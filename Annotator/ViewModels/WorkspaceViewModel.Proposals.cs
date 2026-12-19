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
        if (pending.Count == 0) { Message("Bu görüntüde bekleyen öneri yok"); return; }
        SelectProposal(pending[(pending.FindIndex(p => p.ProposalId == SelectedProposalId) + 1) % pending.Count].ProposalId);
        SelectedIndex = -1;
        Changed?.Invoke();
    }
    ModelProposal RequireProposal() => SelectedProposal ?? throw new InvalidOperationException("Önce bekleyen bir öneri seçin");

    void RequireSameImage(ModelProposal p)
    {
        using var stream = File.OpenRead(Paths.Read(Source!.Image));
        if (Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream)).ToLowerInvariant() != p.ImageSha256)
            throw new IOException("Öneri bu görüntü dosyasına ait değil");
    }

    void AfterDecision(int position, string text)
    {
        var left = CurrentPending;
        SelectProposal(left.Count == 0 ? "" : left[Math.Min(Math.Max(position, 0), left.Count - 1)].ProposalId);
        Message($"{text} · {left.Count} öneri bekliyor");
    }

    public void AcceptProposal()
    {
        var proposal = RequireProposal();
        RequireSameImage(proposal);
        int position = CurrentPending.FindIndex(p => p.ProposalId == proposal.ProposalId), index = -1;
        Edit(r => index = ProposalReview.Accept(r, proposal, ShowYoloPolygon));
        SelectedIndex = index;
        ActiveClass = proposal.ClassId;
        AfterDecision(position, "Öneri kabul edildi");
    }

    /// <summary>One undoable step. Later proposals that now duplicate an accepted object stay out.</summary>
    public void AcceptAllProposals()
    {
        var pending = CurrentPending;
        if (pending.Count == 0) throw new InvalidOperationException("Bu görüntüde bekleyen öneri yok");
        RequireSameImage(pending[0]);
        string chosen = ShowYoloPolygon ? SelectedProposalId : "";
        int accepted = 0;
        Edit(r =>
        {
            while (ProposalReview.Pending(r, proposalRuns[r.Identity], ProposalModel?.Sha256 ?? "", ProposalThresholds).FirstOrDefault() is {} next)
            { ProposalReview.Accept(r, next, next.ProposalId == chosen); accepted++; }
        });
        SelectedIndex = -1;
        AfterDecision(0, $"{accepted} öneri kabul edildi");
    }

    public void RejectProposal(bool removeBox)
    {
        var proposal = RequireProposal();
        int position = CurrentPending.FindIndex(p => p.ProposalId == proposal.ProposalId);
        bool hadBox = ProposalReview.SourceBox(Session!.Current, proposal) >= 0;
        if (removeBox && !hadBox) throw new InvalidOperationException("Bu önerinin kaldırılacak boş bir kaynak kutusu yok; reddetmek için X kullanın");
        Edit(r => ProposalReview.Reject(r, proposal, removeBox));
        SelectedIndex = -1;
        AfterDecision(position, removeBox ? "Öneri reddedildi ve kaynak kutu kaldırıldı" : hadBox ? "Öneri reddedildi, kaynak kutu duruyor" : "Öneri reddedildi");
    }

    public void ToggleProposalPolygon()
    {
        var proposal = RequireProposal();
        if (!proposal.HasSam || !proposal.HasYolo) { Message("Bu öneride tek poligon var: " + (proposal.HasSam ? "SAM" : "YOLO")); return; }
        ShowYoloPolygon = !ShowYoloPolygon;
        Message("Gösterilen poligon: " + (ShowYoloPolygon ? "YOLO" : "SAM"));
    }
}
