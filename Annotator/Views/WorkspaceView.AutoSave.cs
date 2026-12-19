using Avalonia.Controls;
using Avalonia.Threading;
using Annotator.ViewModels;

namespace Annotator.Views;

public partial class WorkspaceView
{
    DateTime autoSavedUntil;
    string lastAutoSaveDetail = "";
    string lastAutomaticStatus = "";
    long saveStatusGeneration;
    string ToolbarSaveState => Model.IsSaving ? "Saving..." : Model.SaveFeedback == "Save failed" ? "Save failed" :
        Model.Session?.Dirty == true || editor.IsInteracting ? "Unsaved changes" :
        autoSavedUntil > DateTime.UtcNow ? lastAutomaticStatus : Model.SaveState;

    async Task<bool> SavePendingAsync()
    {
        if (busy || prompting) return false;
        if (editor.IsInteracting)
        {
            Model.Message("Finish the polygon or cancel the active tool before leaving this image");
            return false;
        }
        if (!Model.HasSaveCandidate) return true;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        busy = true;
        IsEnabled = false;
        editor.IsEnabled = false;
        Update();
        try
        {
            Model.Reviewer = this.FindControl<TextBox>("Reviewer")!.Text ?? "";
            var outcome = await Model.SaveAsync();
            if (outcome != SaveOutcome.NoChanges)
            {
                lastAutomaticStatus = outcome switch
                {
                    SaveOutcome.OutputUpdated => "Auto-saved ✓ — Output updated",
                    SaveOutcome.OutputCurrent => "Saved — Output already current",
                    _ => "Draft saved — Output pending"
                };
                lastAutoSaveDetail = Model.Status;
                autoSavedUntil = DateTime.UtcNow.AddSeconds(2);
                long generation = ++saveStatusGeneration;
                DispatcherTimer.RunOnce(() => { if (generation == saveStatusGeneration) Update(); }, TimeSpan.FromSeconds(2.1));
                if (outcome != SaveOutcome.OutputCurrent) RefreshList();
            }
            return true;
        }
        catch (Exception) { return false; }
        finally
        {
            busy = false;
            IsEnabled = true;
            editor.IsEnabled = true;
            focused?.Focus();
            Update();
        }
    }
}
