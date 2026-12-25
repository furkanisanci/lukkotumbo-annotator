using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Annotator.ViewModels;
using LukkoTumbo.Core;

namespace Annotator.Views;
public partial class WorkspaceView
{
    async void RunV151Tests()
    {
        var results=new List<string>();var windows=new List<Window>();
        string log=Model.Paths.Write(".runtime/annotator-jobs/v151-ui-"+Guid.NewGuid().ToString("N")+".log");
        void Check(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        try
        {
            while(busy)await Task.Delay(20);var m=Model;var e=editor;
            async Task Settled(){await Task.Delay(40);for(int i=0;i<1000&&busy;i++)await Task.Delay(10);if(busy)throw new TimeoutException("Save did not settle");}
            void Press(Key key,KeyModifiers mods=KeyModifiers.None){e.Focus();e.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=key,KeyModifiers=mods});}
            void Button(string name)=>this.FindControl<Button>(name)!.RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            void Edit()=>m.Edit(r=>r.Instances[0].PolygonPoints[0]=new(r.Instances[0].PolygonPoints[0].X+.01,r.Instances[0].PolygonPoints[0].Y));
            string first=m.Source!.Identity;int originalCount=m.Session!.Current.Instances.Count;
            Edit();var geometry=m.Session.Current.Instances[0].PolygonPoints.ToList();
            Check(ToolbarSaveState=="Unsaved changes","dirty toolbar state");
            Press(Key.Right);Check(busy&&m.IsSaving&&ToolbarSaveState=="Saving..."&&m.Source.Identity==first,"Saving shown before completed write and before navigation");
            bool guarded=false;try{m.Edit(r=>r.Instances.Clear());}catch(InvalidOperationException){guarded=true;}Check(guarded,"background save blocks mutation of the live source session");
            await Settled();Check(m.Source.Identity!=first&&!m.Session!.Dirty,"Right arrow automatically saves then navigates");
            Check(ToolbarSaveState=="Auto-saved ✓ — Output updated","success indicator appears only after completed save");
            Check(!((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Windows.Any(w=>w.Title=="Unsaved changes"),"successful navigation has no save confirmation");
            Press(Key.Left);await Settled();Check(m.Source.Identity==first&&m.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(geometry),"return restores exact automatic revision");
            int version=m.Session!.Current.AnnotationVersion;Press(Key.Right);await Settled();Press(Key.Left);await Settled();Check(m.Session!.Current.AnnotationVersion==version,"clean navigation creates no extra revision");
            Edit();geometry=m.Session.Current.Instances[0].PolygonPoints.ToList();Button("Next");await Settled();Edit();Button("Previous");await Settled();
            Check(m.Source.Identity==first&&m.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(geometry),"Next and Previous buttons both save edited images");
            Edit();geometry=m.Session.Current.Instances[0].PolygonPoints.ToList();list.SelectedIndex=2;await Settled();
            Check(m.Source==m.Records[2],"sidebar click saves before changing image");await RequestOpenAsync(m.Records[0]);
            Check(m.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(geometry),"sidebar autosave survives reopen");
            Edit();this.FindControl<TextBox>("Search")!.Text="pic-149";await Settled();Check(m.Source==m.Records[1],"search changing the displayed image automatically saves");
            this.FindControl<TextBox>("Search")!.Text="";await RequestOpenAsync(m.Records[0]);Edit();this.FindControl<ComboBox>("ReviewFilter")!.SelectedItem="rejected";await Settled();
            Check(m.Source==m.Records[0]&&visible.Count==m.Records.Count,"hidden review filter does not change the image");this.FindControl<ComboBox>("ReviewFilter")!.SelectedIndex=0;await Settled();
            await RequestOpenAsync(m.Records[0]);Edit();JumpQueue("quarantined");await Settled();Check(m.Source!=m.Records[0],"queue jump automatically saves");
            await RequestOpenAsync(m.Records[0]);Edit();var edited=m.Session!.Current.Instances[0].PolygonPoints.ToList();Press(Key.Z,KeyModifiers.Control);Press(Key.Y,KeyModifiers.Control);
            Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(edited),"Ctrl Z and Ctrl Y retain edit history before navigation");
            Press(Key.S,KeyModifiers.Control);int manual=m.Session.Current.AnnotationVersion;Check(!m.Session.Dirty&&m.Source.Identity==first,"Ctrl S manually saves without navigation");
            Press(Key.Z,KeyModifiers.Control);Check(m.Session.Dirty,"saved edits remain undoable on the same image");Press(Key.Y,KeyModifiers.Control);Check(!m.Session.Dirty&&m.Session.Current.AnnotationVersion==manual,"Redo returns to correct persisted baseline");
            // Resize and second-instance data must survive the same authoritative save.
            m.Edit(r=>{r.Instances.Add(new(){ClassId=1,PolygonPoints=[new(.2,.2),new(.4,.2),new(.3,.4)]});});
            var before=m.Session.Current.Instances[0].PolygonPoints.ToList();PolygonResize.TryTransform(before,ResizeHandle.East,.01,0,m.Session.Current.Width,m.Session.Current.Height,out var resized);m.Edit(r=>r.Instances[0].PolygonPoints=resized);
            await RequestOpenAsync(m.Records[1]);await RequestOpenAsync(m.Records[0]);Check(m.Session!.Current.Instances.Count==originalCount+1&&m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(resized),"multiple polygons and resize survive automatic save");
            string deleted=m.Session.Current.Instances[^1].InstanceId;m.SelectedIndex=m.Session.Current.Instances.Count-1;m.DeleteSelected();
            await RequestOpenAsync(m.Records[1]);await RequestOpenAsync(m.Records[0]);Check(m.Session!.Current.Instances.All(i=>i.InstanceId!=deleted)&&m.Session.Current.WorkingExport!.State!="complete","deleted object stays deleted; unresolved extras draft has no misleading TXT");
            var restart=new WorkspaceViewModel(m.Paths.Root,false);restart.Load(m.ManifestPath);restart.Open(restart.Records[0]);
            Check(restart.Session!.Current.Instances.All(i=>i.InstanceId!=deleted),"deleted polygon remains deleted in a fresh model");
            Check(m.Session.Current.ReviewStatus!="approved_for_training"&&m.Session.Current.CorrectionRequired,"autosave does not approve or clear correction holds");
            Edit();var failedGeometry=m.Session.Current.Instances[0].PolygonPoints.ToList();int failedVersion=m.Session.Current.AnnotationVersion;
            string lockPath=m.Paths.Write("annotations/desktop-review/"+RevisionStore.Key(m.Source!)+"/writer.lock");
            using(var held=new FileStream(lockPath,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
            {
                await RequestOpenAsync(m.Records[1]);
                Check(m.Source.Identity==first&&m.Session.Dirty&&m.Session.Current.AnnotationVersion==failedVersion&&m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(failedGeometry),"locked writer failure preserves source identity geometry and dirty state");
                Check(ToolbarSaveState=="Save failed"&&this.FindControl<Button>("RetrySave")!.IsVisible&&m.SaveError!="","failure shows actionable Retry Save");
                await RequestCloseDataset();Check(m.HasActiveDataset&&m.Source.Identity==first,"failed save blocks dataset close");
            }
            Button("RetrySave");Check(!m.Session.Dirty&&m.Session.Current.AnnotationVersion>failedVersion,"Retry Save commits after write lock is released");
            // A different writer's newer revision must never be silently overwritten.
            var other=new WorkspaceViewModel(m.Paths.Root,false);other.Load(m.ManifestPath);other.Open(other.Records[0]);other.Edit(r=>r.Instances[0].ClassId=1);other.Save(false);
            Edit();await RequestOpenAsync(m.Records[1]);Check(m.Source.Identity==first&&m.Session.Dirty&&ToolbarSaveState=="Save failed","concurrent revision conflict blocks navigation without losing edits");
            CompleteClose(true);m.Load(other.ManifestPath);m.Open(m.Records[0]);e.OpenImage(m.Paths.Read(m.Source!.Image));RefreshList();
            Edit();Task one=RequestOpenAsync(m.Records[1]);Task two=RequestOpenAsync(m.Records[2]);await Task.WhenAll(one,two);
            Check(m.Source==m.Records[1]&&!m.Session!.Dirty,"rapid requests serialize one source save and reject overlapping navigation");
            await RequestOpenAsync(m.Records[0]);int committed=m.Session!.Current.AnnotationVersion;
            Check(m.Session.Current.Identity==first&&committed>failedVersion,"rapid requests never save under another image identity");
            Edit();geometry=m.Session.Current.Instances[0].PolygonPoints.ToList();string manifest=m.ManifestPath;await RequestCloseDataset();
            Check(!m.HasActiveDataset&&list.ItemCount==0&&e.CurrentImage==null,"Close Dataset automatically saves and clears active view");
            m.Load(manifest);m.Open(m.Records[0]);e.OpenImage(m.Paths.Read(m.Source!.Image));RefreshList();Check(m.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(geometry),"closed dataset reopens saved progress");
            await Task.Delay(2200);Check(ToolbarSaveState=="Saved — No changes","success flash expires to correct clean state");
            // Real Window.Closing path, on an isolated owned child window.
            var child=new WorkspaceView(["--manifest",manifest],m.Paths.Root);var window=new Window{Title="V151 auto-save exit fixture",Width=1100,Height=750,Content=child};windows.Add(window);window.Show();while(child.busy)await Task.Delay(20);await Task.Delay(150);
            child.Model.Edit(r=>r.Instances[0].ClassId=r.Instances[0].ClassId==0?1:0);int expected=child.Model.Session!.Current.Instances[0].ClassId;var source=child.Model.Source!;
            string childLock=child.Model.Paths.Write("annotations/desktop-review/"+RevisionStore.Key(source)+"/writer.lock");
            using(var held=new FileStream(childLock,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){window.Close();while(child.busy)await Task.Delay(20);Check(window.IsVisible&&child.Model.Session.Dirty,"failed save prevents normal application window closure");}
            window.Close();
            for (int attempt = 0; attempt < 250 && window.IsVisible && (child.busy || child.allowClose); attempt++)
                await Task.Delay(20);
            Check(!window.IsVisible, $"window close succeeds after automatic save without confirmation ({child.Model.Status}, {child.Model.SaveError})");
            var disk=new WorkspaceViewModel(m.Paths.Root,false);disk.Load(manifest);disk.Open(source);Check(disk.Session!.Current.Instances[0].ClassId==expected,"window exit and fresh-model restart preserve committed edits");
            Check(disk.Session.Current.Quarantined==source.Quarantined&&disk.Session.Current.OriginalSplit==source.OriginalSplit&&!disk.Session.Current.DesktopHumanReviewed&&disk.Session.Current.ReviewStatus!="approved_for_training","autosave preserves split quarantine and independent review gates");
        }
        catch(Exception ex){results.Add("FAIL "+ex);}
        finally{foreach(var w in windows){if(w.Content is WorkspaceView v)v.allowClose=true;w.Close();}Directory.CreateDirectory(Path.GetDirectoryName(log)!);using(var f=new FileStream(log,FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(string line in results)writer.WriteLine(line);allowClose=true;((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(s=>s.StartsWith("FAIL"))?1:0);}
    }
}
