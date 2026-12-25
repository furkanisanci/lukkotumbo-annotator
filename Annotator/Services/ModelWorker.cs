using System.Diagnostics;
using System.Text;
using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;

public sealed class ModelWorkerException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
    /// <summary>The same request can never succeed, so a whole batch has to stop.</summary>
    public bool Fatal => Code is "model_sha256_mismatch" or "model_rejected" or "missing_model" or "unavailable";
}

public sealed record ModelVersions(string YoloSha256, string SamSha256, string ConverterVersion);
public sealed record BoxPrompt(string Target, int ClassId, double[] Box);
public sealed record PredictRequest(byte[] Image, string Extension, int Width, int Height, IReadOnlyList<BoxPrompt> Boxes,
    bool RunYolo, double[] Thresholds, IReadOnlyList<BoxPrompt> Existing);

public interface IModelBackend : IDisposable
{
    Task<ModelVersions> Load(DetectionModel? model, CancellationToken cancel);
    Task<JsonElement> Predict(PredictRequest request, CancellationToken cancel);
}

/// <summary>One persistent Python process. It is restarted only after a crash, a timeout or a hard cancel.</summary>
public sealed class ModelWorker(PathPolicy backend) : IModelBackend
{
    public const string Script = "scripts/annotator_model_worker.py";
    readonly string folder = ".runtime/annotator-jobs/" + Guid.NewGuid().ToString("N");
    readonly SemaphoreSlim gate = new(1, 1);
    readonly Queue<string> errors = new();
    Process? process;
    DetectionModel? loaded;
    ModelVersions? versions;
    int sequence;
    bool disposed;
    public TimeSpan LoadTimeout { get; init; } = TimeSpan.FromMinutes(3);
    public TimeSpan PredictTimeout { get; init; } = TimeSpan.FromMinutes(2);
    public TimeSpan CancelGrace { get; init; } = TimeSpan.FromSeconds(10);
    public int? ProcessId => process is { HasExited: false } p ? p.Id : null;

    public static bool Available(PathPolicy backend) => File.Exists(backend.Read(".venv/Scripts/python.exe")) &&
        File.Exists(backend.Read(Script)) && File.Exists(backend.Read("models/mobile_sam.pt"));

    async Task Start()
    {
        if (!Available(backend)) throw new ModelWorkerException("unavailable", "Model worker not found: " + Script);
        var start = new ProcessStartInfo(backend.Read(".venv/Scripts/python.exe"))
        {
            WorkingDirectory = backend.Root, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
        };
        start.ArgumentList.Add("-B");
        start.ArgumentList.Add(Script);
        start.Environment["PYTHONIOENCODING"] = "utf-8";
        var started = Process.Start(start) ?? throw new ModelWorkerException("unavailable", "Python could not be started");
        lock (errors) errors.Clear();
        started.ErrorDataReceived += (_, e) =>
        {
            if (string.IsNullOrWhiteSpace(e.Data)) return;
            lock (errors) { errors.Enqueue(e.Data); while (errors.Count > 20) errors.Dequeue(); }
        };
        started.BeginErrorReadLine();
        process = started;
        loaded = null;
        versions = null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try { _ = await Read(started, 0, timeout.Token); }
        catch { Kill(); throw; }
    }

    string LastError() { lock (errors) return errors.LastOrDefault() ?? ""; }

    async Task<JsonElement> Read(Process worker, int id, CancellationToken cancel)
    {
        string? line = await worker.StandardOutput.ReadLineAsync(cancel);
        if (line == null) throw new ModelWorkerException("crashed", "The model worker closed unexpectedly. " + LastError());
        JsonElement reply;
        try { using var doc = JsonDocument.Parse(line); reply = doc.RootElement.Clone(); }
        catch (JsonException) { throw new ModelWorkerException("protocol", "The model worker sent an invalid reply"); }
        if (!reply.TryGetProperty("id", out var number) || number.ValueKind != JsonValueKind.Number || number.GetInt32() != id)
            throw new ModelWorkerException("protocol", "The model worker reply does not match the request");
        return reply;
    }

