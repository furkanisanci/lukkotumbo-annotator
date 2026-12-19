using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LukkoTumbo.Core;

public static class V152CoreChecks
{
    static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    static void Write(PathPolicy paths, string name, string contents)
    {
        string file = paths.Read(name);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using var output = new StreamWriter(new FileStream(file, FileMode.CreateNew));
        output.Write(contents);
    }

    static (PathPolicy Paths, RevisionStore Store, ImageRecord Source) Fixture()
    {
        string root = Path.Combine(Environment.CurrentDirectory, ".runtime", $"v152-core-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        var paths = new PathPolicy(root);
        Write(paths, "datasets/raw/left/same.jpg", "left source bytes");
        Write(paths, "datasets/raw/right/same.jpg", "right source bytes");
        Write(paths, "datasets/raw/label.txt", "");
        var record = new ImageRecord { DatasetSource = "synthetic/v152", SourceImageId = "left/same.jpg",
            Image = "datasets/raw/left/same.jpg", SourceAnnotation = "datasets/raw/label.txt",
            Instances = [new() { ClassId = 0, PolygonPoints = [new(.1,.1),new(.8,.1),new(.5,.8)] }] };
        return (paths, new RevisionStore(paths, [0,1]), record);
    }

    public static int Run()
    {
        int count = 0;
        void Check(bool success, string name)
        {
            if (!success) throw new InvalidOperationException(name);
            count++;
            Console.WriteLine("PASS V152 " + name);
        }

        {
            var (paths, store, row) = Fixture();
            var other = JsonData.Copy(row);
            other.SourceImageId = "right/same.jpg";
            other.Image = "datasets/raw/right/same.jpg";
            other.Instances[0].ClassId = 1;
            store.Save(row, "reviewer", false);
            store.Save(other, "", false);
            var first = row.WorkingExport!;
            var second = other.WorkingExport!;
            Check(first.ImagePath != second.ImagePath && first.LabelPath != second.LabelPath &&
                File.ReadAllText(paths.Read(first.ImagePath)) == "left source bytes" &&
                File.ReadAllText(paths.Read(second.ImagePath)) == "right source bytes",
                "same basename across source identities cannot collide");
            store.Save(row, "", false);
            Check(store.LoadLatest(row).Reviewer == "reviewer", "automatic draft without new reviewer preserves existing reviewer");
        }

        {
            var (paths, store, source) = Fixture();
            var legacy = JsonData.Copy(source);
            legacy.AnnotationVersion = 2;
            legacy.Instances[0].PolygonPoints[0] = new(.2,.2);
            string key = RevisionStore.Key(legacy), folder = WorkingDataset.FolderFor([legacy]);
            string label = $"{folder}/labels/{key}/v00000002/{key}.txt", image = $"{folder}/images/{key}.jpg";
            string text = Polygon.WriteSegmentation(legacy.Instances, [0,1]);
            string sourceBytes = File.ReadAllText(paths.Read(source.Image));
            legacy.WorkingExport = new() { State = "complete", Revision = 2, InstanceCount = 1,
                LabelPath = $"datasets/working/labels/{key}/v00000002.txt", PairedLabelPath = label,
                ImagePath = image, ImageSha256 = Hash(Encoding.UTF8.GetBytes(sourceBytes)),
                Sha256 = Hash(Encoding.UTF8.GetBytes(text)), DatasetId = WorkingDataset.DatasetId(legacy) };
            Write(paths, RevisionStore.RelativePath(legacy), JsonSerializer.Serialize(legacy, JsonData.Options));
            // Simulate a missing V1.5.1 canonical TXT copy while the versioned pair survives.
            Write(paths, label, text);
            Write(paths, image, sourceBytes);
            var projection = store.Reconcile(source)!.Value;
            string archive = $"datasets/working/legacy-output/{WorkingDataset.DatasetId(legacy)}/labels/{key}/v00000002/{key}.txt";
            Check(projection.Record.AnnotationVersion == 2 && projection.Export.ImagePath == image &&
                File.ReadAllText(paths.Read(projection.Export.LabelPath)) == text &&
                File.Exists(paths.Read(archive)) && !File.Exists(paths.Read(label)) &&
                Directory.GetFiles(paths.Read(folder + "/labels"), "*.txt", SearchOption.AllDirectories).Length == 1,
                "V1.5.1 latest JSON survives and old labels are archived while the same image is reused");
            File.Delete(paths.Write(projection.Export.ImagePath));
            File.Delete(paths.Write(projection.Export.LabelPath));
            var recovered = new RevisionStore(paths, [0,1]).Reconcile(source)!.Value;
            Check(recovered.Record.AnnotationVersion == 2 && File.ReadAllText(paths.Read(recovered.Export.LabelPath)) == text &&
                File.ReadAllText(paths.Read(recovered.Export.ImagePath)) == sourceBytes,
                "fresh store reconstructs missing V1.5.1 image and label without new revision");
        }

        {
            var (paths, store, row) = Fixture();
            row.Negative = true;
            row.Instances.Clear();
            store.Save(row, "", false);
            Check(row.WorkingExport?.State == "incomplete", "imported or legacy negative flag alone cannot produce empty TXT");
            row.DesktopNegativeConfirmed = true;
            store.Save(row, "", false);
            Check(File.ReadAllText(paths.Read(row.WorkingExport!.LabelPath)) == "" &&
                row.ReviewStatus != "approved_for_training", "explicit empty label remains unapproved working data");
        }

        {
            var (paths, store, row) = Fixture();
            string expected = $"{WorkingDataset.FolderFor([row])}/labels/{RevisionStore.Key(row)}.txt";
            Write(paths, expected, "unowned bytes");
            bool blocked = false;
            try { store.Save(row, "", false); }
            catch (IOException) { blocked = true; }
            Check(blocked && row.AnnotationVersion == 0 && File.ReadAllText(paths.Read(expected)) == "unowned bytes",
                "unowned canonical label is never overwritten");
        }
        {
            var (_, store, first) = Fixture();
            first.DatasetSource = "test:dataset";
            first.SourceImageId = "image";
            store.Save(first, "", false);
            var collision = JsonData.Copy(first);
            collision.DatasetSource = "test";
            collision.SourceImageId = "dataset:image";
            bool blocked = false;
            try { store.LoadLatest(collision); }
            catch (RevisionConflictException) { blocked = true; }
            Check(blocked && first.Identity == collision.Identity, "ambiguous legacy composite identity cannot share revisions");
        }
        return count;
    }
}
