using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Avalonia.Media.Imaging;
using LukkoTumbo.Core;

namespace Annotator.Services;
// Standalone manual import. No Python, network, model, or second revision store.
public sealed class ManagedDatasetImport(PathPolicy paths,CancellationToken cancellation=default)
{
    public sealed class Entry
    {
        public string RelativeImage {get;set;}="";public string Image {get;set;}="";public string ImageSha256 {get;set;}="";
        public int Width {get;set;}public int Height {get;set;}public string? Label {get;set;}public string OriginalAnnotation {get;set;}="";
        public List<Row> Rows {get;set;}=[];public List<string> Errors {get;set;}=[];public string Split {get;set;}="unassigned";
    }
    public sealed class Row {public string SourceClassId {get;set;}="";public double[] Box {get;set;}=[];public List<NPoint> Polygon {get;set;}=[];}
    public sealed class Preview
    {
        public string Kind {get;set;}="unlabeled_images";public string Source {get;set;}="";public int Images {get;set;}
        public Dictionary<string,string> Classes {get;set;}=[];public Dictionary<string,int> Splits {get;set;}=[];public Dictionary<string,int> Formats {get;set;}=[];
        public List<Entry> Entries {get;set;}=[];public List<object> Errors {get;set;}=[];public List<string> UnpairedTextFiles {get;set;}=[];
        public int MissingOrEmptyLabels {get;set;}public int MalformedLabels {get;set;}public DatasetManifest? Manifest {get;set;}
    }
    static string Hash(string path){using var f=File.OpenRead(path);return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();}
    static string HashText(string value)=>Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    // Match the existing Python folder-import identity, including its canonical
    // separators/ASCII escaping, so switching runtimes never forks review history.
    static string PythonString(string value)
    {
        string encoded=JsonSerializer.Serialize(value,new JsonSerializerOptions{Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping});var result=new StringBuilder();
        foreach(char c in encoded)if(c>127)result.Append("\\u"+((int)c).ToString("x4"));else result.Append(c);return result.ToString();
    }
    public static string FolderIdentity(Preview preview,Dictionary<string,int> mapping)
    {
        string entries=string.Join(", ",preview.Entries.Select(e=>"["+PythonString(e.RelativeImage)+", "+PythonString(e.ImageSha256)+", "+PythonString(e.OriginalAnnotation)+"]"));
        string map=string.Join(", ",mapping.OrderBy(p=>p.Key,StringComparer.Ordinal).Select(p=>PythonString(p.Key)+": "+p.Value));
        return HashText("{\"entries\": ["+entries+"], \"manifest\": null, \"mapping\": {"+map+"}}")[..24];
    }
    string Relative(string absolute)=>Path.GetRelativePath(paths.Root,absolute).Replace('\\','/');
    string Safe(string relative){if(!relative.StartsWith("datasets/imports/",StringComparison.Ordinal))throw new IOException("Import adapter reads controlled copies only");return paths.Read(relative);}
    void Write(string relative,object value){string f=paths.Write(relative);Directory.CreateDirectory(Path.GetDirectoryName(f)!);using var stream=new FileStream(f,FileMode.CreateNew);JsonSerializer.Serialize(stream,value,JsonData.Options);stream.Flush(true);}
    IEnumerable<string> Files(string folder)
    {
        paths.Read(Relative(folder));foreach(string f in Directory.EnumerateFiles(folder)){paths.Read(Relative(f));yield return f;}
        foreach(string d in Directory.EnumerateDirectories(folder))foreach(string f in Files(d))yield return f;
    }
    string Unpack(string archive)
    {
        string parent=Relative(Path.GetDirectoryName(archive)!);string marker=parent+"/native-extraction-"+Hash(archive)+".json";
        if(File.Exists(paths.Read(marker))){using var doc=JsonDocument.Parse(File.ReadAllText(paths.Read(marker)));return Safe(doc.RootElement.GetProperty("source").GetString()!);}
        using var zip=ZipFile.OpenRead(archive);long size=0;var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if(zip.Entries.Count>200000)throw new IOException("ZIP exceeds 200000 entries");
        foreach(var entry in zip.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            string name=entry.FullName.Replace('\\','/').TrimEnd('/');if(name==""||!seen.Add(name))throw new IOException("Duplicate/case-colliding ZIP entry");
            Safe(parent+"/validate/"+name);if(entry.FullName.StartsWith('/')||entry.FullName.StartsWith('\\'))throw new IOException("Absolute ZIP path rejected");
            if(((entry.ExternalAttributes>>16)&0xF000)==0xA000)throw new IOException("ZIP symlink rejected");
            size=checked(size+entry.Length);if(size>8L*1024*1024*1024||entry.Length>1024L*1024*1024||entry.Length/Math.Max(1.0,entry.CompressedLength)>1000)throw new IOException("ZIP exceeds expansion safety budget");
        }
        string output=parent+"/native-extracted-"+Guid.NewGuid().ToString("N");Directory.CreateDirectory(paths.Write(output));
        foreach(var e in zip.Entries)
        {
            cancellation.ThrowIfCancellationRequested();
            string target=paths.Write(output+"/"+e.FullName.Replace('\\','/').TrimEnd('/'));
            if(e.FullName.EndsWith('/')||e.FullName.EndsWith('\\')){Directory.CreateDirectory(target);continue;}
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);using var input=e.Open();using var f=new FileStream(target,FileMode.CreateNew);input.CopyTo(f,1024*1024);f.Flush(true);
        }
        Write(marker,new{source=output});return paths.Read(output);
    }
    // Only data.yaml names are read. Dataset path directives are never followed.
    // Supports Roboflow inline lists and simple block lists/maps; YAML tags/anchors
    // and complex structures fail explicitly instead of being executed/inferred.
    static List<string> Tokens(string value)
    {
        List<string> result=[];var token=new StringBuilder();char quote='\0';
        foreach(char c in value){if(quote!='\0'){if(c==quote)quote='\0';else token.Append(c);}else if(c is '\'' or '"')quote=c;else if(c==','){result.Add(token.ToString().Trim());token.Clear();}else token.Append(c);}
        if(quote!='\0')throw new FormatException("Unclosed YAML class name quote");result.Add(token.ToString().Trim());return result;
    }
    static Dictionary<string,string> Names(string text)
    {
        Dictionary<string,string> result=[];bool block=false;int listIndex=0;
        foreach(string original in text.Split('\n'))
        {
            string line=original.Trim();if(line==""||line.StartsWith('#'))continue;
            if(line.StartsWith("names:",StringComparison.Ordinal))
            {
                string rest=line[6..].Trim();block=rest=="";
                if(rest.StartsWith('[')&&rest.EndsWith(']')){int i=0;foreach(string name in Tokens(rest[1..^1]))result[(i++).ToString()]=name;}
                else if(rest.StartsWith('{')&&rest.EndsWith('}')){foreach(string item in Tokens(rest[1..^1])){int colon=item.IndexOf(':');if(colon<1||!int.TryParse(item[..colon].Trim(),out int id)||id<0)throw new FormatException("Invalid YAML class mapping");result[id.ToString()]=item[(colon+1)..].Trim();}}
                else if(rest!="")throw new FormatException("Unsupported YAML names expression; use a plain list or numeric map");continue;
            }
            if(!block)continue;
            if(line.StartsWith("- ")){result[(listIndex++).ToString()]=Tokens(line[2..])[0];continue;}
            var match=Regex.Match(line,@"^(\d+)\s*:\s*(.+)$");if(match.Success){result[match.Groups[1].Value]=Tokens(match.Groups[2].Value)[0];continue;}
            block=false;
        }
        return result;
    }
    public Preview Inspect(string relative)
    {
        string source=Safe(relative);var p=new Preview();
        if(File.Exists(source)&&Path.GetExtension(source).Equals(".zip",StringComparison.OrdinalIgnoreCase))source=Unpack(source);
        if(File.Exists(source)&&Path.GetExtension(source).Equals(".json",StringComparison.OrdinalIgnoreCase))
        {
            var data=JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(source),JsonData.Options)??throw new FormatException("Empty manifest");
            if(data.SchemaVersion!=1||data.ClassesFile!="configs/annotation_classes.json")throw new FormatException("Only LukkoTumbo schema-v1 manifests supported; COCO/VOC unsupported");
            foreach(var r in data.Records)
            {
                string Rebase(string name){if(Path.IsPathRooted(name)||name.Replace('\\','/').Split('/').Any(x=>x is ".." or "."))throw new IOException("Manifest reference escapes selected folder");string path=Relative(Path.Combine(Path.GetDirectoryName(source)!,name));if(!File.Exists(Safe(path)))throw new IOException("Missing referenced manifest source");return path;}
                r.Image=Rebase(r.Image);r.SourceAnnotation=Rebase(r.SourceAnnotation);
            }
            p.Kind="desktop_manifest";p.Manifest=data;p.Images=data.Records.Count;p.Splits=data.Records.GroupBy(r=>r.OriginalSplit).ToDictionary(g=>g.Key,g=>g.Count());return p;
        }
        if(!Directory.Exists(source))throw new FormatException("Select an image/YOLO folder, YOLO ZIP or LukkoTumbo JSON");
        p.Source=Relative(source);var files=Files(source).Order(StringComparer.Ordinal).ToList();if(files.Count>200000)throw new IOException("File budget exceeded");
        foreach(string yaml in files.Where(f=>Path.GetFileName(f) is "data.yaml" or "data.yml"))foreach(var pair in Names(File.ReadAllText(yaml)))
        {if(p.Classes.TryGetValue(pair.Key,out string? old)&&old!=pair.Value)throw new FormatException("Conflicting source class names in YAML files");p.Classes[pair.Key]=pair.Value;}
        foreach(string image in files.Where(f=>new[]{".jpg",".jpeg",".png"}.Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase)))
        {
            cancellation.ThrowIfCancellationRequested();int w,h;try{using var input=File.OpenRead(image);using var codec=SkiaSharp.SKCodec.Create(input);if(codec==null)throw new IOException("Unreadable image header");w=codec.Info.Width;h=codec.Info.Height;if(w<=0||h<=0||(long)w*h>64000000)throw new IOException("Image exceeds 64 MP safety budget");input.Position=0;using var bitmap=new Bitmap(input);if(bitmap.PixelSize.Width!=w||bitmap.PixelSize.Height!=h)throw new IOException("Image dimension mismatch");}
            catch(Exception ex) when(ex is not OutOfMemoryException){p.Errors.Add(new{image=Relative(image),reason="corrupt_image: "+ex.Message});continue;}
            string rel=Path.GetRelativePath(source,image).Replace('\\','/');var parts=rel.Split('/');int component=Array.FindIndex(parts,s=>s.Equals("images",StringComparison.OrdinalIgnoreCase));string label=Path.ChangeExtension(image,".txt");if(component>=0){parts[component]="labels";label=Path.ChangeExtension(Path.Combine(source,Path.Combine(parts)),".txt");}
            string? labelRel=File.Exists(label)?Relative(label):null;if(labelRel!=null)Safe(labelRel);
            var e=new Entry{RelativeImage=rel,Image=Relative(image),ImageSha256=Hash(image),Width=w,Height=h,Label=labelRel,Split=rel.Split('/').FirstOrDefault(s=>s is "train" or "valid" or "val" or "test")??"unassigned"};
            try{e.OriginalAnnotation=labelRel==null?"":new UTF8Encoding(false,true).GetString(File.ReadAllBytes(label)).TrimStart('\uFEFF');}catch(DecoderFallbackException){e.Errors.Add("Source label is not UTF-8; raw bytes retained");}
            foreach(string line in e.OriginalAnnotation.Split('\n').Where(s=>!string.IsNullOrWhiteSpace(s)))
            {
                try
                {
                    var t=line.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries);int id=int.Parse(t[0],CultureInfo.InvariantCulture);if(id<0)throw new FormatException("Negative source class");string cid=id.ToString();p.Classes.TryAdd(cid,"class_"+cid);
                    var values=t.Skip(1).Select(v=>double.Parse(v,CultureInfo.InvariantCulture)).ToArray();if(values.Any(v=>!double.IsFinite(v)))throw new FormatException("Nonfinite coordinates");var row=new Row{SourceClassId=cid};
                    if(values.Length==4){var b=Polygon.ReadDetection(line,new(){{id,id}},out _);row.Box=[b[0]*w,b[1]*h,b[2]*w,b[3]*h];}
                    else{if(values.Length<6||values.Length%2!=0)throw new FormatException("Invalid polygon field count");row.Polygon=Enumerable.Range(0,values.Length/2).Select(i=>new NPoint(values[2*i],values[2*i+1])).ToList();if(row.Polygon.Count>3&&row.Polygon[0]==row.Polygon[^1])row.Polygon.RemoveAt(row.Polygon.Count-1);if(!Polygon.Valid(row.Polygon))throw new FormatException("Invalid polygon geometry");}
                    e.Rows.Add(row);string kind=row.Box.Length==4?"detection":"segmentation";p.Formats[kind]=p.Formats.GetValueOrDefault(kind)+1;
                }
                catch(Exception ex) when(ex is FormatException or OverflowException or IndexOutOfRangeException){e.Errors.Add(ex.Message);}
            }
            p.Entries.Add(e);p.Splits[e.Split]=p.Splits.GetValueOrDefault(e.Split)+1;if(string.IsNullOrWhiteSpace(e.OriginalAnnotation))p.MissingOrEmptyLabels++;if(e.Errors.Count>0)p.MalformedLabels++;
        }
        p.Images=p.Entries.Count;if(p.Images==0)throw new FormatException("No readable JPG/JPEG/PNG images found");if(p.Formats.Count>0)p.Kind="yolo";
        var used=p.Entries.Where(e=>e.Label!=null).Select(e=>e.Label!).ToHashSet(StringComparer.OrdinalIgnoreCase);p.UnpairedTextFiles=files.Where(f=>Path.GetExtension(f).Equals(".txt",StringComparison.OrdinalIgnoreCase)&&!used.Contains(Relative(f))).Select(Relative).ToList();return p;
    }
    static string LogicalImagePath(string path)
    {
        string[] parts = path.Split('/');
        for (int i = 0; i + 1 < parts.Length; i++)
        {
            if (parts[i] != "images") continue;
            int start = i > 0 && parts[i - 1] is "train" or "valid" or "val" or "test" ? i - 1 : i;
            return string.Join('/', parts.Skip(start));
        }
        return path;
    }

    string SourceLabelHash(string? label) => label == null ? HashText("") : Hash(Safe(label));

    bool Matches(Preview preview, DatasetManifest manifest, Dictionary<string,int>? mapping)
    {
        if (manifest.Records.Count != preview.Entries.Count ||
            manifest.Records.Any(record => !record.DatasetSource.StartsWith("desktop-import/", StringComparison.Ordinal)))
            return false;
        if (mapping != null && manifest.ImportMapping is {} known &&
            (known.Count != mapping.Count || known.Any(pair => !mapping.TryGetValue(pair.Key, out int target) || target != pair.Value)))
            return false;
        var matched = new HashSet<string>(StringComparer.Ordinal);
        var records = manifest.Records.ToLookup(r => LogicalImagePath(r.SourceImageId), StringComparer.Ordinal);
        foreach (var entry in preview.Entries)
        {
            var candidates = records[LogicalImagePath(entry.RelativeImage)];
            var record = candidates.SingleOrDefault(r => r.SourceImageId == entry.RelativeImage)
                ?? (candidates.Count() == 1 ? candidates.First() : null);
            if (record == null || !matched.Add(record.SourceImageId) || record.OriginalAnnotation != entry.OriginalAnnotation ||
                SessionStateStore.SourceHash(record) != entry.ImageSha256 || Hash(paths.Read(record.Image)) != entry.ImageSha256 ||
                SourceLabelHash(entry.Label) != SourceLabelHash(record.SourceAnnotation))
                return false;
            if (mapping == null) continue;
            if (record.AdditionalMetadata?.ContainsKey("source_annotations_unmapped") == true) return false;
            if (record.Instances.Count != entry.Rows.Count ||
                !entry.Rows.Zip(record.Instances).All(pair =>
                    mapping[pair.First.SourceClassId] == pair.Second.ClassId &&
                    preview.Classes[pair.First.SourceClassId] == pair.Second.OriginalClass))
                return false;
        }
        return true;
    }

    string? Existing(Preview preview, Dictionary<string,int>? mapping)
    {
        string folder = paths.Read("datasets/imports/registered");
        if (!Directory.Exists(folder) || preview.Entries.Count == 0) return null;
        var matches = new List<(string Path, DatasetManifest Data)>();
        foreach (string file in Directory.EnumerateFiles(folder, "desktop-manifest.json", SearchOption.AllDirectories))
        {
            cancellation.ThrowIfCancellationRequested();
            string relative = Relative(file);
            var data = JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(paths.Read(relative)), JsonData.Options);
            if (data != null && Matches(preview, data, mapping)) matches.Add((relative, data));
        }
        if (matches.Count <= 1) return matches.Count == 1 ? matches[0].Path : null;
        var saved = matches.Where(match => match.Data.Records.Any(r =>
            Directory.Exists(paths.Read("annotations/desktop-review/" + RevisionStore.Key(r))))).ToList();
        if (saved.Count == 1) return saved[0].Path;
        throw new IOException("Multiple registrations match this input. Reopen the intended registration from Registered datasets or select its class mapping.");
    }

    public object Register(Preview preview,string mappingJson,bool imagesOnly=false)
    {
        using var map=JsonDocument.Parse(mappingJson);if(map.RootElement.ValueKind!=JsonValueKind.Object)throw new FormatException("Mapping must be an object");
        var mapping=map.RootElement.EnumerateObject().ToDictionary(p=>p.Name,p=>p.Value.TryGetInt32(out int v)&&v is 0 or 1?v:throw new FormatException("Only explicit targets 0/1 allowed"));
        if(!imagesOnly&&preview.Classes.Keys.Any(k=>!mapping.ContainsKey(k)))throw new FormatException("Explicit mapping required for every source class");
        if (Existing(preview, imagesOnly ? null : mapping) is string existing)
            return new { manifest = existing, already_registered = true };
        string id;
        if (preview.Manifest == null)
        {
            var normalized = preview.Entries.Select(e => new[] { LogicalImagePath(e.RelativeImage), e.ImageSha256, SourceLabelHash(e.Label) })
                .OrderBy(e => e[0], StringComparer.Ordinal).ThenBy(e => e[1], StringComparer.Ordinal).ThenBy(e => e[2], StringComparer.Ordinal);
            id = HashText(JsonSerializer.Serialize(new { entries = normalized, imagesOnly,
                mapping = mapping.OrderBy(p => p.Key, StringComparer.Ordinal),
                classes = preview.Classes.OrderBy(p => p.Key, StringComparer.Ordinal) }))[..24];
        }
        else id = HashText(JsonSerializer.Serialize(preview.Manifest, JsonData.Options))[..24];
        string prefix = "datasets/imports/registered/" + id;
        string manifest = prefix + "/desktop-manifest.json";
        if(File.Exists(paths.Read(manifest)))return new{manifest,already_registered=true};
        var records=preview.Manifest?.Records??new List<ImageRecord>();
        foreach(var e in preview.Entries)
        {
            cancellation.ThrowIfCancellationRequested();Safe(e.Image);string label=e.Label??prefix+"/source-labels/"+HashText(e.RelativeImage)+".txt";
            if(e.Label==null){string file=paths.Write(label);Directory.CreateDirectory(Path.GetDirectoryName(file)!);if(!File.Exists(file)){using var f=new FileStream(file,FileMode.CreateNew);}else if(new FileInfo(file).Length!=0)throw new IOException("Reserved source placeholder changed");}
            var r=new ImageRecord{DatasetSource="desktop-import/"+id,SourceImageId=e.RelativeImage,Image=e.Image,SourceAnnotation=label,OriginalAnnotation=e.OriginalAnnotation,Width=e.Width,Height=e.Height,OriginalSplit=e.Split,Split=e.Split,SimilarityGroup=id+":"+e.RelativeImage,CorrectionRequired=e.Errors.Count>0,SourceFormat=e.Rows.Count>0&&e.Rows.All(o=>o.Polygon.Count>=3)&&e.Errors.Count==0?"segmentation":"detection",AdditionalMetadata=new(){{"image_sha256",JsonSerializer.SerializeToElement(e.ImageSha256)},{"import_label_errors",JsonSerializer.SerializeToElement(e.Errors)}}};
            if(imagesOnly){r.CorrectionRequired=false;r.SourceFormat="detection";r.AdditionalMetadata!.Remove("import_label_errors");r.AdditionalMetadata["source_annotations_unmapped"]=JsonSerializer.SerializeToElement(true);r.AdditionalMetadata["source_reference_rows"]=JsonSerializer.SerializeToElement(e.Rows,JsonData.Options);r.AdditionalMetadata["source_reference_classes"]=JsonSerializer.SerializeToElement(preview.Classes);r.AdditionalMetadata["source_reference_errors"]=JsonSerializer.SerializeToElement(e.Errors);}
            int index = 0;
            if (!imagesOnly)
                foreach (var row in e.Rows)
                {
                    var instance = new SegmentationInstance
                    {
                        InstanceId = HashText(e.RelativeImage + ":" + index++)[..24],
                        ClassId = mapping[row.SourceClassId],
                        OriginalClass = preview.Classes[row.SourceClassId]
                    };
                    if (row.Box.Length == 4) LabelGeometry.SetBox(instance, LabelGeometry.Normalize(row.Box, r), "mapped_yolo_box");
                    else LabelGeometry.SetPolygon(instance, row.Polygon, "mapped_yolo_polygon");
                    r.Instances.Add(instance);
                }
            records.Add(r);
        }
        Write(prefix+"/import-audit-"+Guid.NewGuid().ToString("N")+".json",preview);
        cancellation.ThrowIfCancellationRequested();string temporary = manifest + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Write(temporary, new DatasetManifest { SchemaVersion = 1, Records = records,
            ImportMapping = preview.Manifest == null && !imagesOnly ? mapping : null });
        try { File.Move(paths.Write(temporary), paths.Write(manifest)); }
        catch (IOException) when (File.Exists(paths.Read(manifest))) { return new { manifest, already_registered = true }; }
        return new { manifest, already_registered = false };
    }
    public async Task<string> Run(string action,string input,string mapping)
    {
        string output=".runtime/annotator-jobs/native-import-"+Guid.NewGuid().ToString("N")+"/result.json";
        await Task.Run(()=>{cancellation.ThrowIfCancellationRequested();object value=action is "inspect" or "inspect-images"?Inspect(input):action is "register" or "register-images" or "register-mapped"?Register(JsonSerializer.Deserialize<Preview>(File.ReadAllText(paths.Read(input)),JsonData.Options)!,mapping,action=="register-images"):throw new FormatException("Unknown import action");Write(output,value);});return output;
    }
}
