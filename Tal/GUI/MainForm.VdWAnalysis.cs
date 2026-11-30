// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// MainForm partial — van der Waals analysis run and reporting.

using System.Diagnostics;
using System.Text;
using Tal.Cavity;
using Tal.Diagnostics;
using Tal.GUI;

namespace Tal
{
    public partial class MainForm
    {
        #region VdW Analysis

        private async Task RunVdWAnalysisAsync(Molecule molecule, CavityDetector detector, DebugWindow debugWin)
        {
            VdWAnalysisResults results = null;
            float userResolution = Flags.Instance.Resolution;
            bool resolutionOverridden = false;

            // Worker-thread messages (VdWScaleAnalyzer, CavityDetector, Marching Cubes …) go through
            // SafeDebugLogger; without an attached window they only reach Debug.WriteLine and the Debug
            // window shows no progress. Attach it here (UI thread) — the drain timer shows them at 1 Hz.
            SafeDebugLogger.AttachDebugWindow(debugWin);

            try
            {
                debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);
                debugWin.Log("              VDW SCALING ANALYSIS STARTED", System.Drawing.Color.Cyan);
                debugWin.Log($"              {DateTime.Now}", System.Drawing.Color.Cyan);
                debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);

                if (!detector.HasBaseSDF)
                {
                    debugWin.Log("No base SDF available. Computing base SDF first...", System.Drawing.Color.Yellow);
                    SetStatus("Computing base SDF...", $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");

                    // ComputeBaseSDFAsync has no internal await (synchronous SDF) — run it off the UI thread
                    bool baseOk = await Task.Run(() => detector.ComputeBaseSDFAsync(CavityDetector.BASE_SDF_RADIUS));
                    if (!baseOk)
                    {
                        debugWin.Log("❌ Failed to compute base SDF!", System.Drawing.Color.Red);
                        SetStatus("Failed to compute base SDF", $"Structures: {StructureStorage.Instance.StructureCount}", "❌");
                        return;
                    }
                    debugWin.Log("✅ Base SDF computed successfully", System.Drawing.Color.LightGreen);
                }

                // The analysis rebuilds the SDF for 21 scales on the current grid. A fine grid
                // (e.g. h = 0.07 Å left from the setting-invariance test) gives ~16 M voxels per scale
                // and the run takes very long without looking busy. Ask before such a run.
                long voxels = (long)detector.SupercellResX * detector.SupercellResY * detector.SupercellResZ;
                var baseSdf = detector.GetBaseSDF();
                if (voxels == 0 && baseSdf != null)
                    voxels = baseSdf.LongLength;
                const float SuggestedH = 0.10f;
                const long LargeGrid = 6_000_000;
                if (voxels > LargeGrid && userResolution < SuggestedH)
                {
                    double ratio = Math.Pow(userResolution / SuggestedH, 3);
                    var answer = MessageBox.Show(this,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "The current voxel size h = {0:F3} Å gives about {1:F1} M voxels per scale.\n" +
                            "The VdW analysis rebuilds the SDF for 21 scales, so this run can take a long time.\n\n" +
                            "Yes – run this analysis with h = {2:F2} Å (≈ {3:F1} M voxels, the setting is restored afterwards)\n" +
                            "No – keep h = {0:F3} Å\n" +
                            "Cancel – do not start",
                            userResolution, voxels / 1e6, SuggestedH, voxels * ratio / 1e6),
                        "VdW Analysis – grid size", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                    if (answer == DialogResult.Cancel)
                    {
                        debugWin.Log("VdW analysis not started (grid size).", System.Drawing.Color.Orange);
                        SetStatus("VdW analysis not started", $"Structures: {StructureStorage.Instance.StructureCount}", "ℹ️");
                        return;
                    }
                    if (answer == DialogResult.Yes)
                    {
                        Flags.Instance.Resolution = SuggestedH;
                        resolutionOverridden = true;
                    }
                }

                detector.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
                detector.UpdateVdwMultiplier(CavityDetector.BASE_SDF_RADIUS);
                detector.UpdateRes(Flags.Instance.Resolution);
                if (detector.Scanner != null)
                {
                    detector.Scanner.VoxelSize = Flags.Instance.Resolution;
                    detector.Scanner.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
                }

                debugWin.Log($"Using resolution: {Flags.Instance.Resolution:F3} Å", System.Drawing.Color.LightGray);
                debugWin.Log($"Anisotropic: {Flags.Instance.UseThermalMotion}", System.Drawing.Color.LightGray);

                var progress = new Progress<float>(p =>
                {
                    int percent = (int)(p * 100);
                    if (percent % 10 == 0 || percent == 100)
                    {
                        SetProgress(percent);
                        SetStatus($"VDW analysis: {percent}%", $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
                    }
                });

                debugWin.Log("Starting VdW scale analysis...", System.Drawing.Color.Cyan);

                // The analyzer runs the detector synchronously (DetectVoidsAsync, sphere fits,
                // Marching Cubes, channels) for every scale — keep the whole loop off the UI thread.
                // Progress<T> was created on the UI thread and posts back to it; renderer updates
                // inside the analyzer are marshalled to the UI thread (UpdateCavityRenderer).
                results = await Task.Run(() => VdWScaleAnalyzer.RunAnalysisAsync(
                    molecule,
                    detector,
                    scales: null,
                    progress: progress,
                    cancellationToken: CancellationToken.None
                ));

                SafeDebugLogger.Drain();   // flush the progress messages before the report

                if (results != null && results.CavityResults.Count > 0)
                {
                    debugWin.Log("", System.Drawing.Color.LightGray);
                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);
                    debugWin.Log("                    ANALYSIS COMPLETE", System.Drawing.Color.Cyan);
                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);

                    // Each report is generated separately: an error in one must not lose the other.
                    string report = null, html = null;
                    try { report = VdWAnalysisReport.GenerateTxtReport(results); }
                    catch (Exception ex) { LogReportError(debugWin, "TXT report", ex); }
                    try { html = VdWAnalysisReport.GenerateHtmlReport(results); }
                    catch (Exception ex) { LogReportError(debugWin, "HTML report", ex); }

                    if (report != null)
                        debugWin.Log(report, System.Drawing.Color.White);

                    int totalChannels = results.GetTotalChannelCount();
                    int cavitiesWithChannels = results.GetCavitiesWithChannelsCount();
                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);
                    debugWin.Log($"Analysis completed: {DateTime.Now:yyyy-MM-dd HH:mm:ss}", System.Drawing.Color.Cyan);
                    debugWin.Log($"Total cavities analyzed: {results.CavityResults.Count}", System.Drawing.Color.LightGreen);
                    debugWin.Log($"Total processing time: {results.TotalProcessingTimeMs / 1000:F2} s", System.Drawing.Color.LightGreen);
                    debugWin.Log($"Channels found: {totalChannels} channels in {cavitiesWithChannels} cavities", System.Drawing.Color.LightGreen);

                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);
                    SetProgress(100);
                    SetStatus($"Report generated - {results.CavityResults.Count} cavities analyzed",
                              $"Structures: {StructureStorage.Instance.StructureCount}", "📊");

