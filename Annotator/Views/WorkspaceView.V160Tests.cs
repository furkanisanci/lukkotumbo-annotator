using System.Text.Json;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Annotator.Services;
using LukkoTumbo.Core;

namespace Annotator.Views;

public partial class WorkspaceView
{
    // Deterministic stand-in for Python: one SAM rectangle per box and fixed YOLO detections.
    sealed class FakeBackend : IModelBackend
    {
        public readonly List<PredictRequest> Requests = [];
        public readonly Queue<Exception> Failures = new();
        public TaskCompletionSource? Hold;
        public string Yolo = "";
        public int Loads;
        public Task<ModelVersions> Load(DetectionModel? model, CancellationToken cancel)
        { Loads++; Yolo = model?.Sha256 ?? ""; return Task.FromResult(new ModelVersions(Yolo, new('5', 64), "raster-v3.0")); }
        public async Task<JsonElement> Predict(PredictRequest r, CancellationToken cancel)
        {
            Requests.Add(r);
            if (Hold is {} hold) await hold.Task.WaitAsync(cancel);
            await Task.Yield();
            if (Failures.TryDequeue(out var failure)) throw failure;
            object Points(double[] b, double inset) => new[] { (b[0] + inset, b[1] + inset), (b[2] - inset, b[1] + inset), (b[2] - inset, b[3] - inset), (b[0] + inset, b[3] - inset) }.Select(p => new { x = p.Item1 / 100, y = p.Item2 / 100 }).ToArray();
            object Item(string source, string target, int cid, double[] box, double? score) => new { source, target, class_id = cid, box, yolo_score = score,
                yolo_polygon = score == null ? Array.Empty<object>() : Points(box, 3), sam_polygon = Points(box, 0), sam_score = .9, geometry_metrics = new { geometry_valid = true, requires_correction = false, fidelity_pass = true, iou = .99, components = 1, holes = 0, reasons = Array.Empty<string>() } };
            var items = r.Boxes.Select(b => Item("existing_box", b.Target, b.ClassId, b.Box, null)).ToList();
            double shift = Yolo.StartsWith('7') ? 2 : 0;
            if (r.RunYolo)
                foreach (var (cid, box, score) in new[] { (0, new[] { 5 + shift, 60, 25, 80 }, .20), (1, new[] { 60 + shift, 60, 90, 90 }, .45) })
                    if (score > r.Thresholds[cid] && !r.Existing.Any(e => e.ClassId == cid && ProposalReview.Iou(e.Box, box) >= .5)) items.Add(Item("yolo", "", cid, box, score));
            return JsonSerializer.SerializeToElement(new { proposals = items, gpu_peak_mib = 1.0 });
        }
        public void Dispose() { }
    }

