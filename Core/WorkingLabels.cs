using System.Security.Cryptography;
using System.Text;

namespace LukkoTumbo.Core;
public sealed class RevisionConflictException(string message):IOException(message);
public sealed class WorkingLabelExport
{
    public string State { get; set; }="incomplete";
    public string LabelPath { get; set; }="";
    public string Sha256 { get; set; }="";
    public int Revision { get; set; }
    public int InstanceCount { get; set; }
    public string Reason { get; set; }="";
    public bool IsTrainingExport { get; set; }=false;
    public string DatasetId { get; set; }="";
    public string ImagePath { get; set; }="";
    public string ImageSha256 { get; set; }="";
    public string PairedLabelPath { get; set; }="";
}
public static class WorkingLabels
{
    public static WorkingLabelExport Prepare(PathPolicy paths,ImageRecord record,HashSet<int> classes)
    {
        var export=new WorkingLabelExport{Revision=record.AnnotationVersion,InstanceCount=record.Instances.Count};
        if(record.AdditionalMetadata?.ContainsKey("deleted_polygons")==true&&!(record.AdditionalMetadata.TryGetValue("deleted_extras_confirmed",out var confirmed)&&confirmed.ValueKind==System.Text.Json.JsonValueKind.True))
        {export.Reason="Removed polygons require explicit extra-component/object resolution";return export;}
        if(record.AdditionalMetadata?.TryGetValue("import_label_errors",out var errors)==true&&errors.GetArrayLength()>0&&record.ReviewStatus is not ("corrected" or "approved_for_training"))
        {export.Reason="Malformed source labels require explicit manual correction";return export;}
        var groups=record.Instances.Where(i=>i.AdditionalMetadata?.ContainsKey("component_group_id")==true).GroupBy(i=>i.AdditionalMetadata!["component_group_id"].ToString());
        if(groups.Any(g=>g.Count()>1)){export.Reason="Multi-component source object cannot silently become separate YOLO instances";return export;}
        if(record.Instances.Any(i=>!Polygon.Valid(i.PolygonPoints))||record.Instances.Count==0&&!record.Negative)
        {export.Reason="Unfinished prompts or empty draft; no partial TXT emitted";return export;}
        var text=Polygon.WriteSegmentation(record.Instances,classes);
        var bytes=new UTF8Encoding(false).GetBytes(text);
        export.State="complete";export.LabelPath=$"datasets/working/labels/{RevisionStore.Key(record)}/v{record.AnnotationVersion:D8}.txt";
        export.Sha256=Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var file=paths.Write(export.LabelPath);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary=paths.Write($"datasets/working/labels/{RevisionStore.Key(record)}/{Guid.NewGuid():N}.pending");
        using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None)){stream.Write(bytes);stream.Flush(true);}
        File.Move(temporary,file,false);
        WorkingDataset.Attach(paths,record,export,bytes);
        return export;
    }
    public static bool Verify(PathPolicy paths,ImageRecord record,WorkingLabelExport export,HashSet<int> classes)
    {
        string expected=$"datasets/working/labels/{RevisionStore.Key(record)}/v{record.AnnotationVersion:D8}.txt";
        if(export.Revision!=record.AnnotationVersion||export.LabelPath!=expected||export.InstanceCount!=record.Instances.Count||export.IsTrainingExport)return false;
        if(export.ImagePath!="")
        {
            string prefix="datasets/working/"+WorkingDataset.DatasetId(record);
            string shared=WorkingDataset.LabeledRoot+"/"+WorkingDataset.DatasetId(record),key=RevisionStore.Key(record),ext=Path.GetExtension(record.Image).ToLowerInvariant();
            bool legacy=export.ImagePath==prefix+"/images/"+key+ext&&export.PairedLabelPath==prefix+"/labels/"+key+$"/v{record.AnnotationVersion:D8}.txt";
            bool current=export.ImagePath==shared+"/images/"+key+ext&&export.PairedLabelPath==shared+"/labels/"+key+$"/v{record.AnnotationVersion:D8}/"+key+".txt";
            if(export.DatasetId!=WorkingDataset.DatasetId(record)||!(legacy||current))return false;
            var paired=File.ReadAllBytes(paths.Read(export.PairedLabelPath));
            if(Convert.ToHexString(SHA256.HashData(paired)).ToLowerInvariant()!=export.Sha256||!File.Exists(paths.Read(export.ImagePath)))return false;
        }
        var bytes=File.ReadAllBytes(paths.Read(export.LabelPath));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()==export.Sha256&&
            Encoding.UTF8.GetString(bytes)==Polygon.WriteSegmentation(record.Instances,classes);
    }
}