                    // As before: when the analysis ends the user chooses where and in which format
                    // the report is saved (TXT, HTML or both). Owner = this, so the dialog is on top.
                    SaveReportDialog(results, report, html, molecule);
                }
                else
                {
                    debugWin.Log("❌ No results from VdW analysis", System.Drawing.Color.Orange);
                    SetStatus("No results from VdW analysis", $"Structures: {StructureStorage.Instance.StructureCount}", "ℹ️");
                    MessageBox.Show(this,
                        "The VdW analysis returned no cavities, so there is no report to save.\n" +
                        "Check the Debug window (cancelled run, missing base SDF, or no voids at f = 1.00).",
                        "VdW Analysis", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
            }
            catch (OperationCanceledException)
            {
                debugWin.Log("⚠️ Analysis cancelled by user", System.Drawing.Color.Orange);
                SetStatus("Analysis cancelled", $"Structures: {StructureStorage.Instance.StructureCount}", "⚠️");
            }
            catch (Exception ex)
            {
                debugWin.Log($"❌ ERROR: {ex.GetType().Name}: {ex.Message}", System.Drawing.Color.Red);
                debugWin.Log($"Stack: {ex.StackTrace}", System.Drawing.Color.Red);
                SetStatus($"VdW analysis error: {ex.Message}", $"Structures: {StructureStorage.Instance.StructureCount}", "❌");
                // Make the failure visible — before, it only went to the Debug window.
                MessageBox.Show(this,
                    $"The VdW analysis stopped with an error:\n\n{ex.GetType().Name}: {ex.Message}\n\n" +
                    "Details (stack trace) are in the Debug window.",
                    "VdW Analysis Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetProgressIndeterminate(false);

                if (resolutionOverridden)
                {
                    Flags.Instance.Resolution = userResolution;
                    detector?.UpdateRes(userResolution);
                    if (detector?.Scanner != null)
                        detector.Scanner.VoxelSize = userResolution;
                    debugWin.Log($"Voxel size restored to {userResolution:F3} Å", System.Drawing.Color.LightGray);
                }

                if (detector != null)
                {
                    float currentVdw = Flags.Instance.VdWValue;
                    detector.RadiusMultiplier = currentVdw;
                    detector.UpdateVdwMultiplier(currentVdw);
                }

                // The analyzer meshes the cavities it displays with smoothing level 1 (fixed, so the
                // report does not depend on the display setting). Until 3.7.6 the user's setting was
                // then overwritten with 1 (and saved with the other flags on exit). Now the setting is
                // kept and the displayed cavities are re-meshed with it — the same as moving the
                // Smoothing control in Cavity Settings.
                int smoothing = Flags.Instance.smuth;
                if (smoothing != 1)
                    await RemeshDisplayedCavitiesAsync(smoothing);
            }
        }

        private async Task RemeshDisplayedCavitiesAsync(int smoothing)
        {
            try
            {
                var doc = GetActiveDocument();
                if (doc == null) return;
                var renderer = doc.GetCavityRenderer();
                if (renderer == null) return;

                await renderer.RegenerateMeshWithSmoothingAsync(smoothing);
                renderer.ForceRefresh();
                doc.RefreshView();
                Debug.WriteLine($"[VDW] Analysis complete - displayed cavities re-meshed with smoothing {smoothing}");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"[VDW] Re-mesh after analysis failed: {ex.Message}");
            }
        }

        private static string SafeFileName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return "structure";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return name.Length > 60 ? name.Substring(0, 60) : name;
        }

        private static void LogReportError(DebugWindow debugWin, string what, Exception ex)
        {
            debugWin?.Log($"❌ {what} failed: {ex.GetType().Name}: {ex.Message}", System.Drawing.Color.Red);
            debugWin?.Log(ex.StackTrace ?? "", System.Drawing.Color.Red);
        }

        /// <summary>
        /// Save dialog shown when the analysis ends: folder of the structure file by default,
        /// file name &lt;structure&gt;_VdW_&lt;date&gt;, format TXT, HTML or both.
        /// Reports already generated are reused; a report that failed is generated again here.
        /// </summary>
        private void SaveReportDialog(VdWAnalysisResults results, string txt = null, string html = null, Molecule molecule = null)
        {
            var debugWin = GetDebugWindow();
            try
            {
                using var dialog = new SaveFileDialog
                {
                    Title = "Save VdW Analysis Report",
                    FileName = $"{SafeFileName(molecule?.Name)}_VdW_{DateTime.Now.ToString("yyyy-MM-dd_HH-mm", System.Globalization.CultureInfo.InvariantCulture)}",
                    Filter = "Text report (*.txt)|*.txt|HTML report (*.html)|*.html|Both: TXT + HTML (same name)|*.txt",
                    FilterIndex = 3,
                    DefaultExt = "txt",
                    AddExtension = true,
                    OverwritePrompt = true,
                    InitialDirectory = ReportFolder()
                };

                if (dialog.ShowDialog(this) != DialogResult.OK)
                {
                    debugWin?.Log("Report not saved (dialog cancelled).", System.Drawing.Color.Orange);
                    SetStatus("Report not saved", $"Structures: {StructureStorage.Instance.StructureCount}", "ℹ️");
                    return;
                }

                string path = dialog.FileName;
                string stem = Path.Combine(Path.GetDirectoryName(path)!, Path.GetFileNameWithoutExtension(path));
                bool wantTxt, wantHtml;
                switch (dialog.FilterIndex)
                {
                    case 2: wantTxt = false; wantHtml = true; break;
                    case 3: wantTxt = true; wantHtml = true; break;
                    default:
                        wantHtml = Path.GetExtension(path).Equals(".html", StringComparison.OrdinalIgnoreCase)
                                || Path.GetExtension(path).Equals(".htm", StringComparison.OrdinalIgnoreCase);
                        wantTxt = !wantHtml;
                        break;
                }

                var saved = new List<string>();
                if (wantTxt)
                {
                    txt ??= VdWAnalysisReport.GenerateTxtReport(results);
                    string p = stem + ".txt";
                    File.WriteAllText(p, txt, new UTF8Encoding(true));
                    saved.Add(p);
                }
                if (wantHtml)
                {
                    html ??= VdWAnalysisReport.GenerateHtmlReport(results);
                    string p = stem + ".html";
                    File.WriteAllText(p, html, new UTF8Encoding(true));
                    saved.Add(p);
                }

                foreach (var p in saved)
                    debugWin?.Log($"✅ Report saved to: {p}", System.Drawing.Color.LightGreen);
                SetStatus($"Report saved: {string.Join(", ", saved.Select(x => Path.GetFileName(x)))}",
                          $"Structures: {StructureStorage.Instance.StructureCount}", "💾");
            }
            catch (Exception ex)
            {
                LogReportError(debugWin, "Saving the report", ex);
                SetStatus($"Save error: {ex.Message}", "Structures: 0", "❌");
                MessageBox.Show(this, $"Error saving report: {ex.Message}", "Save Error",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Folder of the structure file, otherwise Documents.</summary>
        private string ReportFolder()
        {
            try
            {
                string src = GetActiveStructureData()?.FilePath;
                if (!string.IsNullOrWhiteSpace(src) && File.Exists(src))
                    return Path.GetDirectoryName(src)!;
            }
            catch { /* fall back */ }
            return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        }

        private void OnVdWProgressChanged(float progress, string message)
        {
            int percent = (int)(progress * 100);
            SetProgress(percent);
            SetStatus($"{message} ({percent}%)", $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
        }

        private void OnVdWStatusChanged(string message)
        {
            SetStatus(message, $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
        }

        private void OnVdWErrorOccurred(string message)
        {
            SetStatus($"Error: {message}", "Structures: 0", "❌");
            var debugWin = Application.OpenForms.OfType<DebugWindow>().FirstOrDefault();
            debugWin?.Log($"❌ ERROR: {message}", System.Drawing.Color.Red);
        }

        #endregion
    }
}
