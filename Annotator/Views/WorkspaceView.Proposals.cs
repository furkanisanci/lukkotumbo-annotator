using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Annotator.Services;
using Annotator.ViewModels;
using LukkoTumbo.Core;

namespace Annotator.Views;

public partial class WorkspaceView
{
    const string PendingFilter = "Pending proposals";
    IModelBackend? modelBackend;
    string? backendOverride;
    string? BackendFolder => backendOverride ?? RuntimeWorkspace.BackendRoot(Model.Paths);
    Func<IModelBackend>? createBackend;
    CancellationTokenSource? modelCancellation;
    Task modelTask = Task.CompletedTask;
    List<DetectionModel> detectionModels = [];
    ProposalProgress? modelProgress;
    string modelMessage = "";
    bool modelControls;

    void SetupProposals()
    {
        var pothole = this.FindControl<Slider>("PotholeThreshold")!;
        var bump = this.FindControl<Slider>("BumpThreshold")!;
        void Thresholds(double[] values) { modelControls = true; pothole.Value = values[0]; bump.Value = values[1]; modelControls = false; Model.SetProposalThresholds(values[0], values[1]); }
        Thresholds(WorkspaceViewModel.LabelingThresholds);
        foreach (var slider in new[] { pothole, bump })
            slider.PropertyChanged += (_, e) =>
            {
                if (!modelControls && e.Property == Avalonia.Controls.Primitives.RangeBase.ValueProperty) Model.SetProposalThresholds(pothole.Value, bump.Value);
            };
        this.FindControl<ComboBox>("ModelSelector")!.SelectionChanged += (_, _) =>
        {
            if (modelControls) return;
            int index = this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex;
            Model.SetProposalModel(index >= 0 && index < detectionModels.Count ? detectionModels[index] : null);
        };
        foreach (string name in new[] { "SourceBoxes", "SourceYolo" }) this.FindControl<CheckBox>(name)!.IsCheckedChanged += (_, _) => Update();
        void Click(string name, Action action) => this.FindControl<Button>(name)!.Click += (_, _) => { Decide(action); editor.Focus(); };
        Click("DemoThresholds", () => Thresholds(Model.ProposalModel?.DemoThresholds ?? throw new InvalidOperationException("The selected model JSON has no demo threshold")));
        Click("LabelThresholds", () => Thresholds(WorkspaceViewModel.LabelingThresholds));
        Click("ProposeImage", () => { if (Model.Source is {} source) modelTask = RunProposals([source]); });
        Click("ProposeDataset", () => { if (Model.Records.Count > 0) modelTask = RunProposals(Model.Records); });
        this.FindControl<Button>("CancelProposals")!.Click += (_, _) => modelCancellation?.Cancel();
        Click("AcceptProposal", Model.AcceptProposal);
        Click("RejectProposal", () => Model.RejectProposal(false));
        Click("RejectBox", () => Model.RejectProposal(true));
        Click("SwapPolygon", Model.ToggleProposalPolygon);
        Click("AcceptAll", Model.AcceptAllProposals);
        Click("NextProposal", Model.NextProposal);
        RefreshModels();
    }