    // Must be called while holding the gate.
    async Task<JsonElement> Send(Dictionary<string, object?> message, TimeSpan limit, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        var worker = process!;
        message["id"] = ++sequence;
        // A cancelled image may finish within the grace time; then the loaded models stay in memory.
        using var deadline = new CancellationTokenSource(limit);
        using var grace = cancel.Register(() => { try { deadline.CancelAfter(CancelGrace); } catch (ObjectDisposedException) { } });
        JsonElement reply;
        try
        {
            await worker.StandardInput.WriteLineAsync(JsonSerializer.Serialize(message).AsMemory(), deadline.Token);
            await worker.StandardInput.FlushAsync(deadline.Token);
            reply = await Read(worker, sequence, deadline.Token);
        }
        catch (OperationCanceledException)
        {
            Kill();
            cancel.ThrowIfCancellationRequested();
            throw new ModelWorkerException("timeout", $"The model worker did not reply within {limit.TotalSeconds:0} seconds and was closed");
        }
        catch (Exception ex) when (ex is IOException or ModelWorkerException)
        {
            Kill();
            if (ex is ModelWorkerException) throw;
            throw new ModelWorkerException("crashed", "The model worker closed unexpectedly. " + LastError());
        }
        cancel.ThrowIfCancellationRequested();
        if (!reply.GetProperty("ok").GetBoolean())
            throw new ModelWorkerException(reply.GetProperty("code").GetString()!, reply.GetProperty("message").GetString()!);
        return reply;
    }

    async Task<ModelVersions> EnsureLoaded(DetectionModel? model, CancellationToken cancel)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (process is not { HasExited: false }) { Kill(); await Start(); }
        if (versions != null && Equals(loaded?.Weights, model?.Weights) && loaded?.Sha256 == model?.Sha256) return versions;
        versions = null;
        var reply = await Send(new()
        {
            ["cmd"] = "load", ["device"] = "0",
            ["model"] = model == null ? null : new Dictionary<string, object> { ["weights"] = model.Weights, ["sha256"] = model.Sha256, ["imgsz"] = model.Imgsz }
        }, LoadTimeout, cancel);
        loaded = model;
        return versions = new(reply.GetProperty("yolo_sha256").GetString()!, reply.GetProperty("sam_sha256").GetString()!,
            reply.GetProperty("converter_version").GetString()!);
    }

    public async Task<ModelVersions> Load(DetectionModel? model, CancellationToken cancel)
    {
        await gate.WaitAsync(cancel);
        try
        {
            if (model != null)
                try { await Task.Run(() => ModelCatalog.Verify(backend, model), cancel); }
                catch (InvalidDataException ex) { throw new ModelWorkerException("model_sha256_mismatch", ex.Message); }
            return await EnsureLoaded(model, cancel);
        }
        finally { gate.Release(); }
    }

    public async Task<JsonElement> Predict(PredictRequest request, CancellationToken cancel)
    {
        if (request.Extension is not (".jpg" or ".jpeg" or ".png")) throw new ModelWorkerException("unsupported_image", "Unsupported image type: " + request.Extension);
        await gate.WaitAsync(cancel);
        // The source image is only read. Python sees a private copy in this session's job folder; the next image overwrites it.
        string image = folder + "/input" + request.Extension;
        try
        {
            await EnsureLoaded(loaded, cancel);
            Directory.CreateDirectory(backend.Write(folder));
            await using (var copy = new FileStream(backend.Write(image), FileMode.Create, FileAccess.Write, FileShare.Read))
                await copy.WriteAsync(request.Image, cancel);
            static object Box(BoxPrompt b) => new { target = b.Target, class_id = b.ClassId, box = b.Box };
            return await Send(new()
            {
                ["cmd"] = "predict", ["image"] = image, ["width"] = request.Width, ["height"] = request.Height, ["run_yolo"] = request.RunYolo,
                ["boxes"] = request.Boxes.Select(Box).ToArray(), ["existing"] = request.Existing.Select(Box).ToArray(),
                ["thresholds"] = new Dictionary<string, double> { ["0"] = request.Thresholds[0], ["1"] = request.Thresholds[1] }
            }, PredictTimeout, cancel);
        }
        finally { gate.Release(); }
    }

    void Kill()
    {
        var old = process;
        process = null;
        loaded = null;
        versions = null;
        if (old == null) return;
        try { if (!old.HasExited) old.Kill(entireProcessTree: true); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        // The venv launcher starts the real interpreter as a child; closing stdin ends it even when only the launcher died.
        try { old.StandardInput.Close(); } catch (Exception ex) when (ex is IOException or InvalidOperationException) { }
        old.Dispose();
    }

    // Closing stdin also ends Python when this process disappears without Dispose.
    public void Dispose() { disposed = true; Kill(); }
}
