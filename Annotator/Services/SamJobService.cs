using System.Diagnostics;
using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;
public sealed class SamJobService(PathPolicy paths)
{
    public async Task<SegmentationInstance> Propose(ImageRecord record,double[] box,int classId)
    {
        if(classId is not (0 or 1)||box.Length!=4)throw new FormatException("Invalid SAM class/bbox");
        var id=Guid.NewGuid().ToString("N");var folder=".runtime/annotator-jobs/"+id;
        var request=paths.Write(folder+"/request.json");var result=paths.Write(folder+"/result.json");
        Directory.CreateDirectory(Path.GetDirectoryName(request)!);
        using(var f=new FileStream(request,FileMode.CreateNew))JsonSerializer.Serialize(f,new{job_id=id,image=record.Image,source_image_id=record.SourceImageId,class_id=classId,box,device="0"},JsonData.Options);
        var start=new ProcessStartInfo(paths.Read(".venv/Scripts/python.exe")){WorkingDirectory=paths.Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var a in new[]{"-B","scripts/annotator_sam_job.py","--request",Path.GetRelativePath(paths.Root,request),"--output",Path.GetRelativePath(paths.Root,result)})start.ArgumentList.Add(a);
        start.Environment["PYTHONIOENCODING"]="utf-8";
        using var process=Process.Start(start)??throw new IOException("Cannot start local Python");
        var stdout=process.StandardOutput.ReadToEndAsync();var stderr=process.StandardError.ReadToEndAsync();
        using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try{await process.WaitForExitAsync(timeout.Token);}catch{if(!process.HasExited)process.Kill();throw;}
        if(process.ExitCode!=0)throw new InvalidOperationException("Local MobileSAM job failed: "+(await stderr).Split('\n').LastOrDefault(x=>!string.IsNullOrWhiteSpace(x)));
        using var doc=JsonDocument.Parse(await File.ReadAllTextAsync(paths.Read(Path.GetRelativePath(paths.Root,result))));
        var data=doc.RootElement;
        if(data.GetProperty("job_id").GetString()!=id||data.GetProperty("image").GetString()!=record.Image||data.GetProperty("class_id").GetInt32()!=classId||data.GetProperty("review_status").GetString()!="pending_review")throw new IOException("SAM response identity/status mismatch");
        var points=JsonSerializer.Deserialize<List<NPoint>>(data.GetProperty("polygon_points").GetRawText(),JsonData.Options)!;
        bool correction=data.GetProperty("requires_correction").GetBoolean();
        if(!Polygon.Valid(points)&&!(points.Count==0&&correction))throw new FormatException("Invalid SAM polygon proposal");
        return new(){InstanceId="sam-"+id,ClassId=classId,BoxPrompt=box,PolygonPoints=points,IsProposal=true,ReviewStatus="pending_review",RequiresCorrection=correction,
            AdditionalMetadata=new(){["raw_mask"]=data.GetProperty("raw_mask").Clone(),["raw_overlay"]=data.GetProperty("raw_overlay").Clone(),["geometry_metrics"]=data.GetProperty("geometry_metrics").Clone()}};
    }
}
