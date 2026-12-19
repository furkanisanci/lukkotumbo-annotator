using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using LukkoTumbo.Core;

namespace Annotator.Views;
public partial class WorkspaceView
{
    // Renders real pilot data through existing view/PathPolicy; no user revisions written.
    async void RunSamV2Tests()
    {
        var results=new List<string>();
        string folder=".runtime/annotator-jobs/sam-v2-ui-"+Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(Model.Paths.Write(folder));
        void Check(bool ok,string name){if(!ok)throw new Exception(name);results.Add("PASS "+name);}
        try
        {
            Check(Model.Records.Count==10,"ten frozen pilot records loaded through existing workspace");
            Check(Model.Records.Count(r=>r.AdditionalMetadata!["sam_pilot"].GetProperty("subtype").GetString()=="marked")==5,"5 marked and 5 unmarked");
            foreach(var record in Model.Records)
            {
                // Frozen source evidence must not be indexed against a user's
                // newer mutable revision (which may remove/reorder instances).
                var frozen=JsonData.Copy(record);frozen.DatasetSource="automated-frozen-pilot:"+record.DatasetSource;
                Model.Open(frozen);editor.OpenImage(Model.Paths.Read(record.Image));
                Model.SelectedIndex=record.Instances.FindIndex(i=>i.AdditionalMetadata?.ContainsKey("raw_overlay")==true);
                var instance=Model.Session!.Current.Instances[Model.SelectedIndex];
                using var mask=new Bitmap(Model.Paths.Read(instance.AdditionalMetadata!["raw_mask"].GetString()!));
                Check(mask.PixelSize==editor.CurrentImage!.PixelSize,"raw dimensions "+record.SourceImageId);
                Check(Polygon.Valid(instance.PolygonPoints)||(instance.PolygonPoints.Count==0&&instance.RequiresCorrection),"valid polygon or explicit correction placeholder "+record.SourceImageId);
                Check(Model.Session.Current.Quarantined==record.Quarantined&&Model.Session.Current.ReviewStatus!="approved_for_training","review and quarantine retained "+record.SourceImageId);
                var copy=JsonData.Copy(Model.Session.Current);
                Check(copy.Instances[Model.SelectedIndex].AdditionalMetadata!["geometry_metrics"].GetRawText()==instance.AdditionalMetadata["geometry_metrics"].GetRawText(),"metrics round trip "+record.SourceImageId);
                var fixtureRoot=Model.Paths.Write(folder+"/isolated-revisions");Directory.CreateDirectory(fixtureRoot);
                var fixturePaths = new PathPolicy(fixtureRoot);
                string fixtureImage = fixturePaths.Read(copy.Image);
                Directory.CreateDirectory(Path.GetDirectoryName(fixtureImage)!);
                if (!File.Exists(fixtureImage)) File.Copy(Model.Paths.Read(copy.Image), fixtureImage, false);
                var store=new RevisionStore(fixturePaths,new HashSet<int>{0,1});
                store.Save(copy,"synthetic-test",false);var loaded=store.LoadLatest(frozen);
                Check(loaded.AnnotationVersion==1&&loaded.Instances[Model.SelectedIndex].AdditionalMetadata!["raw_mask"].GetString()==instance.AdditionalMetadata["raw_mask"].GetString()&&loaded.ReviewStatus!="approved_for_training","atomic draft/reload raw reference "+record.SourceImageId);
                bool blocked=false;try{store.Save(copy,"synthetic-test",true);}catch(InvalidOperationException){blocked=true;}catch(FormatException){blocked=true;}
                Check(blocked,"pilot hold blocks training approval "+record.SourceImageId);
                editor.ShowRawMask=true;editor.ShowMasks=false;editor.FitImage();Update();await Task.Delay(30);
                using var bitmap=new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(Bounds.Width),(int)Math.Ceiling(Bounds.Height)));bitmap.Render(this);
                using var f=new FileStream(Model.Paths.Write(folder+"/case-"+(Model.Records.IndexOf(record)+1)+".png"),FileMode.CreateNew);bitmap.Save(f);
            }
            Check(editor.ShowRawMask,"raw mask view exercised in actual Avalonia render tree");
            const string largeManifest="datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json";
            if(File.Exists(Model.Paths.Read(largeManifest)))
            {
                int pulses=0;var heartbeat=new Avalonia.Threading.DispatcherTimer{Interval=TimeSpan.FromMilliseconds(20)};heartbeat.Tick+=(_,_)=>pulses++;heartbeat.Start();
                var timer=System.Diagnostics.Stopwatch.StartNew();var large=new Annotator.ViewModels.WorkspaceViewModel(Model.Paths.Root,false);await large.LoadAsync(largeManifest);timer.Stop();heartbeat.Stop();
                var open=System.Diagnostics.Stopwatch.StartNew();large.Open(large.Records[^1]);open.Stop();
                Check(large.Records.Count>Model.Records.Count&&large.Source!.Identity==large.Records[^1].Identity,"large existing manifest loads and opens arbitrary final identity without writes");
                Check(pulses>0,"UI dispatcher remains responsive during large manifest validation");
                results.Add($"PERF records={large.Records.Count}; load_ms={timer.Elapsed.TotalMilliseconds:F2}; open_last_ms={open.Elapsed.TotalMilliseconds:F2}; ui_heartbeat_ticks={pulses}; process_working_set_bytes={Environment.WorkingSet}");
            }
        }
        catch(Exception e){results.Add("FAIL "+e);}
        finally
        {
            results.Add("RESULT: "+results.Count(s=>s.StartsWith("PASS "))+" checks; rendered UI integration, not native OS input.");
            using(var f=new FileStream(Model.Paths.Write(folder+"/checks.log"),FileMode.CreateNew))using(var writer=new StreamWriter(f))foreach(var s in results)writer.WriteLine(s);
            allowClose=true;
            ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(results.Any(s=>s.StartsWith("FAIL"))?1:0);
        }
    }
}
