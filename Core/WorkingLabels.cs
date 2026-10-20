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
}
public static class WorkingLabels
{
    public static WorkingLabelExport Prepare(PathPolicy paths,ImageRecord record,HashSet<int> classes)
    {
        var export=new WorkingLabelExport{Revision=record.AnnotationVersion,InstanceCount=record.Instances.Count};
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
        return export;
    }
    public static bool Verify(PathPolicy paths,ImageRecord record,WorkingLabelExport export,HashSet<int> classes)
    {
        string expected=$"datasets/working/labels/{RevisionStore.Key(record)}/v{record.AnnotationVersion:D8}.txt";
        if(export.Revision!=record.AnnotationVersion||export.LabelPath!=expected||export.InstanceCount!=record.Instances.Count||export.IsTrainingExport)return false;
        var bytes=File.ReadAllBytes(paths.Read(export.LabelPath));
        return Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant()==export.Sha256&&
            Encoding.UTF8.GetString(bytes)==Polygon.WriteSegmentation(record.Instances,classes);
    }
}
