using System.Text.Json;
using LukkoTumbo.Core;

public static class V160CoreChecks
{
    static readonly List<NPoint> Shape = [new(.1,.1),new(.4,.1),new(.4,.4),new(.1,.4)], Other = [new(.12,.12),new(.38,.12),new(.25,.38)];
    static readonly string Image = new('a', 64), V8 = new('8', 64), V7 = new('7', 64), Sam = new('5', 64);
    static readonly double[] Low = [.15, .25];

    static (PathPolicy Paths, RevisionStore Store, ImageRecord Source) Fixture(params SegmentationInstance[] instances)
    {
        string root = Path.Combine(Environment.CurrentDirectory, ".runtime", $"v160-core-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(root, "datasets", "raw"));
        File.WriteAllText(Path.Combine(root, "datasets", "raw", "a.jpg"), "synthetic image bytes");
        File.WriteAllText(Path.Combine(root, "datasets", "raw", "a.txt"), "");
        var paths = new PathPolicy(root);
        return (paths, new RevisionStore(paths, [0,1]), new() { DatasetSource = "synthetic/v160", SourceImageId = "a.jpg", Image = "datasets/raw/a.jpg",
            SourceAnnotation = "datasets/raw/a.txt", Width = 100, Height = 100, Instances = [.. instances] });
    }
    static SegmentationInstance Box(int cid = 0, params double[] box) => new() { InstanceId = Guid.NewGuid().ToString("N"), ClassId = cid, BoxPrompt = box.Length == 4 ? box : [10,10,40,40] };
    static ModelProposal Make(string source, double[]? box = null, int cid = 0, double score = .5, string model = "", string target = "")
    {
        var p = new ModelProposal { ImageSha256 = Image, Source = source, ClassId = cid, Box = box ?? [10,10,40,40], SamPolygon = Shape.ToList(), SamScore = .9,
            SamModelSha256 = Sam, ConverterVersion = "raster-v3.0", TargetInstanceId = target, GeometryMetrics = JsonSerializer.SerializeToElement(new { geometry_valid = true, requires_correction = false }) };
        if (source == ModelProposal.Yolo) { p.YoloPolygon = Other.ToList(); p.YoloScore = score; p.Threshold = Low[cid]; p.YoloModel = "m.pt"; p.YoloModelSha256 = model == "" ? V8 : model; }
        p.ProposalId = ModelProposal.Identity(p);
        return p;
    }
    static ProposalRun[] Runs(params ModelProposal[] p) => [new() { ImageSha256 = Image, Proposals = [.. p] }];

    public static int Run()
    {
        int count = 0;
        void Check(bool success, string name) { if (!success) throw new InvalidOperationException(name); count++; Console.WriteLine("PASS V160 " + name); }
        void Rejects(Action action, string name) { try { action(); } catch (Exception ex) when (ex is not InvalidOperationException { Message: "unreachable" }) { Check(true, name); return; } throw new InvalidOperationException(name); }

        {
            string root = Path.Combine(Environment.CurrentDirectory, ".runtime", $"v160-models-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path.Combine(root, "models"));
            var backend = new PathPolicy(root);
            byte[] bytes = [1,2,3];
            string sha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)).ToLowerInvariant();
            void Model(string name, string? json) { File.WriteAllBytes(Path.Combine(root, "models", name + ".pt"), bytes); if (json != null) File.WriteAllText(Path.Combine(root, "models", name + ".json"), json); }
            string Json(string name, string extra, string hash = "", string classes = "{\"0\":\"pothole\",\"1\":\"speed_bump\"}") =>
                $"{{\"dosya\":\"{name}.pt\",\"sha256\":\"{(hash == "" ? sha : hash)}\",\"sinif_sirasi\":{classes},\"imgsz\":640{extra}}}";
            Model("seven", Json("seven", ",\"secilen_demo_esigi\":0.4"));
            Model("eight", Json("eight", ",\"secilen_demo_esigi\":{\"cukur\":0.35,\"kasis\":0.5},\"demo_modeli\":true"));
            Model("nojson", null);
            var list = ModelCatalog.List(backend);
            Check(list.Select(m => m.File).SequenceEqual(["eight.pt","seven.pt"]), "only weights with a JSON beside them are listed");
            Check(list[1].DemoThresholds!.SequenceEqual([.4,.4]) && list[0].DemoThresholds!.SequenceEqual([.35,.5]), "demo threshold is read as one number and per class");
            Check(ModelCatalog.Default(list) == list[0], "the single demo model is preselected");
            ModelCatalog.Verify(backend, list[0]);
            Model("second", Json("second", ",\"demo_modeli\":true"));
            Check(ModelCatalog.Default(ModelCatalog.List(backend)) == null, "two demo models leave the choice to the user");
            Check(ModelCatalog.Default([list[1]]) == null, "no demo model leaves the choice to the user");
            Check(ModelCatalog.Read(backend, "second.pt").DemoThresholds == null, "missing demo threshold is not invented");
            foreach (string field in new[] { "dosya", "sha256", "sinif_sirasi", "imgsz" })
            {
                Model("bad", Json("bad", "").Replace($"\"{field}\"", "\"x\""));
                var bad = ModelCatalog.Read(backend, "bad.pt");
                Check(bad.Error.Contains(field), $"missing {field} is named and the model is refused");
                Rejects(() => ModelCatalog.Verify(backend, bad), $"model without {field} cannot be loaded");
            }
            Model("bad", Json("bad", "", new string('0', 64)));
            Rejects(() => ModelCatalog.Verify(backend, ModelCatalog.Read(backend, "bad.pt")), "wrong model SHA256 is refused");
            Model("bad", Json("bad", "", "", "{\"0\":\"speed_bump\",\"1\":\"pothole\"}"));
            Check(ModelCatalog.Read(backend, "bad.pt").Error != "", "swapped class order is refused");
            Model("bad", Json("other", ""));
            Check(ModelCatalog.Read(backend, "bad.pt").Error != "", "JSON of another file is refused");

            Check(!ProtectedImages.Load(backend).Exists && ProtectedImages.Load(backend).Notice == "" && !ProtectedImages.Load(backend).Blocks(Image), "without a protected list everything runs and nothing is shown");
            Directory.CreateDirectory(Path.Combine(root, "configs"));
            string guard = Path.Combine(root, ProtectedImages.File);
            foreach (string text in new[] { $"[\"{Image.ToUpperInvariant()}\"]", $"{{\"images\":[{{\"sha256\":\"{Image}\"}}]}}" })
            {
                File.WriteAllText(guard, text);
                var guarded = ProtectedImages.Load(backend);
                Check(guarded.Blocks(Image) && !guarded.Blocks(V8) && guarded.Count == 1 && guarded.Notice.Contains("Protected images: 1."), "protected image list is honoured");
            }
            File.WriteAllText(guard, "[\"short\"]");
            Check(ProtectedImages.Load(backend).Blocks(V8), "unreadable protected list blocks every image");
        }

        {
            var (paths, store, source) = Fixture(Box());
            var proposals = new ProposalStore(paths);
            var box = Make(ModelProposal.ExistingBox, target: source.Instances[0].InstanceId);
            proposals.Save(source, new() { ImageSha256 = Image, Kind = "batch", Done = ["k"], Proposals = [box] });
            var loaded = proposals.Load(source);
            Check(loaded.Count == 1 && loaded[0].Done.SequenceEqual(["k"]) && loaded[0].Proposals[0].SamPolygon.SequenceEqual(Shape), "proposal survives restart");
            Check(!File.ReadAllText(Directory.GetFiles(paths.Read(ProposalStore.Root), "*.json", SearchOption.AllDirectories)[0]).Contains("accepted"), "store holds no accepted state");
            Check(Directory.GetFiles(paths.Read(ProposalStore.Root), "*.pending", SearchOption.AllDirectories).Length == 0, "atomic write leaves no partial file");
            string folder = Path.GetDirectoryName(Directory.GetFiles(paths.Read(ProposalStore.Root), "*.json", SearchOption.AllDirectories)[0])!;
            File.WriteAllText(Path.Combine(folder, "p9.json"), "{ broken");
            File.WriteAllText(Path.Combine(folder, "x.pending"), "{ partial");
            Check(proposals.Load(source).Count == 1, "corrupt or partial proposal file is ignored");
            Rejects(() => paths.Write("annotations/other/x.json"), "other annotation folders remain read-only");
            Rejects(() => paths.Write("annotations/model-proposals-x/x.json"), "similar folder name is not writable");
            Check(store.LoadLatest(source).AnnotationVersion == 0 && source.Instances[0].PolygonPoints.Count == 0, "storing a proposal touches no annotation");
            store.Save(source, "", false);
            Check(source.WorkingExport!.State == "incomplete" && store.Reconcile(source) == null, "save and reconcile do not turn a proposal into a label");
            Rejects(() => WorkingDataset.Export(paths, [source], store), "export contains no unaccepted proposal");

            var session = new EditSession(store.LoadLatest(source));
            var runs = proposals.Load(source);
            List<ModelProposal> Pending() => ProposalReview.Pending(session.Current, runs, V8, Low);
            string id = session.Current.Instances[0].InstanceId;
            session.Change(r => ProposalReview.Accept(r, box, false));
            var filled = session.Current.Instances[0];
            Check(session.Current.Instances.Count == 1 && filled.InstanceId == id && filled.PolygonPoints.SequenceEqual(Shape), "accepting a box proposal fills that box without a new object");
            var meta = filled.AdditionalMetadata![ProposalReview.Accepted];
            Check(meta.GetProperty("proposal_id").GetString() == box.ProposalId && meta.GetProperty("sam_model_sha256").GetString() == Sam &&
                meta.GetProperty("image_sha256").GetString() == Image && meta.GetProperty("converter_version").GetString() == "raster-v3.0" && !meta.GetProperty("human_edited").GetBoolean(), "provenance moves to the accepted object");
            Check(Pending().Count == 0, "accepted state is derived from the record");
            session.Undo();
            Check(Pending().Count == 1 && session.Current.Instances[0].PolygonPoints.Count == 0, "Undo brings the proposal back");
            session.Redo();
            Check(Pending().Count == 0, "Redo accepts it again");
            session.Change(r => r.Instances[0].PolygonPoints[0] = new(.11,.11));
            meta = session.Current.Instances[0].AdditionalMetadata![ProposalReview.Accepted];
            Check(meta.GetProperty("human_edited").GetBoolean() && meta.GetProperty("proposal_id").GetString() == box.ProposalId && meta.GetProperty("sam_polygon").GetArrayLength() == 4, "later vertex edit sets human_edited and keeps the model data");
            session.Undo();
            Check(!session.Current.Instances[0].AdditionalMetadata![ProposalReview.Accepted].GetProperty("human_edited").GetBoolean(), "Undo of the edit clears human_edited");
            var record = session.Current;
            store.Save(record, "", false);
            Check(record.WorkingExport!.State == "complete" && store.LoadLatest(source).Instances[0].AdditionalMetadata!.ContainsKey(ProposalReview.Accepted), "accepted proposal becomes a label and keeps provenance on disk");
            Check(ProposalReview.Pending(store.LoadLatest(source), proposals.Load(source), V8, Low).Count == 0, "accepted state survives restart");
        }

        {
            var (paths, store, source) = Fixture(Box());
            var box = Make(ModelProposal.ExistingBox, target: source.Instances[0].InstanceId);
            var session = new EditSession(source);
            session.Change(r => ProposalReview.Reject(r, box, false));
            Check(session.Current.Instances.Count == 1 && ProposalReview.Pending(session.Current, Runs(box), V8, Low).Count == 0, "reject drops the mask and keeps the source box");
            session.Undo();
            Check(ProposalReview.Pending(session.Current, Runs(box), V8, Low).Count == 1, "Undo restores a rejected proposal");
            session.Change(r => { (r.AdditionalMetadata ??= new())["deleted_polygons"] = JsonSerializer.SerializeToElement(new[] { new { class_id = 1 } }); r.AdditionalMetadata["deleted_extras_confirmed"] = JsonSerializer.SerializeToElement(false); });
            string unresolved = session.Current.AdditionalMetadata!["deleted_polygons"].GetRawText();
            session.Change(r => ProposalReview.Reject(r, box, true));
            var removed = session.Current.AdditionalMetadata![ProposalReview.RemovedBoxes];
            Check(session.Current.Instances.Count == 0 && removed.GetArrayLength() == 1 && removed[0].GetProperty("decision").GetString() == "human_removed_source_box" &&
                removed[0].GetProperty("instance").GetProperty("box_prompt").GetArrayLength() == 4, "Shift+X records the removed box as a human decision");
            Check(session.Current.AdditionalMetadata["deleted_polygons"].GetRawText() == unresolved && session.Current.AdditionalMetadata["deleted_extras_confirmed"].ValueKind == JsonValueKind.False,
                "Shift+X does not confirm another unresolved deletion");
            store.Save(session.Current, "", false);
            Check(session.Current.WorkingExport!.State == "incomplete" && !session.Current.DesktopNegativeConfirmed && !session.Current.Negative, "rejecting everything does not make the image negative");
            session.Undo();
            Check(session.Current.Instances.Count == 1 && !session.Current.AdditionalMetadata!.ContainsKey(ProposalReview.RemovedBoxes), "Undo restores the removed box");

            var (_, clean, empty) = Fixture(Box());
            var only = new EditSession(empty);
            only.Change(r => ProposalReview.Reject(r, box, true));
            clean.Save(only.Current, "", false);
            Check(only.Current.WorkingExport!.State == "incomplete", "removed box alone gives no empty label");
            only.Change(r => { r.Negative = true; r.DesktopNegativeConfirmed = true; });
            clean.Save(only.Current, "", false);
            Check(only.Current.WorkingExport!.State == "complete", "only explicit confirmation makes the image negative");
        }

        {
            var (_, _, source) = Fixture(new SegmentationInstance { ClassId = 0, PolygonPoints = Shape.ToList() });
            var same = Make(ModelProposal.Yolo, [12,10,40,40]);
            var otherClass = Make(ModelProposal.Yolo, [12,10,40,40], 1);
            var far = Make(ModelProposal.Yolo, [60,60,90,90], score: .2);
            var seven = Make(ModelProposal.Yolo, [60,60,91,91], model: V7);
            List<ModelProposal> Pending(string model, params double[] limits) => ProposalReview.Pending(source, Runs(same, otherClass, far, seven), model, limits);
            Check(Pending(V8, Low).SequenceEqual([otherClass, far]), "YOLO duplicate of a same-class object is hidden, other class stays");
            Check(Pending(V7, Low).SequenceEqual([seven]) && Pending("", Low).Count == 0, "only proposals of the selected model are shown");
            Check(Pending(V8, .2, .25).SequenceEqual([otherClass]) && Pending(V8, .19, .5).SequenceEqual([far]), "class thresholds filter with score > threshold");
            Check(source.Instances.Count == 1, "switching model or threshold changes no label");
            var session = new EditSession(source);
            session.Change(r => ProposalReview.Accept(r, far, true));
            Check(session.Current.Instances.Count == 2 && session.Current.Instances[1].PolygonPoints.SequenceEqual(Other) &&
                session.Current.Instances[1].AdditionalMetadata![ProposalReview.Accepted].GetProperty("accepted_polygon").GetString() == "yolo", "the YOLO polygon can be accepted instead of SAM");
            Check(ProposalReview.Pending(session.Current, Runs(seven), V7, Low).Count == 0, "other model does not offer an object that was already accepted");
            Rejects(() => session.Change(r => ProposalReview.Accept(r, far, false)), "the same proposal cannot be accepted twice");
            session.Change(r => { r.AdditionalMetadata ??= new(); r.AdditionalMetadata["deleted_polygons"] = JsonSerializer.SerializeToElement(new[] { r.Instances[1] }, JsonData.Options); r.Instances.RemoveAt(1); });
            Check(ProposalReview.Pending(session.Current, Runs(far), V8, Low).Count == 0, "an accepted object deleted by a person is not offered again");
            var yoloOnly = Make(ModelProposal.Yolo, [60,60,90,90]);
            yoloOnly.SamPolygon = [];
            Check(yoloOnly.Points(false).SequenceEqual(Other), "YOLO polygon is used when SAM has none");
        }

        {
            // Same shape as the three old records: an already stored is_proposal mask stays exactly as it was.
            var (_, store, source) = Fixture(new SegmentationInstance { ClassId = 1, PolygonPoints = Shape.ToList(), IsProposal = true, BoxPrompt = [10,10,40,40] });
            store.Save(source, "", false);
            Check(source.WorkingExport!.State == "complete" && store.LoadLatest(source).Instances[0].IsProposal, "old is_proposal records keep their saved label");
            var (_, held, box) = Fixture(new SegmentationInstance { ClassId = 1, PolygonPoints = [], IsProposal = true, RequiresCorrection = true, BoxPrompt = [10,10,40,40] });
            held.Save(box, "", false);
            Check(box.WorkingExport!.State == "incomplete" && box.Instances.Count == 1, "old empty is_proposal record stays pending");
        }

        {
            var model = new DetectionModel("m.pt", V8, 640, null, false, "");
            string key = ProposalStore.YoloKey(Image, model, [.15,.25], Sam, "raster-v3.0");
            Check(key == ProposalStore.YoloKey(Image, model, [.15,.25], Sam, "raster-v3.0") && key != ProposalStore.YoloKey(Image, model, [.15,.3], Sam, "raster-v3.0") &&
                key != ProposalStore.YoloKey(Image, model, [.2,.25], Sam, "raster-v3.0") && key != ProposalStore.YoloKey(Image, model with { Sha256 = V7 }, [.15,.25], Sam, "raster-v3.0") &&
                key != ProposalStore.YoloKey(V7, model, [.15,.25], Sam, "raster-v3.0"), "resume key needs the same image, model and both thresholds");
        }
        return count;
    }
}
