using LukkoTumbo.Core;

namespace Annotator.ViewModels;

public sealed partial class WorkspaceViewModel
{
    public static readonly double[] LabelingThresholds = [.15, .25];
    ProposalStore? proposalStore;
    public ProposalStore Proposals => proposalStore ??= new(Paths);
    // Stored runs per image and the latest saved record of those images. Both are only caches of disk state.
    Dictionary<string, List<ProposalRun>> proposalRuns = new(StringComparer.Ordinal);
    Dictionary<string, ImageRecord> proposalRecords = new(StringComparer.Ordinal);
    public DetectionModel? ProposalModel { get; private set; }
    public double[] ProposalThresholds { get; private set; } = [.. LabelingThresholds];
    public string SelectedProposalId { get; private set; } = "";
    public bool ShowYoloPolygon { get; private set; }

    void LoadProposals()
    {
        proposalRuns = new(StringComparer.Ordinal);
        proposalRecords = new(StringComparer.Ordinal);
        var keys = Proposals.RecordKeys();
        if (keys.Count == 0) return;
        foreach (var record in Records.Where(r => keys.Contains(RevisionStore.Key(r))))
        {
            var runs = Proposals.Load(record);
            if (runs.Count == 0) continue;
            proposalRuns[record.Identity] = runs;
            proposalRecords[record.Identity] = Store.LoadLatest(record);
        }
    }

    public void AddProposals(ImageRecord source, ProposalRun run)
    {
        if (!ByIdentity.ContainsKey(source.Identity)) return;
        if (!proposalRuns.TryGetValue(source.Identity, out var runs)) proposalRuns[source.Identity] = runs = [];
        runs.Add(run);
        pendingCounts.Remove(source.Identity);
        if (!proposalRecords.ContainsKey(source.Identity)) proposalRecords[source.Identity] = Store.LoadLatest(source);
        if (Source?.Identity == source.Identity) SelectFirstPending();
        Changed?.Invoke();
    }

    public void SetProposalModel(DetectionModel? model) { pendingCounts.Clear(); ProposalModel = model; SelectFirstPending(); Changed?.Invoke(); }
    public void SetProposalThresholds(double pothole, double speedBump)
    {
        ProposalThresholds = [Math.Clamp(Math.Round(pothole, 2), .05, .90), Math.Clamp(Math.Round(speedBump, 2), .05, .90)];
        pendingCounts.Clear();
        if (SelectedProposal == null) SelectFirstPending();
        Changed?.Invoke();
    }

    public List<ModelProposal> Pending(ImageRecord source)
    {
        if (!proposalRuns.TryGetValue(source.Identity, out var runs)) return [];
        var record = Session?.Current.Identity == source.Identity ? Session.Current : proposalRecords.GetValueOrDefault(source.Identity) ?? source;
        return ProposalReview.Pending(record, runs, ProposalModel?.Sha256 ?? "", ProposalThresholds);
    }
    public List<ModelProposal> CurrentPending => Source == null || Session == null ? [] : Pending(Source);
    // Counting reads annotation metadata, so every image is counted once per change.
    readonly Dictionary<string, int> pendingCounts = new(StringComparer.Ordinal);
    public int PendingCount(ImageRecord source)
    {
        if (!proposalRuns.ContainsKey(source.Identity)) return 0;
        if (Session?.Current.Identity == source.Identity) return Pending(source).Count;
        if (!pendingCounts.TryGetValue(source.Identity, out int count)) pendingCounts[source.Identity] = count = Pending(source).Count;
        return count;
    }
    public int PendingImages => proposalRuns.Keys.Count(id => ByIdentity.TryGetValue(id, out var r) && PendingCount(r) > 0);
    public ModelProposal? SelectedProposal => SelectedProposalId == "" ? null : CurrentPending.FirstOrDefault(p => p.ProposalId == SelectedProposalId);
    public ImageRecord LatestForProposals(ImageRecord source) =>
        JsonData.Copy(Session?.Current.Identity == source.Identity ? Session.Current : Store.LoadLatest(source));

