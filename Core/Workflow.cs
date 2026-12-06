using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LukkoTumbo.Core;

public static class JsonData
{
    public static readonly JsonSerializerOptions Options = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, WriteIndented = true };
    public static T Copy<T>(T value) => JsonSerializer.Deserialize<T>(JsonSerializer.Serialize(value, Options), Options)!;
}
public sealed record NPoint(double X, double Y);
public sealed record ClassDefinition(int Id, string Name, string Color);
public sealed class SegmentationInstance
{
    public string InstanceId { get; set; } = Guid.NewGuid().ToString("N");
    public int ClassId { get; set; }
    public List<NPoint> PolygonPoints { get; set; } = [];
    public double[] BoxPrompt { get; set; } = [];
    public string OriginalAnnotation { get; set; } = "";
    public string ReviewStatus { get; set; } = "pending_review";
    public bool IsProposal { get; set; }
    public bool RequiresCorrection { get; set; }
    public string OriginalClass { get; set; } = "";
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string,JsonElement>? AdditionalMetadata { get; set; }
}
public sealed class ImageRecord
{
    public WorkingLabelExport? WorkingExport { get; set; }
    public string DatasetSource { get; set; } = "";
    public string SourceImageId { get; set; } = "";
    public string Image { get; set; } = "";
    public string SourceAnnotation { get; set; } = "";
    public string OriginalAnnotation { get; set; } = "";
    public string SourceFormat { get; set; } = "segmentation";
    public string OriginalSplit { get; set; } = "";
    public string Split { get; set; } = "";
    public string SimilarityGroup { get; set; } = "";
    public bool Quarantined { get; set; }
    public List<string> QuarantineReasons { get; set; } = [];
    public bool CorrectionRequired { get; set; }
    public string CorrectionBaseline { get; set; } = "";
    public string HumanReviewStatus { get; set; } = "pending_review";
    public bool DesktopHumanReviewed { get; set; }
    public string DesktopHumanReviewedAt { get; set; } = "";
    public string HumanReviewedAt { get; set; } = "";
    public JsonElement? UserReview { get; set; }
    public string ReviewStatus { get; set; } = "pending_review";
    public string Reviewer { get; set; } = "";
    public string Timestamp { get; set; } = "";
    public int AnnotationVersion { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
    public bool Negative { get; set; }
    public List<SegmentationInstance> Instances { get; set; } = [];
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string,JsonElement>? AdditionalMetadata { get; set; }
    public string Identity => DatasetSource + ":" + SourceImageId;
    public string Display => $"{SourceImageId} | {(ReviewStatus=="rejected"?"rejected + hold":Quarantined ? "quarantined" : CorrectionRequired ? "needs_correction" : ReviewStatus)}";
}
public sealed class DatasetManifest
{
    public int SchemaVersion { get; set; }
    public string ClassesFile { get; set; } = "configs/annotation_classes.json";
    public List<ImageRecord> Records { get; set; } = [];
}

public sealed class PathPolicy
{
    public string Root { get; }
    public PathPolicy(string root)
    {
        Root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar);
        RejectLinks(Root);
    }
    public string Read(string relative)
    {
        var full=ReadLexical(relative);RejectLinks(full);return full;
    }
    // Manifest strings may be validated without touching every source file.
    // Actual image/label/revision access MUST still use Read (reparse checked).
    public string ReadLexical(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative) || Path.IsPathRooted(relative) || relative.Contains(':') || relative.Contains('\0'))
            throw new IOException("Only project-relative paths are accepted");
        var parts = relative.Replace('\\','/').Split('/');
        if (parts.Any(p => p is "" or "." or ".." || p.EndsWith(' ') || p.EndsWith('.') ||
                p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
                System.Text.RegularExpressions.Regex.IsMatch(p, @"^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)", System.Text.RegularExpressions.RegexOptions.IgnoreCase)))
            throw new IOException("Unsafe path component");
        var full = Path.GetFullPath(Path.Combine(Root, Path.Combine(parts)));
        if (!full.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new IOException("Project boundary violation");
        return full;
    }
    public string Write(string relative)
    {
        var full=Read(relative);
        var name=relative.Replace('\\','/');
        if (!name.StartsWith("annotations/desktop-review/",StringComparison.Ordinal) &&
            !name.StartsWith("datasets/imports/",StringComparison.Ordinal) &&
            !name.StartsWith("datasets/working/",StringComparison.Ordinal) &&
            !name.StartsWith("annotations/.local-session/",StringComparison.Ordinal) &&
            !name.StartsWith("datasets/working/labels/",StringComparison.Ordinal) &&
            !name.StartsWith(".runtime/annotator-jobs/",StringComparison.Ordinal))
            throw new IOException("Writes restricted to versioned review data and local SAM jobs");
        return full;
    }
    static void RejectLinks(string full)
    {
        for (var current=full; !string.IsNullOrEmpty(current); current=Path.GetDirectoryName(current)!)
            if ((File.Exists(current) || Directory.Exists(current)) && (File.GetAttributes(current)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("Symlink/junction/reparse access rejected");
    }
}

public static class Polygon
{
    public static bool Valid(IReadOnlyList<NPoint> p)
    {
        if(p.Count<3 || p.Distinct().Count()<3 || p.Any(q => !double.IsFinite(q.X)||!double.IsFinite(q.Y)||q.X<0||q.X>1||q.Y<0||q.Y>1))return false;
        double cross(NPoint a,NPoint b,NPoint c)=>(b.X-a.X)*(c.Y-a.Y)-(b.Y-a.Y)*(c.X-a.X);
        bool on(NPoint a,NPoint b,NPoint c)=>Math.Abs(cross(a,b,c))<1e-12&&Math.Min(a.X,b.X)<=c.X&&c.X<=Math.Max(a.X,b.X)&&Math.Min(a.Y,b.Y)<=c.Y&&c.Y<=Math.Max(a.Y,b.Y);
        bool intersects(NPoint a,NPoint b,NPoint c,NPoint d)=>cross(a,b,c)*cross(a,b,d)<0&&cross(c,d,a)*cross(c,d,b)<0||on(a,b,c)||on(a,b,d)||on(c,d,a)||on(c,d,b);
        double area=0;
        for(int i=0;i<p.Count;i++)
        {
            var next=(i+1)%p.Count;
            if(p[i]==p[next])return false;
            area+=p[i].X*p[next].Y-p[next].X*p[i].Y;
            for(int j=i+1;j<p.Count;j++)
                if(j!=next&&!(i==0&&j==p.Count-1)&&intersects(p[i],p[next],p[j],p[(j+1)%p.Count]))return false;
        }
        return Math.Abs(area)>1e-10;
    }
    public static List<SegmentationInstance> ReadSegmentation(string text, HashSet<int> classes)
    {
        var list=new List<SegmentationInstance>();
        foreach(var row in text.Split('\n',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries))
        {
            var t=row.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
            if(t.Length<7||t.Length%2!=1||!int.TryParse(t[0],out int c)||!classes.Contains(c))throw new FormatException("Invalid segmentation row/class; detection rows cannot replace polygons");
            var p=new List<NPoint>();
            for(int i=1;i<t.Length;i+=2)p.Add(new(double.Parse(t[i],CultureInfo.InvariantCulture),double.Parse(t[i+1],CultureInfo.InvariantCulture)));
            if(p.Count>1&&p[0]==p[^1])p.RemoveAt(p.Count-1);
            if(!Valid(p))throw new FormatException("Invalid polygon");
            list.Add(new(){ClassId=c,PolygonPoints=p,OriginalAnnotation=row});
        }
        return list;
    }
    public static string WriteSegmentation(IEnumerable<SegmentationInstance> instances, HashSet<int> classes)
    {
        return string.Join("\n",instances.Select(o => {
            if(!classes.Contains(o.ClassId)||!Valid(o.PolygonPoints))throw new FormatException("Invalid polygon/class; cannot serialize");
            return o.ClassId+" "+string.Join(" ",o.PolygonPoints.SelectMany(p=>new[]{p.X.ToString("R",CultureInfo.InvariantCulture),p.Y.ToString("R",CultureInfo.InvariantCulture)}));
        }));
    }
    public static double[] ReadDetection(string row, Dictionary<int,int?> mapping, out int? targetClass)
    {
        var t=row.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);
        if(t.Length!=5||!int.TryParse(t[0],out int c)||!mapping.TryGetValue(c,out targetClass))throw new FormatException("Invalid detection row/mapping");
        var v=t.Skip(1).Select(x=>double.Parse(x,CultureInfo.InvariantCulture)).ToArray();
        var b=new[]{v[0]-v[2]/2,v[1]-v[3]/2,v[0]+v[2]/2,v[1]+v[3]/2};
        if(v.Any(x=>!double.IsFinite(x))||v[2]<=0||v[3]<=0||b.Any(x=>x<0||x>1))throw new FormatException("Invalid detection bbox");
        return b;
    }
    public static double[] Bounds(IReadOnlyList<NPoint> points)=>[points.Min(p=>p.X),points.Min(p=>p.Y),points.Max(p=>p.X),points.Max(p=>p.Y)];
}

