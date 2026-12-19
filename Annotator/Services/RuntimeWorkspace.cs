using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;

public static class RuntimeWorkspace
{
    sealed record Preferences(string? Workspace, string? Backend);
    public static string? DetectorRoot { get; private set; }
    public static string Error { get; set; } = "";

    static bool explicitWorkspace;

    static string SettingsFile => Path.GetFullPath(
        Environment.GetEnvironmentVariable("LUKKOTUMBO_SETTINGS_FILE") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "LukkoTumbo", "Annotator", "settings.json"));

    static Preferences ReadSettings()
    {
        try
        {
            using var stream = File.OpenRead(SettingsFile);
            return JsonSerializer.Deserialize<Preferences>(stream, JsonData.Options)
                ?? throw new IOException("Workspace preferences are empty: " + SettingsFile);
        }
        catch (FileNotFoundException) { return new(null, null); }
        catch (DirectoryNotFoundException) { return new(null, null); }
    }

    static void WriteSettings(Preferences preferences)
    {
        string file = SettingsFile;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
        using (var stream = new FileStream(temporary, FileMode.CreateNew))
        {
            JsonSerializer.Serialize(stream, preferences, JsonData.Options);
            stream.Flush(true);
        }
        File.Move(temporary, file, overwrite: true);
    }

    public static string Initialize(string[] args)
    {
        for (string? p = AppContext.BaseDirectory; p != null; p = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(p)))
            if (File.Exists(Path.Combine(p, "AGENTS.md")) && File.Exists(Path.Combine(p, "scripts", "annotator_sam_job.py")))
            {
                DetectorRoot = p;
                break;
            }

        int index = Array.IndexOf(args, "--workspace");
        explicitWorkspace = index >= 0;
        if (index >= 0)
        {
            if (index + 1 == args.Length) throw new IOException("--workspace requires a folder path.");
            return Prepare(Path.GetFullPath(args[index + 1]), create: false);
        }

        string? configured = ReadSettings().Workspace;
        if (configured != null) return Prepare(configured, create: false);
        if (DetectorRoot != null)
        {
            string projectWorkspace = Path.Combine(DetectorRoot, "annotator-workspace");
            if (Directory.Exists(projectWorkspace))
            {
                string selected = Prepare(projectWorkspace, create: false);
                WriteSettings(new(selected, ReadSettings().Backend ?? DetectorRoot));
                return selected;
            }
        }

        string adjacentData = Path.Combine(AppContext.BaseDirectory, "Data");
        string adjacentSettings = Path.Combine(AppContext.BaseDirectory, ".runtime", "workspace-settings");
        if ((Directory.Exists(adjacentData) && Directory.EnumerateFileSystemEntries(adjacentData).Any())
            || Directory.Exists(adjacentSettings))
            throw new IOException("A legacy workspace may contain saved annotations. Choose its existing folder or the recovered workspace. Legacy data location: " + adjacentData);

        string root = Prepare(Path.Combine(Path.GetDirectoryName(SettingsFile)!, "Workspace"), create: true);
        WriteSettings(new(root, ReadSettings().Backend));
        return root;
    }

    static string Prepare(string root, bool create)
    {
        Validate(root);
        if (create) Directory.CreateDirectory(root);
        else if (!Directory.Exists(root))
            throw new IOException("Annotation workspace is unavailable: " + root);

        var paths = new PathPolicy(root);
        string config = paths.Read("configs/annotation_classes.json");
        if (!File.Exists(config))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(config)!);
            using var stream = new FileStream(config, FileMode.CreateNew);
            JsonSerializer.Serialize(stream, new[] {
                new ClassDefinition(0, "pothole", "#FFB454"), new ClassDefinition(1, "speed_bump", "#72E6AD")
            }, JsonData.Options);
        }
        return paths.Root;
    }

    public static void Validate(string root)
    {
        if (!Path.IsPathFullyQualified(root)) throw new IOException("An absolute workspace folder is required.");
        root = Path.GetFullPath(root);
        _ = new PathPolicy(root);
        if (DetectorRoot is {} detector)
        {
            string parent = Path.GetDirectoryName(detector)!;
            if (root.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                && !root.Equals(detector, StringComparison.OrdinalIgnoreCase)
                && !root.StartsWith(detector + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("Protected sibling workspace rejected");
        }
    }

    public static void Choose(string root, bool recover = false)
    {
        Validate(root);
        if (!Directory.Exists(root)) throw new IOException("Annotation workspace is unavailable: " + root);
        Preferences preferences;
        try { preferences = ReadSettings(); }
        catch (JsonException) when (recover) { preferences = new(null, null); }
        WriteSettings(preferences with { Workspace = Path.GetFullPath(root) });
    }

    public static void ChooseBackend(string root, PathPolicy workspace)
    {
        var backend = new PathPolicy(root);
        if (!HasSamFiles(backend)) throw new IOException("Select a Detector folder containing the local Python, bridge script and MobileSAM weights.");
        var preferences = ReadSettings();
        WriteSettings(new(preferences.Workspace ?? workspace.Root, backend.Root));
    }

    static bool HasSamFiles(PathPolicy p) =>
        File.Exists(p.Read(".venv/Scripts/python.exe")) &&
        File.Exists(p.Read("scripts/annotator_sam_job.py")) &&
        File.Exists(p.Read("models/mobile_sam.pt"));

    public static string? BackendRoot(PathPolicy workspace)
    {
        try
        {
            if (explicitWorkspace) return HasSamFiles(workspace) ? workspace.Root : null;
            string? configured = ReadSettings().Backend;
            if (configured != null) return Path.IsPathFullyQualified(configured) ? configured : null;
            if (HasSamFiles(workspace)) return workspace.Root;
            return DetectorRoot;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException)
        { return null; }
    }

    public static bool SamAvailable(PathPolicy workspace)
    {
        try { return BackendRoot(workspace) is string root && HasSamFiles(new PathPolicy(root)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return false; }
    }

    public static string SamStatus(PathPolicy workspace) => SamAvailable(workspace)
        ? "MobileSAM backend: " + BackendRoot(workspace) + ". Python, CUDA and model validation occurs when requested."
        : "Manual annotation ready. Choose a prepared Detector folder in Dataset → MobileSAM backend.";

    public static void Log(Exception error)
    {try{string dir=Path.Combine(AppContext.BaseDirectory,".runtime","diagnostics");Directory.CreateDirectory(dir);File.WriteAllText(Path.Combine(dir,"error-"+Guid.NewGuid().ToString("N")+".log"),error.ToString());}catch{}}
    public static string? LastManifest(PathPolicy paths)
    {string dir=paths.Read("annotations/.local-session/application");if(!Directory.Exists(dir))return null;foreach(string f in Directory.GetFiles(dir,"s*.json").OrderDescending())try{using var doc=JsonDocument.Parse(File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root,f))));if(doc.RootElement.TryGetProperty("closed",out var closed)&&closed.ValueKind==JsonValueKind.True)return "";string path=doc.RootElement.GetProperty("manifest").GetString()!;if(File.Exists(paths.Read(path)))return path;}catch(Exception ex) when(ex is IOException or JsonException){ }return null;}
    public static void RememberManifest(PathPolicy paths,string manifest)
    {if(LastManifest(paths)==manifest)return;string f=paths.Write("annotations/.local-session/application/s"+DateTime.UtcNow.Ticks+"-"+Guid.NewGuid().ToString("N")+".json");Directory.CreateDirectory(Path.GetDirectoryName(f)!);using var file=new FileStream(f,FileMode.CreateNew);JsonSerializer.Serialize(file,new{manifest,closed=manifest==""},JsonData.Options);file.Flush(true);}
}
