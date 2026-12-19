using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Annotator.Services;
using Annotator.ViewModels;
using LukkoTumbo.Core;

namespace Annotator.Views;
public partial class WorkspaceView
{
    async void RunV15Tests()
    {
        var results=new List<string>();
        string log=Model.Paths.Write(".runtime/annotator-jobs/v15-ui-"+Guid.NewGuid().ToString("N")+".log");
        void Check(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        try
        {
            while(busy)await Task.Delay(30);
            var m=Model;var e=editor;var window=(Window)TopLevel.GetTopLevel(this)!;
            m.SelectedIndex=0;e.FitImage();
            var pointer=new Pointer(715,PointerType.Mouse,true);
            Point Root(Point p)=>e.TranslatePoint(p,window)!.Value;
            void Down(Point p)=>e.RaiseEvent(new PointerPressedEventArgs(e,pointer,window,Root(p),1,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.LeftButtonPressed),KeyModifiers.None,1));
            void Move(Point p)=>e.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent,e,pointer,window,Root(p),2,new PointerPointProperties(RawInputModifiers.LeftMouseButton,PointerUpdateKind.Other),KeyModifiers.None));
            void Up(Point p)=>e.RaiseEvent(new PointerReleasedEventArgs(e,pointer,window,Root(p),3,new PointerPointProperties(RawInputModifiers.None,PointerUpdateKind.LeftButtonReleased),KeyModifiers.None,MouseButton.Left));
            foreach(var handle in Enum.GetValues<ResizeHandle>())
            {
                var before=JsonData.Copy(m.Session!.Current);var points=before.Instances[0].PolygonPoints;
                var start=e.ResizeHandles()[handle];var end=start+new Vector(7,6);
                Down(start);Move(start+new Vector(4,3));Move(end);
                Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(points),handle+" preview is transient");
                Up(end);var after=m.Session.Current.Instances[0].PolygonPoints.ToList();
                Check(!after.SequenceEqual(points)&&m.Session.Current.Instances[0].InstanceId==before.Instances[0].InstanceId&&m.Session.Current.Instances.Skip(1).Select(i=>JsonSerializer.Serialize(i,JsonData.Options)).SequenceEqual(before.Instances.Skip(1).Select(i=>JsonSerializer.Serialize(i,JsonData.Options))),handle+" changes selected geometry only");
                e.UndoEdit();Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(points),handle+" one Undo restores whole drag");
                e.RedoEdit();Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(after),handle+" Redo restores geometry");e.UndoEdit();
            }
            var unchanged=m.Session!.Current.Instances[0].PolygonPoints.ToList();var invalidStart=e.ResizeHandles()[ResizeHandle.West];Down(invalidStart);Move(invalidStart+new Vector(100000,0));Up(invalidStart+new Vector(100000,0));
            Check(m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(unchanged),"out-of-bounds resize is rejected without changing saved geometry");
            e.View.Zoom*=1.3;e.View.PanX+=23;e.View.PanY+=17;
            var initial=m.Session!.Current.Instances[0].PolygonPoints.ToList();var east=e.ResizeHandles()[ResizeHandle.East];Down(east);Move(east+new Vector(9,0));Up(east+new Vector(9,0));
            Check(!m.Session.Current.Instances[0].PolygonPoints.SequenceEqual(initial)&&m.Session.Current.Instances[0].PolygonPoints.Select(p=>p.Y).SequenceEqual(initial.Select(p=>p.Y)),"zoom/pan side resize preserves Y without translation");
            Save(false);var saved=m.Session.Current;string paired=saved.WorkingExport!.PairedLabelPath;
            Check(saved.WorkingExport.ImagePath.StartsWith(WorkingDataset.LabeledRoot+"/")&&Path.GetFileNameWithoutExtension(paired)==Path.GetFileNameWithoutExtension(saved.WorkingExport.ImagePath)&&WorkingLabels.Verify(m.Paths,saved,saved.WorkingExport,[0,1]),"saved resize has checksum-verified matching image/YOLO label stems in shared root");
            string oldManifest=m.ManifestPath;var source=m.Source!;var savedGeometry=saved.Instances[0].PolygonPoints.ToList();
            CompleteClose(false);Check(!m.HasActiveDataset&&m.Records.Count==0&&e.CurrentImage==null&&list.ItemCount==0,"close clears canvas list and active dataset");
            m.Load(oldManifest);m.Open(source);e.OpenImage(m.Paths.Read(source.Image));m.SelectedIndex=0;
            Check(m.Session!.Current.Instances[0].PolygonPoints.SequenceEqual(savedGeometry),"close and reopen restore saved resized geometry");
            var service=new DatasetImportService(m.Paths);string copy=await service.CopyControlled(Path.GetDirectoryName(m.Paths.Read(source.Image))!);string preview=await service.Run("inspect-images",copy);
            string response=await service.Run("register-images",preview);using var doc=JsonDocument.Parse(File.ReadAllText(m.Paths.Read(response)));string imported=doc.RootElement.GetProperty("manifest").GetString()!;
            bool blocked=false;try{m.Load(imported);}catch(InvalidOperationException){blocked=true;}Check(blocked&&m.ManifestPath==oldManifest,"B cannot replace or append active A");
            CompleteClose(true);m.Load(imported);Check(m.Records.All(r=>r.Instances.Count==0&&!r.Negative&&r.AdditionalMetadata!["source_annotations_unmapped"].GetBoolean()&&r.OriginalAnnotation!=""),"folder default needs no mapping and preserves original labels as references");
            m.Open(m.Records[0]);e.OpenImage(m.Paths.Read(m.Source!.Image));m.ActiveClass=1;e.BeginPolygon();e.AddVertex(new(.2,.2));e.AddVertex(new(.8,.2));e.AddVertex(new(.5,.8));e.ClosePolygon();Save(false);
            Check(m.Session!.Current.Instances.Single().ClassId==1&&m.Session.Current.WorkingExport!.State=="complete","image-only import accepts explicit user class and saves valid pair");
            response=await service.Run("register-images",preview);using var again=JsonDocument.Parse(File.ReadAllText(m.Paths.Read(response)));Check(again.RootElement.GetProperty("already_registered").GetBoolean()&&again.RootElement.GetProperty("manifest").GetString()==imported,"reimport reopens same workspace without duplicating history");
            m.SelectedIndex=0;m.ChangeClass(0);e.BeginPolygon();await RequestCloseDataset();Check(m.HasActiveDataset&&m.Session!.Dirty,"unfinished tool blocks Close without discarding edits");e.CancelDrawing();
            await RequestCloseDataset();Check(!m.HasActiveDataset,"Close automatically saves draft before unloading");
            m.Load(imported);m.Open(m.Records[0]);e.OpenImage(m.Paths.Read(m.Source!.Image));Check(m.Session!.Current.Instances[0].ClassId==0,"reopen restores automatic Close save result");
            m.SelectedIndex=0;m.ChangeClass(1);Save(false);
            m.SelectedIndex=0;m.ChangeClass(0);blocked=false;try{m.Unload();}catch(InvalidOperationException){blocked=true;}Check(blocked&&m.Session.Dirty,"unsaved close requires save or explicit discard");
            CompleteClose(true);m.Load(imported);m.Open(m.Records[0]);Check(m.Session!.Current.Instances[0].ClassId==1,"explicit discard preserves committed revision");
            RuntimeWorkspace.RememberManifest(m.Paths,imported);RuntimeWorkspace.RememberManifest(m.Paths,"");Check(RuntimeWorkspace.LastManifest(m.Paths)=="","close tombstone survives restart and overrides prior manifest");
            using var cts=new CancellationTokenSource();cts.Cancel();bool canceled=false;try{await service.CopyControlled(Path.GetDirectoryName(m.Paths.Read(source.Image))!,cancellation:cts.Token);}catch(OperationCanceledException){canceled=true;}Check(canceled,"canceled import exposes no active partial dataset");
            var managed=new ManagedDatasetImport(m.Paths);var typed=JsonSerializer.Deserialize<ManagedDatasetImport.Preview>(File.ReadAllText(m.Paths.Read(preview)),JsonData.Options)!;
            typed.Classes=new(){{"73","unknown"}};foreach(var item in typed.Entries){item.RelativeImage="unknown/"+item.RelativeImage;foreach(var row in item.Rows)row.SourceClassId="73";}
            var unknown=JsonSerializer.SerializeToElement(managed.Register(typed,"{}",true),JsonData.Options);var unknownData=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(m.Paths.Read(unknown.GetProperty("manifest").GetString()!)),JsonData.Options)!;
            Check(unknownData.Records.All(r=>r.Instances.Count==0),"unknown source classes are never automatically mapped to zero or one");
            foreach(var item in typed.Entries)item.RelativeImage="mapped-compatible/"+item.RelativeImage;
            var mapped=JsonSerializer.SerializeToElement(managed.Register(typed,"{\"73\":1}"),JsonData.Options);
            var compatible=JsonSerializer.SerializeToElement(managed.Register(typed,"{}",true),JsonData.Options);
            Check(mapped.GetProperty("manifest").GetString()==compatible.GetProperty("manifest").GetString()&&compatible.GetProperty("already_registered").GetBoolean(),"default reimport recognizes existing explicitly mapped workspace");
            const string fixture = "datasets/imports/v154-equivalence";
            foreach (string folder in new[] { "train/images", "train/labels" })
                Directory.CreateDirectory(m.Paths.Write(fixture + "/folder/" + folder));
            File.Copy(m.Paths.Read(source.Image), m.Paths.Write(fixture + "/folder/train/images/fixture.png"));
            File.Copy(m.Paths.Read(source.SourceAnnotation), m.Paths.Write(fixture + "/folder/train/labels/fixture.txt"));
            using (var zip = System.IO.Compression.ZipFile.Open(m.Paths.Write(fixture + "/wrapped.zip"), System.IO.Compression.ZipArchiveMode.Create))
                foreach (string relative in new[] { "train/images/fixture.png", "train/labels/fixture.txt" })
                    System.IO.Compression.ZipFileExtensions.CreateEntryFromFile(zip, m.Paths.Read(fixture + "/folder/" + relative), "wrapper/" + relative);
            var folderPreview = managed.Inspect(fixture + "/folder");
            var zipPreview = managed.Inspect(fixture + "/wrapped.zip");
            var folderRegistration = JsonSerializer.SerializeToElement(managed.Register(folderPreview,"{\"0\":0}"), JsonData.Options);
            var zipRegistration = JsonSerializer.SerializeToElement(managed.Register(zipPreview,"{\"0\":0}"), JsonData.Options);
            Check(zipRegistration.GetProperty("already_registered").GetBoolean() && zipRegistration.GetProperty("manifest").GetString() ==
                folderRegistration.GetProperty("manifest").GetString(), "ZIP with wrapper and extracted folder reuse mapped dataset identity");
            var different = JsonSerializer.SerializeToElement(managed.Register(zipPreview,"{\"0\":1}"), JsonData.Options);
            Check(!different.GetProperty("already_registered").GetBoolean() && different.GetProperty("manifest").GetString() !=
                folderRegistration.GetProperty("manifest").GetString(), "incompatible class mapping gets its own registration");
            string raw=Path.Combine(RuntimeWorkspace.DetectorRoot??"", "datasets/raw/Farzadpotholedataset.zip");
            if(File.Exists(raw))
            {
                // Read-only source; controlled copy belongs exclusively to this synthetic workspace.
                string zip=await service.CopyControlled(raw);var farzad=managed.Inspect(zip);var registered=JsonSerializer.SerializeToElement(managed.Register(farzad,"{}",true),JsonData.Options);
                var data=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(m.Paths.Read(registered.GetProperty("manifest").GetString()!)),JsonData.Options)!;
                Check(farzad.Images>0&&farzad.Formats.ContainsKey("segmentation")&&data.Records.All(r=>r.Instances.Count==0),"real Farzad ZIP imports without mapping or regenerating masks: "+farzad.Images+" images");
            }
            else results.Add("SKIP real Farzad ZIP unavailable");
        }
        catch(Exception ex){results.Add("FAIL "+ex);}
        finally{Directory.CreateDirectory(Path.GetDirectoryName(log)!);using(var f=new FileStream(log,FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(string line in results)writer.WriteLine(line);allowClose=true;((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(s=>s.StartsWith("FAIL"))?1:0);}
    }
}