// Retains the legacy editor's image-space transform and cursor-centred zoom.
public sealed class Viewport
{
    public double Zoom { get; set; }=1;
    public double PanX { get; set; }
    public double PanY { get; set; }
    public NPoint ToNormalized(double x,double y,double w,double h)=>new((x-PanX)/Zoom/w,(y-PanY)/Zoom/h);
    public NPoint ToScreen(NPoint p,double w,double h)=>new(p.X*w*Zoom+PanX,p.Y*h*Zoom+PanY);
    public void Fit(double cw,double ch,double w,double h){Zoom=Math.Max(.001,Math.Min(cw/w,ch/h)*.95);PanX=(cw-w*Zoom)/2;PanY=(ch-h*Zoom)/2;}
    public void Wheel(double x,double y,double delta)
    {var px=(x-PanX)/Zoom;var py=(y-PanY)/Zoom;var z=Math.Clamp(Zoom*Math.Clamp(1+delta*.04,.8,1.2),.01,100);PanX=x-px*z;PanY=y-py*z;Zoom=z;}
}

public sealed class EditSession
{
    public ImageRecord Current { get; private set; }
    readonly Stack<ImageRecord> undo=[];readonly Stack<ImageRecord> redo=[];
    public bool CanUndo=>undo.Count>0;
    public bool CanRedo=>redo.Count>0;
    string baseline;
    static string Fingerprint(ImageRecord r){var c=JsonData.Copy(r);c.AnnotationVersion=0;c.Timestamp="";c.Reviewer="";return JsonSerializer.Serialize(c,JsonData.Options);}
    public bool Dirty => Fingerprint(Current)!=baseline;
    public EditSession(ImageRecord record){Current=JsonData.Copy(record);baseline=Fingerprint(Current);}
    public void Change(Action<ImageRecord> mutation)
    {
        var before=JsonData.Copy(Current);
        try {mutation(Current);}catch{Current=before;throw;}
        if(Fingerprint(before)==Fingerprint(Current))return;
        if(before.Instances.Count!=Current.Instances.Count||before.Instances.Zip(Current.Instances).Any(pair=>pair.First.ClassId!=pair.Second.ClassId||!pair.First.PolygonPoints.SequenceEqual(pair.Second.PolygonPoints)))
        {Current.DesktopHumanReviewed=false;Current.DesktopHumanReviewedAt="";}
        undo.Push(before);redo.Clear();
        if(Current.ReviewStatus=="approved_for_training")Current.ReviewStatus="pending_review";
    }
    void Restore(ImageRecord r){r.AnnotationVersion=Current.AnnotationVersion;r.Reviewer=Current.Reviewer;r.Timestamp=Current.Timestamp;r.WorkingExport=Current.WorkingExport;Current=r;}
    public void Undo(){if(undo.TryPop(out var r)){redo.Push(Current);Restore(r);}}
    public void Redo(){if(redo.TryPop(out var r)){undo.Push(Current);Restore(r);}}
    public void Saved(){baseline=Fingerprint(Current);}
    public void AcceptSaved(ImageRecord committed){if(committed.Identity!=Current.Identity)throw new InvalidOperationException("Saved identity mismatch");Current=JsonData.Copy(committed);Saved();}
}

