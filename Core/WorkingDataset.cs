using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LukkoTumbo.Core;
public static class WorkingDataset
{
    public const string LabeledRoot="datasets/working/labeled-output";
    public static string DatasetId(ImageRecord r)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.DatasetSource))).ToLowerInvariant()[..24];
    static string Hash(string file){using var stream=File.OpenRead(file);return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();}
    public static void Attach(PathPolicy paths,ImageRecord record,WorkingLabelExport export,byte[] labels)
    {
        string source=paths.Read(record.Image);if(!File.Exists(source))return; // Legacy synthetic/source-less revisions remain readable.
        export.DatasetId=DatasetId(record);string prefix=LabeledRoot+"/"+export.DatasetId;
        string expected=SessionStateStore.SourceHash(record);string hash=Hash(source);if(expected!=""&&!hash.Equals(expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Source image checksum mismatch");
        export.ImagePath=prefix+"/images/"+RevisionStore.Key(record)+Path.GetExtension(source).ToLowerInvariant();export.ImageSha256=hash;
        string image=paths.Write(export.ImagePath);Directory.CreateDirectory(Path.GetDirectoryName(image)!);
        if(File.Exists(image)){if(Hash(paths.Read(export.ImagePath))!=hash)throw new IOException("Working image changed; raw source was not overwritten");}
        else
        {
            string temp=paths.Write(prefix+"/images/"+Guid.NewGuid().ToString("N")+".pending");
            using(var input=File.OpenRead(source))using(var output=new FileStream(temp,FileMode.CreateNew)){input.CopyTo(output);output.Flush(true);}
            if(Hash(temp)!=hash)throw new IOException("Source changed during image copy");File.Move(temp,image,false);
        }
        export.PairedLabelPath=prefix+"/labels/"+RevisionStore.Key(record)+$"/v{record.AnnotationVersion:D8}/"+RevisionStore.Key(record)+".txt";
        string label=paths.Write(export.PairedLabelPath);Directory.CreateDirectory(Path.GetDirectoryName(label)!);
        using(var output=new FileStream(label,FileMode.CreateNew)){output.Write(labels);output.Flush(true);}
        // Versioned reference only; authoritative JSON is still committed last by RevisionStore.
        string receipt=paths.Write(prefix+"/metadata/"+RevisionStore.Key(record)+$"/v{record.AnnotationVersion:D8}.json");Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);
        using var f=new FileStream(receipt,FileMode.CreateNew);JsonSerializer.Serialize(f,new{revision=RevisionStore.RelativePath(record),image=export.ImagePath,label=export.PairedLabelPath,image_sha256=hash,label_sha256=export.Sha256,source_identity=record.Identity,record.OriginalSplit,record.Split,record.Quarantined,authoritative_json_commit_required=true,training_approval=false},JsonData.Options);f.Flush(true);
    }
    public static void ProjectLegacy(PathPolicy paths,ImageRecord record)
    {
        var e=record.WorkingExport;if(record.AnnotationVersion<=0||e?.State!="complete"||e.ImagePath.StartsWith(LabeledRoot+"/",StringComparison.Ordinal))return;
        if(!WorkingLabels.Verify(paths,record,e,[0,1]))throw new IOException("Legacy label checksum mismatch; projection stopped");
        string source=e.ImagePath!=""?e.ImagePath:record.Image;if(!File.Exists(paths.Read(source)))return;
        string hash=Hash(paths.Read(source));string declared=e.ImageSha256!=""?e.ImageSha256:SessionStateStore.SourceHash(record);if(declared!=""&&hash!=declared)throw new IOException("Legacy image checksum mismatch");
        string prefix=LabeledRoot+"/"+DatasetId(record),key=RevisionStore.Key(record);string image=prefix+"/images/"+key+Path.GetExtension(source).ToLowerInvariant();string label=prefix+"/labels/"+key+$"/v{record.AnnotationVersion:D8}/"+key+".txt";
        foreach(var (src,dest,expected) in new[]{(source,image,hash),(e.LabelPath,label,e.Sha256)})
        {string target=paths.Write(dest);if(File.Exists(target)){if(Hash(target)!=expected)throw new IOException("Existing labeled output changed");continue;}Directory.CreateDirectory(Path.GetDirectoryName(target)!);using var input=File.OpenRead(paths.Read(src));using var output=new FileStream(target,FileMode.CreateNew);input.CopyTo(output);output.Flush(true);}
        string metadata=prefix+"/metadata/"+key+$"/v{record.AnnotationVersion:D8}.json";if(!File.Exists(paths.Read(metadata))){Directory.CreateDirectory(Path.GetDirectoryName(paths.Write(metadata))!);using var f=new FileStream(paths.Write(metadata),FileMode.CreateNew);JsonSerializer.Serialize(f,new{revision=RevisionStore.RelativePath(record),image,label,image_sha256=hash,label_sha256=e.Sha256,legacy_projection=true,record.OriginalSplit,record.Split,record.Quarantined,training_approval=false},JsonData.Options);f.Flush(true);}
    }
    public static string Export(PathPolicy paths,IEnumerable<ImageRecord> records,RevisionStore store)
    {
        var ready=new List<ImageRecord>();int incomplete=0;
        foreach(var source in records)
        {
            var r=store.LoadLatest(source);var e=r.WorkingExport;
            if((e==null||(e.State=="complete"&&e.ImagePath==""))&&r.Instances.Count>0&&r.Instances.All(i=>Polygon.Valid(i.PolygonPoints)))
            {store.Save(r,"",false);e=r.WorkingExport;}
            if(e?.State!="complete"||e.ImagePath==""||e.PairedLabelPath==""){incomplete++;continue;}
            if(!WorkingLabels.Verify(paths,r,e,[0,1])||Hash(paths.Read(e.ImagePath))!=e.ImageSha256||Hash(paths.Read(e.PairedLabelPath))!=e.Sha256)throw new IOException("Working image/label pairing mismatch; export stopped");
            ready.Add(r);
        }
        if(ready.Count==0)throw new InvalidOperationException("No complete saved image/label pairs; drafts remain recoverable");
        bool multiple=ready.Select(DatasetId).Distinct().Count()>1;
        string prefix=LabeledRoot+"/"+(multiple?"export-bundles":DatasetId(ready[0])+"/exports")+"/"+Guid.NewGuid().ToString("N");
        var entries=new List<object>();
        foreach(var r in ready)
        {
            var e=r.WorkingExport!;string key=RevisionStore.Key(r),group=multiple?"datasets/"+DatasetId(r)+"/":"";string image=group+"images/"+key+Path.GetExtension(e.ImagePath);string label=group+"labels/"+key+".txt";
            foreach(var (src,dest) in new[]{(e.ImagePath,image),(e.PairedLabelPath,label)}){string target=paths.Write(prefix+"/"+dest);Directory.CreateDirectory(Path.GetDirectoryName(target)!);using var input=File.OpenRead(paths.Read(src));using var output=new FileStream(target,FileMode.CreateNew);input.CopyTo(output);output.Flush(true);}
            entries.Add(new{image,label,source_identity=r.Identity,revision=r.AnnotationVersion,image_sha256=e.ImageSha256,label_sha256=e.Sha256,original_split=r.OriginalSplit,split=r.Split,quarantined=r.Quarantined,review_status=r.ReviewStatus,training_approval=false});
        }
        using(var f=new FileStream(paths.Write(prefix+"/export-manifest.json"),FileMode.CreateNew)){JsonSerializer.Serialize(f,new{schema_version=1,kind="working_not_training",incomplete_drafts_excluded=incomplete,records=entries,training_approval=false},JsonData.Options);f.Flush(true);}
        return prefix;
    }
}
