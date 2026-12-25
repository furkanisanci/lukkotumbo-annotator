using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LukkoTumbo.Core;

public sealed class ModelProposal
{
    public const string ExistingBox = "existing_box+sam", Yolo = "yolo+sam", ManualBox = "manual_box+sam", ManualObject = "manual_object+sam";
    public string ProposalId { get; set; } = "";
    public string ImageSha256 { get; set; } = "";
    public string Source { get; set; } = "";
    public string TargetInstanceId { get; set; } = "";
    public int ClassId { get; set; }
    public double[] Box { get; set; } = [];
    public List<NPoint> YoloPolygon { get; set; } = [];
    public List<NPoint> SamPolygon { get; set; } = [];
    public double? YoloScore { get; set; }
    public double? SamScore { get; set; }
    public double? Threshold { get; set; }
    public string YoloModel { get; set; } = "";
    public string YoloModelSha256 { get; set; } = "";
    public string SamModelSha256 { get; set; } = "";
    public string ConverterVersion { get; set; } = "";
    public string CreatedAt { get; set; } = "";
    public JsonElement? GeometryMetrics { get; set; }
    public string RawMask { get; set; } = "";
    public string RawOverlay { get; set; } = "";

    [System.Text.Json.Serialization.JsonIgnore] public bool HasSam => Polygon.Valid(SamPolygon);
    [System.Text.Json.Serialization.JsonIgnore] public bool HasYolo => Polygon.Valid(YoloPolygon);
    public List<NPoint> Points(bool yolo) => yolo && HasYolo || !HasSam ? YoloPolygon : SamPolygon;

    /// <summary>The same model output always has the same identity, so a decision survives a rerun with other thresholds.</summary>
    public static string Identity(ModelProposal p) => ProposalStore.Hash(string.Join('|', p.ImageSha256, p.Source, p.YoloModelSha256,
        p.SamModelSha256, p.ConverterVersion, p.ClassId, string.Join(',', p.Box.Select(v => v.ToString("F1", CultureInfo.InvariantCulture)))))[..32];
}

/// <summary>One finished piece of work for one image. A file exists only when that work is complete.</summary>
public sealed class ProposalRun
{
    public int SchemaVersion { get; set; } = 1;
    public string SourceIdentity { get; set; } = "";
    public string ImageSha256 { get; set; } = "";
    public string Kind { get; set; } = "";
    public List<string> Done { get; set; } = [];
    public string CreatedAt { get; set; } = "";
    public List<ModelProposal> Proposals { get; set; } = [];
}

/// <summary>Immutable proposal files, separate from annotations. Accept/reject state is never written here.</summary>
public sealed class ProposalStore(PathPolicy paths)
{
    public const string Root = "annotations/model-proposals";
    internal static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    static string Number(double v) => v.ToString("R", CultureInfo.InvariantCulture);

    // Work keys: what has to be equal for a finished job to be skipped after a restart.
    public static string YoloKey(string image, DetectionModel model, double[] thresholds, string sam, string converter) =>
        Hash(string.Join('|', "yolo", image, model.Sha256, model.Imgsz, Number(thresholds[0]), Number(thresholds[1]), sam, converter));
    public static string BoxKey(string image, int classId, double[] box, string sam, string converter) =>
        Hash(string.Join('|', "box", image, classId, string.Join(',', box.Select(Number)), sam, converter));

