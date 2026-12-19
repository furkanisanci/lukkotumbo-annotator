using System.Security.Cryptography;
using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;

public sealed record ProposalOptions(DetectionModel? Model, bool Boxes, bool Yolo, double[] Thresholds);
public sealed record ProposalProgress(int Done, int Total, int Proposals, int Skipped, int Protected, int Failed, double GpuPeakMib, string Message);

/// <summary>Turns images into stored proposals. It reads annotation records and never changes them.</summary>
public sealed class ProposalRunner(PathPolicy paths, ProposalStore store, IModelBackend backend)
{
    public const int MaxConsecutiveFailures = 5;

    public async Task<ProposalProgress> Run(IReadOnlyList<ImageRecord> sources, Func<ImageRecord, ImageRecord> latest, ProposalOptions options,
        Action<ProposalProgress> report, Action<ImageRecord, ProposalRun> saved, CancellationToken cancel)
    {
        var state = new ProposalProgress(0, sources.Count, 0, 0, 0, 0, 0, "Modeller yükleniyor...");
        report(state);
        var protectedImages = ProtectedImages.Load(paths);
        if (protectedImages.Error != "") throw new InvalidDataException(protectedImages.Error);
        var model = options.Yolo ? options.Model ?? throw new InvalidOperationException("YOLO için bir model seçin") : null;
        var versions = await backend.Load(model, cancel);
        int consecutive = 0;
        foreach (var source in sources)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                var record = latest(source);
                var run = await Process(source, record, model, options, versions, protectedImages, cancel);
                consecutive = run.Outcome == "protected" ? consecutive : 0;
                if (run.Result is {} result)
                {
                    await Task.Run(() => store.Save(source, result), CancellationToken.None);
                    saved(source, result);
                }
                state = state with
                {
                    Proposals = state.Proposals + (run.Result?.Proposals.Count ?? 0), GpuPeakMib = Math.Max(state.GpuPeakMib, run.Gpu),
                    Skipped = state.Skipped + (run.Outcome == "skipped" ? 1 : 0), Protected = state.Protected + (run.Outcome == "protected" ? 1 : 0)
                };
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) when (ex is not ModelWorkerException { Fatal: true })
            {
                // One bad image, a crash, a timeout or a GPU memory error must not end the whole run; it is retried next time.
                state = state with { Failed = state.Failed + 1, Message = source.SourceImageId.Split(".rf.")[0] + ": " + ex.Message };
                if (++consecutive >= MaxConsecutiveFailures)
                    throw new InvalidOperationException($"Art arda {consecutive} görüntü başarısız oldu, iş durduruldu. Son hata: {ex.Message}", ex);
                try { await backend.Load(model, cancel); }
                catch (ModelWorkerException reload) when (!reload.Fatal) { state = state with { Message = reload.Message }; }
            }
            state = state with { Done = state.Done + 1 };
            report(state);
        }
        return state;
    }

    async Task<(ProposalRun? Result, string Outcome, double Gpu)> Process(ImageRecord source, ImageRecord record, DetectionModel? model,
        ProposalOptions options, ModelVersions versions, ProtectedImages protectedImages, CancellationToken cancel)
    {
        byte[] bytes = await Task.Run(() => File.ReadAllBytes(paths.Read(source.Image)), cancel);
        string sha = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), declared = SessionStateStore.SourceHash(source);
        if (protectedImages.Blocks(sha) || declared != "" && protectedImages.Blocks(declared)) return (null, "protected", 0);
        if (declared != "" && !declared.Equals(sha, StringComparison.OrdinalIgnoreCase)) throw new IOException("Görüntü SHA256 değeri kayıttakiyle uyuşmuyor");

        var done = (await Task.Run(() => store.Load(source), cancel)).Where(r => r.ImageSha256 == sha).SelectMany(r => r.Done).ToHashSet(StringComparer.Ordinal);
        var boxes = new List<BoxPrompt>();
        var keys = new List<string>();
        if (options.Boxes)
            foreach (var instance in record.Instances.Where(ProposalReview.IsOpenBox))
            {
                string key = ProposalStore.BoxKey(sha, instance.ClassId, instance.BoxPrompt, versions.SamSha256, versions.ConverterVersion);
                if (done.Contains(key) || keys.Contains(key)) continue;
                keys.Add(key);
                boxes.Add(new(instance.InstanceId, instance.ClassId, instance.BoxPrompt));
            }
        bool yolo = false;
        if (model != null)
        {
            string key = ProposalStore.YoloKey(sha, model, options.Thresholds, versions.SamSha256, versions.ConverterVersion);
            yolo = !done.Contains(key);
            if (yolo) keys.Add(key);
        }
        if (keys.Count == 0) return (null, "skipped", 0);

        var existing = record.Instances.SelectMany(i => ProposalReview.ObjectBoxes(record, i).Select(box => (i, box)))
            .Select(x => new BoxPrompt(x.i.InstanceId, x.i.ClassId, x.box)).ToList();
        var reply = await backend.Predict(new(bytes, Path.GetExtension(source.Image).ToLowerInvariant(), record.Width, record.Height, boxes, yolo, options.Thresholds, existing), cancel);
        return (Parse(reply, sha, model, options.Thresholds, versions, keys, boxes), "done", reply.TryGetProperty("gpu_peak_mib", out var gpu) ? gpu.GetDouble() : 0);
    }

    static ProposalRun Parse(JsonElement reply, string sha, DetectionModel? model, double[] thresholds, ModelVersions versions, List<string> keys, List<BoxPrompt> boxes)
    {
        var run = new ProposalRun { ImageSha256 = sha, Kind = "batch", Done = keys };
        foreach (var item in reply.GetProperty("proposals").EnumerateArray())
        {
            bool yolo = item.GetProperty("source").GetString() == "yolo";
            int cid = item.GetProperty("class_id").GetInt32();
            static List<NPoint> Points(JsonElement item, string name)
            {
                var points = JsonSerializer.Deserialize<List<NPoint>>(item.GetProperty(name).GetRawText(), JsonData.Options)!;
                return Polygon.Valid(points) ? points : [];
            }
            var proposal = new ModelProposal
            {
                ImageSha256 = sha, Source = yolo ? ModelProposal.Yolo : ModelProposal.ExistingBox, ClassId = cid,
                TargetInstanceId = item.GetProperty("target").GetString()!,
                Box = item.GetProperty("box").EnumerateArray().Select(v => v.GetDouble()).ToArray(),
                YoloPolygon = Points(item, "yolo_polygon"), SamPolygon = Points(item, "sam_polygon"),
                SamScore = item.GetProperty("sam_score").ValueKind == JsonValueKind.Number ? item.GetProperty("sam_score").GetDouble() : null,
                SamModelSha256 = versions.SamSha256, ConverterVersion = versions.ConverterVersion,
                GeometryMetrics = item.GetProperty("geometry_metrics").ValueKind == JsonValueKind.Object ? item.GetProperty("geometry_metrics").Clone() : null
            };
            if (cid is not (0 or 1)) throw new ModelWorkerException("protocol", "Geçersiz sınıf");
            if (yolo)
            {
                proposal.YoloScore = item.GetProperty("yolo_score").GetDouble();
                proposal.Threshold = thresholds[cid];
                if (!(proposal.YoloScore > proposal.Threshold)) continue;
                proposal.YoloModel = model!.File;
                proposal.YoloModelSha256 = versions.YoloSha256;
            }
            else if (!boxes.Any(b => b.Target == proposal.TargetInstanceId && b.ClassId == cid)) throw new ModelWorkerException("protocol", "Bilinmeyen kutu");
            if (!proposal.HasSam && !proposal.HasYolo) continue;
            proposal.ProposalId = ModelProposal.Identity(proposal);
            run.Proposals.Add(proposal);
        }
        return run;
    }
}
