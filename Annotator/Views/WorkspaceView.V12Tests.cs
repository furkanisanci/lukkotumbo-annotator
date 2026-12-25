using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using LukkoTumbo.Core;
using Annotator.ViewModels;
using Annotator.Services;

namespace Annotator.Views;
public partial class WorkspaceView
{
    async void RunV12Tests()
    {
        var results=new List<string>();var windows=new List<Window>();var views=new List<WorkspaceView>();
        string log=Model.Paths.Write(".runtime/annotator-jobs/v12-ui-"+Guid.NewGuid().ToString("N")+".log");
        void Check(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        try
        {
            string root=SyntheticWorkspace.Create(Model.Paths.Root);
            var original=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(Path.Combine(root,"datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json")),JsonData.Options)!;
            var failed=JsonData.Copy(original.Records[0]);failed.SourceImageId="sam-failed-synthetic";failed.SourceFormat="detection";failed.HumanReviewStatus="pending_review";failed.CorrectionRequired=true;failed.Quarantined=true;
            var triangle=failed.Instances[0].PolygonPoints.ToList();
            failed.Instances=[new(){InstanceId="failed-source-box",ClassId=1,BoxPrompt=[10,10,80,80],RequiresCorrection=true,IsProposal=true,AdditionalMetadata=new(){{"raw_mask",JsonSerializer.SerializeToElement(failed.Image)},{"raw_overlay",JsonSerializer.SerializeToElement(failed.Image)},{"geometry_metrics",JsonSerializer.SerializeToElement(new{geometry_valid=false,fidelity_pass=false,iou=0,components=2,holes=1,requires_correction=true,reasons=new[]{"disconnected_raster"}})}}},new(){ClassId=1,PolygonPoints=triangle.ToList()}];
            failed.AdditionalMetadata=new(){{"review_warnings",JsonSerializer.SerializeToElement(new[]{"possible shared scene: pilot 06 / 07; hold remains"})}};
            var valid=JsonData.Copy(original.Records[1]);valid.SourceImageId="sam-valid-synthetic";valid.HumanReviewStatus="pending_review";valid.ReviewStatus="pending_review";valid.CorrectionRequired=false;valid.Quarantined=true;valid.Instances[0].IsProposal=true;
            valid.Instances[0].AdditionalMetadata=new(){{"geometry_metrics",JsonSerializer.SerializeToElement(new{geometry_valid=true,fidelity_pass=true,iou=1.0,components=1,holes=0,requires_correction=false,reasons=Array.Empty<string>()})}};
            const string manifest="datasets/v12.json";
            using(var f=new FileStream(Path.Combine(root,manifest),FileMode.CreateNew))JsonSerializer.Serialize(f,new DatasetManifest{SchemaVersion=1,Records=[failed,valid]},JsonData.Options);
            var w=new WorkspaceView(["--manifest",manifest],root);views.Add(w);var window=new Window{Title="V1.2 isolated persistence/session checks",Width=1450,Height=950,Content=w};windows.Add(window);window.Show();await Task.Delay(250);
            var m=w.Model;var e=w.editor;
            void Press(Control control,Key key,KeyModifiers mods=KeyModifiers.None){control.Focus();control.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=key,KeyModifiers=mods});}
            Check(m.Source!.Identity==failed.Identity,"fresh dataset starts first available identity");
            Check(m.Summary(valid).SamGeometryValid&&m.Summary(valid).Matches("pending_review")&&!m.Summary(valid).Approved,"valid SAM proposal remains pending human review");
            Check(m.Summary(failed).Matches("sam_failed")&&m.Summary(failed).Matches("needs_correction"),"failed SAM participates in orthogonal queues");
            m.Reviewed();
            Check(m.Session!.Current.DesktopHumanReviewed&&m.Session.Current.HumanReviewStatus=="pending_review"&&m.Session.Current.CorrectionRequired&&m.Session.Current.Quarantined&&m.Session.Current.ReviewStatus!="approved_for_training","internal human review metadata remains separate from correction and approval");m.Undo();
            var imageBytes=File.ReadAllBytes(m.Paths.Read(failed.Image));var labelBytes=File.ReadAllBytes(m.Paths.Read(failed.SourceAnnotation));
            m.SelectedIndex=0;e.BeginPolygon();foreach(var p in triangle)e.AddVertex(p);e.ClosePolygon();
            Check(m.Session!.Current.Instances.Count==2&&m.Session.Current.Instances[0].InstanceId=="failed-source-box"&&m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(triangle),"manual polygon fills selected failed bbox preserving other instance");
            var saveTimer=System.Diagnostics.Stopwatch.StartNew();Press(w.FindControl<TextBox>("Search")!,Key.S,KeyModifiers.Control);saveTimer.Stop();results.Add("PERF sample_multi_instance_save_ms="+saveTimer.Elapsed.TotalMilliseconds.ToString("F2",System.Globalization.CultureInfo.InvariantCulture));
            Check(!m.Session.Dirty&&m.SaveFeedback=="Saved ✓ — Output updated"&&File.Exists(m.Paths.Read(m.RevisionPath)),"Ctrl+S writes actual JSON revision without reviewer");
            Check(m.Session.Current.WorkingExport!.State=="complete"&&File.Exists(m.Paths.Read(m.Session.Current.WorkingExport.LabelPath)),"same revision has committed working YOLO TXT");
            var exported=Polygon.ReadSegmentation(File.ReadAllText(m.Paths.Read(m.Session.Current.WorkingExport.LabelPath)),[0,1]);
            Check(exported.Count==2&&exported[0].PolygonPoints.SequenceEqual(triangle),"working TXT preserves multiple instance polygon fidelity");
            Check(m.Session.Current.CorrectionRequired&&m.Session.Current.Quarantined&&m.Session.Current.ReviewStatus!="approved_for_training","manual draft preserves correction and quarantine, never auto approves");
            Press(e,Key.S,KeyModifiers.Control);Check(m.Session.Current.AnnotationVersion==1&&m.SaveFeedback=="Saved — Output already current","clean Ctrl+S creates no extra revision");
            Press(e,Key.Right);while(w.busy)await Task.Delay(20);Check(m.Source!.Identity==valid.Identity,"right arrow navigates to second source identity");
            Check(m.LocalSession.LastViewedIdentity==valid.Identity&&m.LocalSession.LastSavedIdentity==failed.Identity&&m.LocalSession.LastCompletedIdentity=="","last viewed saved and completed remain distinct");
            m.MarkSamFailure("synthetic bridge failure");Check(m.Summary(valid).SamState=="sam_failed"&&m.Session!.Current.CorrectionRequired&&m.Session.Current.Instances[0].PolygonPoints.Count==3,"runtime bridge failure becomes reviewable dirty metadata without losing existing geometry");m.Undo();
            w.JumpQueue("pending_review");while(w.busy)await Task.Delay(20);Check(m.Source!.Identity==failed.Identity,"Next Pending wraps by review identity without approving");Press(e,Key.Right);while(w.busy)await Task.Delay(20);
            w.JumpQueue("sam_failed");while(w.busy)await Task.Delay(20);Check(m.Source!.Identity==failed.Identity,"Next SAM Failed opens correction case");
            Press(e,Key.Right);while(w.busy)await Task.Delay(20);w.JumpQueue("needs_correction");while(w.busy)await Task.Delay(20);Check(m.Source!.Identity==failed.Identity,"Next Needs Correction opens held annotation");
            Press(e,Key.Right);while(w.busy)await Task.Delay(20);w.FindControl<Button>("StartBeginning")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));while(w.busy)await Task.Delay(20);Check(m.Source!.Identity==failed.Identity,"Start from Beginning is explicit and opens first identity");
            Press(e,Key.Right);while(w.busy)await Task.Delay(20);w.FindControl<Button>("ResumeSession")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));while(w.busy)await Task.Delay(20);Check(m.Source!.Identity==failed.Identity,"Resume Last Session button resolves remembered identity");
            w.FindControl<ComboBox>("ImageSort")!.SelectedItem="Image ID descending";w.FindControl<ComboBox>("ReviewFilter")!.SelectedItem="sam_failed";
            w.FindControl<Button>("RawMask")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));w.FindControl<Button>("Masks")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Check(w.FindControl<TextBlock>("SamQuality")!.Text!.Contains("disconnected_raster")&&w.FindControl<TextBlock>("SamQuality")!.Text!.Contains("06 / 07"),"failure reason and independent family warning visible");
            m.Edit(r=>r.Instances[0].PolygonPoints[0]=new(.2,.2));Check(m.LocalSession.HadUnsavedChanges,"dirty edit persists crash marker without treating polygon as saved");
            // A fresh view/process-equivalent load while old dirty view still exists: no normal-close callback.
            var restart=new WorkspaceView(["--manifest",manifest],root);views.Add(restart);var window2=new Window{Title="V1.2 restart fixture",Width=1450,Height=950,Content=restart};windows.Add(window2);window2.Show();await Task.Delay(250);
            var resumed=restart.Model;
            Check(resumed.Source!.Identity==failed.Identity&&resumed.Session!.Current.AnnotationVersion==1,"restart auto resumes identity and last successful revision");
            Check(resumed.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(triangle)&&!resumed.Session.Dirty,"crash discards unsaved geometry with explicit warning, saved draft restored exactly");
            Check(resumed.SessionNotice.Contains("unsaved"),"restart visibly warns previous unsaved work was not a successful revision");
            Check(restart.FindControl<ComboBox>("ReviewFilter")!.SelectedItem as string=="All statuses"&&restart.visible.Count==2&&restart.FindControl<ComboBox>("ImageSort")!.SelectedItem as string=="Image ID descending"&&restart.editor.ShowRawMask&&!restart.editor.ShowMasks,"restart clears the hidden filter and restores sort and safe overlay preferences");
            Check(resumed.Session.Current.Quarantined&&resumed.Session.Current.CorrectionRequired&&resumed.Session.Current.AdditionalMetadata!["review_warnings"].GetArrayLength()==1,"restart preserves review gates and scene-family warning");
            m.Undo();m.Edit(r=>r.Instances[0].ClassId=0);m.Save(false);
            resumed.Edit(r=>r.Instances[0].PolygonPoints[0]=new(.3,.3));bool conflict=false;try{resumed.Save(false);}catch(RevisionConflictException){conflict=true;}
            Check(conflict&&resumed.Session.Dirty&&resumed.SaveFeedback=="Save failed","concurrent stale view reports conflict and keeps unsaved edits");
            string block=$"annotations/desktop-review/{RevisionStore.Key(m.Session.Current)}/writer.lock";
            m.Edit(r=>r.Instances[0].ClassId=1);
            bool failedWrite=false;
            using(var held=new FileStream(m.Paths.Write(block),FileMode.Open,FileAccess.Read,FileShare.None))
            {try{m.Save(false);}catch(IOException){failedWrite=true;}}
            Check(failedWrite&&m.Session.Dirty&&m.SaveFeedback=="Save failed"&&m.Store.LoadLatest(failed).AnnotationVersion==2,"writer lock failure keeps dirty and previous committed revision");
            var wrongHash=JsonData.Copy(failed);wrongHash.AdditionalMetadata!["image_sha256"]=JsonSerializer.SerializeToElement(new string('0',64));bool hashBlocked=false;try{m.ValidateSourceImage(wrongHash);}catch(IOException){hashBlocked=true;}
            Check(hashBlocked&&imageBytes.SequenceEqual(File.ReadAllBytes(m.Paths.Read(failed.Image)))&&labelBytes.SequenceEqual(File.ReadAllBytes(m.Paths.Read(failed.SourceAnnotation))),"raw bytes unchanged and wrong source checksum blocked");
            // Reordered manifest at a new immutable path, same source identities and revisions.
            const string reordered="datasets/reordered.json";using(var f=new FileStream(Path.Combine(root,reordered),FileMode.CreateNew))JsonSerializer.Serialize(f,new DatasetManifest{SchemaVersion=1,Records=[valid,failed]},JsonData.Options);
            var recovery=new WorkspaceViewModel(root);recovery.Sessions.Save(new(){ManifestPath=reordered,Fingerprint=SessionStateStore.Fingerprint([valid,failed]),LastViewedIdentity=failed.Identity});recovery.Load(reordered);var target=recovery.ResumeTarget();recovery.Open(target!);
            Check(target!.Identity==failed.Identity&&recovery.Session!.Current.AnnotationVersion==2,"reordered manifest resolves source identity rather than saved numeric index");
            restart.allowClose=true;window2.Close();w.allowClose=true;window.Close();
            // Render a clean, restarted view for manual visual QA.
            var clean=new WorkspaceView(["--manifest",manifest],root);views.Add(clean);var screenshotWindow=new Window{Title="V1.2 visual fixture",Width=1450,Height=950,Content=clean};windows.Add(screenshotWindow);screenshotWindow.Show();await Task.Delay(200);
            string screenshot=Model.Paths.Write(".runtime/annotator-jobs/v12-render-"+Guid.NewGuid().ToString("N")+".png");
            using(var bitmap=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(clean.Bounds.Width),(int)Math.Ceiling(clean.Bounds.Height)))){bitmap.Render(clean);using var f=new FileStream(screenshot,FileMode.CreateNew);bitmap.Save(f);}
            Check(clean.editor.Bounds.Width>200&&clean.editor.Bounds.Height>200,"V1.2 layout retains usable polygon canvas");results.Add("RENDER "+screenshot);
        }
        catch(Exception ex){results.Add("FAIL "+ex);}
        finally
        {
            foreach(var view in views)view.allowClose=true;foreach(var window in windows)window.Close();
            results.Add("RESULT: "+results.Count(x=>x.StartsWith("PASS "))+" checks; generated fixtures and injected Avalonia events, not native OS input.");
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);using(var f=new FileStream(log,FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(var line in results)writer.WriteLine(line);
            ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(x=>x.StartsWith("FAIL"))?1:0);
        }
    }
}