    void KeepProposalSelection() { if (SelectedProposal == null) SelectFirstPending(); }
    void SelectFirstPending() => SelectProposal(CurrentPending.FirstOrDefault()?.ProposalId ?? "");
    public void SelectProposal(string id) { SelectedProposalId = id; ShowYoloPolygon = false; }
    public void NextProposal()
    {
        var pending = CurrentPending;
        if (pending.Count == 0) { Message("No pending proposals in this image"); return; }
        SelectProposal(pending[(pending.FindIndex(p => p.ProposalId == SelectedProposalId) + 1) % pending.Count].ProposalId);
        SelectedIndex = -1;
        Changed?.Invoke();
    }
    ModelProposal RequireProposal() => SelectedProposal ?? throw new InvalidOperationException("Select a pending proposal first");

    void RequireSameImage(ModelProposal p)
    {
        using var stream = File.OpenRead(Paths.Read(Source!.Image));
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant() != p.ImageSha256)
            throw new IOException("The proposal does not belong to this image file");
    }

    void AfterDecision(int position, string text)
    {
        var left = CurrentPending;
        SelectProposal(left.Count == 0 ? "" : left[Math.Min(Math.Max(position, 0), left.Count - 1)].ProposalId);
        Message($"{text} · pending: {left.Count}");
    }

    public void AcceptProposal()
    {
        var proposal = RequireProposal();
        RequireSameImage(proposal);
        int position = CurrentPending.FindIndex(p => p.ProposalId == proposal.ProposalId), index = -1;
        Edit(r => index = ProposalReview.Accept(r, proposal, ShowYoloPolygon, proposal.ClassId == 1 || PotholeBoxMode));
        SelectedIndex = index;
        ActiveClass = proposal.ClassId;
        AfterDecision(position, "Proposal accepted");
    }

    /// <summary>One undoable step. Later proposals that now duplicate an accepted object stay out.</summary>
    public void AcceptAllProposals()
    {
        var pending = CurrentPending;
        if (pending.Count == 0) throw new InvalidOperationException("No pending proposals in this image");
        RequireSameImage(pending[0]);
        string chosen = ShowYoloPolygon ? SelectedProposalId : "";
        int accepted = 0;
        Edit(r =>
        {
            while (ProposalReview.Pending(r, proposalRuns[r.Identity], ProposalModel?.Sha256 ?? "", ProposalThresholds).FirstOrDefault(p => p.ClassId == 1 || PotholeBoxMode || p.HasSam || p.HasYolo) is {} next)
            { ProposalReview.Accept(r, next, next.ProposalId == chosen, next.ClassId == 1 || PotholeBoxMode); accepted++; }
        });
        SelectedIndex = -1;
        AfterDecision(0, $"Proposals accepted: {accepted}");
    }

    public void RejectProposal(bool removeBox)
    {
        var proposal = RequireProposal();
        int position = CurrentPending.FindIndex(p => p.ProposalId == proposal.ProposalId);
        bool hadBox = ProposalReview.SourceBox(Session!.Current, proposal) >= 0;
        if (removeBox && !hadBox) throw new InvalidOperationException("This proposal has no empty source box to remove; press X to reject it");
        Edit(r => ProposalReview.Reject(r, proposal, removeBox));
        SelectedIndex = -1;
        AfterDecision(position, removeBox ? "Proposal rejected and source box removed" : hadBox ? "Proposal rejected, source box kept" : "Proposal rejected");
    }

    public void ToggleProposalPolygon()
    {
        var proposal = RequireProposal();
        if (!proposal.HasSam || !proposal.HasYolo) { Message("This proposal has only one polygon: " + (proposal.HasSam ? "SAM" : "YOLO")); return; }
        ShowYoloPolygon = !ShowYoloPolygon;
        Message("Shown polygon: " + (ShowYoloPolygon ? "YOLO" : "SAM"));
    }
}
