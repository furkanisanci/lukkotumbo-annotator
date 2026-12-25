using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using LukkoTumbo.Core;

namespace Annotator.ViewModels;

public enum SaveOutcome { NoChanges, DraftPending, OutputUpdated, OutputCurrent }

public sealed partial class WorkspaceViewModel : ObservableObject
{
    public PathPolicy Paths { get; }
    public List<ClassDefinition> Classes { get; }
    public List<ImageRecord> Records { get; private set; }=[];
    public EditSession? Session { get; private set; }
    public ImageRecord? Source { get; private set; }
    public RevisionStore Store { get; }
    public SessionStateStore Sessions { get; }
    public LocalSession LocalSession { get; private set; }=new();
    public Dictionary<string,ReviewSummary> Summaries { get; }=new(StringComparer.Ordinal);
    public Dictionary<string,ImageRecord> ByIdentity { get; private set; }=new(StringComparer.Ordinal);
    public string SessionNotice { get; private set; }="";
    public string ProgressText { get; private set; }="";
    public string ManifestPath { get; private set; }="";
    public bool HasActiveDataset=>ManifestPath!="";
    public void Unload(bool discardUnsaved=false)
    {
        RequireIdle();if(Session?.Dirty==true&&!discardUnsaved)throw new InvalidOperationException("Save Draft, cancel, or explicitly discard unsaved changes before closing");
        PendingToolInteraction=false;
        if(TrackSessions&&ManifestPath!=""){LocalSession.HadUnsavedChanges=false;Sessions.Save(LocalSession);}
        proposalRuns=[];proposalRecords=[];pendingCounts.Clear();SelectedProposalId="";Session=null;Source=null;Records=[];ByIdentity=[];Summaries.Clear();ManifestPath="";SaveError="";LocalSession=new();SessionNotice="";ProgressText="";RevisionPath="";LastSaveOutcome=SaveOutcome.NoChanges;SaveFeedback="No changes to save";SelectedIndex=-1;persistedSession="";
        Message("No Dataset Open — Import Dataset to begin");
    }
    public bool TrackSessions { get; }
    public bool PendingToolInteraction { get; set; }
    string persistedSession="";
    int sourceGroupCount;
    public string Status { get; private set; }="Offline — open a project-local desktop manifest";
    public string Reviewer { get; set; }="";
    public int ActiveClass { get; set; }
    public bool PotholeBoxMode { get; set; }
    public int SelectedIndex { get; set; }=-1;
    public string SaveFeedback { get; private set; }="No changes to save";
    public string RevisionPath { get; private set; }="";
    public bool IsSaving {get;private set;}
    public string SaveError {get;private set;}="";
    public bool HasSaveCandidate => Session is { } session &&
        (session.Dirty || session.Current.AnnotationVersion > 0 || session.Current.Instances.Count > 0 ||
         session.Current.DesktopNegativeConfirmed);
    public SaveOutcome LastSaveOutcome { get; private set; }
    string SaveStateText => LastSaveOutcome switch
    {
        SaveOutcome.OutputUpdated => "Saved ✓ — Output updated",
        SaveOutcome.DraftPending => "Draft saved — Output pending",
        SaveOutcome.OutputCurrent => "Saved — Output already current",
        _ => "Saved — No changes"
    };
    public string SaveState => IsSaving ? "Saving..." : SaveFeedback == "Save failed" ? "Save failed" :
        Session?.Dirty == true ? "Unsaved changes" : SaveStateText;
    void RequireIdle(){if(IsSaving)throw new InvalidOperationException("Wait for the current save to finish");}
    public event Action? Changed;
    public WorkspaceViewModel(string root,bool trackSessions=true)
    {
        TrackSessions=trackSessions;
        Paths=new(root);
        Sessions=new(Paths);
        Classes=JsonSerializer.Deserialize<List<ClassDefinition>>(File.ReadAllText(Paths.Read("configs/annotation_classes.json")),JsonData.Options)!;
        if(Classes.Count!=2||Classes[0].Id!=0||Classes[0].Name!="pothole"||Classes[1].Id!=1||Classes[1].Name!="speed_bump")throw new FormatException("Canonical class configuration mismatch");
        Store=new(Paths,Classes.Select(c=>c.Id).ToHashSet());
    }
    public void Message(string text){Status=text;Changed?.Invoke();}
    public void Load(string manifest)
    {
        RequireIdle();if(HasActiveDataset&&ManifestPath!=manifest.Replace('\\','/'))throw new InvalidOperationException("Close Dataset before opening another dataset");
        if(Session?.Dirty==true)throw new InvalidOperationException("Save Draft or Undo unsaved edits before opening another dataset");
        var data=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(Paths.Read(manifest)),JsonData.Options)!;
        if(data.SchemaVersion!=1||data.ClassesFile!="configs/annotation_classes.json")throw new FormatException("Unsupported adapter manifest");
        if(data.Records.Any(r=>string.IsNullOrWhiteSpace(r.DatasetSource)||string.IsNullOrWhiteSpace(r.SourceImageId)))throw new FormatException("Source identities must be nonempty");
        if(data.Records.Select(r=>r.Identity).Distinct().Count()!=data.Records.Count)throw new FormatException("Duplicate source identity");
        foreach(var r in data.Records)
        {
            Paths.ReadLexical(r.Image);Paths.ReadLexical(r.SourceAnnotation);
            if(r.SourceFormat is not ("segmentation" or "detection"))throw new FormatException("Unsupported source annotation format");
            foreach(var instance in r.Instances)
            {
                if(!Classes.Any(c=>c.Id==instance.ClassId))throw new FormatException("Invalid target class in manifest");
                if(instance.PolygonPoints.Count>0&&!Polygon.Valid(instance.PolygonPoints))throw new FormatException("Invalid source polygon; manifest rejected without saving");
                if(instance.PolygonPoints.Count==0&&r.SourceFormat=="segmentation")throw new FormatException("Segmentation instance cannot be silently converted to a box");
            }
        }
        Records=data.Records;Session=null;Source=null;SelectedIndex=-1;
        sourceGroupCount=Records.Select(r=>string.IsNullOrEmpty(r.SimilarityGroup)?r.Identity:r.SimilarityGroup).Distinct().Count();
        ManifestPath=manifest.Replace('\\','/');ByIdentity=Records.ToDictionary(r=>r.Identity,StringComparer.Ordinal);
        Summaries.Clear();foreach(var r in Records)Summaries[r.Identity]=ReviewSummary.From(r);
        // Visit only identities with local revisions, not every image/label on disk.
        var keys=Records.ToDictionary(RevisionStore.Key,StringComparer.Ordinal);
        var revisionRoot=Paths.Read("annotations/desktop-review");
        if(Directory.Exists(revisionRoot))foreach(var directory in Directory.EnumerateDirectories(revisionRoot))
            if(keys.TryGetValue(Path.GetFileName(directory),out var record))Summaries[record.Identity]=ReviewSummary.From(Store.LoadLatest(record));
        UpdateProgress();
        LoadProposals();pendingCounts.Clear();
        var fingerprint=SessionStateStore.Fingerprint(Records);
        LocalSession? restored=null;SessionNotice="";
        if(TrackSessions){restored=Sessions.Load(ManifestPath,out var warning);SessionNotice=warning;}
        LocalSession=restored??new LocalSession{ManifestPath=ManifestPath};
        if(!Summaries.TryGetValue(LocalSession.LastCompletedIdentity,out var completed)||!completed.Approved)LocalSession.LastCompletedIdentity="";
        if(restored!=null&&restored.Fingerprint!=fingerprint)SessionNotice+=" Manifest changed; source identity will be resolved again.";
        if(restored?.HadUnsavedChanges==true)SessionNotice+=" Previous session ended with unsaved changes. Only the last successful disk revision is restored.";
        LocalSession.Fingerprint=fingerprint;persistedSession="";
        Message($"Loaded {Records.Count} records. No training publication; no network services.");
    }
    public async Task LoadAsync(string manifest)
    {
        RequireIdle();if(HasActiveDataset&&ManifestPath!=manifest.Replace('\\','/'))throw new InvalidOperationException("Close Dataset before opening another dataset");
        if(Session?.Dirty==true)throw new InvalidOperationException("Save Draft or Undo unsaved edits before opening another dataset");
        var next=await Task.Run(()=>{var prepared=new WorkspaceViewModel(Paths.Root,TrackSessions);prepared.Load(manifest);return prepared;});
        // Publish one prepared snapshot on the caller/UI context; no worker touches live view state.
        Records=next.Records;ByIdentity=next.ByIdentity;ManifestPath=next.ManifestPath;sourceGroupCount=next.sourceGroupCount;
        Summaries.Clear();foreach(var pair in next.Summaries)Summaries.Add(pair.Key,pair.Value);
        proposalRuns=next.proposalRuns;proposalRecords=next.proposalRecords;pendingCounts.Clear();SelectedProposalId="";
        ProgressText=next.ProgressText;LocalSession=next.LocalSession;SessionNotice=next.SessionNotice;
        persistedSession="";Session=null;Source=null;SelectedIndex=-1;
        Message($"Loaded {Records.Count} records. No training publication; no network services.");
    }
    public ImageRecord? ResumeTarget()
    {
        var target=SessionRecovery.Resolve(LocalSession,ByIdentity,Paths,out var warning);
        if(warning!="")SessionNotice+=" "+warning;
        return target;
    }
    public void RememberView(string search,string filter,string sort,string queue,bool masks,bool boxes,bool raw,double opacity)
    {
        LocalSession.Search=search;LocalSession.Filter=filter;LocalSession.Sort=sort;LocalSession.Queue=queue;
        LocalSession.ShowMasks=masks;LocalSession.ShowBoxes=boxes;LocalSession.ShowRawMask=raw;LocalSession.MaskOpacity=opacity;
        PersistSession();
    }
    public void PersistSession()
    {
        if(!TrackSessions||ManifestPath=="")return;
        LocalSession.HadUnsavedChanges=Session?.Dirty==true||PendingToolInteraction;
        var copy=JsonData.Copy(LocalSession);copy.Timestamp="";
        string fingerprint=JsonSerializer.Serialize(copy,JsonData.Options);
        if(fingerprint==persistedSession)return;
        try{Sessions.Save(LocalSession);persistedSession=fingerprint;}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        {SessionNotice="Session save failed; annotation revision is separate: "+ex.Message;}
    }
    void UpdateProgress()
    {
        var s=Summaries.Values;
        ProgressText=$"{Records.Count} image records / {sourceGroupCount} source groups (not verified independent scenes)\nDraft saved {s.Count(r=>r.DraftSaved)} · human reviewed {s.Count(r=>r.HumanReviewed)} · approved {s.Count(r=>r.Approved)}\nNeeds correction {s.Count(r=>r.Correction)} · rejected {s.Count(r=>r.Rejected)} · technical quarantine {s.Count(r=>r.Quarantined)}\nSAM not processed {s.Count(r=>r.SamState=="sam_not_processed")} · failed geometry/inference {s.Count(r=>r.SamState=="sam_failed")}\nCompleted = explicit approved_for_training only";
    }
    public ReviewSummary Summary(ImageRecord r)=>Session?.Current.Identity==r.Identity?ReviewSummary.From(Session.Current):Summaries.GetValueOrDefault(r.Identity)??ReviewSummary.From(r);
    public void Open(ImageRecord record)
    {
        RequireIdle();if(Session?.Dirty==true)throw new InvalidOperationException("Save Draft before navigating; edits are never silently discarded");
        ValidateSourceImage(record);
        var prepared=new EditSession(Store.LoadLatest(record));Source=record;Session=prepared;SelectedIndex=-1;SaveError="";
        if(Session.Current.Instances.Count>0)ActiveClass=Session.Current.Instances[0].ClassId;
        if(Session.Current.CorrectionRequired&&string.IsNullOrEmpty(Session.Current.CorrectionBaseline))Session.Current.CorrectionBaseline=GeometryFingerprint(Session.Current);
        Session.Saved();
        RevisionPath=Session.Current.AnnotationVersion>0?RevisionStore.RelativePath(Session.Current):"";
        LastSaveOutcome=SaveOutcome.NoChanges;
        SaveFeedback=Session.Current.AnnotationVersion>0?$"Loaded · revision {Session.Current.AnnotationVersion}":"No changes to save";
        SelectFirstPending();
        LocalSession.LastViewedIdentity=record.Identity;PersistSession();
        Message(record.SourceImageId.Split(".rf.")[0]+" · "+(Session.Current.Quarantined?"quarantined":Session.Current.CorrectionRequired?"needs_correction":Session.Current.ReviewStatus));
    }
    public void ValidateSourceImage(ImageRecord record)
    {
        string expected=SessionStateStore.SourceHash(record);
        if(expected=="")return;
        using var stream=File.OpenRead(Paths.Read(record.Image));
        var actual=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant();
        if(!string.Equals(actual,expected,StringComparison.OrdinalIgnoreCase))throw new IOException("Source image checksum mismatch; review blocked without changing saved annotations");
    }
    public void Edit(Action<ImageRecord> action)
    {
        RequireIdle();if(Session is null)return;
        Session.Change(action);PersistSession();Message("Unsaved polygon changes — Save Draft; approval is separate");
    }
    public void ChangeClass(int id)
    {
        if(!Classes.Any(c=>c.Id==id))throw new FormatException("Unknown class ID");
        ActiveClass=id;
        if(Session!=null&&SelectedIndex>=0&&SelectedIndex<Session.Current.Instances.Count)
            Edit(r=>r.Instances[SelectedIndex].ClassId=id);
        Changed?.Invoke();
    }
    public void Undo(){RequireIdle();Session?.Undo();KeepProposalSelection();PersistSession();if(SaveFeedback=="Save failed")SaveFeedback="No changes to save";Message("Undo");}
    public void Redo(){RequireIdle();Session?.Redo();KeepProposalSelection();PersistSession();if(SaveFeedback=="Save failed")SaveFeedback="No changes to save";Message("Redo");}
    public void DeleteSelected(bool confirmed=false)
    {
        if(Session==null||SelectedIndex<0||SelectedIndex>=Session.Current.Instances.Count)return;
        int i=SelectedIndex;Edit(r=>{var metadata=r.AdditionalMetadata??=new();var deleted=metadata.TryGetValue("deleted_polygons",out var old)?JsonSerializer.Deserialize<List<SegmentationInstance>>(old.GetRawText(),JsonData.Options)!:new List<SegmentationInstance>();deleted.Add(JsonData.Copy(r.Instances[i]));metadata["deleted_polygons"]=JsonSerializer.SerializeToElement(deleted,JsonData.Options);metadata["deleted_extras_confirmed"]=JsonSerializer.SerializeToElement(confirmed);r.Instances.RemoveAt(i);if(!confirmed)r.CorrectionRequired=true;});SelectedIndex=-1;Changed?.Invoke();
    }
    public void ResolveDeletedExtras()
    {Edit(r=>(r.AdditionalMetadata??=new())["deleted_extras_confirmed"]=JsonSerializer.SerializeToElement(true));}
    public void Corrected()
    {
        if(Session==null||Source==null)return;
        var baseline=string.IsNullOrEmpty(Session.Current.CorrectionBaseline)?GeometryFingerprint(Source):Session.Current.CorrectionBaseline;
        if(GeometryFingerprint(Session.Current)==baseline)throw new InvalidOperationException("Correction requires an actual polygon change after the held geometry");
        Edit(r=>{r.CorrectionRequired=false;r.ReviewStatus="corrected";foreach(var instance in r.Instances)instance.RequiresCorrection=false;});
    }
    public void Reviewed()
    {Edit(r=>{r.DesktopHumanReviewed=true;r.DesktopHumanReviewedAt=DateTimeOffset.UtcNow.ToString("O");});}
    public void MarkSamFailure(string reason)
    {Edit(r=>{(r.AdditionalMetadata??=new())["sam_failure"]=JsonSerializer.SerializeToElement(new{stage="local_bridge",reason,timestamp=DateTimeOffset.UtcNow.ToString("O")});r.CorrectionRequired=true;r.CorrectionBaseline=GeometryFingerprint(r);});}
    public static string GeometryFingerprint(ImageRecord r)=>JsonSerializer.Serialize(r.Instances.Select(i=>new { i.GeometryType, i.LabelBox, i.PolygonPoints }),JsonData.Options);
    public void Reject()
    {Edit(r=>{r.ReviewStatus="rejected";r.Quarantined=true;if(!r.QuarantineReasons.Contains("local_soft_reject"))r.QuarantineReasons.Add("local_soft_reject");});}
    public void ConfirmNegative()
    {
        if (Session is not { Current.Instances.Count: 0 })
            throw new InvalidOperationException("Resolve existing objects before confirming both classes are absent");
        Edit(r =>
        {
            r.Negative = true;
            r.DesktopNegativeConfirmed = true;
        });
    }

    (string File, SaveOutcome Outcome) Persist(ImageRecord record, string reviewer, bool approve, bool dirty)
    {
        bool firstWorkingSave = record.AnnotationVersion == 0 && (Store.CanWriteOutput(record) || DualTrainingOutput.HasDetection(record));
        if (approve || dirty || firstWorkingSave)
        {
            string file = Store.Save(record, reviewer, approve);
            return (file, (record.WorkingExport?.State == "complete" || DualTrainingOutput.HasDetection(record)) ? SaveOutcome.OutputUpdated : SaveOutcome.DraftPending);
        }
        bool pendingTraining = record.AnnotationVersion > 0 && !DualTrainingOutput.IsCurrent(Paths, record);
        bool trainingReady = pendingTraining ? Store.SynchronizeTraining(record) : DualTrainingOutput.HasDetection(record);
        if (!Store.NeedsReconciliation(record, out bool outputCurrent))
            return ("", outputCurrent || trainingReady ? (pendingTraining ? SaveOutcome.OutputUpdated : SaveOutcome.OutputCurrent) :
                record.AnnotationVersion > 0 ? SaveOutcome.DraftPending : SaveOutcome.NoChanges);
        return ("", Store.Reconcile(record) != null ? SaveOutcome.OutputUpdated : SaveOutcome.DraftPending);
    }

    void AdoptCommitted(EditSession session, ImageRecord record, string file, bool approve)
    {
        if (Session != session || Source?.Identity != record.Identity)
            throw new InvalidOperationException("Active image changed during save");
        session.AcceptSaved(record);
        RevisionPath = Path.GetRelativePath(Paths.Root, file);
        Summaries[record.Identity] = ReviewSummary.From(record);
        if (proposalRuns.ContainsKey(record.Identity)) proposalRecords[record.Identity] = JsonData.Copy(record);
        pendingCounts.Remove(record.Identity);
        UpdateProgress();
        LocalSession.LastSavedIdentity = record.Identity;
        LocalSession.LastSavedRevision = record.AnnotationVersion;
        if (approve) LocalSession.LastCompletedIdentity = record.Identity;
        else if (LocalSession.LastCompletedIdentity == record.Identity && !Summary(Source!).Approved)
            LocalSession.LastCompletedIdentity = "";
        PersistSession();
    }

    string CompleteSave(EditSession session, ImageRecord record, (string File, SaveOutcome Outcome) result, bool approve)
    {
        if (result.File != "") AdoptCommitted(session, record, result.File, approve);
        LastSaveOutcome = result.Outcome;
        SaveError = "";
        SaveFeedback = SaveStateText;
        Message(record.AnnotationVersion > 0 ? $"{SaveFeedback} · revision {record.AnnotationVersion}" : SaveFeedback);
        return result.File;
    }

    void SaveFailed(EditSession session, ImageRecord record, bool approve, Exception ex)
    {
        if (record.AnnotationVersion != session.Current.AnnotationVersion)
            AdoptCommitted(session, record, Paths.Read(RevisionStore.RelativePath(record)), approve);
        SaveError = $"{ex.GetType().Name}: {ex.Message}";
        SaveFeedback = "Save failed";
        Message("Save failed · " + SaveError);
    }

    (EditSession Session, ImageRecord Snapshot, bool Dirty) BeginSave()
    {
        RequireIdle();
        var session = Session ?? throw new InvalidOperationException("Open an image first");
        var snapshot = JsonData.Copy(session.Current);
        snapshot.Quarantined |= Source!.Quarantined || Source.HumanReviewStatus == "rejected";
        IsSaving = true;
        Changed?.Invoke();
        return (session, snapshot, session.Dirty);
    }

    public string Save(bool approve)
    {
        var (session, record, dirty) = BeginSave();
        try { return CompleteSave(session, record, Persist(record, Reviewer, approve, dirty), approve); }
        catch (Exception ex) { SaveFailed(session, record, approve, ex); throw; }
        finally { IsSaving = false; Changed?.Invoke(); }
    }

    public async Task<SaveOutcome> SaveAsync()
    {
        var (session, record, dirty) = BeginSave();
        string reviewer = Reviewer;
        try
        {
            var result = await Task.Run(() => Persist(record, reviewer, false, dirty));
            CompleteSave(session, record, result, false);
            return result.Outcome;
        }
        catch (Exception ex) { SaveFailed(session, record, false, ex); throw; }
        finally { IsSaving = false; Changed?.Invoke(); }
    }
}
