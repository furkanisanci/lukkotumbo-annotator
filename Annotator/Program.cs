// Startup structure retained from the supplied Avalonia annotator; no sync service.
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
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
        if(args.Contains("--synthetic-ui-tests")||args.Contains("--synthetic-v12-ui-tests")||args.Contains("--synthetic-v13-ui-tests")||args.Contains("--synthetic-v14-ui-tests")||args.Contains("--synthetic-v15-ui-tests")||args.Contains("--synthetic-v151-ui-tests")||args.Contains("--demo"))
        {
            Environment.CurrentDirectory=Services.SyntheticWorkspace.Create(Environment.CurrentDirectory);
            if(args.Contains("--synthetic-ui-tests"))Arguments=[..args,"--v11-ui-tests"];
            if(args.Contains("--synthetic-v12-ui-tests"))Arguments=[..args,"--v12-ui-tests"];
            if(args.Contains("--synthetic-v13-ui-tests"))Arguments=[..args,"--v13-ui-tests"];
            if(args.Contains("--synthetic-v14-ui-tests"))Arguments=[..args,"--v14-ui-tests"];
        }
        if(args.Contains("--synthetic-v15-ui-tests"))Arguments=[..args,"--v15-ui-tests"];
        if(args.Contains("--synthetic-v151-ui-tests"))Arguments=[..args,"--v151-ui-tests"];
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }
    public static AppBuilder BuildAvaloniaApp()=>AppBuilder.Configure<App>().UsePlatformDetect().WithInterFont().LogToTrace();
}
public partial class App : Application
{
    public override void Initialize()=>AvaloniaXamlLoader.Load(this);
    public override void OnFrameworkInitializationCompleted()
    {
        if(ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            try{desktop.MainWindow=new Window {Title="LukkoTumbo Annotator V1.5.1 — Offline",Width=1366,Height=850,MinWidth=960,MinHeight=600,WindowState=WindowState.Maximized,Content=Services.RuntimeWorkspace.Error==""?new WorkspaceView(Program.Arguments):new TextBlock{Margin=new Thickness(24),TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text="Startup failed: "+Services.RuntimeWorkspace.Error+"\nSee .runtime/diagnostics next to the EXE. Select a writable portable folder; no data was deleted."}};}
            catch(Exception ex){Services.RuntimeWorkspace.Log(ex);desktop.MainWindow=new Window{Title="LukkoTumbo startup error",Width=700,Height=320,Content=new TextBlock{Margin=new Thickness(24),TextWrapping=Avalonia.Media.TextWrapping.Wrap,Text=ex.Message+"\nDiagnostics: .runtime/diagnostics next to the EXE."}};}
        }
        base.OnFrameworkInitializationCompleted();
    }
}
