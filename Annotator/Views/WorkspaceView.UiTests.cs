using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using LukkoTumbo.Core;

namespace Annotator.Views;

public partial class WorkspaceView
{
    // Runs inside a real Avalonia window/focus tree; injected routed events are
    // not OS keyboard/mouse automation. Every write uses an isolated fixture root.
    async void RunUiTests()
    {
        var results=new List<string>();Window? testWindow=null;
        results.Add(Model.Records.All(r=>r.DatasetSource=="synthetic-only/v1")?"MODE: generated synthetic fixtures; no dataset images":"MODE: local dataset integration");
        string id=Guid.NewGuid().ToString("N");
        string root=Model.Paths.Write(".runtime/annotator-jobs/v11-tests-"+id+"/root.json");
        root=Path.GetDirectoryName(root)!;
        void Assert(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        try
        {
            Directory.CreateDirectory(Path.Combine(root,"configs"));Directory.CreateDirectory(Path.Combine(root,"datasets"));
            File.Copy(Model.Paths.Read("configs/annotation_classes.json"),Path.Combine(root,"configs/annotation_classes.json"),false);
            var full=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(Model.Paths.Read("datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json")),JsonData.Options)!;
            var records=new[]{"pic-288-","pic-149-","pic-142-","pic-88-"}.Select(p=>JsonData.Copy(full.Records.First(r=>r.SourceImageId.StartsWith(p)))).ToList();
            for(int i=0;i<records.Count;i++)
            {
                var r=records[i];File.Copy(Model.Paths.Read(r.Image),Path.Combine(root,$"datasets/{i}.jpg"),false);
                r.Image=$"datasets/{i}.jpg";r.SourceAnnotation=$"datasets/{i}.txt";
                using var label=new FileStream(Path.Combine(root,r.SourceAnnotation),FileMode.CreateNew);using var writer=new StreamWriter(label);writer.Write(r.OriginalAnnotation);
            }
            using(var f=new FileStream(Path.Combine(root,"datasets/test.json"),FileMode.CreateNew))JsonSerializer.Serialize(f,new DatasetManifest{SchemaVersion=1,Records=records},JsonData.Options);
            var w=new WorkspaceView(["--manifest","datasets/test.json"],root);
            testWindow=new Window{Title="LukkoTumbo V1.1 isolated routed tests",Width=1450,Height=950,Content=w};testWindow.Show();await Task.Delay(300);
            var m=w.Model;var e=w.editor;
            void Press(Control focus,Key key,KeyModifiers mods=KeyModifiers.None){focus.Focus();focus.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=key,KeyModifiers=mods});}
            Assert(m.Source?.SourceImageId.StartsWith("pic-288-")==true,"pic-288 workflow fixture loaded");
            var source=m.Source!;var before=File.ReadAllBytes(m.Paths.Read(source.SourceAnnotation));
            var points=m.Session!.Current.Instances[0].PolygonPoints;
            // Deterministic affine shrink retains topology, only in this isolated test.
            var edited=points.Select(p=>new NPoint(.01+p.X*.98,.01+p.Y*.98)).ToList();
            m.Edit(r=>r.Instances[0].PolygonPoints=edited);
            Press(w.FindControl<TextBox>("Reviewer")!,Key.S,KeyModifiers.Control);
            Assert(!m.Session.Dirty&&m.Session.Current.AnnotationVersion==1&&m.SaveFeedback.StartsWith("Saved · revision 1"),"Ctrl+S from reviewer TextBox saves fixture geometry without reviewer");
            Assert(File.Exists(Path.Combine(root,m.RevisionPath)),"visible revision path exists");
            Press(w.FindControl<TextBox>("Search")!,Key.S,KeyModifiers.Control);
            Assert(m.Session.Current.AnnotationVersion==1&&m.SaveFeedback=="No changes to save","clean Ctrl+S creates no revision");
            var menu=w.FindControl<Button>("ManifestMenu")!;menu.Flyout!.ShowAt(menu);await Task.Delay(100);m.Message("dispatch sentinel");
            Press(w.FindControl<TextBox>("ManifestPath")!,Key.S,KeyModifiers.Control);
            Assert(m.Status=="No changes to save"&&m.Session.Current.AnnotationVersion==1,"Ctrl+S from separate manifest flyout root");menu.Flyout.Hide();
            var reload=new Annotator.ViewModels.WorkspaceViewModel(root);reload.Load("datasets/test.json");reload.Open(reload.Records[0]);
            Assert(reload.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(edited),"new workspace reopens same pic-288 draft polygons");
            Assert(reload.Session.Current.HumanReviewStatus=="reviewed"&&reload.Session.Current.CorrectionRequired,"human review and correction hold retained");
            Assert(before.SequenceEqual(File.ReadAllBytes(m.Paths.Read(source.SourceAnnotation))),"original label bytes preserved");
            Press(w.FindControl<TextBox>("Reviewer")!,Key.Right);Assert(m.Source==source,"TextBox arrows retain image");
            Press(w.FindControl<ComboBox>("ClassSelector")!,Key.Right);Assert(m.Source==source,"ComboBox arrows retain image");
            e.Focus();Press(e,Key.Left);Assert(m.Source==source,"first image left boundary");
            Press(e,Key.Right);Assert(m.Source==m.Records[1]&&m.SelectedIndex==-1,"right navigation resets selection");
            Press(e,Key.Left);Assert(m.Source==source,"left navigation");
            e.BeginPolygon();Press(e,Key.Right);Assert(m.Source==source,"drawing blocks navigation");Press(e,Key.Escape);
            m.Edit(r=>r.Instances[0].PolygonPoints=points.ToList());Assert(m.Session!.Dirty,"edited draft dirty");m.Undo();Assert(!m.Session.Dirty,"undo to saved baseline clean");m.Redo();Assert(m.Session.Dirty,"redo dirty");m.Undo();
            m.Edit(r=>r.Instances[0].ClassId=8);Press(w.FindControl<TextBox>("Reviewer")!,Key.S,KeyModifiers.Control);
            Assert(m.Session.Dirty&&m.Status.StartsWith("Save failed")&&m.Session.Current.AnnotationVersion==1,"failed save retains dirty and previous revision");m.Undo();
            w.FindControl<TextBox>("Search")!.Text="pic-149-";await Task.Delay(100);Press(e,Key.Right);Assert(m.Source==m.Records[1]&&w.visible.Count==1,"filtered list navigation");Press(e,Key.Right);Assert(m.Source==m.Records[1],"last image right boundary");
            w.FindControl<TextBox>("Search")!.Text="";await Task.Delay(100);w.FindControl<ComboBox>("ReviewFilter")!.SelectedItem="needs_correction";Assert(w.visible.Count==1&&w.visible[0]==source,"technical review filter");
            w.FindControl<ComboBox>("ReviewFilter")!.SelectedIndex=0;
            m.Open(source);e.OpenImage(m.Paths.Read(source.Image));e.FitImage();m.SelectedIndex=0;w.RestoreSelection();w.Update();
            var p=new NPoint(.3,.7);var screen=e.View.ToScreen(p,source.Width,source.Height);e.View.Wheel(screen.X,screen.Y,2);var round=e.View.ToNormalized(screen.X,screen.Y,source.Width,source.Height);Assert(Math.Abs(round.X-p.X)<1e-12&&Math.Abs(round.Y-p.Y)<1e-12,"editor zoom coordinates");Press(e,Key.F);
            await Task.Delay(150);
            using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1450,950))){bitmap.Render(w);using var f=new FileStream(Path.Combine(root,"ui-wide.png"),FileMode.CreateNew);bitmap.Save(f);}
            testWindow.Width=1050;testWindow.Height=720;await Task.Delay(150);e.FitImage();
            using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize(1050,720))){bitmap.Render(w);using var f=new FileStream(Path.Combine(root,"ui-minimum.png"),FileMode.CreateNew);bitmap.Save(f);}
            Assert(e.Bounds.Width>200&&e.Bounds.Height>200,"minimum window retains usable canvas");
            // Dirty navigation must show a modal Save Draft/Cancel; automatically
            // choose Cancel through its button event, never lose the edit.
            m.Edit(r=>r.Instances[0].PolygonPoints=points.ToList());Press(e,Key.Right);await Task.Delay(100);
            var lifetime=(IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
            var dialog=lifetime.Windows.Single(x=>x.Title=="Unsaved changes");
            Assert(m.Source==source&&m.Session!.Dirty,"dirty navigation blocked by dialog");
            var cancel=((StackPanel)((StackPanel)dialog.Content!).Children[1]).Children.OfType<Button>().Single(b=>(string)b.Content! == "Cancel");
            cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));await Task.Delay(100);
            Assert(m.Source==source&&m.Session.Dirty,"Cancel preserves edit and selection");
            Press(e,Key.Right);await Task.Delay(100);dialog=lifetime.Windows.Single(x=>x.Title=="Unsaved changes");
            var save=((StackPanel)((StackPanel)dialog.Content!).Children[1]).Children.OfType<Button>().Single(b=>(string)b.Content! == "Save Draft");
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));await Task.Delay(100);
            Assert(m.Source==m.Records[1]&&!m.Session!.Dirty,"Save Draft dialog saves before navigation");
            m.Edit(r=>r.Instances[0].ClassId=1);
            var blocked=JsonData.Copy(m.Session!.Current);blocked.AnnotationVersion=1;
            Directory.CreateDirectory(m.Paths.Write(RevisionStore.RelativePath(blocked)));
            Press(w.FindControl<TextBox>("Reviewer")!,Key.S,KeyModifiers.Control);
            Assert(m.Session.Dirty&&m.Status.StartsWith("Save failed")&&m.Status.Contains("IOException"),"atomic move I/O failure retains dirty");
            var recovered=new Annotator.ViewModels.WorkspaceViewModel(root);recovered.Load("datasets/test.json");recovered.Open(recovered.Records[0]);
            Assert(recovered.Session!.Current.AnnotationVersion==2,"I/O failure preserves prior valid pic-288 revision");
            results.Add("RESULT: "+results.Count(x=>x.StartsWith("PASS "))+" checks passed; injected Avalonia routed events, not native input automation.");
        }
        catch(Exception ex){results.Add("FAIL "+ex);}
        finally
        {
            if(testWindow?.Content is WorkspaceView w)w.allowClose=true;
            testWindow?.Close();
            string log=Model.Paths.Write(".runtime/annotator-jobs/v11-ui-tests-"+id+".log");Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            using(var f=new FileStream(log,FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(var line in results)writer.WriteLine(line);
            Model.Message(results.Last());
            ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(x=>x.StartsWith("FAIL"))?1:0);
        }
    }
}
