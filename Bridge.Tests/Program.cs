using System.Text.Json;
using Annotator.Services;
using LukkoTumbo.Core;

var root=Environment.CurrentDirectory;
if (args.Length > 1 && args[0] is ("--worker" or "--worker-parent"))
{
    int passed = await WorkerChecks.Run(root, args[1..], args[0] == "--worker-parent");
    Console.WriteLine($"WORKER TESTS: {passed} passed");
    return;
}
var paths=new PathPolicy(root);
var file=paths.Read("datasets/staging/annotator-m21b-20261017/desktop-pilot-manifest-final.json");
var manifest=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(file),JsonData.Options)!;
var record=manifest.Records.First(r=>r.SourceImageId.StartsWith("Image00206_"));
var obj=record.Instances.First(i=>i.OriginalClass=="Speed Bump");
var proposalWorkspace = paths;
if (args.Length == 1)
{
    proposalWorkspace = new PathPolicy(args[0]);
    string image = "datasets/imports/bridge-fixture/source" + Path.GetExtension(record.Image);
    string copy = proposalWorkspace.Write(image);
    Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
    File.Copy(paths.Read(record.Image), copy);
    record.Image = image;
}
var result=await new SamJobService(proposalWorkspace, root).Propose(record,obj.BoxPrompt,1);
foreach (string artifact in new[] { "raw_mask", "raw_overlay" })
    if (!File.Exists(proposalWorkspace.Read(result.AdditionalMetadata![artifact].GetString()!)))
        throw new Exception("MobileSAM artifact missing from annotation workspace: " + artifact);
if(result.ClassId!=1||!result.IsProposal||result.ReviewStatus!="pending_review"||!Polygon.Valid(result.PolygonPoints))
    throw new Exception("Local C# → Python → MobileSAM bridge contract failed");
Console.WriteLine($"BRIDGE TEST: 1 passed; real source {record.SourceImageId}; {result.PolygonPoints.Count} vertices; pending_review; no publication/approval.");
