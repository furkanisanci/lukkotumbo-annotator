using System.IO.Compression;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Annotator.Services;
using LukkoTumbo.Core;

namespace Annotator.Views;
public partial class WorkspaceView
{
    async void RunV14Tests()
    {
        var results=new List<string>();var windows=new List<Window>();
        string log=Model.Paths.Write(".runtime/annotator-jobs/v14-ui-"+Guid.NewGuid().ToString("N")+".log");
        void Check(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        try
        {
            while(busy)await Task.Delay(30);var m=Model;var e=editor;var window=(Window)TopLevel.GetTopLevel(this)!;
            void Press(Control target,Key key,KeyModifiers mods=KeyModifiers.None){target.Focus();target.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=key,KeyModifiers=mods});}
            void WindowKey(Key key,KeyModifiers mods=KeyModifiers.None){e.Focus();window.RaiseEvent(new KeyEventArgs{RoutedEvent=InputElement.KeyDownEvent,Key=key,KeyModifiers=mods});}
            var pointer=new Pointer(714,PointerType.Mouse,true);
            Point Screen(NPoint p){var s=e.View.ToScreen(p,e.CurrentImage!.PixelSize.Width,e.CurrentImage.PixelSize.Height);return new(s.X,s.Y);}
            Point Root(Point p)=>e.TranslatePoint(p,window)!.Value;
            void Down(NPoint p)=>e.RaiseEvent(new PointerPressedEventArgs(e,pointer,window,Root(Screen(p)),1,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            void Up(NPoint p)=>e.RaiseEvent(new PointerReleasedEventArgs(e,pointer,window,Root(Screen(p)),2,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            void Click(NPoint p){Down(p);Up(p);}
            Check(!e.CanUndo&&!this.FindControl<Button>("Undo")!.IsEnabled,"fresh image Undo is correctly disabled");
            string emptyRoot=m.Paths.Write(".runtime/annotator-jobs/empty-workspace-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Path.Combine(emptyRoot,"configs"));File.Copy(m.Paths.Read("configs/annotation_classes.json"),Path.Combine(emptyRoot,"configs/annotation_classes.json"),false);
            var empty=new WorkspaceView([],emptyRoot);Check(!empty.FindControl<Button>("NewPolygon")!.IsEnabled&&!empty.FindControl<Button>("Draft")!.IsEnabled,"empty workspace cannot enter a drawing tool or save before importing");
            e.BeginPolygon();Click(new(.2,.2));Click(new(.4,.2));
            Check(e.DraftVertexCount==2&&e.CanUndo,"drawing vertices participate in undo state");
            WindowKey(Key.Z,KeyModifiers.Control);Check(e.DraftVertexCount==1,"window-level Ctrl Z removes in-progress vertex (old blocked path)");
            WindowKey(Key.Y,KeyModifiers.Control);Check(e.DraftVertexCount==2,"window-level Ctrl Y restores in-progress vertex");
            Click(new(.3,.4));Press(e,Key.Enter);int count=m.Session!.Current.Instances.Count;
            WindowKey(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances.Count==count-1,"A window shortcut undoes completed polygon creation");
            e.BeginPolygon();Check(!e.CanRedo&&!this.FindControl<Button>("Redo")!.IsEnabled,"empty drawing cannot advertise committed-history Redo until cancelled");e.CancelDrawing();
            WindowKey(Key.Y,KeyModifiers.Control);Check(m.Session.Current.Instances.Count==count,"D window shortcut redoes polygon creation");
            m.SelectedIndex=0;var originalVertex=m.Session.Current.Instances[0].PolygonPoints[0];var near=new NPoint(originalVertex.X+1/(e.View.Zoom*e.CurrentImage!.PixelSize.Width),originalVertex.Y);Down(near);
            e.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,e,pointer,window,Root(Screen(near)),3,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));Up(near);WindowKey(Key.Z,KeyModifiers.Control);
            Check(m.Session.Current.Instances.Count==count-1,"near-vertex stationary capture cannot create an invisible move undo step");WindowKey(Key.Y,KeyModifiers.Control);
            m.SelectedIndex=0;var before=m.Session.Current.Instances[0].PolygonPoints.ToList();Down(before[0]);
            foreach(var p in new[]{new NPoint(.14,.13),new NPoint(.18,.16)})e.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,e,pointer,window,Root(Screen(p)),3,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));Up(new(.18,.16));
            Check(!m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(before),"B routed multi-move drag changes vertex");
            WindowKey(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(before),"B one window Undo restores whole completed drag");
            WindowKey(Key.Y,KeyModifiers.Control);Check(!m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(before),"D vertex drag Redo reapplies geometry");
            var stationary=m.Session.Current.Instances[0].PolygonPoints[0];Click(stationary);WindowKey(Key.Z,KeyModifiers.Control);
            Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(before),"zero-motion vertex click does not consume actual geometry Undo");WindowKey(Key.Y,KeyModifiers.Control);
            m.SelectedIndex=0;string removed=m.Session.Current.Instances[0].InstanceId;Press(e,Key.Back);Check(m.Session.Current.Instances.Count==count-1,"C Backspace removes only selected source polygon");
            WindowKey(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances.Any(i=>i.InstanceId==removed),"C Ctrl Z restores removed source polygon with stable ID");
            WindowKey(Key.Y,KeyModifiers.Control);Check(m.Session.Current.Instances.All(i=>i.InstanceId!=removed),"D deletion Redo removes same source object");WindowKey(Key.Z,KeyModifiers.Control);
            WindowKey(Key.S,KeyModifiers.Control);int saved=m.Session.Current.AnnotationVersion;string revision=m.Paths.Read(RevisionStore.RelativePath(m.Session.Current));string committed=File.ReadAllText(revision);
            var savedPoints=m.Session.Current.Instances[0].PolygonPoints.ToList();m.SelectedIndex=0;Click(new(.3,.4));m.SelectedIndex=0;m.ChangeClass(1);
            WindowKey(Key.Z,KeyModifiers.Control);Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(savedPoints)&&File.ReadAllText(revision)==committed&&m.Session.Current.AnnotationVersion==saved,"E save then edit then Undo preserves committed revision");
            Check(!m.Session.Dirty,"E undo returns clean saved baseline");
            var textbox=this.FindControl<TextBox>("Reviewer")!;textbox.Text="test reviewer";Press(textbox,Key.Z,KeyModifiers.Control);Check(!m.Session.Dirty&&m.Session.Current.AnnotationVersion==saved,"G text-focused Ctrl Z cannot mutate polygons");
            m.SelectedIndex=0;var cleanBefore=m.Session.Current.Instances[0].PolygonPoints.ToList();m.Edit(r=>r.Instances[0].PolygonPoints[0]=new(.19,.17));WindowKey(Key.Z,KeyModifiers.Control);
            Press(e,Key.Right);while(busy)await Task.Delay(20);string second=m.Source!.Identity;WindowKey(Key.Z,KeyModifiers.Control);Check(second!=m.Records[0].Identity&&m.Source.Identity==second&&!m.Session!.Dirty,"F navigation creates fresh per-image undo history");
            Press(e,Key.Left);while(busy)await Task.Delay(20);Check(m.Session!.Current.AnnotationVersion==saved&&m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(cleanBefore),"F reopening first image restores disk state rather than unrelated history");
            Check(!RuntimeWorkspace.SamAvailable(m.Paths)&&RuntimeWorkspace.SamStatus(m.Paths).Contains("Manual annotation ready"),"standalone missing SAM preflight is informative");
            Check(!this.FindControl<Button>("SamBox")!.IsEnabled,"missing SAM disables assist while manual controls remain available");
            foreach(var size in new[]{new Size(1366,768),new Size(1093,614),new Size(1920,1080)})
            {window.WindowState=WindowState.Normal;window.Width=size.Width;window.Height=size.Height;await Task.Delay(90);Check(e.Bounds.Width>260&&e.Bounds.Height>220,"usable resized canvas "+size);Check(this.FindControl<Button>("Draft")!.IsEffectivelyVisible&&this.FindControl<Button>("NewPolygon")!.IsEffectivelyVisible,"critical save/draw controls visible "+size);}
            var service=new DatasetImportService(m.Paths);string source=Path.GetDirectoryName(m.Paths.Read(m.Source!.Image))!;string copied=await service.CopyControlled(source);string previewPath=await service.Run("inspect",copied);using var preview=JsonDocument.Parse(File.ReadAllText(m.Paths.Read(previewPath)));
            Check(preview.RootElement.GetProperty("images").GetInt32()==4&&preview.RootElement.GetProperty("formats").GetProperty("segmentation").GetInt32()==4,"managed standalone import decodes all source polygons without Python");
            string response=await service.Run("register",previewPath,"{\"0\":0}");using var registered=JsonDocument.Parse(File.ReadAllText(m.Paths.Read(response)));string manifest=registered.RootElement.GetProperty("manifest").GetString()!;
            var imported=new Annotator.ViewModels.WorkspaceViewModel(m.Paths.Root);imported.Load(manifest);imported.Open(imported.Records[0]);imported.SelectedIndex=0;imported.ChangeClass(1);imported.Save(false);
            Check(imported.Session!.Current.WorkingExport!.ImagePath!=""&&File.Exists(imported.Paths.Read(imported.Session.Current.WorkingExport.PairedLabelPath)),"published-capable standalone save writes working image and matching labels");
            var restarted=new Annotator.ViewModels.WorkspaceViewModel(m.Paths.Root);restarted.Load(manifest);restarted.Open(restarted.ResumeTarget()!);Check(restarted.Session!.Current.Instances[0].ClassId==1&&!restarted.Session.Dirty,"standalone import/save/restart resumes committed geometry and session");
            string export=WorkingDataset.Export(imported.Paths,imported.Records.Take(1),imported.Store);Check(File.Exists(imported.Paths.Read(export+"/export-manifest.json")),"standalone working export commits portable manifest");
            string zipRel="datasets/imports/native-zip-fixture.zip";using(var z=ZipFile.Open(m.Paths.Write(zipRel),ZipArchiveMode.Create)){foreach(string f in Directory.GetFiles(m.Paths.Read(copied)))z.CreateEntryFromFile(f,"train/"+(Path.GetExtension(f)==".png"?"images/":"labels/")+Path.GetFileName(f));var entry=z.CreateEntry("data.yaml");using var writer=new StreamWriter(entry.Open());writer.Write("names: ['Pothole']");}
            var managed=new ManagedDatasetImport(m.Paths);var zipPreview=managed.Inspect(zipRel);Check(zipPreview.Images==4&&zipPreview.Classes["0"]=="Pothole"&&zipPreview.Splits["train"]==4,"managed Roboflow ZIP preserves classes and source split");
            var identityFixture=new ManagedDatasetImport.Preview{Entries=[new(){RelativeImage="a&\u00e9.png",ImageSha256="abc",OriginalAnnotation="0 .1 .1 .8 .1 .5 .8\n"}]};
            Check(ManagedDatasetImport.FolderIdentity(identityFixture,new(){{"0",0}})=="61e5f7b98885921708a35759","managed identity matches Python canonical Unicode and punctuation fixture");
            var registeredAgain=managed.Register(zipPreview,"{\"0\":0}");Check(JsonSerializer.Serialize(managed.Register(zipPreview,"{\"0\":0}"),JsonData.Options).Contains("true"),"managed repeated registration is idempotent");
            foreach(string bad in new[]{"../escape.png","/absolute.png","a/NUL.txt","a./bad.png"})
            {string path="datasets/imports/bad-"+Guid.NewGuid().ToString("N")+".zip";using(var z=ZipFile.Open(m.Paths.Write(path),ZipArchiveMode.Create))z.CreateEntry(bad);bool denied=false;try{managed.Inspect(path);}catch(IOException){denied=true;}Check(denied,"managed ZIP rejects "+bad);}
            string mixed="datasets/imports/mixed-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(m.Paths.Write(mixed));
            foreach(string name in new[]{"a","b","c"}){using var f=new FileStream(m.Paths.Write(mixed+"/"+name+".png"),FileMode.CreateNew);f.Write(File.ReadAllBytes(m.Paths.Read(m.Source.Image)));}
            void Text(string path,string text){using var f=new FileStream(m.Paths.Write(path),FileMode.CreateNew);using var writer=new StreamWriter(f);writer.Write(text);}
            Text(mixed+"/a.txt","2 .5 .5 .3 .2");Text(mixed+"/c.txt","2 nan .5 .3 .2");Text(mixed+"/broken.png","not an image");
            var mixedPreview=managed.Inspect(mixed);Check(mixedPreview.Images==3&&mixedPreview.Errors.Count==1&&mixedPreview.MalformedLabels==1&&mixedPreview.MissingOrEmptyLabels==1,"managed detection/unlabeled/malformed/corrupt preview counts are explicit");
            var mixedResult=JsonSerializer.SerializeToElement(managed.Register(mixedPreview,"{\"2\":1}"),JsonData.Options);var mixedManifest=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(m.Paths.Read(mixedResult.GetProperty("manifest").GetString()!)),JsonData.Options)!;
            Check(mixedManifest.Records.Count==3&&mixedManifest.Records.Single(r=>r.SourceImageId=="a.png").Instances[0].ClassId==1&&mixedManifest.Records.All(r=>!r.Negative)&&mixedManifest.Records.Single(r=>r.SourceImageId=="c.png").CorrectionRequired,"managed mapping and missing-label semantics preserve correction holds");
            for(int kind=0;kind<3;kind++)
            {
                string path="datasets/imports/unsafe-native-"+Guid.NewGuid().ToString("N")+".zip";
                using(var z=ZipFile.Open(m.Paths.Write(path),ZipArchiveMode.Create))
                {
                    if(kind==0){z.CreateEntry("A.png");z.CreateEntry("a.png");}
                    if(kind==1){var link=z.CreateEntry("link");link.ExternalAttributes=unchecked((int)0xA1FF0000);}
                    if(kind==2){var bomb=z.CreateEntry("bomb.txt",CompressionLevel.Optimal);using var f=bomb.Open();f.Write(new byte[2000000]);}
                }
                bool denied=false;try{managed.Inspect(path);}catch(IOException){denied=true;}Check(denied,"managed unsafe ZIP case/symlink/expansion "+kind);
            }
            Check(this.FindControl<TextBlock>("SamQuality")!=null&&this.FindControl<Button>("NextSamFailed")!=null&&this.FindControl<Button>("ResolveDeleted")!=null,"moved advanced and review queue controls remain present");
            results.Add("KINDS: isolated generated fixtures; Avalonia routed window/pointer events; not OS input. Run the same suite through the published EXE separately.");
        }
        catch(Exception ex){results.Add("FAIL "+ex);}
        finally
        {Directory.CreateDirectory(Path.GetDirectoryName(log)!);using(var f=new FileStream(log,FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(string line in results)writer.WriteLine(line);allowClose=true;foreach(var w in windows)w.Close();((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(s=>s.StartsWith("FAIL"))?1:0);}
    }
}
