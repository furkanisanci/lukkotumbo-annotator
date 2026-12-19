using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LukkoTumbo.Core;

namespace Annotator.Services;
public sealed class DatasetImportService(PathPolicy paths)
{
    static readonly HashSet<string> Supported=new(StringComparer.OrdinalIgnoreCase){".jpg",".jpeg",".png",".txt",".yaml",".yml",".json"};
    void CheckSource(string file)
    {
        string full=Path.GetFullPath(file),parent=Path.GetDirectoryName(paths.Root)!;
        if(RuntimeWorkspace.DetectorRoot is {} detector)
        {string protectedParent=Path.GetDirectoryName(detector)!;if(full.StartsWith(protectedParent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&!full.Equals(detector,StringComparison.OrdinalIgnoreCase)&&!full.StartsWith(detector+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Protected Detector sibling source rejected");}
        if(full.Equals(paths.Root,StringComparison.OrdinalIgnoreCase))throw new IOException("Select a dataset folder, not the project root");
        foreach(string name in new[]{".git",".runtime",".venv",".isolation","annotations","datasets/working"})
        {string restricted=Path.Combine(paths.Root,name.Replace('/',Path.DirectorySeparatorChar));if(full.Equals(restricted,StringComparison.OrdinalIgnoreCase)||full.StartsWith(restricted+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Runtime, annotations and working outputs are not raw import sources");}
        if(RuntimeWorkspace.DetectorRoot==null&&full.StartsWith(parent+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase)&&!full.StartsWith(paths.Root+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Sibling/protected workspace access is forbidden");
        for(string? p=full;p!=null;p=Path.GetDirectoryName(p))if((File.Exists(p)||Directory.Exists(p))&&(File.GetAttributes(p)&FileAttributes.ReparsePoint)!=0)throw new IOException("Linked/reparse import source rejected");
        if(full.StartsWith(Path.Combine(paths.Root,"datasets","working")+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("Working outputs cannot be reinterpreted as a raw dataset");
    }
    public async Task<string> CopyControlled(string source,IProgress<string>? progress=null,CancellationToken cancellation=default)
    {
        CheckSource(source);
        return await Task.Run(()=>{
            string basis=Directory.Exists(source)?source:Path.GetDirectoryName(source)!;
            List<string> files=[];
            if(Directory.Exists(source))
            {
                void Scan(string dir){cancellation.ThrowIfCancellationRequested();CheckSource(dir);foreach(var f in Directory.EnumerateFiles(dir))if(Supported.Contains(Path.GetExtension(f))){CheckSource(f);files.Add(f);if(files.Count>200000)throw new IOException("Import exceeds file safety budget");}foreach(var sub in Directory.EnumerateDirectories(dir))if(!new[]{".git",".venv",".runtime","annotations"}.Contains(Path.GetFileName(sub),StringComparer.OrdinalIgnoreCase))Scan(sub);}
                Scan(source);
            }
            else if(Path.GetExtension(source).Equals(".json",StringComparison.OrdinalIgnoreCase))
            {
                files.Add(source);using var doc=JsonDocument.Parse(File.ReadAllText(source));
                if(!doc.RootElement.TryGetProperty("schema_version",out var version)||version.GetInt32()!=1)throw new IOException("Only LukkoTumbo schema-v1 JSON supported; COCO unsupported");
                foreach(var r in doc.RootElement.GetProperty("records").EnumerateArray())foreach(string field in new[]{"image","source_annotation"})
                {string name=r.GetProperty(field).GetString()!;if(Path.IsPathRooted(name)||name.Replace('\\','/').Split('/').Any(p=>p is ".." or "."))throw new IOException("External manifest references must remain in selected manifest folder");string f=Path.GetFullPath(Path.Combine(basis,name));CheckSource(f);if(!f.StartsWith(Path.GetFullPath(basis)+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase))throw new IOException("External manifest reference escapes folder");files.Add(f);}
            }
            else if(Path.GetExtension(source).Equals(".zip",StringComparison.OrdinalIgnoreCase))files.Add(source);
            else throw new IOException("Select an image dataset folder, YOLO ZIP or LukkoTumbo JSON manifest");
            files=files.Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.Ordinal).ToList();if(files.Count>200000)throw new IOException("Import exceeds 200000-file safety budget");
            using var hash=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);int index=0;
            var hashes=new Dictionary<string,string>();
            foreach(string f in files){cancellation.ThrowIfCancellationRequested();progress?.Report($"Inspect source {++index}/{files.Count}");CheckSource(f);using var stream=File.OpenRead(f);string digest=Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();hashes[f]=digest;hash.AppendData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]{Path.GetRelativePath(basis,f).Replace('\\','/'),digest})));}
            string key=Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();string relative="datasets/imports/source-"+key;
            string receipt=paths.Read(relative+"/source-ready.json");
            if(File.Exists(receipt))
            {
                using var saved=JsonDocument.Parse(File.ReadAllText(receipt));string cached=saved.RootElement.GetProperty("source").GetString()!;
                string cacheBase=Directory.Exists(source)?cached:Path.GetDirectoryName(cached)!.Replace('\\','/');
                foreach(string f in files){using var copied=File.OpenRead(paths.Read(cacheBase+"/"+Path.GetRelativePath(basis,f).Replace('\\','/')));if(Convert.ToHexString(SHA256.HashData(copied)).ToLowerInvariant()!=hashes[f])throw new IOException("Controlled source cache changed; import stopped");}
                return cached;
            }
            string attempt=relative+"/copy-"+Guid.NewGuid().ToString("N");index=0;
            foreach(string f in files)
            {
                cancellation.ThrowIfCancellationRequested();progress?.Report($"Copy immutable source {++index}/{files.Count}");string dest=paths.Write(attempt+"/"+Path.GetRelativePath(basis,f).Replace('\\','/'));Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                CheckSource(f);using(var input=File.OpenRead(f))using(var output=new FileStream(dest,FileMode.CreateNew,FileAccess.Write,FileShare.None)){byte[] buffer=new byte[1024*1024];int count;while((count=input.Read(buffer))>0){cancellation.ThrowIfCancellationRequested();output.Write(buffer,0,count);}output.Flush(true);}
                using var copied=File.OpenRead(dest);if(Convert.ToHexString(SHA256.HashData(copied)).ToLowerInvariant()!=hashes[f])throw new IOException("Source changed during import; no dataset registered");
            }
            cancellation.ThrowIfCancellationRequested();string result=Directory.Exists(source)?attempt:attempt+"/"+Path.GetFileName(source);
            Directory.CreateDirectory(Path.GetDirectoryName(receipt)!);using(var output=new FileStream(paths.Write(relative+"/source-ready.json"),FileMode.CreateNew))JsonSerializer.Serialize(output,new{source=result},JsonData.Options);
            return result;
        });
    }
    public async Task<string> Run(string action,string sourceOrPreview,string mapping="{}",CancellationToken cancellation=default)
    {
        if(action is "inspect-images" or "register-images" or "register-mapped")return await new ManagedDatasetImport(paths,cancellation).Run(action,sourceOrPreview,mapping);
        if(!File.Exists(paths.Read(".venv/Scripts/python.exe"))||!File.Exists(paths.Read("scripts/import_desktop_v13.py")))return await new ManagedDatasetImport(paths).Run(action,sourceOrPreview,mapping);
        string folder=".runtime/annotator-jobs/import-"+Guid.NewGuid().ToString("N");string output=folder+"/result.json";Directory.CreateDirectory(paths.Write(folder));
        var start=new ProcessStartInfo(paths.Read(".venv/Scripts/python.exe")){WorkingDirectory=paths.Root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-B","scripts/import_desktop_v13.py",action,action=="inspect"?"--source":"--preview",sourceOrPreview,"--output",output})start.ArgumentList.Add(arg);
        if(action=="register"){start.ArgumentList.Add("--mapping");start.ArgumentList.Add(mapping);}
        start.Environment["PYTHONIOENCODING"]="utf-8";
        using var process=Process.Start(start)??throw new IOException("Cannot start local import adapter");var stderr=process.StandardError.ReadToEndAsync();var stdout=process.StandardOutput.ReadToEndAsync();await process.WaitForExitAsync();
        if(process.ExitCode!=0)throw new IOException("Import failed: "+(await stderr).Split('\n').LastOrDefault(s=>!string.IsNullOrWhiteSpace(s)));
        await stdout;return output;
    }
    public void RegisterManifest(string manifest)
    {
        paths.Read(manifest);string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(manifest))).ToLowerInvariant();string file=paths.Write("annotations/.local-session/dataset-registry/"+key+".json");
        if(File.Exists(file))return;Directory.CreateDirectory(Path.GetDirectoryName(file)!);using var stream=new FileStream(file,FileMode.CreateNew);JsonSerializer.Serialize(stream,new{manifest},JsonData.Options);
    }
    public IReadOnlyList<string> Registered()
    {string dir=paths.Read("annotations/.local-session/dataset-registry");if(!Directory.Exists(dir))return [];return Directory.GetFiles(dir,"*.json").Select(f=>{try{return JsonDocument.Parse(File.ReadAllText(paths.Read(Path.GetRelativePath(paths.Root,f)))).RootElement.GetProperty("manifest").GetString();}catch{return null;}}).Where(p=>p!=null&&File.Exists(paths.Read(p))).Cast<string>().ToList();}
}