    void RefreshModels()
    {
        string? current = Model.ProposalModel?.File;
        try { detectionModels = BackendFolder is string root ? ModelCatalog.List(new PathPolicy(root)) : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { detectionModels = []; modelMessage = ex.Message; }
        var chosen = detectionModels.FirstOrDefault(m => m.File == current) ?? ModelCatalog.Default(detectionModels);
        var selector = this.FindControl<ComboBox>("ModelSelector")!;
        modelControls = true;
        selector.ItemsSource = detectionModels.Select(m => m.ToString()).ToList();
        selector.SelectedIndex = chosen == null ? -1 : detectionModels.IndexOf(chosen);
        modelControls = false;
        Model.SetProposalModel(chosen);
    }

    bool WorkerAvailable()
    {
        if (createBackend != null) return true;
        try { return BackendFolder is string root && ModelWorker.Available(new PathPolicy(root)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    static string Number(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);

    // Runs beside normal annotation work: results go to the proposal store, never into the open record.
    async Task RunProposals(IReadOnlyList<ImageRecord> sources)
    {
        if (modelCancellation != null) return;
        bool boxes = this.FindControl<CheckBox>("SourceBoxes")!.IsChecked == true, yolo = this.FindControl<CheckBox>("SourceYolo")!.IsChecked == true;
        if (!boxes && !yolo) { Model.Message("Select at least one proposal source"); return; }
        if (yolo && Model.ProposalModel == null) { Model.Message("Select a model for YOLO"); return; }
        if (yolo && Model.ProposalModel!.Error != "") { Model.Message(Model.ProposalModel.Error); return; }
        RefreshProtection();
        var cancellation = modelCancellation = new();
        modelMessage = "";
        string manifest = Model.ManifestPath;
        var options = new ProposalOptions(Model.ProposalModel, boxes, yolo, [.. Model.ProposalThresholds]);
        Update();
        try
        {
            modelBackend ??= createBackend?.Invoke() ?? new ModelWorker(new PathPolicy(BackendFolder ?? throw new IOException("No model backend selected")));
            var result = await new ProposalRunner(Model.Paths, Model.Proposals, modelBackend).Run(sources, Model.LatestForProposals, options,
                p => { modelProgress = p; Update(); },
                (source, run) => { if (Model.ManifestPath == manifest) Model.AddProposals(source, run); }, cancellation.Token);
            modelMessage = $"Done. Proposals: {result.Proposals}" + (result.Skipped > 0 ? $", already processed: {result.Skipped}" : "") +
                (result.Protected > 0 ? $", protected: {result.Protected}" : "") + (result.Failed > 0 ? $", failed: {result.Failed} ({result.Message})" : "");
        }
        catch (OperationCanceledException) { modelMessage = $"Cancelled. Finished images kept: {modelProgress?.Done ?? 0}"; }
        catch (Exception ex) { modelMessage = "Stopped: " + ex.Message; }
        finally
        {
            modelCancellation = null;
            modelProgress = null;
            cancellation.Dispose();
            if (Model.HasActiveDataset) RefreshList();
            Model.Message(modelMessage);
        }
    }

    async Task StopModelsAsync()
    {
        modelCancellation?.Cancel();
        await modelTask;
    }

    void DisposeModels()
    {
        modelCancellation?.Cancel();
        modelBackend?.Dispose();
        modelBackend = null;
    }

    void Decide(Action action) => Safe(() =>
    {
        try { action(); }
        catch (InvalidOperationException ex) { Model.Message(ex.Message); }
    });

    bool OnProposalKey(KeyEventArgs e)
    {
        bool shift = e.KeyModifiers == KeyModifiers.Shift;
        if (!shift && e.KeyModifiers != KeyModifiers.None) return false;
        switch (e.Key)
        {
            case Key.A: Decide(shift ? Model.AcceptAllProposals : Model.AcceptProposal); return true;
            case Key.X: Decide(() => Model.RejectProposal(shift)); return true;
            case Key.M when !shift: Decide(Model.ToggleProposalPolygon); return true;
            default: return false;
        }
    }

    static string SourceText(ModelProposal p) => p.Source switch
    {
        ModelProposal.ExistingBox => "Box + SAM", ModelProposal.Yolo => "YOLO + SAM", ModelProposal.ManualBox => "Manual box + SAM", _ => "Selected object + SAM"
    };

    void UpdateProposals()
    {
        bool running = modelCancellation != null, open = Model.Session != null, editable = open && !busy && !prompting;
        bool boxes = this.FindControl<CheckBox>("SourceBoxes")!.IsChecked == true, yolo = this.FindControl<CheckBox>("SourceYolo")!.IsChecked == true;
        var model = Model.ProposalModel;
        bool ready = WorkerAvailable() && !running && !busy && !prompting && (boxes || yolo) && (!yolo || model is { Error: "" });
        var pending = Model.CurrentPending;
        var selected = Model.SelectedProposal;
        editor.Proposals = pending;
        editor.SelectedProposal = Model.SelectedProposalId;
        editor.ShowYoloPolygon = Model.ShowYoloPolygon;
        this.FindControl<TextBlock>("ModelInfo")!.Text = model == null
            ? detectionModels.Count == 0 ? "No model with a matching .json in models\\" : "Select a model"
            : model.Error != "" ? model.Error : $"{model.File} · input {model.Imgsz}";
        this.FindControl<ComboBox>("ModelSelector")!.IsEnabled = !running;
        foreach (string name in new[] { "SourceBoxes", "SourceYolo" }) this.FindControl<CheckBox>(name)!.IsEnabled = !running;
        foreach (string name in new[] { "PotholeThreshold", "BumpThreshold" }) this.FindControl<Slider>(name)!.IsEnabled = !running;
        this.FindControl<TextBlock>("PotholeThresholdText")!.Text = ModelCatalog.ClassNames[0] + " " + Number(Model.ProposalThresholds[0]);
        this.FindControl<TextBlock>("BumpThresholdText")!.Text = ModelCatalog.ClassNames[1] + " " + Number(Model.ProposalThresholds[1]);
        this.FindControl<Button>("DemoThresholds")!.IsEnabled = !running && model?.DemoThresholds != null;
        this.FindControl<Button>("LabelThresholds")!.IsEnabled = !running;
        this.FindControl<Button>("ProposeImage")!.IsEnabled = ready && open;
        this.FindControl<Button>("ProposeDataset")!.IsEnabled = ready && Model.Records.Count > 0;
        this.FindControl<Button>("CancelProposals")!.IsVisible = running;
        var bar = this.FindControl<ProgressBar>("ProposalProgress")!;
        bar.IsVisible = running;
        bar.Maximum = Math.Max(1, modelProgress?.Total ?? 1);
        bar.Value = modelProgress?.Done ?? 0;
        this.FindControl<TextBlock>("ProposalStatus")!.Text = running
            ? modelProgress is { } p ? $"{p.Done} / {p.Total} images · proposals: {p.Proposals}" + (p.Skipped > 0 ? $" · skipped: {p.Skipped}" : "") +
                (p.Protected > 0 ? $" · protected: {p.Protected}" : "") + (p.Failed > 0 ? $" · failed: {p.Failed}" : "") + (p.Message != "" ? "\n" + p.Message : "") : "Starting..."
            : !WorkerAvailable() ? "No model worker. Select the Detector folder with Dataset → MobileSAM backend." : modelMessage;
        this.FindControl<TextBlock>("ProtectionNotice")!.Text = protectionNotice;
        this.FindControl<TextBlock>("ProtectionNotice")!.IsVisible = protectionNotice != "";
        this.FindControl<TextBlock>("ProposalCount")!.Text = open ? $"Pending in this image: {pending.Count}\nImages with pending proposals: {Model.PendingImages}" : "";
        this.FindControl<TextBlock>("ProposalInfo")!.Text = selected == null ? pending.Count > 0 ? "Click a proposal to select it" : "" :
            $"Selected: {selected.ClassId}: {Model.Classes[selected.ClassId].Name}\nSource: {SourceText(selected)}" +
            (selected.YoloScore is {} y ? $"\nYOLO score {Number(y)} (threshold {Number(selected.Threshold ?? 0)})" : "") + (selected.SamScore is {} s ? $"\nSAM score {Number(s)}" : "") +
            (selected.ClassId == 1 || Model.PotholeBoxMode ? "\nGeometry: Box" : $"\nPolygon: {(Model.ShowYoloPolygon || !selected.HasSam ? "YOLO" : "SAM")}") +
            (selected.Source == ModelProposal.ManualObject && ProposalReview.SourceBox(Model.Session!.Current, selected) < 0 ? "\nAccepting replaces the polygon of the selected object." : "");
        foreach (string name in new[] { "AcceptProposal", "RejectProposal" }) this.FindControl<Button>(name)!.IsEnabled = editable && selected != null;
        this.FindControl<Button>("SwapPolygon")!.IsEnabled = editable && !Model.PotholeBoxMode && selected is { ClassId: 0, HasSam: true, HasYolo: true };
        this.FindControl<Button>("RejectBox")!.IsEnabled = editable && selected != null && ProposalReview.SourceBox(Model.Session!.Current, selected) >= 0;
        foreach (string name in new[] { "AcceptAll", "NextProposal" }) this.FindControl<Button>(name)!.IsEnabled = editable && pending.Count > 0;
    }

    string protectionNotice = "";
    void RefreshProtection() => protectionNotice = ProtectedImages.Load(Model.Paths).Notice;

    // "SAM: draw box" and "SAM: selected object" also produce a stored proposal instead of an annotation.
    async Task Propose(double[] box, bool selectedObject)
    {
        if (!RuntimeWorkspace.SamAvailable(Model.Paths)) { Model.Message(RuntimeWorkspace.SamStatus(Model.Paths)); return; }
        if (busy || Model.Session == null || Model.Source == null) return;
        busy = true; list.IsEnabled = false; editor.IsEnabled = false;
        var session = Model.Session; var source = Model.Source; var record = JsonData.Copy(session.Current);
        int selected = selectedObject ? Model.SelectedIndex : -1;
        Model.Message("MobileSAM is running on this computer; editing is disabled until it finishes");
        try
        {
            string sha = await Task.Run(() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Model.Paths.Read(source.Image)))).ToLowerInvariant());
            var protection = ProtectedImages.Load(Model.Paths);
            if (protection.Blocks(sha)) { Model.Message(protection.Error != "" ? protection.Error : "This image is on the protected list; SAM was not run"); return; }
            var target = selected >= 0 ? record.Instances[selected] : null;
            int cid = target?.ClassId ?? Model.ActiveClass;
            var backend = new PathPolicy(RuntimeWorkspace.BackendRoot(Model.Paths)!);
            var result = await new SamJobService(Model.Paths, backend.Root).Propose(record, box, cid);
            if (Model.Session != session) throw new IOException("Image changed while SAM was running");
            if (!Polygon.Valid(result.PolygonPoints)) throw new InvalidDataException("SAM produced no polygon for this box");
            string samSha = await Task.Run(() => { using var s = File.OpenRead(backend.Read("models/mobile_sam.pt")); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s)).ToLowerInvariant(); });
            var metrics = result.AdditionalMetadata!["geometry_metrics"];
            var proposal = new ModelProposal
            {
                ProposalId = "manual-" + Guid.NewGuid().ToString("N"), ImageSha256 = sha, Source = selectedObject ? ModelProposal.ManualObject : ModelProposal.ManualBox,
                TargetInstanceId = target?.InstanceId ?? "", ClassId = cid, Box = box, SamPolygon = result.PolygonPoints, GeometryMetrics = metrics,
                SamScore = metrics.TryGetProperty("sam_score", out var score) && score.ValueKind == System.Text.Json.JsonValueKind.Number ? score.GetDouble() : null,
                SamModelSha256 = samSha, ConverterVersion = metrics.GetProperty("version").GetString()!,
                RawMask = result.AdditionalMetadata["raw_mask"].GetString()!, RawOverlay = result.AdditionalMetadata["raw_overlay"].GetString()!
            };
            var run = new ProposalRun { ImageSha256 = sha, Kind = "manual", Proposals = [proposal] };
            await Task.Run(() => Model.Proposals.Save(source, run));
            if (record.AdditionalMetadata?.ContainsKey("sam_failure") == true) Model.Edit(r => r.AdditionalMetadata?.Remove("sam_failure"));
            Model.AddProposals(source, run);
            Model.SelectProposal(proposal.ProposalId);
            Model.Message("SAM proposal ready: A accept, X reject. It is not a label until accepted.");
        }
        catch (Exception e) { Model.MarkSamFailure(e.Message); Model.Message("SAM failed; existing geometry preserved. Manual correction is available; Ctrl+S saves the failure draft. " + e.Message); }
        finally { busy = false; list.IsEnabled = true; editor.IsEnabled = true; Update(); editor.Focus(); }
    }
}
