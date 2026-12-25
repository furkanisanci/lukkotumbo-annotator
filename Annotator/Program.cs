// Startup structure retained from the supplied Avalonia annotator; no sync service.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Annotator.Services;
using Annotator.Views;

namespace Annotator;
sealed class Program
{
    public static string[] Arguments = [];
    [STAThread]
    public static void Main(string[] args)
    {
        Arguments=args;
        AppDomain.CurrentDomain.UnhandledException+=(_,e)=>Services.RuntimeWorkspace.Log(e.ExceptionObject as Exception??new Exception("Unhandled runtime error"));
        try{Environment.CurrentDirectory=Services.RuntimeWorkspace.Initialize(args);}catch(Exception ex){Services.RuntimeWorkspace.Log(ex);Services.RuntimeWorkspace.Error=ex.Message;}
        if(Services.RuntimeWorkspace.Error == "" && (args.Contains("--synthetic-ui-tests")||args.Contains("--synthetic-v12-ui-tests")||args.Contains("--synthetic-v13-ui-tests")||args.Contains("--synthetic-v14-ui-tests")||args.Contains("--synthetic-v15-ui-tests")||args.Contains("--synthetic-v151-ui-tests")||args.Contains("--synthetic-v152-ui-tests")||args.Contains("--synthetic-v160-ui-tests")||args.Contains("--demo")))
        {
            Environment.CurrentDirectory=Services.SyntheticWorkspace.Create(Environment.CurrentDirectory);
            if(args.Contains("--synthetic-ui-tests"))Arguments=[..args,"--v11-ui-tests"];
            if(args.Contains("--synthetic-v12-ui-tests"))Arguments=[..args,"--v12-ui-tests"];
            if(args.Contains("--synthetic-v13-ui-tests"))Arguments=[..args,"--v13-ui-tests"];
            if(args.Contains("--synthetic-v14-ui-tests"))Arguments=[..args,"--v14-ui-tests"];
        }
        if(args.Contains("--synthetic-v15-ui-tests"))Arguments=[..args,"--v15-ui-tests"];
        if(args.Contains("--synthetic-v151-ui-tests"))Arguments=[..args,"--v151-ui-tests"];
        if(args.Contains("--synthetic-v152-ui-tests"))Arguments=[..args,"--v152-ui-tests"];
        if(args.Contains("--synthetic-v160-ui-tests"))Arguments=[..args,"--v160-ui-tests"];
        if (args.Contains("--verify-dual-save") || args.Contains("--verify-dual-resume"))
        {
            string fixture = Environment.CurrentDirectory;
            if (!Path.GetFullPath(fixture).Split(Path.DirectorySeparatorChar).Any(p=>p.StartsWith("dual-ui-",StringComparison.Ordinal)))
                throw new IOException("Dual verification requires an isolated dual-ui- workspace");
            if (args.Contains("--verify-dual-save")) Environment.CurrentDirectory=Services.SyntheticWorkspace.Create(fixture);
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }
    public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
public partial class App : Application
{
    public override void Initialize()=>AvaloniaXamlLoader.Load(this);
    static Window RecoveryWindow(string error)
    {
        var window = new Window { Title = "LukkoTumbo — Annotation Workspace unavailable", Width = 720, Height = 320 };
        var detail = new TextBlock { Text = error, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var choose = new Button { Content = "Choose existing annotation workspace" };
        choose.Click += async (_, _) =>
        {
            try
            {
                var selection = await window.StorageProvider.OpenFolderPickerAsync(new() { Title = "Locate your annotation workspace" });
                if (selection.FirstOrDefault()?.TryGetLocalPath() is not string root) return;
                RuntimeWorkspace.Choose(root, recover: true);
                detail.Text = "Workspace saved: " + root + "\nClose this window and reopen the EXE.";
            }
            catch (Exception ex) { detail.Text = ex.Message; }
        };
        window.Content = new StackPanel { Margin = new Thickness(24), Spacing = 16, Children = { detail, choose } };
        return window;
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try
            {
                desktop.MainWindow = RuntimeWorkspace.Error == "" ? new Window
                {
                    Title = "LukkoTumbo Annotator V1.7.0 — Offline", Width = 1366, Height = 850,
                    MinWidth = 960, MinHeight = 600, WindowState = WindowState.Maximized,
                    Content = new WorkspaceView(Program.Arguments)
                } : RecoveryWindow(RuntimeWorkspace.Error);
            }
            catch(Exception ex){Services.RuntimeWorkspace.Log(ex);desktop.MainWindow=new Window{Title="LukkoTumbo startup error",Width=700,Height=320,Content=new TextBlock{Margin=new Thickness(24),TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text=ex.Message+"\nDiagnostics: .runtime/diagnostics next to the EXE."}};}
        }
        base.OnFrameworkInitializationCompleted();
    }
}
