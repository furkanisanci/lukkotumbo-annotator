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
        int workspace=Array.IndexOf(args,"--workspace");
        if(workspace>=0&&workspace+1<args.Length)Environment.CurrentDirectory=Path.GetFullPath(args[workspace+1]);
        if(args.Contains("--synthetic-ui-tests")||args.Contains("--synthetic-v12-ui-tests")||args.Contains("--demo"))
        {
            Environment.CurrentDirectory=Services.SyntheticWorkspace.Create(Environment.CurrentDirectory);
            if(args.Contains("--synthetic-ui-tests"))Arguments=[..args,"--v11-ui-tests"];
            if(args.Contains("--synthetic-v12-ui-tests"))Arguments=[..args,"--v12-ui-tests"];
        }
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
            desktop.MainWindow=new Window {Title="LukkoTumbo Annotator V1.2 — Offline",Width=1450,Height=950,MinWidth=1050,MinHeight=720,WindowState=WindowState.Maximized,Content=new WorkspaceView(Program.Arguments)};
        }
        base.OnFrameworkInitializationCompleted();
    }
}
