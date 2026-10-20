using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LukkoTumbo.Core;

public static class V12CoreChecks
{
    public static bool HandleWorker(string[] args)
    {
        if(args.Length!=3||args[0]!="--v12-session-worker")return false;
        string root=Path.GetFullPath(args[2]);
        if(!root.StartsWith(Path.GetFullPath(Environment.CurrentDirectory)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Worker fixture must stay inside its caller workspace");
        var paths=new PathPolicy(root);var source=JsonSerializer.Deserialize<ImageRecord>(File.ReadAllText(paths.Read("datasets/session-input.json")),JsonData.Options)!;
        var store=new RevisionStore(paths,[0,1]);var sessions=new SessionStateStore(paths);
        const string manifest="datasets/session-manifest.json";
        if(args[1]=="write")
        {
            var loaded=store.LoadLatest(source);loaded.Instances[0].PolygonPoints[0]=new(.3,.3); // deliberately UNSAVED
            sessions.Save(new(){ManifestPath=manifest,Fingerprint=SessionStateStore.Fingerprint([source]),LastViewedIdentity=source.Identity,LastSavedIdentity=source.Identity,LastSavedRevision=loaded.AnnotationVersion,HadUnsavedChanges=true});
            Console.WriteLine("READY");Console.Out.Flush();Console.ReadLine();return true;
        }
        var state=sessions.Load(manifest,out _)!;var restored=store.LoadLatest(source);
        Require(state.LastViewedIdentity==source.Identity&&state.LastSavedRevision==1&&state.HadUnsavedChanges&&restored.AnnotationVersion==1&&restored.Instances[0].PolygonPoints[0]==new NPoint(.1,.1));
        Console.WriteLine("SESSION_RECOVERY_OK");return true;
    }
    static void Require(bool ok){if(!ok)throw new Exception("V1.2 assertion failed");}
    static void Reject(Action action){try{action();}catch(IOException){return;}catch(FormatException){return;}catch(InvalidOperationException){return;}throw new Exception("Expected rejection");}
    static void Write(string file,string text){Directory.CreateDirectory(Path.GetDirectoryName(file)!);using var f=new FileStream(file,FileMode.CreateNew);using var w=new StreamWriter(f,new UTF8Encoding(false));w.Write(text);}
    static (PathPolicy Paths,RevisionStore Store,ImageRecord Source) Fixture()
    {
        var root=Path.Combine(Environment.CurrentDirectory,".runtime","v12-core-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        var paths=new PathPolicy(root);Write(Path.Combine(root,"datasets/raw/source.jpg"),"synthetic-image-bytes");Write(Path.Combine(root,"datasets/raw/source.txt"),"original-label-bytes");
        return (paths,new RevisionStore(paths,[0,1]),new(){DatasetSource="synthetic/v12",SourceImageId="fixture",Image="datasets/raw/source.jpg",SourceAnnotation="datasets/raw/source.txt",OriginalAnnotation="original-label-bytes",Width=100,Height=100,Instances=[new(){ClassId=1,PolygonPoints=[new(.1,.1),new(.8,.1),new(.5,.8)]}]});
    }
    public static int Run()
    {
        int passed=0;void Test(string name,Action action){action();passed++;Console.WriteLine("PASS V12 "+name);}
        Test("JSON commit points to exact TXT revision/checksum and multiple instances",()=>{
            var (p,s,r)=Fixture();r.Instances.Add(new(){ClassId=0,PolygonPoints=[new(.2,.2),new(.4,.2),new(.3,.4)]});
            var source=JsonData.Copy(r);string file=s.Save(r,"",false);var saved=s.LoadLatest(source);
            Require(File.Exists(file)&&saved.AnnotationVersion==1&&saved.WorkingExport!.Revision==1&&!saved.WorkingExport.IsTrainingExport);
            var rows=Polygon.ReadSegmentation(File.ReadAllText(p.Read(saved.WorkingExport!.LabelPath)),[0,1]);
            Require(rows.Count==2&&rows[0].PolygonPoints.SequenceEqual(r.Instances[0].PolygonPoints)&&rows[1].PolygonPoints.SequenceEqual(r.Instances[1].PolygonPoints));
        });
        Test("source raw bytes unchanged and immutable previous versions",()=>{
            var(p,s,r)=Fixture();string image=File.ReadAllText(p.Read(r.Image)),label=File.ReadAllText(p.Read(r.SourceAnnotation));string a=s.Save(r,"",false);string before=File.ReadAllText(a);string txt=File.ReadAllText(p.Read(r.WorkingExport!.LabelPath));r.Instances[0].PolygonPoints[0]=new(.2,.2);s.Save(r,"",false);
            Require(r.AnnotationVersion==2&&File.ReadAllText(a)==before&&File.ReadAllText(p.Read(r.Image))==image&&File.ReadAllText(p.Read(r.SourceAnnotation))==label&&File.ReadAllText(p.Read(r.WorkingExport.LabelPath))!=txt);
        });
        Test("incomplete prompts save JSON without misleading partial TXT",()=>{
            var(p,s,r)=Fixture();r.SourceFormat="detection";r.Instances.Add(new(){ClassId=1,BoxPrompt=[0,0,40,40]});s.Save(r,"",false);
            Require(r.WorkingExport!.State=="incomplete"&&r.WorkingExport.LabelPath==""&&r.WorkingExport.InstanceCount==2&&s.LoadLatest(r).Instances.Count==2);
        });
        Test("manual labeling failed SAM retains raw metadata and correction hold",()=>{
            var(p,s,r)=Fixture();r.SourceFormat="detection";r.CorrectionRequired=true;r.ReviewStatus="needs_correction";r.Instances[0].AdditionalMetadata=new(){{"raw_mask",JsonSerializer.SerializeToElement("datasets/raw/source.png")}};r.Instances[0].RequiresCorrection=true;s.Save(r,"",false);var reload=s.LoadLatest(r);
            Require(reload.CorrectionRequired&&reload.Instances[0].RequiresCorrection&&reload.Instances[0].AdditionalMetadata!["raw_mask"].GetString()=="datasets/raw/source.png"&&reload.ReviewStatus!="approved_for_training");
        });
        Test("stale base revision conflicts without last-write-wins",()=>{
            var(p,s,r)=Fixture();s.Save(r,"",false);var first=s.LoadLatest(r);var second=s.LoadLatest(r);first.Instances[0].ClassId=0;s.Save(first,"",false);second.Instances[0].PolygonPoints[0]=new(.2,.2);
            bool conflict=false;try{s.Save(second,"",false);}catch(RevisionConflictException){conflict=true;}Require(conflict&&second.AnnotationVersion==1&&s.LoadLatest(r).Instances[0].ClassId==0);
        });
        Test("concurrent writers create one successor",()=>{
            var(p,s,r)=Fixture();s.Save(r,"",false);var a=s.LoadLatest(r);var b=s.LoadLatest(r);int successes=0,conflicts=0;
            Parallel.ForEach(new[]{a,b},record=>{try{new RevisionStore(p,[0,1]).Save(record,"",false);Interlocked.Increment(ref successes);}catch(IOException){Interlocked.Increment(ref conflicts);}});
            Require(successes==1&&conflicts==1&&s.LoadLatest(r).AnnotationVersion==2);
        });
        Test("TXT failure commits no revision and preserves editable snapshot",()=>{
            var(p,s,r)=Fixture();string blocked=p.Write("datasets/working/labels/"+RevisionStore.Key(r)+"/probe.txt");Write(Path.GetDirectoryName(blocked)!,"block directory creation");
            var session=new EditSession(r);session.Change(x=>x.Instances[0].ClassId=0);Reject(()=>s.Save(session.Current,"",false));Require(session.Dirty&&session.Current.AnnotationVersion==0&&s.LoadLatest(r).AnnotationVersion==0);
        });
        Test("JSON interruption leaves orphan TXT uncommitted and retry skips reserved version",()=>{
            var(p,s,r)=Fixture();var source=JsonData.Copy(r);Directory.CreateDirectory(p.Write(RevisionStore.RelativePath(new(){DatasetSource=r.DatasetSource,SourceImageId=r.SourceImageId,AnnotationVersion=1})));
            Reject(()=>s.Save(r,"",false));Require(r.AnnotationVersion==0&&s.LoadLatest(source).AnnotationVersion==0);
            s.Save(r,"",false);Require(r.AnnotationVersion==2&&s.LoadLatest(source).AnnotationVersion==2);
        });
        Test("corrupt export checksum makes committed pair unavailable with fallback",()=>{
            var(p,s,r)=Fixture();s.Save(r,"",false);var invalid=JsonData.Copy(r);invalid.AnnotationVersion=2;invalid.WorkingExport!.Revision=2;invalid.WorkingExport.LabelPath=$"datasets/working/labels/{RevisionStore.Key(r)}/v00000002.txt";
            Write(p.Write(invalid.WorkingExport.LabelPath),"bad export bytes");Write(p.Write(RevisionStore.RelativePath(invalid)),JsonSerializer.Serialize(invalid,JsonData.Options));Require(s.LoadLatest(r).AnnotationVersion==1);
        });
        Test("quarantine and family warning survive saved draft restart",()=>{
            var(p,s,r)=Fixture();r.Quarantined=true;r.CorrectionRequired=true;r.AdditionalMetadata=new(){{"review_warnings",JsonSerializer.SerializeToElement(new[]{"possible_shared_scene_06_07"})}};
            var copy=JsonData.Copy(r);copy.Quarantined=false;copy.CorrectionRequired=false;copy.AdditionalMetadata=null;s.Save(copy,"",false);var reload=s.LoadLatest(r);
            Require(reload.Quarantined&&reload.CorrectionRequired&&reload.AdditionalMetadata!["review_warnings"].GetArrayLength()==1);Reject(()=>s.Save(reload,"reviewer",true));
        });
        Test("orthogonal SAM geometry pending failed draft and quarantine states",()=>{
            var(p,s,r)=Fixture();r.Instances[0].IsProposal=true;r.Instances[0].AdditionalMetadata=new(){{"geometry_metrics",JsonSerializer.SerializeToElement(new{geometry_valid=true,requires_correction=false})}};
            var summary=ReviewSummary.From(r);Require(summary.Matches("sam_geometry_valid")&&summary.Matches("pending_review")&&!summary.Approved);
            r.Instances[0].AdditionalMetadata!["geometry_metrics"]=JsonSerializer.SerializeToElement(new{geometry_valid=false,requires_correction=true});r.CorrectionRequired=true;r.Quarantined=true;s.Save(r,"",false);summary=ReviewSummary.From(r);
            Require(summary.Matches("sam_failed")&&summary.Matches("needs_correction")&&summary.Matches("draft_saved")&&summary.Matches("technical_quarantine")&&!summary.Matches("human_reviewed"));
            r.DesktopHumanReviewed=true;s.Save(r,"",false);Require(ReviewSummary.From(s.LoadLatest(r)).HumanReviewed&&r.CorrectionRequired&&r.Quarantined&&r.ReviewStatus!="approved_for_training");
            var edit=new EditSession(r);edit.Change(x=>x.Instances[0].PolygonPoints[0]=new(.2,.2));Require(!edit.Current.DesktopHumanReviewed);edit.Undo();Require(edit.Current.DesktopHumanReviewed);
            r.Instances[0].RequiresCorrection=true;r.CorrectionRequired=false;r.Quarantined=false;Reject(()=>s.Save(r,"synthetic-reviewer",true));
        });
        foreach(int size in new[]{3,12137})foreach(string position in new[]{"first","random","last"})
        Test($"identity recovery {position} of {size} and reordered manifest",()=>{
            var(p,s,r)=Fixture();var records=Enumerable.Range(0,size).Select(i=>{var c=JsonData.Copy(r);c.SourceImageId="identity-"+i;return c;}).ToList();int index=position=="first"?0:position=="last"?size-1:new Random(41).Next(size);
            var store=new SessionStateStore(p);var state=new LocalSession{ManifestPath="datasets/a.json",Fingerprint=SessionStateStore.Fingerprint(records),LastViewedIdentity=records[index].Identity,LastCompletedIdentity=records[0].Identity,LastSavedIdentity=records[0].Identity,LastSavedRevision=7};store.Save(state);
            var loaded=store.Load(state.ManifestPath,out _)!;records.Reverse();Require(loaded.Fingerprint==SessionStateStore.Fingerprint(records));var resolved=SessionRecovery.Resolve(loaded,records.ToDictionary(x=>x.Identity),p,out _);
            Require(resolved!.Identity==state.LastViewedIdentity&&loaded.LastCompletedIdentity==state.LastCompletedIdentity&&loaded.LastSavedRevision==7);
        });
        Test("different datasets have distinct durable sessions",()=>{
            var(p,s,r)=Fixture();var store=new SessionStateStore(p);store.Save(new(){ManifestPath="datasets/a.json",LastViewedIdentity="a:one"});store.Save(new(){ManifestPath="datasets/b.json",LastViewedIdentity="b:two"});Require(store.Load("datasets/a.json",out _)!.LastViewedIdentity=="a:one"&&store.Load("datasets/b.json",out _)!.LastViewedIdentity=="b:two");
        });
        Test("view preferences queue filter and sort survive without serializing unsafe tool",()=>{
            var(p,s,r)=Fixture();var store=new SessionStateStore(p);var state=new LocalSession{ManifestPath="datasets/a.json",Search="fixture",Filter="sam_failed",Sort="Image ID descending",Queue="needs_correction",Tool="polygon",ShowRawMask=true,ShowMasks=false,ShowBoxes=false,MaskOpacity=.62};store.Save(state);var reload=store.Load(state.ManifestPath,out _)!;
            Require(reload.Search=="fixture"&&reload.Filter=="sam_failed"&&reload.Sort==state.Sort&&reload.Queue==state.Queue&&reload.Tool=="select"&&reload.ShowRawMask&&!reload.ShowMasks&&!reload.ShowBoxes&&reload.MaskOpacity==.62);
        });
        Test("missing image falls back visibly without losing prior journal",()=>{
            var(p,s,r)=Fixture();var missing=JsonData.Copy(r);missing.SourceImageId="missing";missing.Image="datasets/raw/absent.jpg";var target=SessionRecovery.Resolve(new(){LastViewedIdentity=missing.Identity},new Dictionary<string,ImageRecord>{{missing.Identity,missing},{r.Identity,r}},p,out var warning);Require(target==r&&warning!="");
        });
        Test("corrupt session entry recovers previous valid state",()=>{
            var(p,s,r)=Fixture();var store=new SessionStateStore(p);string saved=store.Save(new(){ManifestPath="datasets/a.json",LastViewedIdentity=r.Identity});string dir=Path.GetDirectoryName(saved)!;
            Write(p.Write(dir+"/s9999999999999999999-corrupt.json"),"{broken");Require(store.Load("datasets/a.json",out var warning)!.LastViewedIdentity==r.Identity&&warning!="");
        });
        Test("interrupted session write ignores pending and crash restores saved revision only",()=>{
            var(p,s,r)=Fixture();var source=JsonData.Copy(r);s.Save(r,"",false);var store=new SessionStateStore(p);string saved=store.Save(new(){ManifestPath="datasets/a.json",LastViewedIdentity=r.Identity,LastSavedIdentity=r.Identity,LastSavedRevision=1,HadUnsavedChanges=true});
            Write(p.Write(Path.GetDirectoryName(saved)!+"/s9999999999999999999-crash.json.pending"),"{partial");r.Instances[0].PolygonPoints[0]=new(.3,.3);
            var recovered=store.Load("datasets/a.json",out _)!;Require(recovered.HadUnsavedChanges&&s.LoadLatest(source).Instances[0].PolygonPoints[0]!=r.Instances[0].PolygonPoints[0]);
        });
        Test("session and working labels remain path confined",()=>{
            var(p,s,r)=Fixture();Reject(()=>p.Write("datasets/raw/overwrite.txt"));Reject(()=>p.Write("annotations/.local-session/../escape.json"));Reject(()=>new SessionStateStore(p).Save(new(){ManifestPath="../foreign.json"}));
        });
        Test("forced worker termination and fresh-process saved revision recovery",()=>{
            var(p,s,r)=Fixture();var source=JsonData.Copy(r);s.Save(r,"",false);Write(Path.Combine(p.Root,"datasets/session-input.json"),JsonSerializer.Serialize(source,JsonData.Options));
            ProcessStartInfo Start(string action)
            {var start=new ProcessStartInfo("dotnet"){WorkingDirectory=Environment.CurrentDirectory,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};foreach(var a in new[]{Path.Combine(AppContext.BaseDirectory,"Core.Tests.dll"),"--v12-session-worker",action,p.Root})start.ArgumentList.Add(a);return start;}
            using(var writer=Process.Start(Start("write"))!)
            {
                try{var ready=writer.StandardOutput.ReadLineAsync();Require(ready.Wait(TimeSpan.FromSeconds(15))&&ready.Result=="READY");}
                finally{if(!writer.HasExited)writer.Kill();writer.WaitForExit();}
            }
            using var reader=Process.Start(Start("read"))!;
            var output=reader.StandardOutput.ReadToEndAsync();Require(reader.WaitForExit(15000)&&reader.ExitCode==0&&output.Result.Contains("SESSION_RECOVERY_OK"));
        });
        return passed;
    }
}
