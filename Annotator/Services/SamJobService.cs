using System.Diagnostics;
using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;

public sealed class SamJobService(PathPolicy paths, string? backendRoot = null)
{
    public async Task<SegmentationInstance> Propose(ImageRecord record, double[] box, int classId)
    {
        if (classId is not (0 or 1) || box.Length != 4) throw new FormatException("Invalid SAM class/bbox");
        var backend = backendRoot == null ? paths : new PathPolicy(backendRoot);
        bool separate = !string.Equals(backend.Root, paths.Root, StringComparison.OrdinalIgnoreCase);
        string id = Guid.NewGuid().ToString("N");
        string folder = ".runtime/annotator-jobs/" + id;
        string request = backend.Write(folder + "/request.json");
        string result = backend.Write(folder + "/result.json");
        Directory.CreateDirectory(Path.GetDirectoryName(request)!);
        string image = record.Image.Replace('\\', '/');
        if (separate)
        {
            string extension = Path.GetExtension(image).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png")) throw new IOException("Unsupported SAM image type");
            string original = paths.Read(image);
            image = folder + "/input" + extension;
            File.Copy(original, backend.Write(image));
        }
        using (var stream = new FileStream(request, FileMode.CreateNew))
            JsonSerializer.Serialize(stream, new { job_id = id, image, source_image_id = record.SourceImageId, class_id = classId, box, device = "0" }, JsonData.Options);

        var start = new ProcessStartInfo(backend.Read(".venv/Scripts/python.exe"))
        {
            WorkingDirectory = backend.Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in new[] { "-B", "scripts/annotator_sam_job.py", "--request", folder + "/request.json", "--output", folder + "/result.json" })
            start.ArgumentList.Add(argument);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        using var process = Process.Start(start) ?? throw new IOException("Cannot start local Python");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch { if (!process.HasExited) process.Kill(entireProcessTree: true); throw; }
        await stdout;
        if (process.ExitCode != 0)
            throw new InvalidOperationException("Local MobileSAM job failed: " + (await stderr).Split('\n').LastOrDefault(x => !string.IsNullOrWhiteSpace(x)));

        using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(backend.Read(folder + "/result.json")));
        var data = doc.RootElement;
        if (data.GetProperty("job_id").GetString() != id || data.GetProperty("image").GetString() != image
            || data.GetProperty("source_image_id").GetString() != record.SourceImageId
            || data.GetProperty("class_id").GetInt32() != classId || data.GetProperty("review_status").GetString() != "pending_review")
            throw new IOException("SAM response identity/status mismatch");
        var points = JsonSerializer.Deserialize<List<NPoint>>(data.GetProperty("polygon_points").GetRawText(), JsonData.Options)!;
        bool correction = data.GetProperty("requires_correction").GetBoolean();
        if (!Polygon.Valid(points) && !(points.Count == 0 && correction)) throw new FormatException("Invalid SAM polygon proposal");

        JsonElement StoreArtifact(string property, string file)
        {
            string relative = folder + "/" + file;
            if (data.GetProperty(property).GetString() != relative) throw new IOException("SAM response artifact path mismatch");
            if (separate)
            {
                string destination = paths.Write(relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(backend.Read(relative), destination);
            }
            return JsonSerializer.SerializeToElement(relative);
        }

        return new()
        {
            InstanceId = "sam-" + id, ClassId = classId, BoxPrompt = box, PolygonPoints = points,
            IsProposal = true, ReviewStatus = "pending_review", RequiresCorrection = correction,
            AdditionalMetadata = new()
            {
                ["raw_mask"] = StoreArtifact("raw_mask", "raw-mask.png"),
                ["raw_overlay"] = StoreArtifact("raw_overlay", "raw-overlay.png"),
                ["geometry_metrics"] = data.GetProperty("geometry_metrics").Clone()
            }
        };
    }
}
