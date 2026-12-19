using System.Diagnostics;
using Annotator.Services;
using LukkoTumbo.Core;

// Real Python worker, real weights, GPU. Writes only to a temporary workspace and to .runtime/annotator-jobs.
public static class WorkerChecks
{
    public static async Task<int> Run(string root, string[] images, bool parentOnly = false)
    {
        int count = 0;
        void Check(bool ok, string name) { if (!ok) throw new Exception("FAIL " + name); count++; Console.WriteLine("PASS WORKER " + name); }
        async Task<string> Code(Func<Task> action) { try { await action(); return ""; } catch (ModelWorkerException ex) { return ex.Code; } catch (OperationCanceledException) { return "cancelled"; } }
        var backend = new PathPolicy(root);
        var models = ModelCatalog.List(backend);
        var model = ModelCatalog.Default(models) ?? throw new Exception("No demo model");
        byte[] bytes = File.ReadAllBytes(images[0]);
        PredictRequest Request(byte[]? data = null) => new(data ?? bytes, Path.GetExtension(images[0]).ToLowerInvariant(), 0, 0, [new("box", 0, [100,100,200,200])], true, [.15,.25], []);

        if (parentOnly)
        {
            // The caller kills this process to prove that Python does not survive it.
            var orphan = new ModelWorker(backend);
            await orphan.Load(null, CancellationToken.None);
            Console.WriteLine("WORKER PID " + orphan.ProcessId);
            await Task.Delay(Timeout.Infinite);
        }

        using var worker = new ModelWorker(backend);
        Check(await Code(() => worker.Load(model with { Sha256 = new('0', 64) }, CancellationToken.None)) == "model_sha256_mismatch" && worker.ProcessId == null, "wrong SHA256 is refused before Python starts");
        var versions = await worker.Load(model, CancellationToken.None);
        Check(versions.YoloSha256 == model.Sha256 && versions.ConverterVersion == "raster-v3.0" && versions.SamSha256.Length == 64, "demo model and SAM load with known versions");
        await worker.Predict(Request(), CancellationToken.None);
        int first = worker.ProcessId!.Value;
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 3; i++) await worker.Predict(Request(), CancellationToken.None);
        Check(worker.ProcessId == first && watch.Elapsed < TimeSpan.FromSeconds(15), $"models stay in memory ({watch.ElapsedMilliseconds / 3} ms per image)");
        Check(await Code(() => worker.Predict(Request([1,2,3]), CancellationToken.None)) == "unreadable_image" && worker.ProcessId == first, "unreadable image does not end the worker");
        foreach (var other in models.Where(m => m.Error == "" && m != model))
            Check((await worker.Load(other, CancellationToken.None)).YoloSha256 == other.Sha256 && worker.ProcessId == first, "switch to " + other.File);

        await worker.Load(model, CancellationToken.None);
        Process.GetProcessById(first).Kill(entireProcessTree: true);
        await worker.Predict(Request(), CancellationToken.None);
        Check(worker.ProcessId is {} second && second != first, "a worker that died while idle is restarted with the same model");
        var inFlight = Code(() => worker.Predict(Request(), CancellationToken.None));
        await Task.Delay(60);
        Process.GetProcessById(worker.ProcessId!.Value).Kill(entireProcessTree: true);
        Check(await inFlight == "crashed", "a crash during an image is reported");
        await worker.Load(model, CancellationToken.None);
        await worker.Predict(Request(), CancellationToken.None);
        Check(worker.ProcessId != null, "worker restarts after a crash");

        int alive = worker.ProcessId!.Value;
        using (var cancelled = new CancellationTokenSource())
        {
            cancelled.Cancel();
            Check(await Code(() => worker.Predict(Request(), cancelled.Token)) == "cancelled" && worker.ProcessId == alive, "cancel before start keeps the loaded models");
        }
        using (var cancelled = new CancellationTokenSource(20))
            Check(await Code(() => worker.Predict(Request(), cancelled.Token)) == "cancelled" && worker.ProcessId == alive, "cancel during an image waits for it and keeps the models");
        await worker.Predict(Request(), CancellationToken.None);

        using (var slow = new ModelWorker(backend) { LoadTimeout = TimeSpan.FromMilliseconds(50) })
            Check(await Code(() => slow.Load(null, CancellationToken.None)) == "timeout" && slow.ProcessId == null, "timeout ends the stuck worker");
        worker.Dispose();
        for (int i = 0; i < 100 && Process.GetProcesses().Any(p => p.Id == alive); i++) await Task.Delay(50);
        Check(Process.GetProcesses().All(p => p.Id != alive), "closing the annotator ends the worker");

        // A whole run with one unreadable image in the middle, then a restart that skips finished work.
        string folder = Path.Combine(Path.GetTempPath(), "lukkotumbo-worker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(folder, "datasets", "imports", "x"));
        var paths = new PathPolicy(folder);
        var records = new List<ImageRecord>();
        for (int i = 0; i < 3; i++)
        {
            string name = $"datasets/imports/x/{i}{Path.GetExtension(images[0])}";
            if (i == 1) File.WriteAllBytes(paths.Write(name), [0,1,2]); else File.Copy(images[Math.Min(i, images.Length - 1)], paths.Write(name));
            records.Add(new() { DatasetSource = "worker-check", SourceImageId = i.ToString(), Image = name, SourceAnnotation = name });
        }
        var store = new ProposalStore(paths);
        using var batch = new ModelWorker(backend);
        var options = new ProposalOptions(model, true, true, [.15,.25]);
        var one = await new ProposalRunner(paths, store, batch).Run(records, r => r, options, _ => { }, (_, _) => { }, CancellationToken.None);
        Check(one is { Done: 3, Failed: 1, Skipped: 0 }, "a bad image does not stop the run");
        var two = await new ProposalRunner(paths, new ProposalStore(paths), batch).Run(records, r => r, options, _ => { }, (_, _) => { }, CancellationToken.None);
        Check(two is { Failed: 1, Skipped: 2, Proposals: 0 }, "restart repeats only the failed image");
        return count;
    }
}
