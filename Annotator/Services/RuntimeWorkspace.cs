using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;
public static class RuntimeWorkspace
{
    public static string? DetectorRoot {get;private set;}
    public static string Error {get;set;}="";
    static string Settings=>Path.Combine(AppContext.BaseDirectory,".runtime","workspace-settings");
    public static string Initialize(string[] args)
    {
        int index=Array.IndexOf(args,"--workspace");
        for(string? p=AppContext.BaseDirectory;p!=null;p=Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)))
            if(File.Exists(Path.Combine(p,"AGENTS.md"))&&File.Exists(Path.Combine(p,"scripts","annotator_sam_job.py"))){DetectorRoot=p;break;}
        string root=index>=0&&index+1<args.Length?Path.GetFullPath(args[index+1]):ReadWorkspace()??DetectorRoot??Path.Combine(AppContext.BaseDirectory,"Data");
        Validate(root);Directory.CreateDirectory(root);var paths=new PathPolicy(root);
        string config=paths.Read("configs/annotation_classes.json");
        if(!File.Exists(config)){Directory.CreateDirectory(Path.GetDirectoryName(config)!);using var f=new FileStream(config,FileMode.CreateNew);JsonSerializer.Serialize(f,new[]{new ClassDefinition(0,"pothole","#FFB454"),new ClassDefinition(1,"speed_bump","#72E6AD")},JsonData.Options);}
        return root;
    }
    static string? ReadWorkspace()
    {
        new PathPolicy(AppContext.BaseDirectory).Read(".runtime/workspace-settings");
        if(!Directory.Exists(Settings))return null;
        foreach(string f in Directory.GetFiles(Settings,"s*.json").OrderDescending())try{string relative=JsonDocument.Parse(File.ReadAllText(f)).RootElement.GetProperty("workspace").GetString()!;string root=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,relative));Validate(root);if(Directory.Exists(root))return root;}catch(Exception ex) when(ex is IOException or JsonException or ArgumentException){ }
        return null;
    }
    public static void Validate(string root)
    {
        root=Path.GetFullPath(root);_ = new PathPolicy(root);
        if(DetectorRoot is {} detector){string parent=Path.GetDirectoryName(detector)!;if(root.StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&!root.Equals(detector,StringComparison.OrdinalIgnoreCase)&&!root.StartsWith(detector+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Protected sibling workspace rejected");}
    }
    public static void Choose(string root)
    {
        Validate(root);new PathPolicy(AppContext.BaseDirectory).Read(".runtime/workspace-settings");Directory.CreateDirectory(Settings);using var file=new FileStream(Path.Combine(Settings,"s"+DateTime.UtcNow.Ticks+"-"+Guid.NewGuid().ToString("N")+".json"),FileMode.CreateNew);
        JsonSerializer.Serialize(file,new{workspace=Path.GetRelativePath(AppContext.BaseDirectory,root)},JsonData.Options);file.Flush(true);
    }
    public static bool SamAvailable(PathPolicy p)=>File.Exists(p.Read(".venv/Scripts/python.exe"))&&File.Exists(p.Read("scripts/annotator_sam_job.py"))&&File.Exists(p.Read("models/mobile_sam.pt"));
    public static string SamStatus(PathPolicy p)=>SamAvailable(p)?"Local SAM bridge files found. Python/CUDA/model validation occurs when requested.":"Manual annotation ready. SAM is not configured. Choose the prepared Detector workspace via Dataset → Workspace / MobileSAM setup, then restart. No automatic downloads.";
    public static void Log(Exception error)
    {try{string dir=Path.Combine(AppContext.BaseDirectory,".runtime","diagnostics");Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"error-"+Guid.NewGuid().ToString("N")+".log"),error.ToString());}catch{}}
    public static string? LastManifest(PathPolicy paths)
    {string dir=paths.Read("annotations/.local-session/application");if(!Directory.Exists(dir))return null;foreach(string f in Directory.GetFiles(dir,"s*.json").OrderDescending())try{using var doc=JsonDocument.Parse(File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root,f))));if(doc.RootElement.TryGetProperty("closed",out var closed)&&closed.ValueKind==JsonValueKind.True)return "";string path=doc.RootElement.GetProperty("manifest").GetString()!;if(File.Exists(paths.Read(path)))return path;}catch(Exception ex) when(ex is IOException or JsonException){ }return null;}
    public static void RememberManifest(PathPolicy paths,string manifest)
    {if(LastManifest(paths)==manifest)return;string f=paths.Write("annotations/.local-session/application/s"+DateTime.UtcNow.Ticks+"-"+Guid.NewGuid().ToString("N")+".json");Directory.CreateDirectory(Path.GetDirectoryName(f)!);using var file=new FileStream(f,FileMode.CreateNew);JsonSerializer.Serialize(file,new{manifest,closed=manifest==""},JsonData.Options);file.Flush(true);}
}
