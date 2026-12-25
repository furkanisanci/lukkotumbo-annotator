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
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public string? GeometryType { get; set; }
    public string GeometrySource { get; set; } = "";
    public double[] LabelBox { get; set; } = [];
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
    public bool DesktopNegativeConfirmed { get; set; }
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
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Dictionary<string,int>? ImportMapping { get; set; }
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
            !name.StartsWith("annotations/model-proposals/",StringComparison.Ordinal) &&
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
        try {mutation(Current);ProposalReview.MarkHumanEdits(before,Current);}catch{Current=before;throw;}
        if(Current.Instances.Count>0&&Current.DesktopNegativeConfirmed){Current.DesktopNegativeConfirmed=false;Current.Negative=false;}
        if(Fingerprint(before)==Fingerprint(Current))return;
        if(before.Negative!=Current.Negative||before.Instances.Count!=Current.Instances.Count||before.Instances.Zip(Current.Instances).Any(pair=>pair.First.ClassId!=pair.Second.ClassId||!pair.First.PolygonPoints.SequenceEqual(pair.Second.PolygonPoints)))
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
    static string RevisionFolder(ImageRecord record) => $"annotations/desktop-review/{Key(record)}";
    static bool RevisionName(string path) =>
        System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(path), @"^v\d{8}\.json$");
    static int Version(string path) => int.Parse(Path.GetFileNameWithoutExtension(path)[1..], CultureInfo.InvariantCulture);
    static bool SafeDraftGeometry(SegmentationInstance instance) =>
        (instance.GeometryType != "box" || LabelGeometry.ValidBox(instance.LabelBox)) && instance.PolygonPoints.All(p => p is not null && double.IsFinite(p.X) && double.IsFinite(p.Y) &&
            p.X >= 0 && p.X <= 1 && p.Y >= 0 && p.Y <= 1);

    FileStream Lock(ImageRecord record)
    {
        string directory = paths.Write(RevisionFolder(record));
        Directory.CreateDirectory(directory);
        return new FileStream(paths.Write(RevisionFolder(record) + "/writer.lock"), FileMode.OpenOrCreate,
            FileAccess.ReadWrite, FileShare.None);
    }

    public ImageRecord LoadLatest(ImageRecord source)
    {
        string folder = paths.Read(RevisionFolder(source));
        if (!Directory.Exists(folder)) return JsonData.Copy(source);
        foreach (var candidate in Directory.EnumerateFiles(folder, "v*.json").Where(RevisionName).OrderDescending())
        {
            ImageRecord? local;
            try
            {
                local = JsonSerializer.Deserialize<ImageRecord>(
                    File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root, candidate))), JsonData.Options);
            }
            catch (JsonException) { continue; }
            if (local == null || local.AnnotationVersion != Version(candidate)) continue;
            if (local.DatasetSource != source.DatasetSource || local.SourceImageId != source.SourceImageId || local.Image != source.Image ||
                local.SourceAnnotation != source.SourceAnnotation || local.OriginalAnnotation != source.OriginalAnnotation ||
                SessionStateStore.SourceHash(source) != "" && SessionStateStore.SourceHash(local) != SessionStateStore.SourceHash(source))
                throw new RevisionConflictException("Saved revision belongs to a different source or source bytes");
            if (local.Instances.Select(i => i.InstanceId).Distinct().Count() != local.Instances.Count ||
                local.Instances.Any(i => !classes.Contains(i.ClassId) || !SafeDraftGeometry(i))) continue;
            if (local.WorkingExport is { State: "complete" } export && !WorkingLabels.ValidDescriptor(local, export, classes)) continue;
            ApplySourceHolds(source, local);
            return local;
        }
        return JsonData.Copy(source);
    }

    static void ApplySourceHolds(ImageRecord source, ImageRecord local)
    {
        local.Quarantined |= source.Quarantined;
        foreach (var reason in source.QuarantineReasons)
            if (!local.QuarantineReasons.Contains(reason)) local.QuarantineReasons.Add(reason);
        local.UserReview = source.UserReview;
        local.HumanReviewStatus = source.HumanReviewStatus;
        local.HumanReviewedAt = source.HumanReviewedAt;
        if (source.AdditionalMetadata?.TryGetValue("review_warnings", out var warnings) == true)
            (local.AdditionalMetadata ??= new())["review_warnings"] = warnings.Clone();
        if (source.ReviewStatus == "rejected" || source.HumanReviewStatus == "rejected")
        {
            local.Quarantined = true;
            local.ReviewStatus = "rejected";
        }
        if (source.CorrectionRequired && !(local.ReviewStatus is "corrected" or "approved_for_training" &&
            !local.Instances.SelectMany(i => i.PolygonPoints).SequenceEqual(source.Instances.SelectMany(i => i.PolygonPoints))))
            local.CorrectionRequired = true;
        if (local.ReviewStatus == "approved_for_training" &&
            (local.Quarantined || local.CorrectionRequired || local.Instances.Count == 0 ||
             local.Instances.Any(i => i.RequiresCorrection || LabelGeometry.Bounds(i) == null)))
            local.ReviewStatus = "pending_review";
    }

    public bool CanWriteOutput(ImageRecord record) => WorkingLabels.CanWrite(record, classes);

    public bool NeedsReconciliation(ImageRecord record) => NeedsReconciliation(record, out _);

    public bool NeedsReconciliation(ImageRecord record, out bool outputCurrent)
    {
        outputCurrent = false;
        if (record.AnnotationVersion == 0 || !File.Exists(paths.Read(RelativePath(record)))) return false;
        if (record.WorkingExport is { State: "complete" } previous)
        {
            var output = WorkingLabels.Describe(record, classes);
            output.ImageSha256 = previous.ImageSha256;
            if (output.State == "complete")
            {
                outputCurrent = WorkingDataset.IsCurrent(paths, record, output);
                return !outputCurrent;
            }
        }
        return WorkingDataset.NeedsWithdrawal(paths, record);
    }

    public (ImageRecord Record, WorkingLabelExport Export)? Reconcile(ImageRecord source)
    {
        // Unvisited records are never implicitly labeled. Avoid creating a lock directory for them.
        if (!Directory.Exists(paths.Read(RevisionFolder(source)))) return null;
        using var writeLock = Lock(source);
        var record = LoadLatest(source);
        if (record.AnnotationVersion == 0 || !File.Exists(paths.Read(RelativePath(record)))) return null;
        var export = WorkingLabels.Describe(record, classes);
        if (record.WorkingExport is not { State: "complete" })
        {
            export.State = "incomplete";
            if (!WorkingDataset.NeedsWithdrawal(paths, record)) return null;
        }
        if (export.State == "complete")
        {
            export.ImageSha256 = record.WorkingExport!.ImageSha256;
            if (WorkingDataset.IsCurrent(paths, record, export)) return (record, export);
        }
        WorkingDataset.Prepare(paths, record, export);
        WorkingDataset.Finish(paths, record, export, classes);
        return export.State == "complete" ? (record, export) : null;
    }

    public bool SynchronizeTraining(ImageRecord source)
    {
        if (!Directory.Exists(paths.Read(RevisionFolder(source)))) return false;
        using var writeLock = Lock(source);
        var record = LoadLatest(source);
        if (record.AnnotationVersion == 0) return false;
        DualTrainingOutput.Synchronize(paths, record);
        return DualTrainingOutput.HasDetection(record);
    }

    public string Save(ImageRecord record, string reviewer, bool approve)
    {
        if (approve && string.IsNullOrWhiteSpace(reviewer))
            throw new InvalidOperationException("Reviewer is required for approval");
        paths.Read(record.Image);
        paths.Read(record.SourceAnnotation);
        if (record.Instances.Select(o => o.InstanceId).Distinct().Count() != record.Instances.Count)
            throw new FormatException("Duplicate instance ID");
        if (record.Instances.Any(o => !classes.Contains(o.ClassId) || !SafeDraftGeometry(o)))
            throw new FormatException("Invalid target class or non-normalized polygon");
        if (approve && (record.Quarantined || record.CorrectionRequired ||
            record.ReviewStatus is "rejected" or "quarantined" or "needs_correction" ||
            record.Instances.Count == 0 || record.Instances.Any(i => i.RequiresCorrection)))
            throw new InvalidOperationException("Rejected/quarantined/correction-required/empty records cannot be approved");

        using var writeLock = Lock(record);
        var latest = LoadLatest(record);
        if (record.AnnotationVersion != latest.AnnotationVersion)
            throw new RevisionConflictException($"Revision conflict: opened {record.AnnotationVersion}, current {latest.AnnotationVersion}. Reopen and reconcile your edits.");
        var snapshot = JsonData.Copy(record);
        if (!string.IsNullOrWhiteSpace(reviewer)) snapshot.Reviewer = reviewer.Trim();
        snapshot.Timestamp = DateTimeOffset.UtcNow.ToString("O");
        if (approve) snapshot.ReviewStatus = "approved_for_training";

        string folder = paths.Write(RevisionFolder(record));
        snapshot.AnnotationVersion = Directory.EnumerateFileSystemEntries(folder, "v*.json")
            .Where(RevisionName).Select(Version).DefaultIfEmpty(0).Max() + 1;
        var export = WorkingLabels.Describe(snapshot, classes);
        if (approve && export.State != "complete")
            throw new InvalidOperationException("Incomplete working labels cannot be approved: " + export.Reason);
        WorkingDataset.Prepare(paths, snapshot, export);
        DualTrainingOutput.MarkPending(paths, snapshot);
        snapshot.WorkingExport = export;

        string file = paths.Write(RelativePath(snapshot));
        string temporary = paths.Write(RevisionFolder(record) + $"/{Guid.NewGuid():N}.pending");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, snapshot, JsonData.Options);
                stream.Flush(true);
            }
            File.Move(temporary, file, false);
        }
        finally { File.Delete(temporary); }

        // Publish the committed revision to the caller even if projection fails. Retry then reconciles it.
        record.AnnotationVersion = snapshot.AnnotationVersion;
        record.ReviewStatus = snapshot.ReviewStatus;
        record.Reviewer = snapshot.Reviewer;
        record.Timestamp = snapshot.Timestamp;
        record.WorkingExport = export;
        WorkingDataset.Finish(paths, record, export, classes);
        DualTrainingOutput.Synchronize(paths, record);
        return file;
    }
}
