using System.Text.Json;
using Annotator.Services;
using LukkoTumbo.Core;

var root=Environment.CurrentDirectory;
var paths=new PathPolicy(root);
var file=paths.Read("datasets/staging/annotator-m21b-20261017/desktop-pilot-manifest-final.json");
var manifest=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(file),JsonData.Options)!;
var record=manifest.Records.First(r=>r.SourceImageId.StartsWith("Image00206_"));
var obj=record.Instances.First(i=>i.OriginalClass=="Speed Bump");
var result=await new SamJobService(paths).Propose(record,obj.BoxPrompt,1);
if(result.ClassId!=1||!result.IsProposal||result.ReviewStatus!="pending_review"||!Polygon.Valid(result.PolygonPoints))
    throw new Exception("Local C# → Python → MobileSAM bridge contract failed");
Console.WriteLine($"BRIDGE TEST: 1 passed; real source {record.SourceImageId}; {result.PolygonPoints.Count} vertices; pending_review; no publication/approval.");
