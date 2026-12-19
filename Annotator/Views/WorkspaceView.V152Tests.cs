using System.Security.Cryptography;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Annotator.ViewModels;
using LukkoTumbo.Core;

namespace Annotator.Views;

public partial class WorkspaceView
{
    async void RunV152Tests()
    {
        var results = new List<string>();
        Window? childWindow = null;
        string log = Model.Paths.Write($".runtime/annotator-jobs/v152-ui-{Guid.NewGuid():N}.log");
        void Check(bool success, string name)
        {
            if (!success) throw new InvalidOperationException(name);
            results.Add("PASS " + name);
        }
        try
        {
            async Task Settle()
            {
                for (int attempt = 0; busy && attempt < 400; attempt++) await Task.Delay(25);
                if (busy) throw new TimeoutException("Output synchronization did not finish");
            }
            await Settle();
            var m = Model;
            string originalManifest = m.ManifestPath;
            var manifest = new DatasetManifest { SchemaVersion = 1, Records = m.Records.Select(r =>
            {
                var copy = JsonData.Copy(r);
                copy.Instances.Clear();
                copy.CorrectionRequired = copy.Quarantined = false;
                copy.HumanReviewStatus = copy.ReviewStatus = "pending_review";
                copy.DatasetSource = "synthetic/v152";
                return copy;
            }).ToList() };
            string manifestPath = "datasets/imports/v152/desktop-manifest.json";
            string file = m.Paths.Write(manifestPath);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, JsonSerializer.Serialize(manifest, JsonData.Options));
            CompleteClose(true);
            m.Load(manifestPath);RefreshList();
            ImageRecord first = m.Records[0], second = m.Records[1], third = m.Records[2], fourth = m.Records[3];
            await RequestOpenAsync(first);

            string SourceHash(string relative) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(m.Paths.Read(relative))));
            string rawImage = SourceHash(first.Image), rawLabel = SourceHash(first.SourceAnnotation);
            string folder = WorkingDataset.FolderFor(m.Records);
            string Image(ImageRecord r) => $"{folder}/images/{RevisionStore.Key(r)}{Path.GetExtension(r.Image)}";
            string Label(ImageRecord r) => $"{folder}/labels/{RevisionStore.Key(r)}.txt";
            string Receipt(ImageRecord r) => $"{folder}/metadata/{RevisionStore.Key(r)}.json";
            string Text(ImageRecord r) => File.ReadAllText(m.Paths.Read(Label(r)));
            int Count(string child, string filter) => Directory.GetFiles(m.Paths.Read($"{folder}/{child}"), filter, SearchOption.AllDirectories).Length;
            async Task Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
            {
                editor.Focus();
                editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
                await Settle();
            }
            async Task Click(string button)
            {
                this.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Settle();
            }
            void Draw(int classId)
            {
                m.ActiveClass = classId;
                editor.BeginPolygon();
                editor.AddVertex(new(.2,.2));
                editor.AddVertex(new(.8,.2));
                editor.AddVertex(new(.5,.8));
                editor.ClosePolygon();
            }
            void Change() => m.Edit(r => r.Instances[0].PolygonPoints[0] = new(r.Instances[0].PolygonPoints[0].X + .01, .2));

            Draw(0);
            await Press(Key.Right);
            Check(m.Source == second && File.Exists(m.Paths.Read(Image(first))) &&
                File.Exists(m.Paths.Read(Label(first))) && File.Exists(m.Paths.Read(Receipt(first))),
                $"draw then Right creates canonical image, label and receipt on disk ({m.Status}, {m.SaveError})");
            Check(ToolbarSaveState == "Auto-saved ✓ — Output updated" && SourceHash(Image(first)) == rawImage,
                "success state follows disk synchronization of original image bytes");
            string initialLabel = Text(first);
            await Press(Key.Right);
            Check(m.Source == third && !File.Exists(m.Paths.Read(Label(second))) &&
                m.Store.LoadLatest(second).AnnotationVersion == 0, "clean skipped image does not become negative");
            Draw(1);
            await Press(Key.Left);
            Check(m.Source == second && Text(third).StartsWith("1 "), "Left synchronizes outgoing class 1");
            Draw(0);
            await Click("Next");
            Check(m.Source == third && Text(second).StartsWith("0 "), "Next synchronizes outgoing output");
            Change();
            list.SelectedIndex = 0;
            await Settle();
            Check(m.Source == first && Text(third) != initialLabel, "sidebar synchronizes before switching");
            Draw(1);
            await Press(Key.S, KeyModifiers.Control);
            var pair = Polygon.ReadSegmentation(Text(first), [0,1]);
            Check(pair.Select(p => p.ClassId).SequenceEqual(new[]{0,1}) && WorkingLabels.Verify(m.Paths, m.Session!.Current,
                m.Session.Current.WorkingExport!, [0,1]), "Ctrl+S uses the same canonical files and both classes parse");
            string before = Text(first);
            for (int n = 0; n < 10; n++)
            {
                Change();
                await Press(Key.Right);
                await Press(Key.Left);
            }
            Check(Text(first) != before && Count("images", "*.png") == 3 && Count("labels", "*.txt") == 3 &&
                Count("metadata", "*.json") == 3 && SourceHash(Image(first)) == rawImage,
                "ten corrections replace the same TXT without duplicate images, labels or receipts");
            int version = m.Session!.Current.AnnotationVersion;
            await Press(Key.Right);
            await Press(Key.Left);
            Check(m.Session!.Current.AnnotationVersion == version && Count("labels", "*.txt") == 3,
                "clean navigation keeps revision and outputs");
            using (var locked = new FileStream(m.Paths.Read(Label(first)), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Change();
                await Press(Key.Right);
                Check(m.Source == first && ToolbarSaveState == "Save failed" &&
                    m.Session!.Current.AnnotationVersion == version + 1 &&
                    m.Store.LoadLatest(first).Instances[0].PolygonPoints.SequenceEqual(m.Session.Current.Instances[0].PolygonPoints),
                    "locked TXT blocks navigation while retaining newly committed editable geometry");
            }
            await Click("RetrySave");
            Check(m.Session!.Current.AnnotationVersion == version + 1 && WorkingLabels.Verify(m.Paths, m.Session.Current,
                m.Session.Current.WorkingExport!, [0,1]), "retry repairs committed output without duplicate revision");
            File.Move(m.Paths.Write(Label(first)), m.Paths.Write("datasets/working/v152-missing-label.txt"));
            await Press(Key.Right);
            Check(m.Source == second && Text(first) != before && m.Store.LoadLatest(first).AnnotationVersion == version + 1,
                "clean navigation repairs missing output from the latest JSON");
            await RequestOpenAsync(first);
            m.Edit(r => r.Instances[0].PolygonPoints = [new(.1,.1),new(.8,.8),new(.1,.8),new(.8,.1)]);
            await Press(Key.Right);
            Check(!File.Exists(m.Paths.Read(Label(first))) && m.Store.LoadLatest(first).WorkingExport?.State == "incomplete" &&
                m.Store.LoadLatest(first).Instances.Count == 2, "invalid draft withdraws stale label but keeps geometry");
            await RequestOpenAsync(fourth);
            m.ConfirmNegative();
            await Click("Previous");
            Check(Text(fourth) == "" && m.Store.LoadLatest(fourth).DesktopNegativeConfirmed,
                "explicit confirmation is the only empty label path");
            Change();
            var one = RequestOpenAsync(second);
            var two = RequestOpenAsync(fourth);
            await Task.WhenAll(one,two);
            Check(m.Source == second && Text(third).StartsWith("1 ") && Text(fourth) == "",
                "rapid navigation keeps the outgoing image identity");
            Change();
            await RequestCloseDataset();
            Check(!m.HasActiveDataset && m.Store.LoadLatest(second).WorkingExport?.State == "complete" &&
                Text(second) != initialLabel, "dataset close synchronizes pending output");
            Check(SourceHash(first.Image) == rawImage && SourceHash(first.SourceAnnotation) == rawLabel &&
                folder == $"{WorkingDataset.LabeledRoot}/{WorkingDataset.DatasetId(first)}",
                "source image and source label unchanged; destination resolves to dataset in configured workspace");

            var importedManifest = JsonSerializer.Deserialize<DatasetManifest>(
                File.ReadAllText(m.Paths.Read(originalManifest)), JsonData.Options)!;
            var extra = importedManifest.Records.Take(2).Select((record, index) =>
            {
                var copy = JsonData.Copy(record);
                copy.SourceImageId = $"test-extra-{index}";
                return copy;
            }).ToArray();
            importedManifest.Records.AddRange(extra);
            string importedPath = "datasets/imports/v152/unchanged-source.json";
            File.WriteAllText(m.Paths.Write(importedPath), JsonSerializer.Serialize(importedManifest, JsonData.Options));
            m.Load(importedPath);
            RefreshList();
            var firstUse = m.Records.ToArray();

            async Task CheckFirstSave(ImageRecord source, Func<Task> action, string input)
            {
                await RequestOpenAsync(source);
                Check(!m.Session!.Dirty && m.Session.Current.AnnotationVersion == 0,
                    input + " starts with clean, never-saved source polygons");
                string originalImage = SourceHash(source.Image), originalLabel = SourceHash(source.SourceAnnotation);
                await action();
                var saved = m.Store.LoadLatest(source);
                Check(saved.AnnotationVersion == 1 && saved.WorkingExport is { State: "complete" } output &&
                    WorkingLabels.Verify(m.Paths, saved, output, [0,1]) &&
                    File.ReadAllText(m.Paths.Read(output.LabelPath)) == Polygon.WriteSegmentation(source.Instances, [0,1]) &&
                    SourceHash(output.ImagePath) == originalImage && SourceHash(source.SourceAnnotation) == originalLabel &&
                    saved.DesktopHumanReviewed == source.DesktopHumanReviewed &&
                    saved.Quarantined == source.Quarantined && saved.CorrectionRequired == source.CorrectionRequired &&
                    saved.ReviewStatus != "approved_for_training",
                    input + " saves unchanged source geometry and verified receipt without review or source modification");
            }

            await CheckFirstSave(firstUse[0], () => Press(Key.Right), "Right");
            await CheckFirstSave(firstUse[1], () => Press(Key.S, KeyModifiers.Control), "Ctrl+S");
            await CheckFirstSave(firstUse[2], () => Click("Draft"), "Save Draft");
            await CheckFirstSave(firstUse[3], () => Press(Key.Left), "Left");
            await CheckFirstSave(firstUse[4], () => Click("Next"), "Next");
            await CheckFirstSave(firstUse[5], async () => { list.SelectedIndex = 0; await Settle(); }, "Sidebar");
            await RequestOpenAsync(firstUse[0]);
            await Click("Draft");
            Check(m.Session!.Current.AnnotationVersion == 1 && ToolbarSaveState == "Saved — Output already current",
                "repeated manual save verifies disk without creating another revision");
            Check(this.FindControl<Button>("HumanReviewed") is null, "normal workflow has no manual review button");
            string importedFolder = WorkingDataset.FolderFor(firstUse);
            Check(Directory.GetFiles(m.Paths.Read(importedFolder + "/labels"), "*.txt", SearchOption.AllDirectories).Length == 6 &&
                Directory.GetFiles(m.Paths.Read(importedFolder + "/images"), "*.png", SearchOption.AllDirectories).Length == 6,
                "valid imported source retains exactly one image and one TXT per identity");

            var child = new WorkspaceView(["--manifest", manifestPath], m.Paths.Root);
            childWindow = new Window { Title = "V1.5.2 output close fixture", Content = child, Width = 1100, Height = 750 };
            childWindow.Show();
            for (int attempt = 0; child.busy && attempt < 400; attempt++) await Task.Delay(25);
            var active = child.Model.Source!;
            child.Model.Edit(r =>
            {
                r.Instances = [new() { ClassId = 1, PolygonPoints = [new(.1,.1),new(.7,.1),new(.4,.7)] }];
            });
            childWindow.Close();
            for (int attempt = 0; childWindow.IsVisible && (child.busy || child.allowClose) && attempt < 400; attempt++)
                await Task.Delay(25);
            var closed = new RevisionStore(m.Paths, [0,1]).LoadLatest(active);
            Check(!childWindow.IsVisible && closed.WorkingExport is { State: "complete" } &&
                File.ReadAllText(m.Paths.Read(closed.WorkingExport.LabelPath)).StartsWith("1 "),
                "regular Window.Closing commits the canonical label before closing");
        }
        catch (Exception ex) { results.Add("FAIL " + ex); }
        finally
        {
            if (childWindow?.Content is WorkspaceView child && childWindow.IsVisible)
            {
                child.allowClose = true;
                childWindow.Close();
            }
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.WriteAllLines(log, results);
            allowClose = true;
            ((IClassicDesktopStyleApplicationLifetime)Avalonia.Application.Current!.ApplicationLifetime!)
                .Shutdown(results.Any(line => line.StartsWith("FAIL ")) ? 1 : 0);
        }
    }
}
