using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace LukkoTumbo.Core;
public sealed class LocalSession
{
    public int SchemaVersion { get; set; }=1;
    public string ManifestPath { get; set; }="";
    public string Fingerprint { get; set; }="";
    public string LastViewedIdentity { get; set; }="";
    public string LastCompletedIdentity { get; set; }="";
    public string LastSavedIdentity { get; set; }="";
    public int LastSavedRevision { get; set; }
    public string Search { get; set; }="";
    public string Filter { get; set; }="All statuses";
    public string Sort { get; set; }="Manifest order";
    public string SourceClass { get; set; }="All source classes";
    public string Queue { get; set; }="pending_review";
    public string Tool { get; set; }="select";
    public bool ShowMasks { get; set; }=true;
    public bool ShowBoxes { get; set; }=true;
    public bool ShowRawMask { get; set; }
    public double MaskOpacity { get; set; }=.3;
    public bool HadUnsavedChanges { get; set; }
    public string Timestamp { get; set; }="";
}
public sealed class SessionStateStore(PathPolicy paths)
{
    static string Hash(string s)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    string Folder(string manifest)=>$"annotations/.local-session/{Hash(Environment.MachineName+"|"+Environment.UserName)}/{Hash(manifest.Replace('\\','/'))}";
    public static string Fingerprint(IEnumerable<ImageRecord> records)
    {
        using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var r in records.OrderBy(r=>r.Identity,StringComparer.Ordinal))
            hash.AppendData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]{r.Identity,r.Image,r.SourceAnnotation,r.OriginalAnnotation,r.SourceFormat,SourceHash(r)})));
        return Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
    }
    public static string SourceHash(ImageRecord r)=>r.AdditionalMetadata?.TryGetValue("image_sha256",out var value)==true&&value.ValueKind==JsonValueKind.String?value.GetString()??"":"";
    public LocalSession? Load(string manifest,out string warning)
    {
        paths.Read(manifest);warning="";
        string folder=Path.GetDirectoryName(paths.Write(Folder(manifest)+"/probe.json"))!;
        if(!Directory.Exists(folder))return null;
        // Incomplete .pending files are never candidates; corrupt newest falls back to prior journal entry.
        foreach(var file in Directory.EnumerateFiles(folder,"s*.json").OrderDescending(StringComparer.Ordinal))
        {
            try
            {
                var state=JsonSerializer.Deserialize<LocalSession>(File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root,file))),JsonData.Options);
                if(state==null||state.SchemaVersion!=1||state.ManifestPath!=manifest||state.Tool!="select"||!double.IsFinite(state.MaskOpacity)||state.MaskOpacity<0||state.MaskOpacity>1||!DateTimeOffset.TryParse(state.Timestamp,CultureInfo.InvariantCulture,out _))throw new JsonException("Invalid session contract");
                return state;
            }
            catch(Exception ex)when(ex is JsonException or IOException or FormatException){warning="Invalid session entry ignored; recovered prior valid state if available";}
        }
        return null;
    }
    public string Save(LocalSession state)
    {
        paths.Read(state.ManifestPath);state.SchemaVersion=1;state.Tool="select";state.Timestamp=DateTimeOffset.UtcNow.ToString("O");
        string relative=Folder(state.ManifestPath)+$"/s{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.json";
        string file=paths.Write(relative);Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary=paths.Write(relative+".pending");
        using(var stream=new FileStream(temporary,FileMode.CreateNew,FileAccess.Write,FileShare.None))
        {JsonSerializer.Serialize(stream,state,JsonData.Options);stream.Flush(true);}
        File.Move(temporary,file,false);return relative;
    }
}

public static class SessionRecovery
{
    public static ImageRecord? Resolve(LocalSession state,IReadOnlyDictionary<string,ImageRecord> records,PathPolicy paths,out string warning)
    {
        warning="";
        if(records.TryGetValue(state.LastViewedIdentity,out var remembered)&&File.Exists(paths.Read(remembered.Image)))return remembered;
        if(state.LastViewedIdentity!="")warning="Last viewed image missing/removed; prior session entries retained.";
        return records.Values.FirstOrDefault(r=>File.Exists(paths.Read(r.Image)));
    }
}

public sealed record ReviewSummary(string Identity,string Status,bool DraftSaved,bool HumanReviewed,bool Approved,bool Correction,bool Rejected,bool Quarantined,string SamState,bool SamGeometryValid,bool SamQualityWarning)
{
    public static ReviewSummary From(ImageRecord r)
    {
        bool metrics=r.Instances.Any(i=>i.AdditionalMetadata?.ContainsKey("geometry_metrics")==true);
        bool valid=r.Instances.Any(i=>i.AdditionalMetadata?.TryGetValue("geometry_metrics",out var m)==true&&m.TryGetProperty("geometry_valid",out var v)&&v.ValueKind==JsonValueKind.True);
        bool warning=r.Instances.Any(i=>i.AdditionalMetadata?.TryGetValue("geometry_metrics",out var m)==true&&m.TryGetProperty("requires_correction",out var v)&&v.ValueKind==JsonValueKind.True);
        bool failed=r.AdditionalMetadata?.TryGetValue("sam_failure",out _)==true||r.AdditionalMetadata?.TryGetValue("sam_pilot",out var pilot)==true&&pilot.TryGetProperty("failure_reason",out _);
        string sam=failed||metrics&&!valid?"sam_failed":metrics||r.Instances.Any(i=>i.IsProposal)?"sam_proposed":"sam_not_processed";
        bool rejected=r.ReviewStatus=="rejected"||r.HumanReviewStatus=="rejected";
        string status=rejected?"rejected":r.Quarantined?"quarantined":r.CorrectionRequired?"needs_correction":r.ReviewStatus;
        bool approved=r.ReviewStatus=="approved_for_training"&&!r.Quarantined&&!r.CorrectionRequired&&r.Instances.Count>0&&r.Instances.All(i=>i.PolygonPoints.Count>=3&&!i.RequiresCorrection);
        return new(r.Identity,status,r.AnnotationVersion>0,r.HumanReviewStatus=="reviewed"||r.DesktopHumanReviewed||r.ReviewStatus is "reviewed" or "approved_for_training",approved,r.CorrectionRequired,rejected,r.Quarantined,sam,valid,warning);
    }
    public bool Matches(string filter)=>filter switch
    {
        "All statuses"=>true,"needs_correction"=>Correction,"technical_quarantine" or "quarantined"=>Quarantined,
        "sam_geometry_valid"=>SamGeometryValid,"sam_quality_warning"=>SamQualityWarning,
        "sam_failed" or "sam_not_processed" or "sam_proposed"=>SamState==filter,
        "draft_saved"=>DraftSaved,"human_reviewed"=>HumanReviewed,"approved_for_training"=>Approved,
        "rejected"=>Rejected,"pending_review"=>!HumanReviewed&&!Approved&&!Rejected,_=>Status==filter
    };
}
