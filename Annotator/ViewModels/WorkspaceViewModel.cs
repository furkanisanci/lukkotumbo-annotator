using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using LukkoTumbo.Core;

namespace Annotator.ViewModels;

public sealed class WorkspaceViewModel : ObservableObject
{
    public PathPolicy Paths { get; }
    public List<ClassDefinition> Classes { get; }
    public List<ImageRecord> Records { get; private set; }=[];
    public EditSession? Session { get; private set; }
    public ImageRecord? Source { get; private set; }
    public RevisionStore Store { get; }
    public string Status { get; private set; }="Offline — open a project-local desktop manifest";
    public string Reviewer { get; set; }="";
    public int ActiveClass { get; set; }
    public int SelectedIndex { get; set; }=-1;
    public string SaveFeedback { get; private set; }="No changes to save";
    public string RevisionPath { get; private set; }="";
    public string SaveState => Session?.Dirty==true ? "Unsaved changes" : SaveFeedback;
    public event Action? Changed;
    public WorkspaceViewModel(string root)
    {
        Paths=new(root);
        Classes=JsonSerializer.Deserialize<List<ClassDefinition>>(File.ReadAllText(Paths.Read("configs/annotation_classes.json")),JsonData.Options)!;
        if(Classes.Count!=2||Classes[0].Id!=0||Classes[0].Name!="pothole"||Classes[1].Id!=1||Classes[1].Name!="speed_bump")throw new FormatException("Canonical class configuration mismatch");
        Store=new(Paths,Classes.Select(c=>c.Id).ToHashSet());
    }
    public void Message(string text){Status=text;Changed?.Invoke();}
    public void Load(string manifest)
    {
        if(Session?.Dirty==true)throw new InvalidOperationException("Save Draft or Undo unsaved edits before opening another dataset");
        var data=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(Paths.Read(manifest)),JsonData.Options)!;
        if(data.SchemaVersion!=1||data.ClassesFile!="configs/annotation_classes.json")throw new FormatException("Unsupported adapter manifest");
        if(data.Records.Select(r=>r.Identity).Distinct().Count()!=data.Records.Count)throw new FormatException("Duplicate source identity");
        foreach(var r in data.Records)
        {
            Paths.Read(r.Image);Paths.Read(r.SourceAnnotation);
            if(r.SourceFormat is not ("segmentation" or "detection"))throw new FormatException("Unsupported source annotation format");
            foreach(var instance in r.Instances)
            {
                if(!Classes.Any(c=>c.Id==instance.ClassId))throw new FormatException("Invalid target class in manifest");
                if(instance.PolygonPoints.Count>0&&!Polygon.Valid(instance.PolygonPoints))throw new FormatException("Invalid source polygon; manifest rejected without saving");
                if(instance.PolygonPoints.Count==0&&r.SourceFormat=="segmentation")throw new FormatException("Segmentation instance cannot be silently converted to a box");
            }
        }
        Records=data.Records;Session=null;Source=null;SelectedIndex=-1;
        Message($"Loaded {Records.Count} records. No training publication; no network services.");
    }
    public void Open(ImageRecord record)
    {
        if(Session?.Dirty==true)throw new InvalidOperationException("Save Draft before navigating; edits are never silently discarded");
        Source=record;Session=new(Store.LoadLatest(record));SelectedIndex=-1;
        if(Session.Current.Instances.Count>0)ActiveClass=Session.Current.Instances[0].ClassId;
        if(Session.Current.CorrectionRequired&&string.IsNullOrEmpty(Session.Current.CorrectionBaseline))Session.Current.CorrectionBaseline=GeometryFingerprint(Session.Current);
        Session.Saved();
        RevisionPath=Session.Current.AnnotationVersion>0?RevisionStore.RelativePath(Session.Current):"";
        SaveFeedback=Session.Current.AnnotationVersion>0?$"Loaded · revision {Session.Current.AnnotationVersion}":"No changes to save";
        Message(record.SourceImageId.Split(".rf.")[0]+" · "+(Session.Current.Quarantined?"quarantined":Session.Current.CorrectionRequired?"needs_correction":Session.Current.ReviewStatus));
    }
    public void Edit(Action<ImageRecord> action)
    {
        if(Session is null)return;
        Session.Change(action);Message("Unsaved polygon changes — Save Draft; approval is separate");
    }
    public void ChangeClass(int id)
    {
        if(!Classes.Any(c=>c.Id==id))throw new FormatException("Unknown class ID");
        ActiveClass=id;
        if(Session!=null&&SelectedIndex>=0&&SelectedIndex<Session.Current.Instances.Count)
            Edit(r=>r.Instances[SelectedIndex].ClassId=id);
        Changed?.Invoke();
    }
    public void Undo(){Session?.Undo();if(SaveFeedback=="Save failed")SaveFeedback="No changes to save";Message("Undo");}
    public void Redo(){Session?.Redo();if(SaveFeedback=="Save failed")SaveFeedback="No changes to save";Message("Redo");}
    public void DeleteSelected()
    {
        if(Session==null||SelectedIndex<0||SelectedIndex>=Session.Current.Instances.Count)return;
        int i=SelectedIndex;Edit(r=>r.Instances.RemoveAt(i));SelectedIndex=-1;Changed?.Invoke();
    }
    public void Corrected()
    {
        if(Session==null||Source==null)return;
        var baseline=string.IsNullOrEmpty(Session.Current.CorrectionBaseline)?GeometryFingerprint(Source):Session.Current.CorrectionBaseline;
        if(GeometryFingerprint(Session.Current)==baseline)throw new InvalidOperationException("Correction requires an actual polygon change after the held geometry");
        Edit(r=>{r.CorrectionRequired=false;r.ReviewStatus="corrected";foreach(var instance in r.Instances)instance.RequiresCorrection=false;});
    }
    public static string GeometryFingerprint(ImageRecord r)=>JsonSerializer.Serialize(r.Instances.Select(i=>i.PolygonPoints),JsonData.Options);
    public void Reject()
    {Edit(r=>{r.ReviewStatus="rejected";r.Quarantined=true;if(!r.QuarantineReasons.Contains("local_soft_reject"))r.QuarantineReasons.Add("local_soft_reject");});}
    public string Save(bool approve)
    {
        if(Session==null||Source==null)throw new InvalidOperationException("Open an image first");
        // Original manifest policy is authoritative; editing geometry never clears split hold.
        Session.Current.Quarantined|=Source.Quarantined;
        if(Source.HumanReviewStatus=="rejected")Session.Current.Quarantined=true;
        if(!approve&&!Session.Dirty){SaveFeedback="No changes to save";Message(SaveFeedback);return "";}
        try
        {
            string file=Store.Save(Session.Current,Reviewer,approve);Session.Saved();RevisionPath=Path.GetRelativePath(Paths.Root,file);
            SaveFeedback=$"Saved · revision {Session.Current.AnnotationVersion} · {DateTime.Now:HH:mm:ss}";
            Message(SaveFeedback);return file;
        }
        catch(Exception ex){SaveFeedback="Save failed";Message($"Save failed · {ex.GetType().Name}: {ex.Message}");throw;}
    }
}
