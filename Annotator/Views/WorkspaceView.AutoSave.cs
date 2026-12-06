using Avalonia.Controls;
using Avalonia.Threading;

namespace Annotator.Views;
public partial class WorkspaceView
{
    DateTime autoSavedUntil;
    string lastAutoSaveDetail="";
    long saveStatusGeneration;
    string ToolbarSaveState=>Model.IsSaving?"Saving...":Model.SaveFeedback=="Save failed"?"Save failed":
        (Model.Session?.Dirty==true||editor.IsInteracting)?"Unsaved changes":autoSavedUntil>DateTime.UtcNow?"Auto-saved ✓":"Saved";

    // All navigation/close entry points share this serialized gate. The worker
    // receives a copied record; the UI session is adopted only after JSON commit.
    async Task<bool> SavePendingAsync()
    {
        if(busy||prompting)return false;
        if(editor.IsInteracting){Model.Message("Finish the polygon or cancel the active tool before leaving this image");return false;}
        if(Model.Session?.Dirty!=true)return true;
        var focused=TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        busy=true;IsEnabled=false;editor.IsEnabled=false;Update();
        try
        {
            Model.Reviewer=this.FindControl<TextBox>("Reviewer")!.Text??"";
            await Model.SaveAsync(false);
            lastAutoSaveDetail=Model.SaveFeedback;autoSavedUntil=DateTime.UtcNow.AddSeconds(2);
            long generation=++saveStatusGeneration;
            DispatcherTimer.RunOnce(()=>{if(generation==saveStatusGeneration)Update();},TimeSpan.FromSeconds(2.1));
            RefreshList();return true;
        }
        catch(Exception){return false;} // Model retains edits, failure detail and Retry Save state.
        finally{busy=false;IsEnabled=true;editor.IsEnabled=true;focused?.Focus();Update();}
    }
}
