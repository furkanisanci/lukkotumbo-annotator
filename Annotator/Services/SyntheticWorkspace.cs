using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;

public static class SyntheticWorkspace
{
    // A generated checkerboard, not a dataset image or licensed sample.
    const string Png="iVBORw0KGgoAAAANSUhEUgAAAGQAAABkCAYAAABw4pVUAAABWklEQVR4nO3YoQ2AMBRF0S7EBpgaDPvPA4zQpOYmHPFlT5pc98ZxXs/KzcXj7Xmj/sG/eYLEPEFiniAxT5CYJ0jMEyTmCRLzBIl547i/Bws3F4+35wkS8wSJeYLEPEFiniAxT5CYJ0jMEyTmCRLzTCcxT5CYJ0jMEyTmCRLzBIl5gsQ8QWKeIDFPkJhnOol5gsQ8QWKeIDFPkJgnSMwTJOYJEvMEiXmCxDzTScwTJOYJEvMEiXmCxDxBYp4gMU+QmCdIzBMk5plOYp4gMU+QmCdIzBMk5gkS8wSJeYLEPEFiniAxz3QS8wSJeYLEPEFiniAxT5CYJ0jMEyTmCRLzBIl5ppOYJ0jMEyTmCRLzBIl5gsQ8QWKeIDFPkJgnSMwzncQ8QWKeIDFPkJgnSMwTJOYJEvMEiXmCxDxBYp7pJOYJEvMEiXmCxDxBYp4gMU+QmCdIzBMk5gkS814/Xkx1jIK4lQAAAABJRU5ErkJggg==";
    public static string Create(string owner)
    {
        var root=Path.Combine(owner,".runtime","annotator-jobs","synthetic-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root,"configs"));
        File.Copy(Path.Combine(owner,"configs","annotation_classes.json"),Path.Combine(root,"configs","annotation_classes.json"),false);
        Directory.CreateDirectory(Path.Combine(root,"datasets","synthetic"));
        var records=new List<ImageRecord>();
        foreach(var id in new[]{"288","149","142","88"})
        {
            string image=$"datasets/synthetic/{id}.png",label=$"datasets/synthetic/{id}.txt";
            using(var f=new FileStream(Path.Combine(root,image),FileMode.CreateNew))f.Write(Convert.FromBase64String(Png));
            const string annotation="0 .1 .1 .8 .1 .5 .8";
            using(var f=new FileStream(Path.Combine(root,label),FileMode.CreateNew))using(var w=new StreamWriter(f))w.Write(annotation);
            records.Add(new(){DatasetSource="synthetic-only/v1",SourceImageId=$"pic-{id}-synthetic",Image=image,SourceAnnotation=label,OriginalAnnotation=annotation,
                Width=100,Height=100,HumanReviewStatus=id=="288"?"reviewed":id=="149"?"rejected":"pending_review",
                ReviewStatus=id=="149"?"rejected":"pending_review",CorrectionRequired=id=="288",Quarantined=id!="288",
                QuarantineReasons=id=="288"?[]:["synthetic_test_hold"],Instances=Polygon.ReadSegmentation(annotation,[0,1])});
        }
        var folder=Path.Combine(root,"datasets","staging","annotator-m21b-20261017");Directory.CreateDirectory(folder);
        foreach(var name in new[]{"desktop-manifest-final.json","desktop-pilot-manifest-final.json"})
            using(var f=new FileStream(Path.Combine(folder,name),FileMode.CreateNew))JsonSerializer.Serialize(f,new DatasetManifest{SchemaVersion=1,Records=records},JsonData.Options);
        return root;
    }
}
