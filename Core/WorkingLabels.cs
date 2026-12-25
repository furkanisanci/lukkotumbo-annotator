using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LukkoTumbo.Core;

public sealed class RevisionConflictException(string message):IOException(message);

public sealed class WorkingLabelExport
{
    public int LayoutVersion { get; set; }
    public string State { get; set; } = "incomplete";
    public string LabelPath { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public int Revision { get; set; }
    public int InstanceCount { get; set; }
    public string Reason { get; set; } = "";
    public bool IsTrainingExport { get; set; }
    public string DatasetId { get; set; } = "";
    public string ImagePath { get; set; } = "";
    public string ImageSha256 { get; set; } = "";
    public string PairedLabelPath { get; set; } = "";
}
public static class WorkingLabels
{
    internal static WorkingLabelExport Describe(ImageRecord record, HashSet<int> classes)
    {
        var result = new WorkingLabelExport { LayoutVersion = 2, Revision = record.AnnotationVersion,
            InstanceCount = record.Instances.Count, Reason = PendingReason(record) };
        if (result.Reason != "") return result;
        result.State = "complete";
        result.DatasetId = WorkingDataset.DatasetId(record);
        result.ImagePath = WorkingDataset.ImagePath(record);
        result.LabelPath = result.PairedLabelPath = WorkingDataset.LabelPath(record);
        result.Sha256 = Hash(Bytes(record, classes));
        return result;
    }

    internal static bool CanWrite(ImageRecord record, HashSet<int> classes) =>
        record.Instances.All(instance => classes.Contains(instance.ClassId)) && PendingReason(record) == "";

    internal static string SourceHold(ImageRecord record)
    {
        if (record.AdditionalMetadata?.ContainsKey("deleted_polygons") == true &&
            !(record.AdditionalMetadata.TryGetValue("deleted_extras_confirmed", out var confirmed) &&
              confirmed.ValueKind == JsonValueKind.True))
            return "Removed polygons require explicit extra-component/object resolution";
        if (record.AdditionalMetadata?.TryGetValue("import_label_errors", out var errors) == true &&
            errors.ValueKind == JsonValueKind.Array && errors.GetArrayLength() > 0 &&
            record.ReviewStatus is not ("corrected" or "approved_for_training"))
            return "Malformed source labels require explicit manual correction";
        if (record.Instances.Where(i => i.AdditionalMetadata?.ContainsKey("component_group_id") == true)
            .GroupBy(i => i.AdditionalMetadata!["component_group_id"].ToString()).Any(g => g.Count() > 1))
            return "Multi-component source object cannot silently become separate YOLO instances";
        return "";
    }

    static string PendingReason(ImageRecord record)
    {
        string hold = SourceHold(record);
        if (hold != "") return hold;
        if (record.Instances.Any(i => !Polygon.Valid(i.PolygonPoints)) ||
            record.Instances.Count == 0 && !(record.Negative && record.DesktopNegativeConfirmed))
            return "Unfinished or invalid geometry, or absence not explicitly confirmed";
        return "";
    }

    internal static byte[] Bytes(ImageRecord record, HashSet<int> classes) =>
        Encoding.UTF8.GetBytes(Polygon.WriteSegmentation(record.Instances, classes));
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    // A working file can be replaced, withdrawn or missing without losing the JSON revision.
    internal static bool ValidDescriptor(ImageRecord record, WorkingLabelExport export, HashSet<int> classes)
    {
        if (export.Revision != record.AnnotationVersion || export.InstanceCount != record.Instances.Count ||
            export.IsTrainingExport || !record.Instances.All(i => Polygon.Valid(i.PolygonPoints)) ||
            export.Sha256 != Hash(Bytes(record, classes))) return false;
        if (export.LayoutVersion == 2)
            return export.LabelPath == WorkingDataset.LabelPath(record) && export.PairedLabelPath == export.LabelPath &&
                export.ImagePath == WorkingDataset.ImagePath(record) && export.DatasetId == WorkingDataset.DatasetId(record) &&
                !string.IsNullOrEmpty(export.ImageSha256);
        if (export.LayoutVersion != 0) return false;
        string key = RevisionStore.Key(record), version = $"v{record.AnnotationVersion:D8}";
        string datasetId = WorkingDataset.DatasetId(record), prefix = "datasets/working/" + datasetId;
        string extension = Path.GetExtension(record.Image).ToLowerInvariant();
        return export.LabelPath == $"datasets/working/labels/{key}/{version}.txt" &&
            (export.ImagePath == "" && export.PairedLabelPath == "" ||
             export.DatasetId == datasetId &&
             (export.ImagePath == WorkingDataset.ImagePath(record) &&
              export.PairedLabelPath == $"{WorkingDataset.Prefix(record)}/labels/{key}/{version}/{key}.txt" ||
              export.ImagePath == $"{prefix}/images/{key}{extension}" &&
              export.PairedLabelPath == $"{prefix}/labels/{key}/{version}.txt"));
    }

    public static bool Verify(PathPolicy paths, ImageRecord record, WorkingLabelExport export, HashSet<int> classes) =>
        ValidDescriptor(record, export, classes) && WorkingDataset.IsCurrent(paths, record, export);
}
