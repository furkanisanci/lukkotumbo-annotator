using System.Text.Json;
using LukkoTumbo.Core;

public static class V13CoreChecks
{
    public static int Run()
    {
        int count=0;
        void Check(bool ok){if(!ok)throw new Exception("V13 working collection assertion failed");}
        void Test(string name,Action action){action();count++;Console.WriteLine("PASS V13 "+name);}
        (PathPolicy,RevisionStore,ImageRecord) Fixture()
        {
            string root=Path.Combine(Environment.CurrentDirectory,".runtime","v13-core-"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(Path.Combine(root,"datasets/raw"));
            File.WriteAllText(Path.Combine(root,"datasets/raw/image.png"),"synthetic immutable image bytes");
            File.WriteAllText(Path.Combine(root,"datasets/raw/image.txt"),"source annotation");
            var paths=new PathPolicy(root);
            return(paths,new RevisionStore(paths,[0,1]),new(){DatasetSource="v13-fixture",SourceImageId="train/a.png",Image="datasets/raw/image.png",SourceAnnotation="datasets/raw/image.txt",OriginalAnnotation="source annotation",Width=100,Height=100,OriginalSplit="train",Split="train",Quarantined=true,Instances=[new(){InstanceId="stable-object",ClassId=0,PolygonPoints=[new(.1,.1),new(.8,.1),new(.5,.8)]}]});
        }
        Test("image copied byte-exact once and canonical label replaced",()=>{
            var(p,s,r)=Fixture();s.Save(r,"",false);var e=r.WorkingExport!;string image=p.Read(e.ImagePath);var time=File.GetLastWriteTimeUtc(image);var firstLabel=File.ReadAllBytes(p.Read(e.PairedLabelPath));
            Check(File.ReadAllBytes(image).SequenceEqual(File.ReadAllBytes(p.Read(r.Image))));r.Instances[0].ClassId=1;s.Save(r,"",false);
            Check(r.WorkingExport!.ImagePath==e.ImagePath&&File.GetLastWriteTimeUtc(image)==time&&r.WorkingExport.PairedLabelPath==e.PairedLabelPath&&!File.ReadAllBytes(p.Read(e.PairedLabelPath)).SequenceEqual(firstLabel));
            Check(Directory.GetFiles(Path.GetDirectoryName(image)!).Length==1&&File.ReadAllText(p.Read(r.SourceAnnotation))=="source annotation");
        });
        Test("portable export uses same basename and preserves independent holds",()=>{
            var(p,s,r)=Fixture();s.Save(r,"",false);string folder=WorkingDataset.Export(p,[r],s);using var doc=JsonDocument.Parse(File.ReadAllText(p.Read(folder+"/export-manifest.json")));var entry=doc.RootElement.GetProperty("records")[0];
            string image=entry.GetProperty("image").GetString()!,label=entry.GetProperty("label").GetString()!;
            Check(Path.GetFileNameWithoutExtension(image)==Path.GetFileNameWithoutExtension(label)&&File.Exists(p.Read(folder+"/"+image))&&File.Exists(p.Read(folder+"/"+label)));
            Check(entry.GetProperty("quarantined").GetBoolean()&&!entry.GetProperty("training_approval").GetBoolean()&&entry.GetProperty("original_split").GetString()=="train");
        });
        Test("incomplete prompts commit JSON but no partial collection",()=>{
            var(p,s,r)=Fixture();r.SourceFormat="detection";r.Instances.Add(new(){ClassId=1,BoxPrompt=[1,1,20,20]});s.Save(r,"",false);var loaded=s.LoadLatest(r);
            Check(loaded.Instances.Count==2&&loaded.WorkingExport!.State=="incomplete"&&loaded.WorkingExport.ImagePath=="");
            bool rejected=false;try{WorkingDataset.Export(p,[r],s);}catch(InvalidOperationException){rejected=true;}Check(rejected);
        });
        Test("deleted source object blocks TXT until explicit extra confirmation",()=>{
            var(p,s,r)=Fixture();r.AdditionalMetadata=new(){{"deleted_polygons",JsonSerializer.SerializeToElement(new[]{r.Instances[0]})},{"deleted_extras_confirmed",JsonSerializer.SerializeToElement(false)}};s.Save(r,"",false);Check(r.WorkingExport!.State=="incomplete");
            r.AdditionalMetadata["deleted_extras_confirmed"]=JsonSerializer.SerializeToElement(true);s.Save(r,"",false);Check(r.WorkingExport.State=="complete"&&r.Quarantined);
        });
        Test("one source component group cannot silently become two objects",()=>{
            var(p,s,r)=Fixture();r.Instances[0].AdditionalMetadata=new(){{"component_group_id",JsonSerializer.SerializeToElement("same-mask")}};var other=JsonData.Copy(r.Instances[0]);other.InstanceId="second-component";r.Instances.Add(other);s.Save(r,"",false);Check(r.WorkingExport!.State=="incomplete");
        });
        Test("malformed source label requires corrected review status",()=>{
            var(p,s,r)=Fixture();r.AdditionalMetadata=new(){{"import_label_errors",JsonSerializer.SerializeToElement(new[]{"bad row"})}};s.Save(r,"",false);Check(r.WorkingExport!.State=="incomplete");r.ReviewStatus="corrected";s.Save(r,"",false);Check(r.WorkingExport.State=="complete");
        });
        Test("paired label tamper does not hide JSON and is repaired on reconciliation",()=>{
            var(p,s,r)=Fixture();var source=JsonData.Copy(r);s.Save(r,"",false);File.AppendAllText(p.Read(r.WorkingExport!.PairedLabelPath),"tamper");Check(s.LoadLatest(source).AnnotationVersion==1&&s.NeedsReconciliation(r));s.Reconcile(source);Check(WorkingLabels.Verify(p,r,r.WorkingExport!,[0,1]));
        });
        Test("working image tamper blocks portable export",()=>{
            var(p,s,r)=Fixture();s.Save(r,"",false);File.AppendAllText(p.Read(r.WorkingExport!.ImagePath),"tamper");bool rejected=false;try{WorkingDataset.Export(p,[r],s);}catch(IOException){rejected=true;}Check(rejected);
        });
        Test("dataset sources isolate same filename and working directories",()=>{
            var(p,s,r)=Fixture();var b=JsonData.Copy(r);b.DatasetSource="v13-second";s.Save(r,"",false);s.Save(b,"",false);Check(r.Identity!=b.Identity&&r.WorkingExport!.ImagePath!=b.WorkingExport!.ImagePath);
            string bundle=WorkingDataset.Export(p,[r,b],s);Check(bundle.StartsWith(WorkingDataset.ExportRoot+"/bundles/")&&s.LoadLatest(r).AnnotationVersion==1&&s.LoadLatest(b).AnnotationVersion==1);
        });
        Test("unresolved component grouping cannot gain training approval",()=>{
            var(p,s,r)=Fixture();r.Quarantined=false;r.AdditionalMetadata=new(){{"deleted_polygons",JsonSerializer.SerializeToElement(new[]{r.Instances[0]})},{"deleted_extras_confirmed",JsonSerializer.SerializeToElement(false)}};
            bool rejected=false;try{s.Save(r,"synthetic-reviewer",true);}catch(InvalidOperationException){rejected=true;}Check(rejected&&r.AnnotationVersion==0&&r.ReviewStatus!="approved_for_training");
        });
        return count;
    }
}
