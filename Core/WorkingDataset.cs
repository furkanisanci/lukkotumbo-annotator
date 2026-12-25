using System.Security.Cryptography;
using System.Text.Json;

namespace LukkoTumbo.Core;

public static class WorkingDataset
{
    public const string LabeledRoot = "datasets/working/labeled-output";
    public const string ExportRoot = "datasets/working/exports";
    public static string DatasetId(ImageRecord r) =>
        WorkingLabels.Hash(System.Text.Encoding.UTF8.GetBytes(r.DatasetSource))[..24];

    internal static string Prefix(ImageRecord r) => $"{LabeledRoot}/{DatasetId(r)}";
    internal static string ImagePath(ImageRecord r) =>
        $"{Prefix(r)}/images/{RevisionStore.Key(r)}{Path.GetExtension(r.Image).ToLowerInvariant()}";
    internal static string LabelPath(ImageRecord r) => $"{Prefix(r)}/labels/{RevisionStore.Key(r)}.txt";
    static string MetadataPath(ImageRecord r) => $"{Prefix(r)}/metadata/{RevisionStore.Key(r)}.json";
    static string Scratch(ImageRecord r) =>
        $"datasets/working/output-transactions/{DatasetId(r)}/{RevisionStore.Key(r)}/{Guid.NewGuid():N}.pending";

    sealed record Receipt(string State, string SourceIdentity, string DatasetSource, string SourceImageId,
        string SourceImage, string SourceAnnotation, int Revision, string Image, string Label,
        string ImageSha256, string LabelSha256, string OriginalSplit, string Split, bool Quarantined,
        bool CorrectionRequired, string ReviewStatus, bool DesktopNegativeConfirmed, bool TrainingApproval);

    static Receipt ReceiptFor(ImageRecord r, WorkingLabelExport export, string state) =>
        new(state, r.Identity, r.DatasetSource, r.SourceImageId, r.Image, r.SourceAnnotation, r.AnnotationVersion,
            export.ImagePath, export.LabelPath, export.ImageSha256, export.Sha256, r.OriginalSplit, r.Split,
            r.Quarantined, r.CorrectionRequired, r.ReviewStatus, r.DesktopNegativeConfirmed, false);

    internal static string Hash(string file)
    {
        using var stream = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }

    static Receipt? ReadReceipt(PathPolicy paths, ImageRecord record)
    {
        string file = paths.Read(MetadataPath(record));
        if (!File.Exists(file)) return null;
        var receipt = JsonSerializer.Deserialize<Receipt>(File.ReadAllText(file), JsonData.Options);
        if (receipt == null || receipt.SourceIdentity != record.Identity || receipt.DatasetSource != record.DatasetSource ||
            receipt.SourceImageId != record.SourceImageId || receipt.SourceImage != record.Image ||
            receipt.SourceAnnotation != record.SourceAnnotation)
            throw new IOException("Working output identity collision");
        return receipt;
    }

    static bool Matches(string file, string sha256) => File.Exists(file) && Hash(file) == sha256;

    internal static bool IsCurrent(PathPolicy paths, ImageRecord record, WorkingLabelExport export) =>
        export.LayoutVersion == 2 && export.State == "complete" &&
        ReadReceipt(paths, record) == ReceiptFor(record, export, "complete") &&
        Matches(paths.Read(export.LabelPath), export.Sha256) && Matches(paths.Read(export.ImagePath), export.ImageSha256);

