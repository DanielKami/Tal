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

                    // ⭐ Reports are always written to disk (TXT + HTML), no dialog needed.
                    var saved = AutoSaveVdWReports(molecule, report, html, debugWin);
                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);

                    SetProgress(100);
                    if (saved.Count > 0)
                    {
                        SetStatus($"Report saved: {Path.GetFileName(saved[0])}", $"Structures: {StructureStorage.Instance.StructureCount}", "💾");
                        var answer = MessageBox.Show(
                            $"Analysis complete: {results.CavityResults.Count} cavities analyzed.\n\n" +
                            "Reports saved:\n" + string.Join("\n", saved) +
                            "\n\nOpen the folder?\n(No = keep; Cancel = also save a copy elsewhere…)",
                            "VdW Analysis Complete",
                            MessageBoxButtons.YesNoCancel,
                            MessageBoxIcon.Information);
                        if (answer == DialogResult.Yes)
                        {
                            try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{saved[0]}\"") { UseShellExecute = true }); }
                            catch (Exception ex) { debugWin.Log($"Cannot open folder: {ex.Message}", System.Drawing.Color.Orange); }
                        }
                        else if (answer == DialogResult.Cancel)
                        {
                            SaveReportDialog(results);
                        }
                    }
                    else
                    {
                        SetStatus("Report could not be saved — see the Debug window", $"Structures: {StructureStorage.Instance.StructureCount}", "❌");
                        var answer = MessageBox.Show(
                            "Analysis complete, but the reports could not be written automatically (see the Debug window).\n\nSave the report manually?",
                            "VdW Analysis Complete", MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                        if (answer == DialogResult.Yes)
                            SaveReportDialog(results);
                    }
                }
                else
                {
                    debugWin.Log("❌ No results from VdW analysis", System.Drawing.Color.Orange);
                    SetStatus("No results from VdW analysis", $"Structures: {StructureStorage.Instance.StructureCount}", "ℹ️");
                }
            }
            catch (OperationCanceledException)
            {
                debugWin.Log("⚠️ Analysis cancelled by user", System.Drawing.Color.Orange);
                SetStatus("Analysis cancelled", $"Structures: {StructureStorage.Instance.StructureCount}", "⚠️");
            }
            catch (Exception ex)
            {
                debugWin.Log($"❌ ERROR: {ex.Message}", System.Drawing.Color.Red);
                debugWin.Log($"Stack: {ex.StackTrace}", System.Drawing.Color.Red);
                SetStatus($"VdW analysis error: {ex.Message}", $"Structures: {StructureStorage.Instance.StructureCount}", "❌");
            }
            finally
            {
                SetProgressIndeterminate(false);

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

        /// <summary>
        /// Writes the TXT and HTML reports next to the structure file (folder "TAL_reports"), or to
        /// Documents\TAL\Reports when the structure has no file or the folder is not writable.
        /// Returns the paths that were written.
        /// </summary>
        private List<string> AutoSaveVdWReports(Molecule molecule, string txt, string html, DebugWindow debugWin)
        {
            var written = new List<string>();
            if (txt == null && html == null) return written;

            string name = SafeFileName(molecule?.Name);
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
            string baseName = $"{name}_VdW_{stamp}";

            var folders = new List<string>();
            try
            {
                string src = GetActiveStructureData()?.FilePath;
                if (!string.IsNullOrWhiteSpace(src) && File.Exists(src))
                    folders.Add(Path.Combine(Path.GetDirectoryName(src)!, "TAL_reports"));
            }
            catch { /* no source folder */ }
            folders.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "TAL", "Reports"));

            foreach (var folder in folders)
            {
                written.Clear();
                try
                {
                    Directory.CreateDirectory(folder);
                    if (txt != null)
                    {
                        string p = Path.Combine(folder, baseName + ".txt");
                        File.WriteAllText(p, txt, new UTF8Encoding(true));
                        written.Add(p);
                    }
                    if (html != null)
                    {
                        string p = Path.Combine(folder, baseName + ".html");
                        File.WriteAllText(p, html, new UTF8Encoding(true));
                        written.Add(p);
                    }
                    foreach (var p in written)
                        debugWin?.Log($"✅ Report saved: {p}", System.Drawing.Color.LightGreen);
                    return written;
                }
                catch (Exception ex)
                {
                    debugWin?.Log($"⚠️ Cannot write reports to {folder}: {ex.Message}", System.Drawing.Color.Orange);
                }
            }
            written.Clear();
            return written;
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

        private void SaveReportDialog(VdWAnalysisResults results)
        {
            try
            {
                using var dialog = new SaveFileDialog();
                dialog.Title = "Save VdW Analysis Report";
                dialog.FileName = $"VdW_Analysis_{DateTime.Now:yyyy-MM-dd_HH-mm}";
                dialog.Filter = "Text files (*.txt)|*.txt|HTML files (*.html)|*.html|All files (*.*)|*.*";
                dialog.DefaultExt = "txt";
                dialog.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    string filePath = dialog.FileName;
                    string extension = Path.GetExtension(filePath).ToLower();

                    bool saved = false;

                    if (extension == ".html")
                    {
                        string htmlReport = VdWAnalysisReport.GenerateHtmlReport(results);
                        File.WriteAllText(filePath, htmlReport, Encoding.UTF8);
                        saved = true;
                    }
                    else
                    {
                        string txtReport = VdWAnalysisReport.GenerateTxtReport(results);
                        File.WriteAllText(filePath, txtReport, Encoding.UTF8);
                        saved = true;
                    }

                    if (saved)
                    {
                        SetStatus($"Report saved: {Path.GetFileName(filePath)}",
                                  $"Structures: {StructureStorage.Instance.StructureCount}", "💾");

                        // Docked windows are not in Application.OpenForms — use the getter
                        GetDebugWindow()?.Log($"✅ Report saved to: {filePath}", System.Drawing.Color.LightGreen);
                    }
                    else
                    {
                        SetStatus("Failed to save report", "Structures: 0", "❌");
                    }
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Save error: {ex.Message}", "Structures: 0", "❌");
                MessageBox.Show($"Error saving report: {ex.Message}", "Save Error",
                                MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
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
