using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.VisualTree;
using LukkoTumbo.Core;
using Annotator.Services;

namespace Annotator.Views;
public partial class WorkspaceView
{
    async void RunV13Tests()
    {
        var results=new List<string>();
        void Check(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        string log=Model.Paths.Write(".runtime/annotator-jobs/v13-ui-"+Guid.NewGuid().ToString("N")+".log");
        try
        {
            while(busy)await Task.Delay(50);
            var m=Model;var e=editor;var window=(Window)TopLevel.GetTopLevel(this)!;
            var original=m.Session!.Current.Instances[0].PolygonPoints.ToList();string id=m.Session.Current.Instances[0].InstanceId;
            Point Screen(NPoint p){var s=e.View.ToScreen(p,e.CurrentImage!.PixelSize.Width,e.CurrentImage.PixelSize.Height);return new(s.X,s.Y);}
            var pointer=new Pointer(181,PointerType.Mouse,true);
            Point Root(Point p)=>e.TranslatePoint(p,window)!.Value;
            void Down(Point p,KeyModifiers mods=KeyModifiers.None)=>e.RaiseEvent(new PointerPressedEventArgs(e,pointer,window,Root(p),1,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),mods,1));
            void Up(Point p)=>e.RaiseEvent(new PointerReleasedEventArgs(e,pointer,window,Root(p),2,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            void Click(Point p,KeyModifiers mods=KeyModifiers.None){Down(p,mods);Up(p);}
            void Press(Key key,KeyModifiers mods=KeyModifiers.None){e.Focus();e.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=key,KeyModifiers=mods});}
            var inside=Screen(new(.5,.35));
            Check(window.InputHitTest(Root(inside))==e,"platform input hit test reaches rendered canvas");
            Click(inside);Check(m.SelectedIndex==0&&!m.Session.Dirty,"pointer inside SAM polygon selects without changing geometry");
            Click(Screen(new(.95,.95)));Check(m.SelectedIndex==-1,"empty canvas deselects");
            Click(Screen(original[0]));Up(Screen(original[0]));Check(m.SelectedIndex==0,"vertex hit selects polygon");
            e.ShowMasks=false;Click(inside);Check(m.SelectedIndex==0,"hidden overlay remains selectable");e.ShowMasks=true;
            e.View.Wheel(inside.X,inside.Y,2);e.View.PanX+=12;e.View.PanY-=8;Click(Screen(new(.5,.35)));Check(m.SelectedIndex==0,"pointer selection follows zoom and pan");
            m.Edit(r=>{var other=JsonData.Copy(r.Instances[0]);other.InstanceId="overlap-second";r.Instances.Add(other);});id="overlap-second";m.Session!.Saved();m.SelectedIndex=-1;
            Click(Screen(new(.5,.35)));Check(m.SelectedIndex==1,"overlap chooses topmost deterministically");Click(Screen(new(.5,.35)),KeyModifiers.Control);Check(m.SelectedIndex==0,"Ctrl pointer cycles overlapping polygons");
            Press(Key.Back);Check(m.Session.Current.Instances.Count==1&&m.SelectedIndex==-1,"Backspace deletes only selected polygon");
            Check(m.Session.Current.AdditionalMetadata!["deleted_polygons"].GetArrayLength()==1&&m.Session.Dirty,"deleted polygon provenance remains in dirty draft");
            Press(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances.Count==2,"Ctrl Z restores removed geometry");Press(Key.Y,KeyModifiers.Control);Check(m.Session.Current.Instances.Count==1,"Ctrl Y reapplies removal");
            m.Save(false);m.Open(m.Source!);Check(m.Session!.Current.Instances.Count==1&&m.Session.Current.WorkingExport!.State=="complete"&&m.Session.Current.AdditionalMetadata!["deleted_extras_confirmed"].GetBoolean(),"restart restores deletion; Backspace counts as confirmed removal");
            m.SelectedIndex=0;m.ResolveDeletedExtras();m.Save(false);Check(m.Session.Current.WorkingExport!.State=="complete","explicit extra resolution keeps the complete working pair");
            var before=m.Session.Current.Instances[0].PolygonPoints.ToList();var start=Screen(before[0]);Down(start);
            foreach(var p in new[]{new NPoint(.15,.14),new NPoint(.17,.16)})e.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,e,pointer,window,Root(Screen(p)),3,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            Up(Screen(new(.17,.16)));Check(m.Session.Dirty&&Math.Abs(m.Session.Current.Instances[0].PolygonPoints[0].X-.17)<1e-10&&Math.Abs(m.Session.Current.Instances[0].PolygonPoints[0].Y-.16)<1e-10,"routed pointer drag commits real vertex geometry");
            Press(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(before),"one undo reverses entire multi-move drag");Press(Key.Y,KeyModifiers.Control);Check(Math.Abs(m.Session.Current.Instances[0].PolygonPoints[0].X-.17)<1e-10&&Math.Abs(m.Session.Current.Instances[0].PolygonPoints[0].Y-.16)<1e-10,"redo restores vertex drag");
            Press(Key.Z,KeyModifiers.Control);m.SelectedIndex=0;m.ChangeClass(1);Press(Key.Y,KeyModifiers.Control);Check(m.Session.Current.Instances[0].ClassId==1&&m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(before),"new class edit invalidates drag redo");Press(Key.Z,KeyModifiers.Control);
            var text=this.FindControl<TextBox>("Search")!;text.Text="pic";m.SelectedIndex=0;text.Focus();var textBack=new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=Key.Back};text.RaiseEvent(textBack);Check(m.Session.Current.Instances.Count==1,"TextBox Backspace does not delete canvas polygon");text.Text="";
            m.SelectedIndex=-1;Press(Key.Back);Check(m.Session.Current.Instances.Count==1,"Backspace without selection is harmless");
            m.SelectedIndex=0;Click(Screen(new(.3,.1)),KeyModifiers.Shift);Check(m.Session.Current.Instances[0].PolygonPoints.Count==4,"Shift pointer inserts vertex");Press(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances[0].PolygonPoints.Count==3,"insert undo restores triangle");
            e.BeginPolygon();foreach(var p in new[]{new NPoint(.2,.2),new NPoint(.4,.2),new NPoint(.3,.4)})Click(Screen(p));Press(Key.Enter);Check(m.Session.Current.Instances.Count==2,"pointer drawing and Enter create polygon");Press(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances.Count==1,"creation is one undo");
            Check(m.Session.Current.Instances[0].InstanceId==id,"stable existing instance ID survives edit history");
            m.Save(false);string export=WorkingDataset.Export(m.Paths,m.Records.Take(1),m.Store);Check(File.Exists(m.Paths.Read(export+"/export-manifest.json")),"explicit working export produces portable committed receipt");
            var registry=new DatasetImportService(m.Paths);registry.RegisterManifest(m.ManifestPath);registry.RegisterManifest(m.ManifestPath);Check(registry.Registered().Count(p=>p==m.ManifestPath)==1,"reopening registry is idempotent");
            Check(this.FindControl<ListBox>("ImageList")!.Items.Count==m.Records.Count&&m.Records.Count==4,"all synthetic source images visible in sidebar");
            string sourceFolder=Path.GetDirectoryName(m.Paths.Read(m.Source!.Image))!;
            string controlled=await registry.CopyControlled(sourceFolder);string again=await registry.CopyControlled(sourceFolder);
            Check(controlled==again&&Directory.GetFiles(m.Paths.Read(controlled),"*.png").Length==4,"controlled dataset copy includes all images and reimport reuses cache");
            string copy=m.Paths.Read(controlled+"/"+Path.GetFileName(m.Source.Image));
            Check(File.ReadAllBytes(copy).SequenceEqual(File.ReadAllBytes(m.Paths.Read(m.Source.Image))),"controlled import bytes equal original with independent files");
            File.AppendAllText(copy,"synthetic cache corruption");bool rejected=false;try{await registry.CopyControlled(sourceFolder);}catch(IOException){rejected=true;}
            Check(rejected,"changed controlled source cache is rejected on reimport");
            rejected=false;try{await registry.CopyControlled(m.Paths.Root);}catch(IOException){rejected=true;}Check(rejected,"project root cannot be imported recursively");
            rejected=false;try{await registry.CopyControlled(Path.Combine(Path.GetDirectoryName(m.Paths.Root)!,"protected-sibling"));}catch(IOException){rejected=true;}Check(rejected,"protected sibling rejected before enumeration or write");
            var many=Enumerable.Range(0,12137).Select(i=>{var r=JsonData.Copy(m.Records[1]);r.SourceImageId="large-"+i.ToString("D5");return r;}).ToList();
            const string large="datasets/v13-large-list.json";using(var f=new FileStream(m.Paths.Read(large),FileMode.CreateNew))JsonSerializer.Serialize(f,new DatasetManifest{SchemaVersion=1,Records=many},JsonData.Options);
            var timer=System.Diagnostics.Stopwatch.StartNew();CompleteClose(true);LoadManifest(large);while(busy)await Task.Delay(25);await Task.Delay(120);timer.Stop();
            Check(m.Records.Count==12137&&list.Items.Count==12137,"large dataset exposes all 12137 records in actual sidebar");
            int realized=list.GetVisualDescendants().OfType<ListBoxItem>().Count();Check(realized>0&&realized<100,"large sidebar realizes fewer than 100 visible item controls");
            this.FindControl<TextBox>("Search")!.Text="large-12136";await Task.Delay(80);Check(list.Items.Count==1,"large sidebar search reaches arbitrary final image identity");
            results.Add($"PERF actual_sidebar_records=12137; realized_items={realized}; load_and_render_ms={timer.Elapsed.TotalMilliseconds:F2}; working_set_bytes={Environment.WorkingSet}");
        }
        catch(Exception ex){results.Add("FAIL "+ex);}
        finally
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);using(var f=new FileStream(log,FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(string line in results)writer.WriteLine(line);
            allowClose=true;((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(s=>s.StartsWith("FAIL"))?1:0);
        }
    }
}