public sealed class RevisionStore(PathPolicy paths, HashSet<int> classes)
{
    public static string Key(ImageRecord r)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(r.Identity))).ToLowerInvariant();
    public static string RelativePath(ImageRecord r)=>$"annotations/desktop-review/{Key(r)}/v{r.AnnotationVersion:D8}.json";
    public ImageRecord LoadLatest(ImageRecord source)
    {
        var dir=paths.Write("annotations/desktop-review/"+Key(source)+"/probe.json");
        var folder=Path.GetDirectoryName(dir)!;
        if(!Directory.Exists(folder))return JsonData.Copy(source);
        var files=Directory.GetFiles(folder,"v*.json").Where(p=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p),@"^v\d{8}\.json$")).OrderDescending().ToList();
        if(files.Count==0)return JsonData.Copy(source);
        foreach(var candidate in files)
        {
        ImageRecord local;
        try {
            local=JsonSerializer.Deserialize<ImageRecord>(File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root,candidate))),JsonData.Options)!;
            if(local==null||local.AnnotationVersion!=int.Parse(Path.GetFileNameWithoutExtension(candidate)[1..],CultureInfo.InvariantCulture)||local.Identity!=source.Identity||local.Image!=source.Image||local.SourceAnnotation!=source.SourceAnnotation||local.OriginalAnnotation!=source.OriginalAnnotation)continue;
            if(SessionStateStore.SourceHash(source)!=""&&SessionStateStore.SourceHash(local)!=SessionStateStore.SourceHash(source))continue;
            if(local.Instances.Select(i=>i.InstanceId).Distinct().Count()!=local.Instances.Count||local.Instances.Any(i=>!classes.Contains(i.ClassId)||!(i.PolygonPoints.Count==0&&source.SourceFormat=="detection")&&!Polygon.Valid(i.PolygonPoints)))continue;
            if(local.WorkingExport is {State:"complete"} export && !WorkingLabels.Verify(paths,local,export,classes))continue;
        } catch(JsonException){continue;} catch(IOException){continue;}
        local.Quarantined|=source.Quarantined;
        foreach(var reason in source.QuarantineReasons)if(!local.QuarantineReasons.Contains(reason))local.QuarantineReasons.Add(reason);
        local.UserReview=source.UserReview;local.HumanReviewStatus=source.HumanReviewStatus;local.HumanReviewedAt=source.HumanReviewedAt;
        if(source.AdditionalMetadata?.TryGetValue("review_warnings",out var warnings)==true)
        {(local.AdditionalMetadata??=new())["review_warnings"]=warnings.Clone();}
        if(source.ReviewStatus=="rejected"||source.HumanReviewStatus=="rejected")
        {local.Quarantined=true;local.ReviewStatus="rejected";}
        // Only an explicit corrected revision with changed geometry may clear a source correction hold.
        if(source.CorrectionRequired&&!(local.ReviewStatus is "corrected" or "approved_for_training" &&
            JsonSerializer.Serialize(local.Instances.Select(i=>i.PolygonPoints),JsonData.Options)!=JsonSerializer.Serialize(source.Instances.Select(i=>i.PolygonPoints),JsonData.Options)))local.CorrectionRequired=true;
        if(local.ReviewStatus=="approved_for_training"&&(local.Quarantined||local.CorrectionRequired||local.Instances.Count==0&&!local.Negative||local.Instances.Any(i=>i.RequiresCorrection||i.PolygonPoints.Count==0)))local.ReviewStatus="pending_review";
        return local;
        }
        return JsonData.Copy(source);
    }
    public string Save(ImageRecord record,string reviewer,bool approve)
    {
        if(approve&&string.IsNullOrWhiteSpace(reviewer))throw new InvalidOperationException("Reviewer is required for approval");
        paths.Read(record.Image);paths.Read(record.SourceAnnotation);
        if(record.Instances.Select(o=>o.InstanceId).Distinct().Count()!=record.Instances.Count)throw new FormatException("Duplicate instance ID");
        foreach(var o in record.Instances)
        {
            if(!classes.Contains(o.ClassId))throw new FormatException("Invalid target class ID");
            if(o.PolygonPoints.Count==0&&record.SourceFormat=="detection"&&!approve)continue;
            if(!Polygon.Valid(o.PolygonPoints))throw new FormatException("Invalid polygon");
        }
        if(approve&&(record.Quarantined||record.CorrectionRequired||record.ReviewStatus is "rejected" or "quarantined" or "needs_correction"||record.Instances.Count==0||record.Instances.Any(i=>i.RequiresCorrection)))
            throw new InvalidOperationException("Rejected/quarantined/correction-required/empty records cannot be approved");
        var folder=Path.GetDirectoryName(paths.Write("annotations/desktop-review/"+Key(record)+"/probe.json"))!;
        Directory.CreateDirectory(folder);
        // Cross-process exclusive lock plus optimistic base revision check. Never silently overwrite.
        using var writeLock=new FileStream(paths.Write("annotations/desktop-review/"+Key(record)+"/writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        var latest=LoadLatest(record);
        if(record.AnnotationVersion!=latest.AnnotationVersion)
            throw new RevisionConflictException($"Revision conflict: opened {record.AnnotationVersion}, current {latest.AnnotationVersion}. Reopen this image and reconcile your edits.");
        var snapshot=JsonData.Copy(record);snapshot.Reviewer=reviewer.Trim();snapshot.Timestamp=DateTimeOffset.UtcNow.ToString("O");
        if(approve)snapshot.ReviewStatus="approved_for_training";
        else if(snapshot.ReviewStatus=="approved_for_training")snapshot.ReviewStatus="pending_review";
        var current=Directory.GetFiles(folder,"v*.json").Where(p=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p),@"^v\d{8}\.json$")).Select(p=>int.Parse(Path.GetFileNameWithoutExtension(p)[1..],CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max();
        var labels=Path.GetDirectoryName(paths.Write("datasets/working/labels/"+Key(record)+"/probe.txt"))!;
        if(Directory.Exists(labels))current=Math.Max(current,Directory.GetFiles(labels,"v*.txt").Where(p=>System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(p),@"^v\d{8}\.txt$")).Select(p=>int.Parse(Path.GetFileNameWithoutExtension(p)[1..],CultureInfo.InvariantCulture)).DefaultIfEmpty(0).Max());
        snapshot.AnnotationVersion=current+1;
        // TXT first, authoritative JSON commit LAST. Orphan TXT is never a committed revision.
        snapshot.WorkingExport=WorkingLabels.Prepare(paths,snapshot,classes);
        if(approve&&snapshot.WorkingExport.State!="complete")throw new InvalidOperationException("Incomplete working labels cannot be approved: "+snapshot.WorkingExport.Reason);
        var file=paths.Write("annotations/desktop-review/"+Key(record)+$"/v{snapshot.AnnotationVersion:D8}.json");
        var temporary=paths.Write("annotations/desktop-review/"+Key(record)+"/"+Guid.NewGuid().ToString("N")+".pending");
        // No replace/delete of any previous correct version, even on failure/race.
        using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {JsonSerializer.Serialize(stream,snapshot,JsonData.Options);stream.Flush(true);}
        File.Move(temporary,file,false);
        record.AnnotationVersion=snapshot.AnnotationVersion;record.ReviewStatus=snapshot.ReviewStatus;record.Reviewer=snapshot.Reviewer;record.Timestamp=snapshot.Timestamp;
        record.WorkingExport=snapshot.WorkingExport;
        return file;
    }
}
