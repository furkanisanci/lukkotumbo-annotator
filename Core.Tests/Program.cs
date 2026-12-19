using LukkoTumbo.Core;
using System.Text.Json;

if(V12CoreChecks.HandleWorker(args))return;
int passed=0;
void Test(string name,Action check){check();passed++;Console.WriteLine("PASS "+name);}
void Assert(bool condition){if(!condition)throw new Exception("Assertion failed");}
void Reject(Action action){try{action();}catch(Exception){return;}throw new Exception("Expected rejection");}
var root=Path.Combine(Environment.CurrentDirectory,".runtime","annotator-core-tests-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(Path.Combine(root,"datasets","raw"));
var paths=new PathPolicy(root);var classes=new HashSet<int>{0,1};
File.WriteAllText(paths.Read("datasets/raw/image.jpg"),"synthetic immutable image");
File.WriteAllText(paths.Read("datasets/raw/label.txt"),"original bytes");
var triangle=new List<NPoint>{new(.1,.1),new(.8,.1),new(.5,.8)};
ImageRecord Fixture()=>new(){DatasetSource="synthetic",SourceImageId="fixture",Image="datasets/raw/image.jpg",SourceAnnotation="datasets/raw/label.txt",OriginalAnnotation="original bytes",Width=100,Height=100,Instances=[new(){ClassId=0,PolygonPoints=triangle.ToList()}]};
Test("segmentation round trip and multiple instances",()=>{var input="0 .1 .1 .8 .1 .5 .8\n1 .2 .2 .4 .2 .3 .4";var a=Polygon.ReadSegmentation(input,classes);Assert(a.Count==2);var b=Polygon.ReadSegmentation(Polygon.WriteSegmentation(a,classes),classes);Assert(b[0].PolygonPoints.SequenceEqual(a[0].PolygonPoints));Assert(b[1].ClassId==1);});
Test("bbox cannot be read/saved as segmentation",()=>Reject(()=>Polygon.ReadSegmentation("0 .5 .5 .2 .2",classes)));
Test("legacy detection mapping",()=>{var b=Polygon.ReadDetection("2 .5 .5 .4 .2",new(){{2,1}},out int? c);Assert(c==1&&Math.Abs(b[0]-.3)<1e-12);});
Test("invalid class rejected",()=>Reject(()=>Polygon.ReadSegmentation("4 .1 .1 .8 .1 .5 .8",classes)));
Test("self intersection rejected",()=>Assert(!Polygon.Valid([new(0,0),new(1,1),new(0,1),new(1,0)])));
Test("zero area and nonfinite rejected",()=>{Assert(!Polygon.Valid([new(0,0),new(.5,.5),new(1,1)]));Assert(!Polygon.Valid([new(0,0),new(double.NaN,0),new(1,1)]));});
Test("vertex edits undo redo",()=>{var s=new EditSession(Fixture());s.Change(r=>r.Instances[0].PolygonPoints[0]=new(.2,.2));s.Undo();Assert(s.Current.Instances[0].PolygonPoints[0]==triangle[0]);s.Redo();Assert(s.Current.Instances[0].PolygonPoints[0]==new NPoint(.2,.2));s.Change(r=>r.Instances[0].PolygonPoints.Insert(1,new(.4,.1)));Assert(s.Current.Instances[0].PolygonPoints.Count==4);s.Change(r=>r.Instances[0].PolygonPoints.RemoveAt(1));Assert(s.Current.Instances[0].PolygonPoints.Count==3);});
Test("zoom pan inverse and cursor anchor",()=>{var v=new Viewport();v.Fit(1000,800,640,480);var p=new NPoint(.33,.72);var screen=v.ToScreen(p,640,480);v.Wheel(screen.X,screen.Y,3);var back=v.ToNormalized(screen.X,screen.Y,640,480);Assert(Math.Abs(back.X-p.X)<1e-12&&Math.Abs(back.Y-p.Y)<1e-12);v.PanX+=10;var s=v.ToScreen(p,640,480);Assert(Math.Abs(v.ToNormalized(s.X,s.Y,640,480).X-p.X)<1e-12);});
Test("outside/traversal/source writes rejected",()=>{Reject(()=>paths.Read("../outside"));Reject(()=>paths.Read("C:/outside"));Reject(()=>paths.Read("datasets/raw/NUL"));Reject(()=>paths.Write("datasets/raw/label.txt"));});
Test("atomic revisions reload and preserve previous",()=>{var source=Fixture();var store=new RevisionStore(paths,classes);var a=store.Save(source,"synthetic-reviewer",false);var bytes=File.ReadAllText(a);source.Instances[0].PolygonPoints[0]=new(.2,.2);var b=store.Save(source,"synthetic-reviewer",false);Assert(a!=b&&File.ReadAllText(a)==bytes);var restored=store.LoadLatest(Fixture());Assert(restored.AnnotationVersion==2&&restored.Instances[0].PolygonPoints[0]==new NPoint(.2,.2));});
Test("failed save leaves last correct revision",()=>{var store=new RevisionStore(paths,classes);var r=store.LoadLatest(Fixture());var version=r.AnnotationVersion;r.Instances[0].PolygonPoints=[new(-1,0),new(1,1),new(0,1),new(1,0)];Reject(()=>store.Save(r,"synthetic-reviewer",false));Assert(store.LoadLatest(Fixture()).AnnotationVersion==version);});
Test("rejected and quarantined approval blocked",()=>{var store=new RevisionStore(paths,classes);var r=Fixture();r.ReviewStatus="rejected";Reject(()=>store.Save(r,"synthetic-reviewer",true));r.ReviewStatus="reviewed";r.Quarantined=true;Reject(()=>store.Save(r,"synthetic-reviewer",true));});
Test("correction hold and reviewer requirements",()=>{var store=new RevisionStore(paths,classes);var r=Fixture();r.CorrectionRequired=true;Reject(()=>store.Save(r,"synthetic-reviewer",true));Reject(()=>store.Save(Fixture(),"",true));r.SourceImageId="draft-no-reviewer";store.Save(r,"",false);Assert(r.AnnotationVersion==1&&r.ReviewStatus!="approved_for_training");});
Test("draft distinct from explicit approval",()=>{var r=Fixture();r.SourceImageId="synthetic-approval-only";var store=new RevisionStore(paths,classes);store.Save(r,"synthetic-reviewer",false);Assert(r.ReviewStatus=="pending_review");store.Save(r,"synthetic-reviewer",true);Assert(r.ReviewStatus=="approved_for_training");});
Test("source hold restored independently of saved review",()=>{var source=Fixture();source.Quarantined=true;source.HumanReviewStatus="reviewed";var current=new RevisionStore(paths,classes).LoadLatest(source);Assert(current.Quarantined&&current.HumanReviewStatus=="reviewed");});
Test("detection placeholders cannot be approved",()=>{var r=Fixture();r.SourceFormat="detection";r.Instances[0].PolygonPoints=[];r.Instances[0].BoxPrompt=[10,10,40,40];var store=new RevisionStore(paths,classes);Reject(()=>store.Save(r,"synthetic-reviewer",true));});
var manifestFile=Path.Combine(Environment.CurrentDirectory,"datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json");
if(File.Exists(manifestFile))
{
var actual=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(manifestFile),JsonData.Options)!;
Test("real Farzad polygon source and persisted draft round trip",()=>{
    foreach(var prefix in new[]{"pic-149-","pic-288-"})
    {
        var source=actual.Records.First(r=>r.SourceImageId.StartsWith(prefix));
        var parsed=Polygon.ReadSegmentation(source.OriginalAnnotation,classes);
        Assert(parsed.Count==source.Instances.Count);
        for(int i=0;i<parsed.Count;i++)Assert(parsed[i].PolygonPoints.SequenceEqual(source.Instances[i].PolygonPoints));
        var copy=JsonData.Copy(source);copy.DatasetSource="automated-test-only:"+copy.DatasetSource;
        string target=paths.Read(copy.Image);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        File.Copy(new PathPolicy(Environment.CurrentDirectory).Read(source.Image),target,false);
        var store=new RevisionStore(paths,classes);store.Save(copy,"automated-roundtrip-test (not human review)",false);
        var reload=store.LoadLatest(copy);Assert(reload.OriginalAnnotation==source.OriginalAnnotation);
        Assert(Polygon.WriteSegmentation(reload.Instances,classes)==Polygon.WriteSegmentation(source.Instances,classes));
    }
});
Test("actual human review and independent family holds",()=>{
    var farzad=actual.Records.Where(r=>r.DatasetSource.StartsWith("farzad")).ToList();
    Assert(farzad.Count(r=>r.HumanReviewStatus=="reviewed")==19&&farzad.Count(r=>r.HumanReviewStatus=="rejected")==1&&farzad.Count(r=>r.HumanReviewStatus=="pending_review")==760);
    Assert(farzad.Where(r=>r.SourceImageId.StartsWith("pic-149-")).All(r=>r.Quarantined&&r.ReviewStatus=="rejected"));
    var correction=farzad.First(r=>r.SourceImageId.StartsWith("pic-288-"));Assert(correction.HumanReviewStatus=="reviewed"&&correction.CorrectionRequired);
    Assert(farzad.Where(r=>r.SourceImageId.StartsWith("pic-142-")||r.SourceImageId.StartsWith("pic-88-")).All(r=>r.Quarantined));
});
}
else {if(args.Contains("--require-data"))throw new FileNotFoundException("Dataset integration manifest required",manifestFile);Console.WriteLine("SKIP 2 real dataset integration checks; no dataset supplied");}
Test("runtime source excludes remote sync HTTP and old ONNX",()=>{
    var codeRoot=Environment.GetEnvironmentVariable("LUKKOTUMBO_ANNOTATOR_SOURCE")??Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../.."));
    var folder=Path.Combine(codeRoot,"Annotator");
    var code=string.Join("\n",Directory.GetFiles(folder,"*.cs",SearchOption.AllDirectories).Where(p=>!p.Contains(Path.DirectorySeparatorChar+"obj"+Path.DirectorySeparatorChar)).Select(File.ReadAllText));
    Assert(!code.Contains("HttpClient")&&!code.Contains("System.Net.Http")&&!code.Contains("BackgroundSyncService")&&!code.Contains("OnnxRuntime")&&!code.Contains("File.Delete"));
});
Test("source metadata survives draft serialization",()=>{
    var r=Fixture();r.SourceImageId="metadata-fixture";r.AdditionalMetadata=new(){{"license",JsonSerializer.SerializeToElement("synthetic-license")},{"source_version",JsonSerializer.SerializeToElement(7)}};
    r.Instances[0].AdditionalMetadata=new(){{"subtype",JsonSerializer.SerializeToElement("unmarked")}};
    var store=new RevisionStore(paths,classes);store.Save(r,"synthetic-reviewer",false);var reload=store.LoadLatest(r);
    Assert(reload.AdditionalMetadata!["source_version"].GetInt32()==7&&reload.Instances[0].AdditionalMetadata!["subtype"].GetString()=="unmarked");
});
Test("undo redo tracks saved baseline",()=>{var s=new EditSession(Fixture());s.Change(r=>r.Instances[0].ClassId=1);Assert(s.Dirty);s.Undo();Assert(!s.Dirty);s.Redo();Assert(s.Dirty);s.Saved();Assert(!s.Dirty);s.Undo();Assert(s.Dirty);s.Redo();Assert(!s.Dirty);});
Test("no-op mutation remains clean",()=>{var s=new EditSession(Fixture());s.Change(r=>r.Instances[0].ClassId=0);Assert(!s.Dirty);});
Test("undo history retains last persisted revision metadata",()=>{var s=new EditSession(Fixture());s.Change(r=>r.Instances[0].ClassId=1);s.Current.AnnotationVersion=7;s.Current.Reviewer="saved-author";s.Current.Timestamp="saved-time";s.Saved();s.Undo();Assert(s.Current.AnnotationVersion==7&&s.Current.Reviewer=="saved-author"&&s.Current.Timestamp=="saved-time"&&s.Dirty);s.Redo();Assert(s.Current.AnnotationVersion==7&&!s.Dirty);});
Test("invalid latest revision falls back and partial writes ignored",()=>{
 var source=Fixture();source.SourceImageId="recovery";var store=new RevisionStore(paths,classes);var file=store.Save(source,"",false);
 using(var f=new FileStream(Path.Combine(Path.GetDirectoryName(file)!,"v00000002.json"),FileMode.CreateNew))using(var writer=new StreamWriter(f))writer.Write("{broken");
 using(var f=new FileStream(Path.Combine(Path.GetDirectoryName(file)!,"crash.pending"),FileMode.CreateNew))f.WriteByte(123);
 Assert(store.LoadLatest(source).AnnotationVersion==1);source.Instances[0].ClassId=1;store.Save(source,"",false);Assert(source.AnnotationVersion==3);
});
Test("invalid geometry latest revision falls back",()=>{
 var source=Fixture();source.SourceImageId="invalid-geometry-recovery";var store=new RevisionStore(paths,classes);var file=store.Save(source,"",false);var invalid=JsonData.Copy(source);invalid.Instances[0].ClassId=99;
 using(var f=new FileStream(Path.Combine(Path.GetDirectoryName(file)!,"v00000002.json"),FileMode.CreateNew))JsonSerializer.Serialize(f,invalid,JsonData.Options);
 Assert(store.LoadLatest(source).AnnotationVersion==1);
});
passed+=V12CoreChecks.Run();
passed+=V13CoreChecks.Run();
passed+=V14CoreChecks.Run();
passed+=V15CoreChecks.Run();
passed+=V152CoreChecks.Run();
passed += V160CoreChecks.Run();
Console.WriteLine($"CORE TESTS: {passed} passed. Dataset integration checks run only when supplied; persistence used isolated fixtures; no real annotation approved.");
