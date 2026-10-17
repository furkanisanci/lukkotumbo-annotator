using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Annotator.Services;
using Annotator.ViewModels;
using LukkoTumbo.Core;

namespace Annotator.Views;
public partial class WorkspaceView : UserControl
{
    public sealed record ImageListRow(string Title,string Details);
    public WorkspaceViewModel Model { get; }
    readonly AnnotationEditor editor;
    readonly ListBox list;
    List<ImageRecord> visible=[];
    readonly Dictionary<string,ImageRecord> localStates=[];
    bool loading,busy,prompting,allowClose;
    public WorkspaceView():this([]){}
    public WorkspaceView(string[] args,string? root=null)
    {
        AvaloniaXamlLoader.Load(this);
        Model=new(root??Environment.CurrentDirectory);
        editor=this.FindControl<AnnotationEditor>("Editor")!;editor.Workspace=Model;
        list=this.FindControl<ListBox>("ImageList")!;
        var classes=this.FindControl<ComboBox>("ClassSelector")!;classes.ItemsSource=Model.Classes.Select(c=>$"{c.Id}: {c.Name}").ToList();classes.SelectedIndex=0;
        var manifest=this.FindControl<TextBox>("ManifestPath")!;
        string initial="datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json";
        if(args.Contains("--v11-ui-tests"))initial="datasets/staging/annotator-m21b-20261017/desktop-pilot-manifest-final.json";
        int arg=Array.IndexOf(args,"--manifest");if(!args.Contains("--v11-ui-tests")&&arg>=0&&arg+1<args.Length)initial=args[arg+1];manifest.Text=initial;
        void button(string name,Action action)=>this.FindControl<Button>(name)!.Click+=(_,_)=>Safe(action);
        button("OpenManifest",()=>{Model.Load(manifest.Text??"");localStates.Clear();RefreshList();if(visible.Count>0)list.SelectedIndex=0;});
        button("Previous",()=>Navigate(-1));button("Next",()=>Navigate(1));button("Fit",editor.FitImage);
        button("Undo",Model.Undo);button("Redo",Model.Redo);button("NewPolygon",editor.BeginPolygon);
        button("SelectMode",editor.CancelDrawing);button("DeletePolygon",Model.DeleteSelected);
        button("Masks",()=>{editor.ShowMasks=!editor.ShowMasks;editor.InvalidateVisual();});
        button("Boxes",()=>{editor.ShowBoxes=!editor.ShowBoxes;editor.InvalidateVisual();});
        button("SetClass",()=>Model.ChangeClass(Model.Classes[classes.SelectedIndex].Id));
        classes.SelectionChanged+=(_,_)=>{if(classes.SelectedIndex>=0)Model.ActiveClass=Model.Classes[classes.SelectedIndex].Id;};
        button("Draft",()=>Save(false));button("Approve",()=>Save(true));button("Corrected",Model.Corrected);button("Reject",Model.Reject);
        button("SamBox",()=>{editor.Mode="sam-box";editor.Focus();Model.Message("Draw a box around one object; result will remain pending_review");});
        this.FindControl<Button>("SamSelected")!.Click+=async(_,_)=>{
            if(Model.Session==null||Model.SelectedIndex<0){Model.Message("Select an existing source box first");return;}
            var obj=Model.Session.Current.Instances[Model.SelectedIndex];
            double[] box=obj.BoxPrompt;
            if(obj.PolygonPoints.Count>=3){var b=Polygon.Bounds(obj.PolygonPoints);box=[b[0]*Model.Session.Current.Width,b[1]*Model.Session.Current.Height,b[2]*Model.Session.Current.Width,b[3]*Model.Session.Current.Height];}
            await Propose(box);
        };
        editor.BoxRequested+=async box=>await Propose(box);
        this.FindControl<TextBox>("Search")!.TextChanged+=(_,_)=>RefreshList();
        var reviewFilter=this.FindControl<ComboBox>("ReviewFilter")!;
        reviewFilter.ItemsSource=new[]{"All statuses","pending_review","reviewed","quarantined","needs_correction","rejected","corrected","approved_for_training"};reviewFilter.SelectedIndex=0;
        reviewFilter.SelectionChanged+=(_,_)=>RefreshList();
        this.FindControl<Slider>("MaskOpacitySlider")!.PropertyChanged+=(_,e)=>{if(e.Property==Avalonia.Controls.Primitives.RangeBase.ValueProperty){editor.MaskOpacity=this.FindControl<Slider>("MaskOpacitySlider")!.Value;editor.InvalidateVisual();}};
        this.FindControl<TextBox>("Reviewer")!.TextChanged+=(_,_)=>Update();
        list.SelectionChanged+=(_,_)=>{
            if(loading||list.SelectedIndex<0||list.SelectedIndex>=visible.Count)return;
            var target=visible[list.SelectedIndex];RestoreSelection();RequestOpen(target);
        };
        Model.Changed+=Update;
        editor.StateChanged+=Update;
        AddHandler(InputElement.KeyDownEvent,OnWorkspaceKey,RoutingStrategies.Tunnel,true);
        // Flyouts have a separate visual root, so their events do not tunnel
        // through WorkspaceView. Register the same dispatcher at both roots.
        (manifest.Parent as Control)?.AddHandler(InputElement.KeyDownEvent,OnWorkspaceKey,RoutingStrategies.Tunnel,true);
        (this.FindControl<Button>("Masks")!.Parent as Control)?.AddHandler(InputElement.KeyDownEvent,OnWorkspaceKey,RoutingStrategies.Tunnel,true);
        AttachedToVisualTree+=(_,_)=>{
            Safe(()=>{if(File.Exists(Model.Paths.Read(initial))){Model.Load(initial);RefreshList();if(visible.Count>0)list.SelectedIndex=0;}});
            if(TopLevel.GetTopLevel(this) is Window window)window.Closing+=async(_,e)=>{if(!allowClose&&(busy||editor.IsInteracting||Model.Session?.Dirty==true)){e.Cancel=true;if(busy||editor.IsInteracting){Model.Message("Finish or cancel the active tool before closing");return;}if(await ConfirmSave()){allowClose=true;window.Close();}}};
            if(args.Contains("--ui-smoke"))DispatcherTimer.RunOnce(RunSmoke,TimeSpan.FromSeconds(2));
            if(args.Contains("--v11-ui-tests"))DispatcherTimer.RunOnce(RunUiTests,TimeSpan.FromSeconds(2));
        };
        Update();
    }
    void Safe(Action action){try{if(!busy&&!prompting)action();}catch(Exception ex){if(!Model.Status.StartsWith("Save failed"))Model.Message(ex.GetType().Name+": "+ex.Message);}Update();}
    public static string Effective(ImageRecord r)=>r.ReviewStatus=="rejected"?"rejected":r.Quarantined?"quarantined":r.CorrectionRequired?"needs_correction":r.ReviewStatus;
    string RowStatus(ImageRecord r)=>Effective(localStates.GetValueOrDefault(r.Identity)??r);
    void OnWorkspaceKey(object? sender,KeyEventArgs e)
    {
        bool ctrl=e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if(ctrl&&e.Key==Key.S){e.Handled=true;if(busy||prompting)Model.Message("Save unavailable while an operation or dialog is active");else Safe(()=>Save(false));return;}
        if(busy||prompting)return;
        var focused=TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if(IsInput(focused))return;
        if(e.Key==Key.Escape){editor.CancelDrawing();Update();e.Handled=true;return;}
        if(editor.IsInteracting)return;
        if(ctrl){if(e.Key==Key.Z){Safe(Model.Undo);e.Handled=true;}else if(e.Key==Key.Y){Safe(Model.Redo);e.Handled=true;}return;}
        switch(e.Key)
        {
            case Key.Left:Navigate(-1);e.Handled=true;break;
            case Key.Right:Navigate(1);e.Handled=true;break;
            case Key.F:editor.FitImage();e.Handled=true;break;
            case Key.N:editor.BeginPolygon();Update();e.Handled=true;break;
            case Key.Delete:Safe(Model.DeleteSelected);e.Handled=true;break;
            case Key.D1:case Key.D2:Safe(()=>Model.ChangeClass(e.Key==Key.D1?0:1));e.Handled=true;break;
            case Key.O:editor.ShowMasks=!editor.ShowMasks;editor.InvalidateVisual();e.Handled=true;break;
        }
    }
    static bool IsInput(IInputElement? input)
    {
        if(input is not Avalonia.Visual v)return false;
        return v.GetVisualAncestors().Prepend(v).Any(x=>x is TextBox or ComboBox or Avalonia.Controls.Primitives.RangeBase or Avalonia.Controls.Primitives.ToggleButton || x is Avalonia.Controls.Primitives.SelectingItemsControl && x is not ListBox);
    }
    void RefreshList()
    {
        string filter=this.FindControl<TextBox>("Search")!.Text??"";
        string status=this.FindControl<ComboBox>("ReviewFilter")?.SelectedItem as string??"All statuses";
        visible=Model.Records.Where(r=>r.Display.Contains(filter,StringComparison.OrdinalIgnoreCase)&&(status=="All statuses"||RowStatus(r)==status)).ToList();
        loading=true;list.ItemsSource=visible.Select(r=>new ImageListRow($"{(RowStatus(r)=="quarantined"?"◇":"•")} {r.SourceImageId.Split(".rf.")[0]} · {RowStatus(r)}",r.Identity)).ToList();loading=false;
        RestoreSelection();Update();
    }
    void Navigate(int delta)
    {if(editor.IsInteracting||busy||prompting){Model.Message("Finish or cancel the active tool before navigating");return;}int current=Model.Source==null?-1:visible.IndexOf(Model.Source);int i=current<0?(delta>0?0:visible.Count-1):current+delta;if(i>=0&&i<visible.Count)RequestOpen(visible[i]);}
    void RestoreSelection(){loading=true;list.SelectedIndex=Model.Source==null?-1:visible.IndexOf(Model.Source);loading=false;}
    async void RequestOpen(ImageRecord target)
    {
        if(target==Model.Source)return;
        if(busy||prompting||editor.IsInteracting){Model.Message("Finish or cancel the active tool before navigating");RestoreSelection();return;}
        if(Model.Session?.Dirty==true&&!await ConfirmSave()){RestoreSelection();return;}
        Safe(()=>{Model.Open(target);editor.OpenImage(Model.Paths.Read(Model.Session!.Current.Image));editor.Focus();});RestoreSelection();Update();
    }
    async Task<bool> ConfirmSave()
    {
        if(prompting)return false;
        prompting=true;
        try
        {
            if(TopLevel.GetTopLevel(this) is not Window owner)return false;
            var dialog=new Window{Title="Unsaved changes",Width=420,Height=175,CanResize=false,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var save=new Button{Content="Save Draft"};var cancel=new Button{Content="Cancel"};
            dialog.Content=new StackPanel{Margin=new Thickness(20),Spacing=15,Children={new TextBlock{Text="Save Draft before leaving this image?"},new StackPanel{Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=12,Children={save,cancel}}}};
            save.Click+=(_,_)=>dialog.Close(true);cancel.Click+=(_,_)=>dialog.Close(false);
            if(!await dialog.ShowDialog<bool>(owner))return false;
            try{Save(false);return Model.Session?.Dirty!=true;}catch{return false;}
        }
        finally{prompting=false;Update();}
    }
    void Save(bool approve)
    {Model.Reviewer=this.FindControl<TextBox>("Reviewer")!.Text??"";Model.Save(approve);RefreshList();}
    async Task Propose(double[] box)
    {
        if(busy||Model.Session==null)return;
        busy=true;list.IsEnabled=false;var session=Model.Session;var record=session.Current;int selected=Model.SelectedIndex;
        Model.Message("MobileSAM running locally — draft edits disabled until result");editor.IsEnabled=false;
        try
        {
            int cid=selected>=0&&selected<record.Instances.Count?record.Instances[selected].ClassId:Model.ActiveClass;
            var proposal=await new SamJobService(Model.Paths).Propose(record,box,cid);
            if(Model.Session!=session)throw new IOException("Image changed while SAM was running");
            Model.Edit(r=>{if(selected>=0&&selected<r.Instances.Count&&r.Instances[selected].PolygonPoints.Count==0){proposal.OriginalAnnotation=r.Instances[selected].OriginalAnnotation;proposal.OriginalClass=r.Instances[selected].OriginalClass;r.Instances[selected]=proposal;}else r.Instances.Add(proposal);if(proposal.RequiresCorrection){r.CorrectionRequired=true;r.CorrectionBaseline=WorkspaceViewModel.GeometryFingerprint(r);}});
            Model.Message("MobileSAM proposal added — pending_review; not approved");
        }
        catch(Exception e){Model.Message(e.Message);}
        finally{busy=false;list.IsEnabled=true;editor.IsEnabled=true;Update();}
    }
    void Update()
    {
        var selector=this.FindControl<ComboBox>("ClassSelector")!;
        selector.SelectedIndex=Model.Classes.FindIndex(c=>c.Id==Model.ActiveClass);
        this.FindControl<TextBlock>("Status")!.Text=Model.Status;
        this.FindControl<TextBlock>("SaveStatus")!.Text=Model.SaveFeedback=="Save failed"?"Save failed · Unsaved changes":Model.SaveState;
        this.FindControl<TextBlock>("ManifestName")!.Text=Path.GetFileName(this.FindControl<TextBox>("ManifestPath")!.Text??"");
        ToolTip.SetTip(this.FindControl<TextBlock>("ManifestName")!,this.FindControl<TextBox>("ManifestPath")!.Text);
        var r=Model.Session?.Current;
        if(r!=null)localStates[r.Identity]=r;
        var correction=r?.QuarantineReasons.Where(x=>x.Contains("correction",StringComparison.OrdinalIgnoreCase)).ToList()??[];
        this.FindControl<TextBlock>("RecordInfo")!.Text=r==null?"No image loaded":$"Source: {r.DatasetSource.Split('/')[0]}\nHuman: {r.HumanReviewStatus}\nEffective: {Effective(r)}\nSplit / quarantine: {(r.Quarantined?string.Join("; ",r.QuarantineReasons.Except(correction)).Replace('_',' '):"none")}\nCorrection: {(r.CorrectionRequired?"Polygon correction required; "+string.Join("; ",correction).Replace('_',' '):"none")}\n{r.Instances.Count} instances";
        ToolTip.SetTip(this.FindControl<TextBlock>("RecordInfo")!,r==null?"":$"{r.Identity}\n{string.Join("; ",r.QuarantineReasons)}");
        bool selected=r!=null&&Model.SelectedIndex>=0&&Model.SelectedIndex<r.Instances.Count;
        var instance=selected?r!.Instances[Model.SelectedIndex]:null;
        this.FindControl<TextBlock>("InstanceInfo")!.Text=instance==null?"No instance selected":$"Instance {Model.SelectedIndex+1}\n{instance.ClassId}: {Model.Classes.Single(c=>c.Id==instance.ClassId).Name}\n{instance.PolygonPoints.Count} vertices";
        foreach(var name in new[]{"SetClass","DeletePolygon","SamSelected"})this.FindControl<Button>(name)!.IsEnabled=!busy&&selected;
        string reason=r==null?"Open an image":busy?"SAM operation in progress":r.Quarantined?"Split / quarantine hold":r.CorrectionRequired?"Polygon correction required":r.ReviewStatus=="rejected"?"Record rejected":r.Instances.Count==0?"No instances":r.Instances.Any(i=>!Polygon.Valid(i.PolygonPoints))?"Valid polygons required":string.IsNullOrWhiteSpace(this.FindControl<TextBox>("Reviewer")!.Text)?"Reviewer required for approval":"";
        this.FindControl<Button>("Approve")!.IsEnabled=reason=="";ToolTip.SetTip(this.FindControl<Button>("Approve")!,reason);
        this.FindControl<TextBlock>("ApprovalReason")!.Text=reason;
        this.FindControl<TextBlock>("RevisionInfo")!.Text=$"Revision {r?.AnnotationVersion??0}\n{Model.RevisionPath}";
        this.FindControl<TextBlock>("Position")!.Text=$"{(Model.Source==null?0:visible.IndexOf(Model.Source)+1)} / {visible.Count}";
        this.FindControl<TextBlock>("ToolState")!.Text=$"Tool: {editor.Mode} · {Model.SaveState} · rev {r?.AnnotationVersion??0}";
        editor.InvalidateVisual();
    }
    async void RunSmoke()
    {
        try
        {
            var selected=new[]{"pic-149-","pic-288-"}.Select(prefix=>Model.Records.First(r=>r.SourceImageId.StartsWith(prefix))).ToList();
            selected.Add(Model.Records.First(r=>r.SourceFormat=="detection"&&r.Instances.Any(i=>i.OriginalClass is "Speed Bump" or "speed-bump")));
            selected.Add(Model.Records.First(r=>r.SourceFormat=="detection"&&r.Instances.Any(i=>i.OriginalClass is "Unmarked Bump" or "unmarked-speed-bump")));
            var output=new List<object>();
            foreach(var record in selected)
            {
                Model.Open(record);editor.OpenImage(Model.Paths.Read(record.Image));editor.FitImage();
                loading=true;list.SelectedIndex=visible.IndexOf(record);loading=false;Update();
                // Let the real Avalonia layout/render queue update text and selection.
                await Task.Delay(150);
                var size=new PixelSize(Math.Max(1,(int)Bounds.Width),Math.Max(1,(int)Bounds.Height));
                string renderFile=Model.Paths.Write(".runtime/annotator-jobs/ui-render-"+Guid.NewGuid().ToString("N")+".png");
                using(var bitmap=new Avalonia.Media.Imaging.RenderTargetBitmap(size))
                {bitmap.Render(this);using var stream=new FileStream(renderFile,FileMode.CreateNew);bitmap.Save(stream);}
                output.Add(new{record.SourceImageId,record.HumanReviewStatus,record.ReviewStatus,record.Quarantined,record.CorrectionRequired,image_loaded=editor.CurrentImage!=null,instances=record.Instances.Count,loaded_dataset_records=Model.Records.Count,render=Path.GetRelativePath(Model.Paths.Root,renderFile)});
            }
            string file=Model.Paths.Write(".runtime/annotator-jobs/ui-smoke-"+Guid.NewGuid().ToString("N")+".json");Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using(var f=new FileStream(file,FileMode.CreateNew))System.Text.Json.JsonSerializer.Serialize(f,output,JsonData.Options);
            Model.Message("UI smoke loaded all four real examples; no review approval performed");
        }catch(Exception e){Model.Message("UI smoke failed: "+e.Message);}
    }
}