    async void RunV160Tests()
    {
        var results = new List<string>();
        string log = Model.Paths.Write($".runtime/annotator-jobs/v160-ui-{Guid.NewGuid():N}.log");
        void Check(bool success, string name) { if (!success) throw new InvalidOperationException(name + " | " + Model.Status + " | " + modelMessage); results.Add("PASS " + name); }
        try
        {
            FakeBackend backend = new();
            async Task Settle() { for (int n = 0; (busy || modelCancellation != null && backend.Hold == null) && n < 400; n++) await Task.Delay(10); await Task.Delay(1); }
            for (int n = 0; busy && n < 400; n++) await Task.Delay(10);
            var m = Model;

            createBackend = () => backend;
            backendOverride = m.Paths.Root;
            string models = Path.Combine(m.Paths.Root, "models");
            Directory.CreateDirectory(models);
            string ModelJson(string name, char sha, string extra) => $"{{\"dosya\":\"{name}.pt\",\"sha256\":\"{new string(sha, 64)}\",\"sinif_sirasi\":{{\"0\":\"pothole\",\"1\":\"speed_bump\"}},\"imgsz\":640,{extra}}}";
            foreach (var (name, digit, extra) in new[] { ("v7", '7', "\"secilen_demo_esigi\":0.4"), ("v8", '8', "\"secilen_demo_esigi\":{\"cukur\":0.35,\"kasis\":0.5},\"demo_modeli\":true") })
            { File.WriteAllText(Path.Combine(models, name + ".pt"), name); File.WriteAllText(Path.Combine(models, name + ".json"), ModelJson(name, digit, extra)); }
            string before = File.ReadAllText(Path.Combine(models, "v8.json"));
            RefreshModels();

            var manifest = new DatasetManifest { SchemaVersion = 1, Records = m.Records.Select((r, index) =>
            {
                var copy = JsonData.Copy(r);
                copy.DatasetSource = "synthetic/v160";
                copy.CorrectionRequired = copy.Quarantined = false;
                copy.SourceFormat = "detection";
                copy.HumanReviewStatus = copy.ReviewStatus = "pending_review";
                copy.Instances = index == 0 ? [new() { InstanceId = "box-0", ClassId = 0, BoxPrompt = [10,10,40,40] }, new() { InstanceId = "box-1", ClassId = 1, BoxPrompt = [55,10,90,40] }] : [];
                return copy;
            }).ToList() };
            const string path = "datasets/imports/v160/desktop-manifest.json";
            Directory.CreateDirectory(Path.GetDirectoryName(m.Paths.Write(path))!);
            File.WriteAllText(m.Paths.Write(path), JsonSerializer.Serialize(manifest, JsonData.Options));
            CompleteClose(true);
            m.Load(path); RefreshList();
            ImageRecord boxed = m.Records[0], empty = m.Records[1], third = m.Records[2], fourth = m.Records[3];
            await RequestOpenAsync(boxed);
            CheckBox a = this.FindControl<CheckBox>("SourceBoxes")!, b = this.FindControl<CheckBox>("SourceYolo")!;
            async Task Press(Key key, KeyModifiers modifiers = KeyModifiers.None, Control? at = null)
            { (at ?? editor).Focus(); (at ?? editor).RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers }); await Settle(); }
            async Task Click(string name) { var button = this.FindControl<Button>(name)!; if (!button.IsEnabled) throw new InvalidOperationException("Disabled button: " + name); button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); await Task.Delay(5); await Settle(); }
            string[] Labels() { string folder = m.Paths.Read(WorkingDataset.LabeledRoot); return Directory.Exists(folder) ? Directory.GetFiles(folder, "*.txt", SearchOption.AllDirectories) : []; }
            int Revision(ImageRecord r) => m.Store.LoadLatest(r).AnnotationVersion;

            Check(a.IsChecked == true && b.IsChecked == true, "both sources are on by default");
            Check(m.ProposalThresholds.SequenceEqual([.15,.25]), "labeling thresholds are the default");
            Check(m.ProposalModel?.File == "v8.pt" && this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex == 1, "demo model is selected at startup");
            await Click("DemoThresholds");
            Check(m.ProposalThresholds.SequenceEqual([.35,.5]) && this.FindControl<Slider>("BumpThreshold")!.Value == .5, "demo button loads both class thresholds");
            await Click("LabelThresholds");
            this.FindControl<Slider>("PotholeThreshold")!.Value = .01;
            Check(m.ProposalThresholds[0] == .05, "threshold stays inside 0.05 - 0.90");
            await Click("LabelThresholds");
            Check(File.ReadAllText(Path.Combine(models, "v8.json")) == before, "threshold settings never change the model JSON");
            Check(this.FindControl<TextBlock>("ProtectionNotice")!.Text!.Contains("YOK"), "missing protected image list is shown");

            await Click("ProposeImage");
            Check(backend.Requests.Count == 1 && backend.Requests[0].Boxes.Count == 2 && backend.Requests[0].RunYolo, "one request carries all boxes and YOLO");
            Check(editor.Proposals.Count == 4 && m.SelectedProposal != null && this.FindControl<TextBlock>("ProposalCount")!.Text!.Contains(": 4"), "pending proposals are listed and the first is selected");
            Check(!m.Session!.Dirty && m.Session.Current.Instances.All(i => i.PolygonPoints.Count == 0), "proposals do not enter the record");
            await Press(Key.S, KeyModifiers.Control);
            await Click("Draft");
            await Press(Key.Right);
            await Press(Key.Left);
            Check(m.Source == boxed && Labels().Length == 0 && m.Store.LoadLatest(boxed).Instances.All(i => i.PolygonPoints.Count == 0), "Ctrl+S, Save Draft and arrow keys create no label from proposals");
            Check(m.Store.Reconcile(boxed) == null, "Reconcile creates no label from proposals");
            try { WorkingDataset.Export(m.Paths, m.Records, m.Store); throw new Exception("exported"); } catch (InvalidOperationException) { Check(true, "Export working has nothing to export"); }

            var search = this.FindControl<TextBox>("Search")!;
            foreach (var key in new[] { Key.A, Key.X, Key.M }) await Press(key, KeyModifiers.None, search);
            await Press(Key.A, KeyModifiers.Shift, search);
            Check(editor.Proposals.Count == 4 && !m.Session!.Dirty, "shortcuts do nothing while typing in a text box");

            string firstId = m.SelectedProposalId;
            await Press(Key.A);
            Check(m.Session!.Current.Instances.Count == 2 && m.Session.Current.Instances[0] is { InstanceId: "box-0", PolygonPoints.Count: 4 } && editor.Proposals.Count == 3, "A fills the source box instead of adding an object");
            await Press(Key.Z, KeyModifiers.Control);
            Check(m.Session.Current.Instances[0].PolygonPoints.Count == 0 && editor.Proposals.Any(p => p.ProposalId == firstId), "Ctrl+Z returns the proposal");
            await Press(Key.Y, KeyModifiers.Control);
            Check(editor.Proposals.Count == 3, "Ctrl+Y accepts it again");
            m.SelectProposal(editor.Proposals.First(p => p.TargetInstanceId == "box-1").ProposalId);
            await Press(Key.X);
            Check(m.Session.Current.Instances.Any(i => i.InstanceId == "box-1" && i.PolygonPoints.Count == 0) && editor.Proposals.Count == 2, "X rejects the mask and keeps the box");
            await Press(Key.Z, KeyModifiers.Control);
            m.SelectProposal(editor.Proposals.First(p => p.TargetInstanceId == "box-1").ProposalId);
            await Press(Key.X, KeyModifiers.Shift);
            Check(m.Session.Current.Instances.All(i => i.InstanceId != "box-1") && m.Session.Current.AdditionalMetadata!.ContainsKey(ProposalReview.RemovedBoxes), "Shift+X removes the source box as a recorded decision");
            await Press(Key.Z, KeyModifiers.Control);
            Check(m.Session.Current.Instances.Count == 2 && editor.Proposals.Count == 3, "Ctrl+Z restores box and proposal");
            m.SelectProposal(editor.Proposals.First(p => p.Source == ModelProposal.Yolo && p.ClassId == 0).ProposalId);
            await Press(Key.X, KeyModifiers.Shift);
            Check(editor.Proposals.Count == 3, "Shift+X refuses a proposal that has no source box");
            await Press(Key.M);
            Check(m.ShowYoloPolygon && editor.ShowYoloPolygon, "M shows the YOLO polygon");
            await Press(Key.A);
            Check(m.Session.Current.Instances.Count == 3 && Math.Abs(m.Session.Current.Instances[2].PolygonPoints[0].X - .08) < 1e-9, "accept uses the shown polygon");
            await Press(Key.A, KeyModifiers.Shift);
            Check(editor.Proposals.Count == 0 && m.Session.Current.Instances.Count == 4 && m.Session.Current.Instances.All(i => i.PolygonPoints.Count >= 3), "Shift+A accepts all proposals of this image");
            await Press(Key.Z, KeyModifiers.Control);
            Check(editor.Proposals.Count == 2, "one Ctrl+Z reverts Shift+A");
            await Press(Key.Y, KeyModifiers.Control);
            m.Edit(r => r.Instances[0].PolygonPoints[0] = new(.12,.12));
            Check(m.Session.Current.Instances[0].AdditionalMetadata![ProposalReview.Accepted].GetProperty("human_edited").GetBoolean(), "vertex edit after accept is marked as human edited");
            await Press(Key.Right);
            Check(Labels().Length == 1 && File.ReadAllLines(Labels()[0]).Length == 4, "accepted proposals are saved as labels");

            Check(m.Source == empty && m.Session!.Current.Instances.Count == 0, "next image has no boxes");
            await Click("ProposeImage");
            Check(backend.Requests[^1].Boxes.Count == 0 && backend.Requests[^1].RunYolo && editor.Proposals.Count == 2, "image without boxes uses YOLO only");
            var v8 = editor.Proposals.Select(p => p.ProposalId).ToArray();
            this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex = 0;
            Check(m.ProposalModel!.File == "v7.pt" && editor.Proposals.Count == 0, "after switching to v7 the v8 proposals are hidden");
            await Click("DemoThresholds");
            Check(m.ProposalThresholds.SequenceEqual([.4,.4]), "single demo threshold applies to both classes");
            await Click("LabelThresholds");
            await Click("ProposeImage");
            Check(editor.Proposals.Count == 2 && editor.Proposals.All(p => p.YoloModel == "v7.pt" && !v8.Contains(p.ProposalId)), "v7 shows its own proposals");
            this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex = 1;
            Check(editor.Proposals.Select(p => p.ProposalId).SequenceEqual(v8) && m.Store.LoadLatest(boxed).Instances.Count == 4, "back on v8 the old proposals return and labels are unchanged");
            await Press(Key.A, KeyModifiers.Shift);
            this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex = 0;
            Check(editor.Proposals.Count == 0, "v7 does not offer objects already accepted from v8");
            await Press(Key.Z, KeyModifiers.Control);
            this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex = 1;
            while (editor.Proposals.Count > 0) await Press(Key.X);
            await Press(Key.Right);
            var rejected = m.Store.LoadLatest(empty);
            Check(rejected.AnnotationVersion > 0 && !rejected.DesktopNegativeConfirmed && rejected.WorkingExport?.State == "incomplete" && Labels().Length == 1, "rejecting every proposal does not make a negative label");

            int requests = backend.Requests.Count;
            string question = "";
            confirmBatch = text => { question = text; return Task.FromResult(false); };
            await Click("ProposeDataset");
            Check(backend.Requests.Count == requests && question.Contains("YOK") && question.Contains("v8.pt"), "batch asks first, states the missing protection list and can be declined");
            confirmBatch = _ => Task.FromResult(true);
            string guard = Path.Combine(m.Paths.Root, ProtectedImages.File);
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(m.Paths.Read(third.Image)))).ToLowerInvariant();
            File.WriteAllText(guard, $"[\"{sha}\"]");
            await Click("ProposeDataset");
            Check(backend.Requests.Count == requests && modelMessage.Contains("4 korunan") && Revision(third) == 0, "no model runs on protected images");
            File.WriteAllText(guard, "[]");
            backend.Failures.Enqueue(new ModelWorkerException("crashed", "synthetic crash"));
            int loads = backend.Loads;
            await Click("ProposeDataset");
            Check(modelMessage.Contains("1 görüntü başarısız") && modelMessage.Contains("2 görüntü zaten işlenmişti") && backend.Loads == loads + 2, "a crash costs one image, finished images are skipped");
            await Click("ProposeDataset");
            Check(backend.Requests.Count == requests + 3 && modelMessage.Contains("3 görüntü zaten işlenmişti"), "only the failed image is repeated");
            await Click("ProposeDataset");
            Check(backend.Requests.Count == requests + 3 && modelMessage.Contains("4 görüntü zaten işlenmişti"), "the same model, thresholds and images are skipped");
            this.FindControl<Slider>("BumpThreshold")!.Value = .3;
            await Click("ProposeImage");
            Check(backend.Requests.Count == requests + 4, "another class threshold is a new job");

            backend.Hold = new();
            this.FindControl<Slider>("BumpThreshold")!.Value = .31;
            var running = Click("ProposeDataset");
            for (int n = 0; backend.Requests.Count == requests + 4 && n < 200; n++) await Task.Delay(10);
            Check(modelCancellation != null && this.FindControl<Button>("CancelProposals")!.IsVisible && this.FindControl<ProgressBar>("ProposalProgress")!.IsVisible, "progress and cancel are visible while running");
            this.FindControl<Button>("CancelProposals")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await modelTask; await running;
            Check(modelCancellation == null && modelMessage.StartsWith("İptal edildi") && m.HasActiveDataset, "cancel ends the job without closing the dataset");
            backend.Hold = null;
            int cancelled = backend.Requests.Count;
            await Click("ProposeDataset");
            Check(backend.Requests.Count == cancelled + 4, "a cancelled job continues later");
            foreach (var _ in Enumerable.Range(0, 5)) backend.Failures.Enqueue(new ModelWorkerException("gpu_memory", "synthetic"));
            backend.Failures.Clear();
            backend.Failures.Enqueue(new ModelWorkerException("model_sha256_mismatch", "synthetic mismatch"));
            this.FindControl<Slider>("BumpThreshold")!.Value = .32;
            await Click("ProposeDataset");
            Check(modelMessage.StartsWith("Durduruldu") && backend.Requests.Count == cancelled + 5, "a rejected model stops the whole job");

            await RequestOpenAsync(boxed);
            var filter = this.FindControl<ComboBox>("ReviewFilter")!;
            filter.SelectedItem = PendingFilter;
            await Settle();
            Check(visible.Count > 0 && visible.All(r => m.PendingCount(r) > 0) && !visible.Contains(boxed), "pending filter lists only images with waiting proposals");
            filter.SelectedIndex = 0;
            await Settle();
            await RequestOpenAsync(fourth);
            Check(editor.Proposals.Count > 0, "batch proposals are waiting on an unopened image");
            int labels = Labels().Length;
            await RequestCloseDataset();
            m.Load(path); RefreshList();
            Check(Labels().Length == labels && Revision(fourth) == 0 && m.PendingCount(m.Records[3]) > 0, "closing creates no label and proposals are still waiting after reopening");
            Check(m.PendingCount(m.Records[0]) == 0, "accepted proposals stay accepted after reopening");
            await RequestOpenAsync(m.Records[3]);
            m.ConfirmNegative();
            await Press(Key.Left);
            Check(m.Store.LoadLatest(fourth).DesktopNegativeConfirmed && Labels().Any(f => new FileInfo(f).Length == 0), "only Confirm no target objects makes a negative");
            Check(this.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).All(f => !f.Name.Contains("AcceptDataset")) &&
                this.FindControl<Button>("AcceptAll")!.Content!.ToString()!.Contains("Bu görüntüde"), "accept-all exists only for the open image");
        }
        catch (Exception ex) { results.Add("FAIL " + ex); }
        finally
        {
            Directory.CreateDirectory(Path.GetDirectoryName(log)!);
            File.WriteAllLines(log, results);
            allowClose = true;
            ((IClassicDesktopStyleApplicationLifetime)Avalonia.Application.Current!.ApplicationLifetime!).Shutdown(results.Any(line => line.StartsWith("FAIL ")) ? 1 : 0);
        }
    }
}
