using System.Diagnostics;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Interactivity;
using LukkoTumbo.Core;

namespace Annotator.Views;

public partial class WorkspaceView
{
    // Real GPU run of sources A and B in a disposable workspace. It shows that the program works, not how good a model is.
    async void RunV160Trial()
    {
        var log = new List<string>();
        string folder = ".runtime/annotator-jobs/v160-trial";
        try
        {
            for (int n = 0; busy && n < 400; n++) await Task.Delay(10);
            if (!Model.Paths.Root.Contains("annotator-v160-trial-", StringComparison.Ordinal)) throw new InvalidOperationException("Disposable trial workspace required");
            Directory.CreateDirectory(Model.Paths.Write(folder + "/x"));
            confirmBatch = text => { log.Add(text.Replace("\n", " ")); return Task.FromResult(true); };
            async Task Shot(string name)
            {
                await Task.Delay(250);
                using var bitmap = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height));
                bitmap.Render(this);
                using var stream = new FileStream(Model.Paths.Write($"{folder}/{name}.png"), FileMode.Create);
                bitmap.Save(stream);
            }
            async Task<string> Batch()
            {
                double gpu = 0;
                var watch = Stopwatch.StartNew();
                this.FindControl<Button>("ProposeDataset")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                await Task.Delay(20);
                while (modelCancellation != null) { gpu = Math.Max(gpu, modelProgress?.GpuPeakMib ?? 0); await Task.Delay(10); }
                return $"{watch.Elapsed.TotalSeconds:0.0} sn, GPU tepe {gpu:0} MiB, {modelMessage}";
            }
            foreach (string mode in new[] { "A", "B" })
            {
                if (Model.HasActiveDataset) CompleteClose(true);
                Model.Load($"datasets/imports/trial/{mode}.json"); RefreshList();
                this.FindControl<CheckBox>("SourceBoxes")!.IsChecked = mode == "A";
                this.FindControl<CheckBox>("SourceYolo")!.IsChecked = mode == "B";
                await RequestOpenAsync(Model.Records[0]);
                log.Add($"{mode}: {await Batch()}");
                log.Add($"{mode} tekrar: {await Batch()}");
                foreach (var r in Model.Records)
                {
                    var pending = Model.Pending(r);
                    log.Add($"  {mode} {r.SourceImageId}: {r.Instances.Count} kutu, {pending.Count} öneri, " + string.Join(" ", pending.Select(p => $"[{p.ClassId} Y{p.YoloScore:0.00} S{p.SamScore:0.00} {p.YoloPolygon.Count}/{p.SamPolygon.Count}]")));
                }
                foreach (int index in new[] { 0, 12, 17 })
                { await RequestOpenAsync(Model.Records[index]); await Shot($"{mode}-{index:00}"); }
                int labels = Directory.Exists(Model.Paths.Read(WorkingDataset.LabeledRoot)) ? Directory.GetFiles(Model.Paths.Read(WorkingDataset.LabeledRoot), "*.txt", SearchOption.AllDirectories).Length : 0;
                log.Add($"{mode}: kabul öncesi etiket dosyası {labels}");
            }
            this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex = detectionModels.FindIndex(m => m.File != Model.ProposalModel!.File);
            log.Add($"B {Model.ProposalModel!.File}: {await Batch()}");
            this.FindControl<ComboBox>("ModelSelector")!.SelectedIndex = detectionModels.FindIndex(m => m.Demo);
            await RequestOpenAsync(Model.Records[0]);
            int before = Model.CurrentPending.Count;
            await Propose([Model.Session!.Current.Width * .3, Model.Session.Current.Height * .4, Model.Session.Current.Width * .7, Model.Session.Current.Height * .8], false);
            log.Add($"Elle SAM kutusu: öneri {before} → {Model.CurrentPending.Count}, kayıttaki nesne {Model.Session.Current.Instances.Count}, seçili kaynak {Model.SelectedProposal?.Source}");
            Model.AcceptProposal();
            await Shot("manual-accepted");
            await SavePendingAsync();
            var saved = Model.Store.LoadLatest(Model.Source!);
            log.Add($"Kabul ve kayıt: {saved.WorkingExport?.State}, nesne {saved.Instances.Count}, kaynak bilgisi {saved.Instances[0].AdditionalMetadata!.ContainsKey(ProposalReview.Accepted)}");
        }
        catch (Exception ex) { log.Add("FAIL " + ex); }
        finally
        {
            File.WriteAllLines(Model.Paths.Write(folder + "/sonuc.txt"), log);
            DisposeModels();
            allowClose = true;
            ((IClassicDesktopStyleApplicationLifetime)Avalonia.Application.Current!.ApplicationLifetime!).Shutdown(log.Any(l => l.StartsWith("FAIL ")) ? 1 : 0);
        }
    }
}