    internal static void AtomicWrite(PathPolicy paths, ImageRecord record, string relative, Action<FileStream> write, bool replace, string expectedHash = "")
    {
        string destination = paths.Write(relative), temp = paths.Write(Scratch(record));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        Directory.CreateDirectory(Path.GetDirectoryName(temp)!);
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                write(stream);
                stream.Flush(true);
            }
            if (expectedHash != "" && !Matches(temp, expectedHash))
                throw new IOException("Source changed during copy");
            File.Move(temp, destination, replace);
        }
        finally { File.Delete(temp); }
    }

    static void WriteReceipt(PathPolicy paths, ImageRecord record, WorkingLabelExport export, string state) =>
        AtomicWrite(paths, record, MetadataPath(record),
            stream => JsonSerializer.Serialize(stream, ReceiptFor(record, export, state), JsonData.Options), true);

    static bool ArchiveLegacy(PathPolicy paths, ImageRecord record)
    {
        bool found = false;
        foreach (string kind in new[] { "labels", "metadata" })
        {
            string key = RevisionStore.Key(record);
            string source = paths.Write($"{Prefix(record)}/{kind}/{key}");
            if (!Directory.Exists(source)) continue;
            string destination = paths.Write($"datasets/working/legacy-output/{DatasetId(record)}/{kind}/{key}");
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            Directory.Move(source, destination);
            found = true;
        }
        return found;
    }

    internal static bool NeedsWithdrawal(PathPolicy paths, ImageRecord record)
    {
        var receipt = ReadReceipt(paths, record);
        return receipt is { State: not "withdrawn" } || File.Exists(paths.Read(LabelPath(record))) ||
            Directory.Exists(paths.Read($"{Prefix(record)}/labels/{RevisionStore.Key(record)}"));
    }

    // Under the revision lock, mark the projection as pending before committing JSON.
    internal static void Prepare(PathPolicy paths, ImageRecord record, WorkingLabelExport export)
    {
        var prior = ReadReceipt(paths, record);
        string label = paths.Write(LabelPath(record)), image = paths.Write(ImagePath(record));
        if (File.Exists(label) && prior == null) throw new IOException("Unowned canonical label; output collision");
        if (export.State == "complete")
        {
            string hash = Hash(paths.Read(record.Image));
            string declared = SessionStateStore.SourceHash(record);
            if ((declared != "" && !hash.Equals(declared, StringComparison.OrdinalIgnoreCase)) ||
                (export.ImageSha256 != "" && export.ImageSha256 != hash) ||
                (File.Exists(image) && !Matches(image, hash)))
                throw new IOException("Source or working image checksum mismatch");
            if (Directory.Exists(label) || Directory.Exists(image))
                throw new IOException("Canonical output path is blocked by a directory");
            Directory.CreateDirectory(Path.GetDirectoryName(label)!);
            Directory.CreateDirectory(Path.GetDirectoryName(image)!);
            export.ImageSha256 = hash;
        }
        if (export.State == "complete" || prior != null) WriteReceipt(paths, record, export, "pending");
    }

    internal static void Finish(PathPolicy paths, ImageRecord record, WorkingLabelExport export, HashSet<int> classes)
    {
        bool archived = ArchiveLegacy(paths, record);
        if (export.State != "complete")
        {
            if (ReadReceipt(paths, record) != null)
            {
                File.Delete(paths.Write(LabelPath(record)));
                string image = paths.Write(ImagePath(record));
                if (File.Exists(image)) File.Delete(image);
                WriteReceipt(paths, record, export, "withdrawn");
            }
            else if (archived)
            {
                string source = paths.Write(ImagePath(record));
                if (File.Exists(source))
                {
                    string target = paths.Write($"datasets/working/legacy-output/{DatasetId(record)}/images/{Path.GetFileName(source)}");
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    File.Move(source, target, false);
                }
            }
            return;
        }

        string destination = paths.Write(export.ImagePath);
        if (!File.Exists(destination))
            AtomicWrite(paths, record, export.ImagePath, stream =>
            {
                using var input = File.OpenRead(paths.Read(record.Image));
                input.CopyTo(stream);
            }, false, export.ImageSha256);
        if (!Matches(destination, export.ImageSha256))
            throw new IOException("Source changed during copy or working image checksum mismatch");
        AtomicWrite(paths, record, export.LabelPath, stream => stream.Write(WorkingLabels.Bytes(record, classes)), true);
        if (!Matches(paths.Read(export.LabelPath), export.Sha256))
            throw new IOException("Working label checksum mismatch");
        WriteReceipt(paths, record, export, "complete");
        if (ReadReceipt(paths, record) != ReceiptFor(record, export, "complete"))
            throw new IOException("Working metadata verification failed");
    }

    public static string FolderFor(IEnumerable<ImageRecord> records)
    {
        var datasets = records.Select(DatasetId).Distinct().Take(2).ToArray();
        return datasets.Length == 1 ? $"{LabeledRoot}/{datasets[0]}" : LabeledRoot;
    }

    public static string Export(PathPolicy paths, IEnumerable<ImageRecord> records, RevisionStore store)
    {
        var ready = new List<(ImageRecord Record, WorkingLabelExport Export)>();
        int incomplete = 0;
        foreach (var source in records)
        {
            var output = store.Reconcile(source);
            if (output is {} pair) ready.Add(pair);
            else incomplete++;
        }
        if (ready.Count == 0)
            throw new InvalidOperationException("No complete saved image/label pairs; drafts remain recoverable");
        bool multiple = ready.Select(pair => DatasetId(pair.Record)).Distinct().Skip(1).Any();
        string prefix = $"{ExportRoot}/{(multiple ? "bundles" : DatasetId(ready[0].Record))}/{Guid.NewGuid():N}";
        var entries = new List<object>();
        foreach (var (r, e) in ready)
        {
            string key = RevisionStore.Key(r), group = multiple ? $"datasets/{DatasetId(r)}/" : "";
            string image = $"{group}images/{key}{Path.GetExtension(e.ImagePath)}", label = $"{group}labels/{key}.txt";
            foreach (var (src, dest, hash) in new[] { (e.ImagePath, image, e.ImageSha256), (e.LabelPath, label, e.Sha256) })
            {
                string target = paths.Write(prefix + "/" + dest);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                File.Copy(paths.Read(src), target, false);
                if (!Matches(target, hash)) throw new IOException("Working output changed during export");
            }
            if (!IsCurrent(paths, r, e)) throw new IOException("Working output changed during export");
            entries.Add(new { image, label, source_identity = r.Identity, revision = r.AnnotationVersion,
                image_sha256 = e.ImageSha256, label_sha256 = e.Sha256, original_split = r.OriginalSplit,
                split = r.Split, quarantined = r.Quarantined, correction_required = r.CorrectionRequired,
                review_status = r.ReviewStatus, confirmed_negative = r.DesktopNegativeConfirmed, training_approval = false });
        }
        using var manifest = new FileStream(paths.Write(prefix + "/export-manifest.json"), FileMode.CreateNew);
        JsonSerializer.Serialize(manifest, new { schema_version = 1, kind = "working_not_training",
            incomplete_drafts_excluded = incomplete, records = entries, training_approval = false }, JsonData.Options);
        manifest.Flush(true);
        return prefix;
    }
}