    public List<ProposalRun> Load(ImageRecord record)
    {
        var runs = new List<ProposalRun>();
        string folder = paths.Read($"{Root}/{RevisionStore.Key(record)}");
        if (!Directory.Exists(folder)) return runs;
        string declared = SessionStateStore.SourceHash(record);
        foreach (string file in Directory.EnumerateFiles(folder, "p*.json").Order(StringComparer.Ordinal))
        {
            try
            {
                var run = JsonSerializer.Deserialize<ProposalRun>(File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root, file))), JsonData.Options);
                if (run is not { SchemaVersion: 1 } || run.SourceIdentity != record.Identity ||
                    declared != "" && !declared.Equals(run.ImageSha256, StringComparison.OrdinalIgnoreCase) ||
                    run.Proposals.Any(p => !Usable(p) || p.ImageSha256 != run.ImageSha256)) continue;
                runs.Add(run);
            }
            catch (JsonException) { }
        }
        return runs;
    }

    static bool Usable(ModelProposal p) => p.ProposalId != "" && p.ClassId is 0 or 1 &&
        p.Box.Length == 4 && p.Box.All(double.IsFinite) && p.Box[2] > p.Box[0] && p.Box[3] > p.Box[1];

    public void Save(ImageRecord record, ProposalRun run)
    {
        if (run.Proposals.Any(p => !Usable(p) || p.ImageSha256 != run.ImageSha256)) throw new FormatException("Invalid model proposal");
        run.SourceIdentity = record.Identity;
        run.CreatedAt = DateTimeOffset.UtcNow.ToString("O");
        foreach (var p in run.Proposals) p.CreatedAt = run.CreatedAt;
        string folder = $"{Root}/{RevisionStore.Key(record)}";
        string file = paths.Write($"{folder}/p{DateTime.UtcNow.Ticks:D19}-{Guid.NewGuid():N}.json");
        string temporary = paths.Write($"{folder}/{Guid.NewGuid():N}.pending");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, run, JsonData.Options);
                stream.Flush(true);
            }
            File.Move(temporary, file, false);
        }
        finally { File.Delete(temporary); }
    }

    public HashSet<string> RecordKeys()
    {
        string folder = paths.Read(Root);
        return Directory.Exists(folder) ? Directory.EnumerateDirectories(folder).Select(d => Path.GetFileName(d)).ToHashSet(StringComparer.Ordinal) : [];
    }
}

/// <summary>Accept, reject and pending rules. All decisions live in the annotation record, so Undo reverts them.</summary>
public static class ProposalReview
{
    public const string Accepted = "model_proposal", Rejected = "rejected_proposals", RemovedBoxes = "human_removed_boxes";

    public static double Iou(double[] a, double[] b)
    {
        double w = Math.Min(a[2], b[2]) - Math.Max(a[0], b[0]), h = Math.Min(a[3], b[3]) - Math.Max(a[1], b[1]);
        if (w <= 0 || h <= 0) return 0;
        double i = w * h;
        return i / ((a[2] - a[0]) * (a[3] - a[1]) + (b[2] - b[0]) * (b[3] - b[1]) - i);
    }

    /// <summary>Both the polygon bounds and the box of an object count when looking for duplicates.</summary>
    public static IEnumerable<double[]> ObjectBoxes(ImageRecord r, SegmentationInstance i)
    {
        if (i.GeometryType == "box" && LabelGeometry.ValidBox(i.LabelBox))
        {
            var finalBox = i.LabelBox;
            yield return [finalBox[0] * r.Width, finalBox[1] * r.Height, finalBox[2] * r.Width, finalBox[3] * r.Height];
            yield break;
        }
        if (i.BoxPrompt.Length == 4) yield return i.BoxPrompt;
        if (i.PolygonPoints.Count < 3) yield break;
        var b = Polygon.Bounds(i.PolygonPoints);
        yield return [b[0] * r.Width, b[1] * r.Height, b[2] * r.Width, b[3] * r.Height];
    }

    public static bool IsOpenBox(SegmentationInstance i) => i.GeometryType != "box" && i.PolygonPoints.Count == 0 && i.BoxPrompt.Length == 4;

    public static double[]? RefinementBox(ImageRecord record, SegmentationInstance instance)
    {
        if (IsOpenBox(instance)) return instance.BoxPrompt;
        if (instance.ClassId != 0 || instance.GeometryType != "box" || !LabelGeometry.ValidBox(instance.LabelBox)) return null;
        var box = instance.LabelBox;
        return [box[0] * record.Width, box[1] * record.Height, box[2] * record.Width, box[3] * record.Height];
    }

