using System.Text;
using System.Text.Json;

namespace LukkoTumbo.Core;

public static class LabelGeometry
{
    public static bool ValidBox(double[] box) => box.Length == 4 &&
        box.All(x => double.IsFinite(x) && x >= 0 && x <= 1) && box[0] < box[2] && box[1] < box[3];

    public static double[] Normalize(double[] box, ImageRecord record) =>
        [box[0] / record.Width, box[1] / record.Height, box[2] / record.Width, box[3] / record.Height];

    public static double[]? Bounds(SegmentationInstance instance)
    {
        if (instance.IsProposal || instance.RequiresCorrection) return null;
        if (instance.GeometryType == "box")
            return ValidBox(instance.LabelBox) ? instance.LabelBox : null;
        return Polygon.Valid(instance.PolygonPoints) ? Polygon.Bounds(instance.PolygonPoints) : null;
    }

    public static List<NPoint> Rectangle(double[] box) =>
        [new(box[0], box[1]), new(box[2], box[1]), new(box[2], box[3]), new(box[0], box[3])];

    public static void SetBox(SegmentationInstance instance, double[] box, string source)
    {
        if (!ValidBox(box)) throw new FormatException("Invalid bounding box");
        instance.GeometryType = "box";
        instance.GeometrySource = source;
        instance.LabelBox = box;
        instance.PolygonPoints.Clear();
        instance.IsProposal = instance.RequiresCorrection = false;
    }

    public static void SetPolygon(SegmentationInstance instance, List<NPoint> points, string source)
    {
        if (!Polygon.Valid(points)) throw new FormatException("Invalid polygon");
        instance.GeometryType = "polygon";
        instance.GeometrySource = source;
        instance.LabelBox = [];
        instance.PolygonPoints = points;
        instance.IsProposal = instance.RequiresCorrection = false;
    }
}

public static class DualTrainingOutput
{
    public const string Mixed = "model-1-mixed";
    public const string Detection = "model-2-detection";
    static readonly string[] Splits = ["train", "val", "test", "unassigned"];
    public sealed record Target(string InstanceId, int ClassId, double[] Box, string GeometrySource);
    public sealed record Mask(string InstanceId, List<NPoint> Points);
    public sealed record Entry(string SourceIdentity, int Revision, string Split, string Family, string ImageSha256,
        bool ConfirmedNegative, Target[] Targets, Mask[] Masks);

    static string Split(ImageRecord record)
    {
        string value = string.IsNullOrWhiteSpace(record.OriginalSplit) || record.OriginalSplit == "unassigned"
            ? record.Split : record.OriginalSplit;
        return value switch { "train" => "train", "val" or "valid" => "val", "test" => "test", _ => "unassigned" };
    }

    static Entry? Describe(ImageRecord r)
    {
        bool negative = r.Instances.Count == 0 && r.Negative && r.DesktopNegativeConfirmed;
        if (r.Quarantined || r.CorrectionRequired || r.ReviewStatus is "rejected" or "quarantined" or "needs_correction" ||
            (r.Instances.Count == 0 && !negative) || WorkingLabels.SourceHold(r) != "") return null;
        var targets = new List<Target>();
        var masks = new List<Mask>();
        foreach (var instance in r.Instances)
        {
            if (LabelGeometry.Bounds(instance) is not {} bounds) return null;
            string source = instance.GeometryType == "box" ? instance.GeometrySource :
                instance.ClassId == 1 ? "polygon_bounds" : (instance.GeometrySource == "" ? "legacy_polygon" : instance.GeometrySource);
            targets.Add(new(instance.InstanceId, instance.ClassId, bounds, source));
            if (instance.ClassId == 0 && instance.GeometryType != "box")
                masks.Add(new(instance.InstanceId, instance.PolygonPoints));
        }
        return new(r.Identity, r.AnnotationVersion, Split(r), r.SimilarityGroup,
            SessionStateStore.SourceHash(r), negative, [..targets], [..masks]);
    }

    public static bool HasDetection(ImageRecord r) => Describe(r) != null;
    static bool HasMixed(Entry e) => e.Targets.Count(t => t.ClassId == 0) == e.Masks.Length;
    static string Stem(ImageRecord r) => RevisionStore.Key(r);
    static string Image(ImageRecord r, string model, string split) =>
        $"{WorkingDataset.Prefix(r)}/{model}/images/{split}/{Stem(r)}{Path.GetExtension(r.Image).ToLowerInvariant()}";
    static string Label(ImageRecord r, string model, string split) => model == Mixed ?
        $"{WorkingDataset.Prefix(r)}/{model}/annotations/{split}/{Stem(r)}.json" :
        $"{WorkingDataset.Prefix(r)}/{model}/labels/{split}/{Stem(r)}.txt";
    static string Receipt(ImageRecord r) => $"{WorkingDataset.Prefix(r)}/shared-records/{Stem(r)}.json";

    static byte[] Yolo(Entry e) => Encoding.UTF8.GetBytes(string.Concat(e.Targets.Select(t =>
    {
        var b = t.Box;
        return FormattableString.Invariant($"{t.ClassId} {(b[0] + b[2]) / 2:F10} {(b[1] + b[3]) / 2:F10} {b[2] - b[0]:F10} {b[3] - b[1]:F10}\n");
    })));

