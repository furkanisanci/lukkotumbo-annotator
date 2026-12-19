using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Annotator.Services;
using LukkoTumbo.Core;

namespace Annotator.Views;
public partial class WorkspaceView
{
    CancellationTokenSource? importCancellation;
    void SetupImport()
    {
        this.FindControl<Button>("CloseDataset")!.Click+=async(_,_)=>await RequestCloseDataset();
        this.FindControl<Button>("CancelImport")!.Click+=(_,_)=>importCancellation?.Cancel();
        this.FindControl<Button>("WorkspaceSettings")!.Click += async (_, _) => await ConfigureFolder(false);
        this.FindControl<Button>("SamSettings")!.Click += async (_, _) => await ConfigureFolder(true);
        this.FindControl<Button>("OpenWorkspace")!.Click += (_, _) => Safe(() =>
            Process.Start(new ProcessStartInfo(Model.Paths.Root) { UseShellExecute = true }));
        this.FindControl<Button>("ImportFolder")!.Click+=async(_,_)=>await PickImport(true);
        this.FindControl<Button>("ImportFile")!.Click+=async(_,_)=>await PickImport(false);
        this.FindControl<Button>("OpenRegistered")!.Click+=(_,_)=>{if(this.FindControl<ComboBox>("RegisteredDatasets")!.SelectedItem is string path)LoadManifest(path);};
        this.FindControl<Button>("ExportWorking")!.Click+=async(_,_)=>{
            if(busy||Model.Session?.Dirty==true){Model.Message("Save Draft first; only committed complete pairs are exported");return;}
            busy=true;IsEnabled=false;
            try{string output=await Task.Run(()=>WorkingDataset.Export(Model.Paths,Model.Records,Model.Store));if(Model.Source is {} current)Model.Open(current);Model.Message("Working export (NOT training-approved): "+output+"/export-manifest.json");}
            catch(Exception ex){Model.Message("Working export failed: "+ex.Message);}
            finally{busy=false;IsEnabled=true;Update();}
        };
        this.FindControl<Button>("OpenLabeled")!.Click+=(_,_)=>Safe(()=>{
            if (Model.Source is not {} source) return;
            string folder = Model.Paths.Write(WorkingDataset.FolderFor([source]));
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
        });
        this.FindControl<Button>("ConfirmNegative")!.Click+=async(_,_)=>await ShowNegativeConfirmation();
        this.FindControl<Button>("ResolveDeleted")!.Click+=async(_,_)=>{
            if(busy||Model.Session==null)return;
            bool confirmed=await ConfirmExtras();if(confirmed)Safe(Model.ResolveDeletedExtras);
        };
        RefreshRegistered();
    }
    async Task ShowNegativeConfirmation()
    {
        if (busy || prompting || editor.IsInteracting || Model.Session?.Current.Instances.Count != 0 ||
            TopLevel.GetTopLevel(this) is not Window owner) return;
        prompting = true;
        try
        {
            var dialog = new Window { Title = "Confirm empty image", Width = 480, Height = 190,
                WindowStartupLocation = WindowStartupLocation.CenterOwner };
            var confirm = new Button { Content = "Confirm both classes absent" };
            var cancel = new Button { Content = "Cancel" };
            dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 12,
                Children = { new TextBlock { Text = "Confirm this image contains neither potholes nor speed bumps. Saving will create an empty working label.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }, confirm, cancel } };
            confirm.Click += (_, _) => dialog.Close(true);
            cancel.Click += (_, _) => dialog.Close(false);
            if (await dialog.ShowDialog<bool>(owner)) Safe(Model.ConfirmNegative);
        }
        finally { prompting = false; Update(); }
    }
    async Task ConfigureFolder(bool backend)
    {
        if (busy || prompting || TopLevel.GetTopLevel(this) is not Window owner) return;
        var dialog = new Window
        {
            Title = backend ? "MobileSAM backend" : "Annotation Workspace",
            Width = 650, Height = 300, WindowStartupLocation = WindowStartupLocation.CenterOwner
        };
        var information = new TextBlock
        {
            Text = backend ? RuntimeWorkspace.SamStatus(Model.Paths) : "Current workspace: " + Model.Paths.Root,
            TextWrapping = Avalonia.Media.TextWrapping.Wrap
        };
        var choose = new Button { Content = backend ? "Choose Detector backend folder" : "Choose workspace folder for next launch" };
        var close = new Button { Content = "Close" };
        dialog.Content = new StackPanel { Margin = new Thickness(20), Spacing = 15, Children = { information, choose, close } };
        choose.Click += async (_, _) =>
        {
            try
            {
                var picked = await dialog.StorageProvider.OpenFolderPickerAsync(new()
                {
                    Title = backend ? "Choose Detector backend folder" : "Choose existing annotation workspace",
                    AllowMultiple = false
                });
                if (picked.FirstOrDefault()?.TryGetLocalPath() is not string folder) return;
                if (backend)
                {
                    RuntimeWorkspace.ChooseBackend(folder, Model.Paths);
                    modelBackend?.Dispose();
                    modelBackend = null;
                    RefreshModels();
                    information.Text = RuntimeWorkspace.SamStatus(Model.Paths);
                    Update();
                }
                else
                {
                    RuntimeWorkspace.Choose(folder);
                    information.Text = "Next launch: " + folder + "\nCurrent workspace: " + Model.Paths.Root;
                }
            }
            catch (Exception ex) { information.Text = ex.Message; }
        };
        close.Click += (_, _) => dialog.Close();
        await dialog.ShowDialog(owner);
    }
    async Task ConfirmReject()
    {
        if(busy||prompting||Model.Session==null||TopLevel.GetTopLevel(this) is not Window owner)return;
        prompting=true;
        try
        {
            var dialog=new Window{Title="Reject / quarantine image",Width=480,Height=210,WindowStartupLocation=WindowStartupLocation.CenterOwner};
            var yes=new Button{Content="Mark rejected / held"};var cancel=new Button{Content="Cancel"};
            dialog.Content=new StackPanel{Margin=new Thickness(20),Spacing=15,Children={new TextBlock{Text="Mark this image rejected and quarantined? Raw sources and existing revisions are preserved. This is an undoable draft change until saved.",TextWrapping=Avalonia.Media.TextWrapping.Wrap},yes,cancel}};
            yes.Click+=(_,_)=>dialog.Close(true);cancel.Click+=(_,_)=>dialog.Close(false);if(await dialog.ShowDialog<bool>(owner))Model.Reject();
        }
        finally{prompting=false;Update();}
    }
    void RefreshRegistered()=>this.FindControl<ComboBox>("RegisteredDatasets")!.ItemsSource=new DatasetImportService(Model.Paths).Registered();
    async Task<bool> ConfirmExtras()
    {
        if(TopLevel.GetTopLevel(this) is not Window owner)return false;
        var dialog=new Window{Title="Resolve removed polygons",Width=520,Height=210,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var yes=new Button{Content="Confirm these were extra components / false proposals"};var cancel=new Button{Content="Cancel"};
        dialog.Content=new StackPanel{Margin=new Thickness(18),Spacing=12,Children={new TextBlock{Text="Confirm only if no real source object has been silently omitted. Source boxes and removed model geometry remain in JSON history. This does not clear quarantine or approve training.",TextWrapping=Avalonia.Media.TextWrapping.Wrap},yes,cancel}};yes.Click+=(_,_)=>dialog.Close(true);cancel.Click+=(_,_)=>dialog.Close(false);return await dialog.ShowDialog<bool>(owner);
    }
    async Task PickImport(bool folder)
    {
        if(busy||Model.HasActiveDataset){Model.Message("Close Dataset before importing or opening another dataset");return;}
        if(TopLevel.GetTopLevel(this) is not Window owner)return;
        string? source;
        if(folder){var chosen=await owner.StorageProvider.OpenFolderPickerAsync(new(){Title="Import image / YOLO dataset folder",AllowMultiple=false});source=chosen.FirstOrDefault()?.TryGetLocalPath();}
        else{var chosen=await owner.StorageProvider.OpenFilePickerAsync(new(){Title="Open YOLO ZIP or LukkoTumbo manifest",AllowMultiple=false,FileTypeFilter=[new("YOLO ZIP / LukkoTumbo JSON"){Patterns=["*.zip","*.json"]}]});source=chosen.FirstOrDefault()?.TryGetLocalPath();}
        if(source==null)return;
        if(File.Exists(source)&&Path.GetExtension(source).Equals(".json",StringComparison.OrdinalIgnoreCase)&&Path.GetFullPath(source).StartsWith(Model.Paths.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))
        {LoadManifest(Path.GetRelativePath(Model.Paths.Root,source).Replace('\\','/'));return;}
        busy=true;importCancellation=new();var cancellation=importCancellation.Token;Update();string? manifest=null;
        try
        {
            var service=new DatasetImportService(Model.Paths);
            string controlled=await service.CopyControlled(source,new Progress<string>(s=>Model.Message(s)),cancellation);
            Model.Message("Inspecting copied dataset; original files remain untouched...");
            string preview=await service.Run("inspect-images",controlled,cancellation:cancellation);
            using var doc=JsonDocument.Parse(File.ReadAllText(Model.Paths.Read(preview)));
            IsEnabled=true;
            string? mapping=await PreviewImport(owner,doc.RootElement,source);cancellation.ThrowIfCancellationRequested();
            if(mapping==null)return;
            Model.Message("Registering images and preserving read-only source labels...");
            string response=await service.Run(mapping=="images-only"?"register-images":"register-mapped",preview,mapping=="images-only"?"{}":mapping,cancellation);
            using var result=JsonDocument.Parse(File.ReadAllText(Model.Paths.Read(response)));manifest=result.RootElement.GetProperty("manifest").GetString();
            cancellation.ThrowIfCancellationRequested();service.RegisterManifest(manifest!);RefreshRegistered();
        }
        catch(OperationCanceledException){manifest=null;Model.Message("Import canceled; original files and saved work preserved. No partial dataset opened.");}
        catch(Exception ex){Model.Message("Dataset import failed safely: "+ex.Message);}
        finally{importCancellation?.Dispose();importCancellation=null;busy=false;IsEnabled=true;Update();}
        if(manifest!=null)LoadManifest(manifest);
    }
    async Task RequestCloseDataset()
    {
        if(busy||prompting){Model.Message("Wait for the operation, or Cancel import first");return;}
        if(!Model.HasActiveDataset)return;
        await StopModelsAsync();
        if(!await SavePendingAsync())return;
        try{CompleteClose(false);}catch(Exception ex){Model.Message("Dataset remains open: "+ex.Message);}
    }
    void CompleteClose(bool discard)
    {
        if(!discard&&(editor.IsInteracting||Model.Session?.Dirty==true))throw new InvalidOperationException("Save or explicitly discard unsaved changes first");
        editor.CancelDrawing();Model.Unload(discard);editor.ClearImage();resumeIdentity="";
        this.FindControl<TextBox>("ManifestPath")!.Text="";
        if(Model.TrackSessions)RuntimeWorkspace.RememberManifest(Model.Paths,"");
        RefreshList();Update();
    }
    async Task<string?> PreviewImport(Window owner,JsonElement preview,string source)
    {
        var dialog=new Window{Title="Import Dataset",Width=690,Height=570,WindowStartupLocation=WindowStartupLocation.CenterOwner};
        var optional=new CheckBox{Content="Use source annotations as editable labels (optional)",IsChecked=false};
        var controls=new StackPanel{Spacing=8,IsVisible=false};var selectors=new Dictionary<string,ComboBox>();
        foreach(var item in preview.GetProperty("classes").EnumerateObject())
        {
            var select=new ComboBox{ItemsSource=new[]{"Choose target class","0: pothole","1: speed_bump"},SelectedIndex=0,Width=220};selectors[item.Name]=select;
            controls.Children.Add(new StackPanel{Orientation=Avalonia.Layout.Orientation.Horizontal,Spacing=12,Children={new TextBlock{Text=item.Name+": "+item.Value.GetString(),Width=260},select}});
        }
        optional.IsCheckedChanged+=(_,_)=>controls.IsVisible=optional.IsChecked==true;
        var message=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap};
        var import=new Button{Content="Import / reopen saved progress"};var cancel=new Button{Content="Cancel"};
        var details=new TextBlock{TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text=$"Dataset: {Path.GetFileName(source)}\nReadable images: {preview.GetProperty("images")}\nSplits: {preview.GetProperty("splits")}\nSource classes: {preview.GetProperty("classes")}\nAvailable source label files: {(preview.TryGetProperty("entries",out var entries)?entries.EnumerateArray().Count(e=>e.TryGetProperty("label",out var label)&&label.ValueKind==JsonValueKind.String):0)}\nSource annotations: available / unmapped by default\nImage errors: {preview.GetProperty("errors").GetArrayLength()}\nDestination: datasets/imports/registered/\nLabeled output: {WorkingDataset.LabeledRoot}\n\nDefault: import images; preserve source labels as read-only references. No class mapping required. Choose pothole or speed_bump when drawing. Existing matching workspace reopens saved progress. Empty labels are not reviewed negatives."};
        dialog.Content=new ScrollViewer{Content=new StackPanel{Margin=new Thickness(18),Spacing=14,Children={details,optional,controls,message,import,cancel}}};
        import.Click+=(_,_)=>{
            if(optional.IsChecked!=true){dialog.Close("images-only");return;}
            if(selectors.Values.Any(c=>c.SelectedIndex<1)){message.Text="Choose a target class for every source class, or turn optional mapping off.";return;}
            dialog.Close(JsonSerializer.Serialize(selectors.ToDictionary(p=>p.Key,p=>p.Value.SelectedIndex-1)));
        };
        cancel.Click+=(_,_)=>dialog.Close(null);return await dialog.ShowDialog<string?>(owner);
    }
}
