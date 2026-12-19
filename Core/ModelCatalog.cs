using System.Security.Cryptography;
using System.Text.Json;

namespace LukkoTumbo.Core;

/// <summary>A models/*.pt file described only by the JSON next to it. Error is non-empty when it must not be loaded.</summary>
public sealed record DetectionModel(string File, string Sha256, int Imgsz, double[]? DemoThresholds, bool Demo, string Error)
{
    public string Weights => "models/" + File;
    public override string ToString() => File + (Error != "" ? " (kullanılamaz)" : Demo ? " (demo)" : "");
}

public static class ModelCatalog
{
    public static readonly string[] ClassNames = ["pothole", "speed_bump"];
    static readonly string[] DemoKeys = ["cukur", "kasis"];

    public static List<DetectionModel> List(PathPolicy backend)
    {
        string folder = backend.Read("models");
        if (!Directory.Exists(folder)) return [];
        return Directory.EnumerateFiles(folder, "*.pt").Where(f => File.Exists(Path.ChangeExtension(f, ".json")))
            .Order(StringComparer.Ordinal).Select(f => Read(backend, Path.GetFileName(f))).ToList();
    }

    public static DetectionModel Read(PathPolicy backend, string file)
    {
        DetectionModel Fail(string reason) => new(file, "", 0, null, false, reason);
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(backend.Read("models/" + Path.ChangeExtension(file, ".json"))));
            var data = doc.RootElement;
            if (data.ValueKind != JsonValueKind.Object) return Fail("Model JSON'u bir nesne değil");
            var missing = new[] { "dosya", "sha256", "sinif_sirasi", "imgsz" }.Where(name => !data.TryGetProperty(name, out _)).ToList();
            if (missing.Count > 0) return Fail("Model JSON'unda eksik alan: " + string.Join(", ", missing));
            if (data.GetProperty("dosya").ValueKind != JsonValueKind.String || data.GetProperty("dosya").GetString() != file)
                return Fail("\"dosya\" alanı model dosyasının adıyla aynı değil");
            string sha = data.GetProperty("sha256").ValueKind == JsonValueKind.String ? data.GetProperty("sha256").GetString()!.ToLowerInvariant() : "";
            if (sha.Length != 64 || !sha.All(Uri.IsHexDigit)) return Fail("\"sha256\" alanı geçersiz");
            if (data.GetProperty("imgsz").ValueKind != JsonValueKind.Number || !data.GetProperty("imgsz").TryGetInt32(out int size) || size is < 32 or > 4096)
                return Fail("\"imgsz\" alanı geçersiz");
            var order = data.GetProperty("sinif_sirasi");
            if (order.ValueKind != JsonValueKind.Object || order.EnumerateObject().Count() != ClassNames.Length ||
                !ClassNames.Select((name, id) => order.TryGetProperty(id.ToString(), out var value) && value.ValueKind == JsonValueKind.String && value.GetString() == name).All(x => x))
                return Fail("Sınıf sırası 0 pothole, 1 speed_bump olmalı");
            bool demo = data.TryGetProperty("demo_modeli", out var flag) && flag.ValueKind == JsonValueKind.True;
            return new(file, sha, size, data.TryGetProperty("secilen_demo_esigi", out var limits) ? Demo(limits) : null, demo, "");
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        { return Fail("Model JSON'u okunamadı: " + ex.Message); }
    }

    // One number for both classes, or {"cukur": x, "kasis": y}.
    static double[]? Demo(JsonElement value)
    {
        static bool Valid(JsonElement v, out double number) { number = 0; return v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out number) && number is > 0 and < 1; }
        if (Valid(value, out double both)) return [both, both];
        if (value.ValueKind != JsonValueKind.Object) return null;
        var found = new double[DemoKeys.Length];
        for (int i = 0; i < found.Length; i++)
            if (!value.TryGetProperty(DemoKeys[i], out var v) || !Valid(v, out found[i])) return null;
        return found;
    }

    /// <summary>The single usable demo model, otherwise null so that the user chooses.</summary>
    public static DetectionModel? Default(IEnumerable<DetectionModel> models)
    {
        var demo = models.Where(m => m.Demo && m.Error == "").Take(2).ToList();
        return demo.Count == 1 ? demo[0] : null;
    }

    public static void Verify(PathPolicy backend, DetectionModel model)
    {
        if (model.Error != "") throw new InvalidDataException(model.Error);
        using var stream = File.OpenRead(backend.Read(model.Weights));
        string actual = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
        if (actual != model.Sha256) throw new InvalidDataException($"Model reddedildi: {model.File} SHA256 değeri JSON ile uyuşmuyor");
    }
}

/// <summary>configs/protected_images.json: SHA256 values of images on which no model may run.</summary>
public sealed class ProtectedImages
{
    public const string File = "configs/protected_images.json";
    readonly HashSet<string> hashes = new(StringComparer.OrdinalIgnoreCase);
    public bool Exists { get; private init; }
    public string Error { get; private set; } = "";
    public int Count => hashes.Count;

    // A list that exists but cannot be understood blocks every run instead of silently protecting nothing.
    public bool Blocks(string sha256) => Error != "" || hashes.Contains(sha256);

    public static ProtectedImages Load(PathPolicy paths)
    {
        string file = paths.Read(File);
        if (!System.IO.File.Exists(file)) return new();
        var result = new ProtectedImages { Exists = true };
        try
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(file));
            var list = doc.RootElement;
            if (list.ValueKind == JsonValueKind.Object)
            {
                var arrays = list.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.Array).ToList();
                if (arrays.Count != 1) throw new FormatException("tek bir SHA256 listesi bekleniyor");
                list = arrays[0].Value;
            }
            if (list.ValueKind != JsonValueKind.Array) throw new FormatException("liste bekleniyor");
            foreach (var item in list.EnumerateArray())
            {
                var value = item.ValueKind == JsonValueKind.Object && item.TryGetProperty("sha256", out var inner) ? inner : item;
                string sha = value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
                if (sha.Length != 64 || !sha.All(Uri.IsHexDigit)) throw new FormatException("geçersiz SHA256: " + item);
                result.hashes.Add(sha);
            }
        }
        catch (Exception ex) when (ex is JsonException or FormatException or IOException)
        { result.Error = "Korunan görüntü listesi okunamadı, modeller çalıştırılmaz: " + ex.Message; }
        return result;
    }

    public string Notice => Error != "" ? Error : Exists ? $"Test seti koruması: {Count} görüntü listede, bunlarda model çalışmaz."
        : "Test seti koruması YOK: configs/protected_images.json bulunamadı.";
}