    static byte[] Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, JsonData.Options);
    static bool Matches(PathPolicy paths, string relative, string hash) =>
        File.Exists(paths.Read(relative)) && WorkingDataset.Hash(paths.Read(relative)) == hash;
    static string ImageHash(PathPolicy paths, ImageRecord record)
    {
        string hash = WorkingDataset.Hash(paths.Read(record.Image));
        string declared = SessionStateStore.SourceHash(record);
        if (declared != "" && !string.Equals(declared, hash, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Training projection source checksum mismatch");
        return hash;
    }

    sealed record Projection(Entry? Entry, string SourceIdentity, int Revision, string Split, string Family,
        string SourceSha256, string? Model1Image, string? Model1Annotation, string? Model2Image, string? Model2Label,
        string RevisionSha256, ImageRecord Record, string State = "complete");

    static Projection Plan(PathPolicy paths, ImageRecord r)
    {
        var entry = Describe(r);
        string hash = ImageHash(paths, r);
        if (entry != null) entry = entry with { ImageSha256 = hash };
        string split = Split(r);
        bool mixed = entry != null && HasMixed(entry);
        string revisionFile = paths.Read(RevisionStore.RelativePath(r));
        var canonical = JsonSerializer.Deserialize<ImageRecord>(File.ReadAllText(revisionFile), JsonData.Options)!;
        string Relative(string path) => path[(WorkingDataset.Prefix(r).Length + 1)..];
        return new(entry, r.Identity, r.AnnotationVersion, split, r.SimilarityGroup, hash,
            mixed ? Relative(Image(r, Mixed, split)) : null, mixed ? Relative(Label(r, Mixed, split)) : null,
            entry != null ? Relative(Image(r, Detection, split)) : null, entry != null ? Relative(Label(r, Detection, split)) : null,
            WorkingDataset.Hash(revisionFile), canonical);
    }

    static bool IsEnabled(Projection projection, string model, string split) =>
        projection.Split == split && (model == Mixed ? projection.Model1Annotation != null : projection.Model2Label != null);

    public static bool IsCurrent(PathPolicy paths, ImageRecord r)
    {
        if (r.AnnotationVersion <= 0 || !File.Exists(paths.Read(Receipt(r)))) return false;
        var p = Plan(paths, r);
        if (!Matches(paths, Receipt(r), WorkingLabels.Hash(Bytes(p)))) return false;
        foreach (string model in new[] { Mixed, Detection })
            foreach (string split in Splits)
            {
                string image = Image(r, model, split), label = Label(r, model, split);
                if (IsEnabled(p, model, split))
                {
                    if (!Matches(paths, image, p.SourceSha256) ||
                        !Matches(paths, label, WorkingLabels.Hash(model == Mixed ? Bytes(p.Entry) : Yolo(p.Entry!))))
                        return false;
                }
                else if (File.Exists(paths.Read(image)) || File.Exists(paths.Read(label))) return false;
            }
        return true;
    }

    internal static void MarkPending(PathPolicy paths, ImageRecord record)
    {
        if (!File.Exists(paths.Read(Receipt(record)))) return;
        WorkingDataset.AtomicWrite(paths, record, Receipt(record), stream => stream.Write(Bytes(new
        {
            source_identity = record.Identity,
            state = "pending"
        })), true);
    }

    // Publish the main record last. The reader rejects interrupted projections.
    internal static void Synchronize(PathPolicy paths, ImageRecord r)
    {
        if (IsCurrent(paths, r)) return;
        var p = Plan(paths, r);
        MarkPending(paths, r);
        foreach (string model in new[] { Mixed, Detection })
            foreach (string split in Splits)
            {
                string image = Image(r, model, split), label = Label(r, model, split);
                if (!IsEnabled(p, model, split))
                {
                    if (File.Exists(paths.Read(label))) File.Delete(paths.Write(label));
                    if (File.Exists(paths.Read(image))) File.Delete(paths.Write(image));
                    continue;
                }
                byte[] data = model == Mixed ? Bytes(p.Entry) : Yolo(p.Entry!);
                if (!Matches(paths, image, p.SourceSha256))
                    WorkingDataset.AtomicWrite(paths, r, image, stream =>
                    {
                        using var input = File.OpenRead(paths.Read(r.Image));
                        input.CopyTo(stream);
                    }, true, p.SourceSha256);
                if (!Matches(paths, label, WorkingLabels.Hash(data)))
                    WorkingDataset.AtomicWrite(paths, r, label, stream => stream.Write(data), true);
            }
        WorkingDataset.AtomicWrite(paths, r, Receipt(r), stream => stream.Write(Bytes(p)), true);
    }

    public static string Export(PathPolicy paths, IEnumerable<ImageRecord> records, RevisionStore store)
    {
        var sources = records.ToList();
        int saved = 0;
        foreach (var source in sources)
            if (store.SynchronizeTraining(source)) saved++;
        if (saved == 0) throw new InvalidOperationException("Save annotations before exporting");
        return WorkingDataset.FolderFor(sources);
    }
}
