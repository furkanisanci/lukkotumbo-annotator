using System.Text.Json;
using Annotator.Services;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using LukkoTumbo.Core;

namespace Annotator.Views;

public partial class WorkspaceView
{
    async void VerifyDual(bool resume)
    {
        string log = Model.Paths.Write($".runtime/annotator-jobs/dual-{(resume ? "resume" : "save")}.log");
        Directory.CreateDirectory(Path.GetDirectoryName(log)!);
        var checks = new List<string>();
        void Check(bool result, string name)
        {
            if (!result) throw new InvalidOperationException(name + " / " + Model.Status);
            checks.Add("PASS " + name);
        }
        async Task Settle()
        {
            for (int i = 0; i < 500 && (busy || Model.Source == null); i++) await Task.Delay(20);
            if (busy) throw new TimeoutException("EXE remained busy");
        }
        async Task Press(Key key, KeyModifiers modifiers = KeyModifiers.None)
        {
            editor.Focus();
            editor.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = key, KeyModifiers = modifiers });
            await Settle();
        }
        const string manifest = "datasets/imports/dual-test/desktop-manifest.json";
        var model = Model;
        string disk = model.Paths.Read(manifest);
        try
        {
            await Settle();
            Check(model.TrackSessions, "actual session tracking enabled");
            if (resume)
            {
                Check(model.ManifestPath == manifest && model.Source?.SourceImageId == "legacy", "new process restores same workspace, dataset and image");
                var item = model.Session!.Current.Instances.Single();
                Check(item.GeometryType == null && item.PolygonPoints.Count == 4 && model.Session.Current.AnnotationVersion == 1,
                    "V1.6.0 four-vertex revision restored as original polygon");
                return;
            }

            var bases = model.Records;
            if (bases.Count == 0)
                bases = JsonSerializer.Deserialize<DatasetManifest>(File.ReadAllText(model.Paths.Read(
                    "datasets/staging/annotator-m21b-20261017/desktop-manifest-final.json")), JsonData.Options)!.Records;
            var names = new[] { "speed", "polygon", "box", "mixed", "negative", "skipped", "proposal", "legacy" };
            var sources = names.Select((name, i) =>
            {
                var r = JsonData.Copy(bases[i % bases.Count]);
                r.DatasetSource = "synthetic/dual";
                r.SourceImageId = name;
                r.SourceFormat = "detection";
                r.OriginalSplit = r.Split = "train";
                r.Instances.Clear();
                r.QuarantineReasons.Clear();
                r.Quarantined = r.CorrectionRequired = false;
                r.ReviewStatus = r.HumanReviewStatus = "pending_review";
                return r;
            }).ToArray();
            Directory.CreateDirectory(Path.GetDirectoryName(disk)!);
            File.WriteAllText(disk, JsonSerializer.Serialize(new DatasetManifest { SchemaVersion = 1, Records = [.. sources] }, JsonData.Options));
            if (model.HasActiveDataset) CompleteClose(true);
            LoadManifest(manifest);
            await Settle();
            if (model.Source == null) await RequestOpenAsync(sources[0]);
            string prefix = WorkingDataset.FolderFor(sources);
            string Stem(ImageRecord r) => RevisionStore.Key(r);
            string Mixed(ImageRecord r) => $"{prefix}/model-1-mixed/annotations/train/{Stem(r)}.json";
            string MixedImage(ImageRecord r) => $"{prefix}/model-1-mixed/images/train/{Stem(r)}{Path.GetExtension(r.Image)}";
            string Detect(ImageRecord r) => $"{prefix}/model-2-detection/labels/train/{Stem(r)}.txt";
            bool Exists(string path) => File.Exists(model.Paths.Read(path));
            string Read(string path) => File.ReadAllText(model.Paths.Read(path));
            JsonElement Entry(ImageRecord r) => JsonSerializer.Deserialize<JsonElement>(Read(Mixed(r)));
            var window = (Window)TopLevel.GetTopLevel(this)!;
            var pointer = new Pointer(186, PointerType.Mouse, true);
            Point Root(Point p) => editor.TranslatePoint(p, window)!.Value;
            Point Screen(NPoint point)
            {
                var p = editor.View.ToScreen(point,100,100);
                return new Point(p.X,p.Y);
            }
            void Drag(Point start, Point end)
            {
                editor.RaiseEvent(new PointerPressedEventArgs(editor, pointer, window, Root(start), 1,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None, 1));
                editor.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, editor, pointer, window, Root(end), 2,
                    new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.Other), KeyModifiers.None));
                editor.RaiseEvent(new PointerReleasedEventArgs(editor, pointer, window, Root(end), 3,
                    new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased), KeyModifiers.None, MouseButton.Left));
            }
            void DrawBox(int cid, NPoint a, NPoint z)
            {
                model.ActiveClass = cid;
                model.PotholeBoxMode = cid == 0;
                editor.BeginLabel();
                Drag(Screen(a), Screen(z));
                Check(model.Session!.Current.Instances.Last().GeometryType == "box", "mouse drag creates final box");
            }
            void DrawPolygon()
            {
                model.ActiveClass = 0;
                model.PotholeBoxMode = false;
                editor.BeginLabel();
                editor.AddVertex(new(.20,.20));
                editor.AddVertex(new(.80,.20));
                editor.AddVertex(new(.55,.80));
                editor.ClosePolygon();
            }
            DrawBox(1, new(.2,.2), new(.8,.8));
            var bump = model.Session!.Current.Instances.Single();
            var id = bump.InstanceId;
            var original = bump.LabelBox.ToArray();
            Drag(Screen(new(.5,.5)),Screen(new(.55,.55)));
            Check(!original.SequenceEqual(model.Session.Current.Instances[0].LabelBox), "box can be moved");
            var handle = editor.ResizeHandles()[ResizeHandle.East];
            Drag(handle, handle + new Vector(10,0));
            Check(model.Session.Current.Instances[0].InstanceId == id && model.Session.Current.Instances[0].PolygonPoints.Count == 0,
                "resize retains box identity and no polygon");
            await Press(Key.Right);
            var speed = Entry(sources[0]);
            Check(model.Source?.SourceImageId=="polygon" && speed.GetProperty("masks").GetArrayLength()==0 &&
                Read(Detect(sources[0])).StartsWith("1 "), "Right saves speed bump with detection targets in both models and zero mask targets");

            DrawPolygon();
            await Press(Key.S, KeyModifiers.Control);
            Check(Entry(sources[1]).GetProperty("masks").GetArrayLength()==1 &&
                Read(Detect(sources[1]))=="0 0.5000000000 0.5000000000 0.6000000000 0.6000000000\n",
                "Ctrl+S writes pothole polygon and exact tight detection box");
            await Press(Key.Right);

            DrawBox(0, new(.25,.25), new(.65,.65));
            this.FindControl<Button>("Draft")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle();
            Check(!Exists(Mixed(sources[2])) && Exists(Detect(sources[2])), "Save Draft writes box-only pothole only to Model 2");
            await Press(Key.Right);

            DrawBox(1, new(.1,.1), new(.35,.35));
            DrawBox(0, new(.3,.3), new(.8,.8));
            string potholeId = model.Session!.Current.Instances.Last().InstanceId;
            await Press(Key.S, KeyModifiers.Control);
            Check(!Exists(Mixed(sources[3])) && Read(Detect(sources[3])).Split('\n',StringSplitOptions.RemoveEmptyEntries).Length==2,
                "mixed image withheld entirely while pothole has only a box");
            DrawPolygon();
            await Press(Key.S, KeyModifiers.Control);
            Check(Entry(sources[3]).GetProperty("masks")[0].GetProperty("instance_id").GetString()==potholeId &&
                model.Session.Current.Instances.Count==2,"adding polygon preserves object ID and makes image eligible");
            await Press(Key.Z, KeyModifiers.Control);
            await Press(Key.S, KeyModifiers.Control);
            Check(!Exists(Mixed(sources[3])) && !Exists(MixedImage(sources[3])),"Undo and save withdraw both Model 1 image and annotation");
            await Press(Key.Y, KeyModifiers.Control);
            await Press(Key.S, KeyModifiers.Control);
            Check(Exists(Mixed(sources[3])),"Redo restores eligibility");
            model.SelectedIndex=1;
            await Press(Key.Back);
            await Press(Key.S, KeyModifiers.Control);
            Check(Entry(sources[3]).GetProperty("targets").GetArrayLength()==1 && Read(Detect(sources[3])).StartsWith("1 ") &&
                Read(Detect(sources[3])).Count(c=>c=='\n')==1,"Backspace removes the same target in both model outputs");
            await Press(Key.Right);

            model.ConfirmNegative();
            await Press(Key.Right);
            Check(Read(Detect(sources[4]))=="" && Entry(sources[4]).GetProperty("confirmed_negative").GetBoolean(),
                "explicit negative is written in both models");
            await Press(Key.Right);
            Check(!Exists(Detect(sources[5])) && model.Store.LoadLatest(sources[5]).AnnotationVersion==0,"skipped image remains unlabeled");

            var pending = new SegmentationInstance { ClassId=0, IsProposal=true, BoxPrompt=[10,10,80,80],
                PolygonPoints=[new(.1,.1), new(.8,.1), new(.5,.8)] };
            model.Edit(r=>r.Instances.Add(pending));
            await Press(Key.Right);
            Check(!Exists(Detect(sources[6])) && !Exists(Mixed(sources[6])), "unaccepted SAM proposal is excluded");
            // Build a historical revision with the V1.6.0 fields and an unrelated SAM prompt.
            var legacy = JsonData.Copy(sources[7]);
            legacy.Instances.Add(new() { ClassId=1, BoxPrompt=[0,0,12,12],
                PolygonPoints=[new(.25,.3),new(.75,.3),new(.70,.70),new(.20,.7)] });
            legacy.AnnotationVersion=1;
            string legacyFile=model.Paths.Write(RevisionStore.RelativePath(legacy));
            Directory.CreateDirectory(Path.GetDirectoryName(legacyFile)!);
            File.WriteAllText(legacyFile,JsonSerializer.Serialize(legacy,JsonData.Options));
            string export = DualTrainingOutput.Export(model.Paths, model.Records, model.Store);
            var legacyTarget=Entry(sources[7]).GetProperty("targets")[0];
            Check(export==prefix && legacyTarget.GetProperty("geometry_source").GetString()=="polygon_bounds" &&
                legacyTarget.GetProperty("box")[0].GetDouble()==.2 && legacyTarget.GetProperty("box")[2].GetDouble()==.75,
                "export derives legacy bump box from corrected geometry rather than original SAM prompt");
            byte[] stable=File.ReadAllBytes(model.Paths.Read(Detect(sources[7])));
            Check(DualTrainingOutput.Export(model.Paths,model.Records,model.Store)==export &&
                stable.SequenceEqual(File.ReadAllBytes(model.Paths.Read(Detect(sources[7])))),
                "repeat export keeps the same output paths and bytes");
            Check(Directory.GetFiles(model.Paths.Read(prefix+"/model-2-detection/labels/train"),"*.txt").Length==6,
                "only one canonical label per eligible image");
            checks.Add("BUNDLE "+model.Paths.Read(prefix));
        }
        catch(Exception error){checks.Add("FAIL "+error);}
        finally
        {
            File.WriteAllLines(log,checks);
            allowClose=true;
            ((IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!).Shutdown(checks.Any(c=>c.StartsWith("FAIL"))?1:0);
        }
    }
}