    static string? AcceptedId(SegmentationInstance i) =>
        i.AdditionalMetadata?.TryGetValue(Accepted, out var m) == true && m.ValueKind == JsonValueKind.Object &&
        m.TryGetProperty("proposal_id", out var id) ? id.GetString() : null;

    /// <summary>Accepted (also when the object was later deleted by a person) or rejected.</summary>
    public static HashSet<string> Decided(ImageRecord r)
    {
        var ids = r.Instances.Select(AcceptedId).OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (r.AdditionalMetadata?.TryGetValue(Rejected, out var list) == true && list.ValueKind == JsonValueKind.Array)
            ids.UnionWith(list.EnumerateArray().Select(x => x.GetString()).OfType<string>());
        if (r.AdditionalMetadata?.TryGetValue("deleted_polygons", out var deleted) == true && deleted.ValueKind == JsonValueKind.Array)
            foreach (var old in deleted.EnumerateArray())
                if (old.TryGetProperty(Accepted, out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("proposal_id", out var id) && id.GetString() is {} text) ids.Add(text);
        return ids;
    }

    public static int TargetIndex(ImageRecord r, ModelProposal p)
    {
        if (p.Source is ModelProposal.Yolo or ModelProposal.ManualBox) return -1;
        int index = r.Instances.FindIndex(i => i.InstanceId == p.TargetInstanceId && i.ClassId == p.ClassId);
        if (p.Source == ModelProposal.ManualObject) return index;
        bool Same(SegmentationInstance i) => i.ClassId == p.ClassId && RefinementBox(r,i) is {} box && box.Zip(p.Box).All(v => Math.Abs(v.First - v.Second) < .5);
        return index >= 0 && Same(r.Instances[index]) ? index : r.Instances.FindIndex(Same);
    }

    static bool Open(ImageRecord r, ModelProposal p)
    {
        if (p.Source == ModelProposal.ManualBox) return true;
        if (p.Source != ModelProposal.Yolo) return TargetIndex(r, p) >= 0;
        return !r.Instances.Any(i => i.ClassId == p.ClassId && ObjectBoxes(r, i).Any(box => Iou(box, p.Box) >= .5));
    }

    /// <summary>Undecided proposals for the selected model. Box + SAM results do not depend on the YOLO model.</summary>
    public static List<ModelProposal> Pending(ImageRecord r, IEnumerable<ProposalRun> runs, string yoloSha256, double[] thresholds)
    {
        var seen = Decided(r);
        var result = new List<ModelProposal>();
        foreach (var p in runs.SelectMany(run => run.Proposals))
        {
            if (p.Source == ModelProposal.Yolo && (p.YoloModelSha256 != yoloSha256 || !(p.YoloScore > thresholds[p.ClassId]))) continue;
            if (Open(r, p) && seen.Add(p.ProposalId)) result.Add(p);
        }
        return result;
    }

    static JsonElement Provenance(ModelProposal p, bool yoloPolygon, bool box) => JsonSerializer.SerializeToElement(new
    {
        p.ProposalId, p.ImageSha256, p.Source, p.ClassId, p.Box, p.YoloPolygon, p.SamPolygon, p.YoloScore, p.SamScore, p.Threshold, p.YoloModel,
        p.YoloModelSha256, p.SamModelSha256, p.ConverterVersion, p.CreatedAt, AcceptedPolygon = box ? null : yoloPolygon ? "yolo" : "sam", AcceptedGeometry = box ? "box" : "polygon",
        AcceptedAt = DateTimeOffset.UtcNow.ToString("O"), HumanEdited = false
    }, JsonData.Options);

    /// <returns>Index of the object that now carries the polygon.</returns>
    public static int Accept(ImageRecord r, ModelProposal p, bool preferYolo, bool? useBox = null)
    {
        if (!Open(r, p) || Decided(r).Contains(p.ProposalId)) throw new InvalidOperationException("This proposal is no longer pending");
        bool yolo = preferYolo && p.HasYolo || !p.HasSam;
        if (useBox == false && !p.HasYolo && !p.HasSam)
            throw new InvalidOperationException("No polygon available. Choose Box to accept the proposal box.");
        int index = TargetIndex(r, p);
        if (index < 0)
        {
            r.Instances.Add(new() { ClassId = p.ClassId, BoxPrompt = p.Box.ToArray() });
            index = r.Instances.Count - 1;
        }
        var target = r.Instances[index];
        if (useBox == true) LabelGeometry.SetBox(target, LabelGeometry.Normalize(p.Box, r), "accepted_model_box");
        else if (useBox == false) LabelGeometry.SetPolygon(target, p.Points(yolo).ToList(), yolo ? "accepted_yolo_polygon" : "accepted_sam_polygon");
        else target.PolygonPoints = p.Points(yolo).ToList();
        target.ReviewStatus = "pending_review";
        target.IsProposal = target.RequiresCorrection = false;
        var metadata = target.AdditionalMetadata ??= new();
        foreach (string name in new[] { "geometry_metrics", "raw_mask", "raw_overlay" }) metadata.Remove(name);
        metadata[Accepted] = Provenance(p, yolo, useBox == true);
        if (p.GeometryMetrics is {} metrics) metadata["geometry_metrics"] = metrics.Clone();
        if (p.RawMask != "") metadata["raw_mask"] = JsonSerializer.SerializeToElement(p.RawMask);
        if (p.RawOverlay != "") metadata["raw_overlay"] = JsonSerializer.SerializeToElement(p.RawOverlay);
        return index;
    }

    static void Append(ImageRecord r, string name, JsonNode value)
    {
        var metadata = r.AdditionalMetadata ??= new();
        var list = metadata.TryGetValue(name, out var old) && old.ValueKind == JsonValueKind.Array ? JsonNode.Parse(old.GetRawText())!.AsArray() : [];
        list.Add(value);
        metadata[name] = JsonSerializer.SerializeToElement(list);
    }

    /// <summary>Index of the still empty source box of this proposal, otherwise -1.</summary>
    public static int SourceBox(ImageRecord r, ModelProposal p) => TargetIndex(r, p) is >= 0 and var index && IsOpenBox(r.Instances[index]) ? index : -1;

    /// <summary>Rejects only the mask. With removeBox the source box goes too, as its own explicit human decision that
    /// neither uses nor confirms the separate deleted_polygons record.</summary>
    public static void Reject(ImageRecord r, ModelProposal p, bool removeBox)
    {
        int index = removeBox ? SourceBox(r, p) : -1;
        Append(r, Rejected, JsonValue.Create(p.ProposalId)!);
        if (index < 0) return;
        Append(r, RemovedBoxes, JsonSerializer.SerializeToNode(new
        {
            p.ProposalId, Instance = r.Instances[index], Decision = "human_removed_source_box", Timestamp = DateTimeOffset.UtcNow.ToString("O")
        }, JsonData.Options)!);
        r.Instances.RemoveAt(index);
    }

    /// <summary>Keeps the model information but records that a person changed the accepted shape or class.</summary>
    internal static void MarkHumanEdits(ImageRecord before, ImageRecord after)
    {
        foreach (var now in after.Instances)
        {
            if (AcceptedId(now) is not {} id) continue;
            var old = before.Instances.FirstOrDefault(i => i.InstanceId == now.InstanceId);
            if (old == null || AcceptedId(old) != id || old.ClassId == now.ClassId && old.PolygonPoints.SequenceEqual(now.PolygonPoints) && old.LabelBox.SequenceEqual(now.LabelBox)) continue;
            var data = JsonNode.Parse(now.AdditionalMetadata![Accepted].GetRawText())!;
            data["human_edited"] = true;
            now.AdditionalMetadata[Accepted] = JsonSerializer.SerializeToElement(data);
        }
    }
}
