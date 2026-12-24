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
            float userResolution = Flags.Instance.Resolution;
            bool userThermal = Flags.Instance.UseThermalMotion;
            bool userIso = Flags.Instance.UseIsotropicAdp;

            // ── Settings of this run: grid, atom model, scale range ──
            long voxels = (long)detector.SupercellResX * detector.SupercellResY * detector.SupercellResZ;
            if (voxels == 0 && detector.GetBaseSDF() is float[,,] baseSdf)
                voxels = baseSdf.LongLength;
            VdWAnalysisSetup setup;
            using (var dlg = new VdWAnalysisSetupDialog(userResolution, voxels, hasAdp: true, thermalNow: userThermal, defaultFolder: ReportFolder()))
            {
                if (dlg.ShowDialog(this) != DialogResult.OK || dlg.Setup == null)
                {
                    SetStatus("VdW analysis not started", $"Structures: {StructureStorage.Instance.StructureCount}", "ℹ️");
                    return;
                }
                setup = dlg.Setup;
            }
            float[] scales = setup.BuildScales();
            VdWRunModel[] runs = setup.Runs;

            // Worker-thread messages (VdWScaleAnalyzer, CavityDetector, Marching Cubes …) go through
            // SafeDebugLogger; without an attached window they only reach Debug.WriteLine and the Debug
            // window shows no progress. Attach it here (UI thread) — the drain timer shows them at 1 Hz.
            SafeDebugLogger.AttachDebugWindow(debugWin);

            // Finished runs; after the last run the reports of all of them are saved automatically
            // (folder and format chosen in the set-up dialog).
            var finished = new List<(VdWAnalysisResults results, string txt, string html, VdWRunModel model)>();
            string stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm", System.Globalization.CultureInfo.InvariantCulture);

            try
            {
                // The settings of the dialog apply to this analysis only; restored in finally.
                Flags.Instance.Resolution = setup.VoxelSize;

                for (int run = 0; run < runs.Length; run++)
                {
                    VdWRunModel runModel = runs[run];
                    string model = VdWAnalysisSetup.Label(runModel);
                    // The atom model of this run (the isotropic/anisotropic switch is global): set it explicitly,
                    // so that the run does not depend on the Cavity settings; restored in finally.
                    Flags.Instance.UseThermalMotion = runModel != VdWRunModel.Static;
                    Flags.Instance.UseIsotropicAdp = runModel == VdWRunModel.Isotropic;
                    Flags.Instance.SDFNeedsRebuild = true;

                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);
                    debugWin.Log($"              VDW SCALING ANALYSIS STARTED  ({run + 1}/{runs.Length}: {model})", System.Drawing.Color.Cyan);
                    debugWin.Log($"              {DateTime.Now}", System.Drawing.Color.Cyan);
                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);

                    detector.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
                    detector.UpdateVdwMultiplier(CavityDetector.BASE_SDF_RADIUS);
                    detector.UpdateRes(setup.VoxelSize);
                    if (detector.Scanner != null)
                    {
                        detector.Scanner.VoxelSize = setup.VoxelSize;
                        detector.Scanner.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
                    }

                    // Every run starts from its own base SDF (the atom model changes between runs).
                    detector.ClearBaseSDF();
                    {
                        debugWin.Log($"Computing base SDF ({model})...", System.Drawing.Color.Yellow);
                        SetStatus($"Computing base SDF ({model})...", $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
                        bool baseOk = await Task.Run(() => detector.ComputeBaseSDFAsync(CavityDetector.BASE_SDF_RADIUS));
                        if (!baseOk)
                        {
                            debugWin.Log($"❌ Failed to compute base SDF ({model})!", System.Drawing.Color.Red);
                            SetStatus("Failed to compute base SDF", $"Structures: {StructureStorage.Instance.StructureCount}", "❌");
                            continue;   // the other models may still run
                        }
                    }

                    debugWin.Log($"Voxel size h: {setup.VoxelSize:F3} Å", System.Drawing.Color.LightGray);
                    debugWin.Log($"Atom model: {model}", System.Drawing.Color.LightGray);
                    debugWin.Log($"Scales ({scales.Length}): {string.Join(", ", scales.Select(f => f.ToString("F2", System.Globalization.CultureInfo.InvariantCulture)))}",
                        System.Drawing.Color.LightGray);

                    int runIndex = run;
                    var progress = new Progress<float>(p =>
                    {
                        int percent = (int)((runIndex + p) / runs.Length * 100);
                        SetProgress(percent);
                        SetStatus($"VDW analysis ({model}): {(int)(p * 100)}%", $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
                    });

                    // The analyzer runs the detector synchronously (DetectVoidsAsync, sphere fits,
                    // Marching Cubes, channels) for every scale — keep the whole loop off the UI thread.
                    VdWAnalysisResults results;
                    try
                    {
                        results = await Task.Run(() => VdWScaleAnalyzer.RunAnalysisAsync(
                            molecule, detector, scales: scales, progress: progress, cancellationToken: CancellationToken.None));
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // One failed model must not lose the reports of the others.
                        LogReportError(debugWin, $"VdW analysis ({model})", ex);
                        continue;
                    }

                    SafeDebugLogger.Drain();   // flush the progress messages before the report

                    if (results == null || results.CavityResults.Count == 0)
                    {
                        debugWin.Log($"❌ No results from VdW analysis ({model})", System.Drawing.Color.Orange);
                        continue;
                    }

                    // Reports are generated now, while the flags still describe this run
                    // (the report header reads h and the atom model). One error must not lose the other.
                    string report = null, html = null;
                    try { report = VdWAnalysisReport.GenerateTxtReport(results); }
                    catch (Exception ex) { LogReportError(debugWin, "TXT report", ex); }
                    try { html = VdWAnalysisReport.GenerateHtmlReport(results); }
                    catch (Exception ex) { LogReportError(debugWin, "HTML report", ex); }

                    if (report != null)
                        debugWin.Log(report, System.Drawing.Color.White);

                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);
                    debugWin.Log($"Analysis completed ({model}): {DateTime.Now:yyyy-MM-dd HH:mm:ss}", System.Drawing.Color.Cyan);
                    debugWin.Log($"Total cavities analyzed: {results.CavityResults.Count}", System.Drawing.Color.LightGreen);
                    debugWin.Log($"Total processing time: {results.TotalProcessingTimeMs / 1000:F2} s", System.Drawing.Color.LightGreen);
                    debugWin.Log($"Channels found: {results.GetTotalChannelCount()} channels in {results.GetCavitiesWithChannelsCount()} cavities", System.Drawing.Color.LightGreen);
                    debugWin.Log("═══════════════════════════════════════════════════════════════", System.Drawing.Color.Cyan);

                    finished.Add((results, report, html, runModel));
                }

                SetProgress(100);
                if (finished.Count == 0)
                {
                    SetStatus("No results from VdW analysis", $"Structures: {StructureStorage.Instance.StructureCount}", "ℹ️");
                    MessageBox.Show(this,
                        "The VdW analysis returned no cavities, so there is no report to save.\n" +
                        "Check the Debug window (missing base SDF, or no voids at f = 1.00).",
                        "VdW Analysis", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    SetStatus($"Report generated - {finished.Count} run(s)", $"Structures: {StructureStorage.Instance.StructureCount}", "📊");
                    // Automatic save of every finished report: <structure>_<VdW|ISO|ADP>_<date>.txt/.html in the
                    // folder chosen before the start; existing files are not overwritten (a number is added).
                    var saved = new List<string>();
                    string dir = string.IsNullOrWhiteSpace(setup.SaveFolder) ? ReportFolder() : setup.SaveFolder;
                    bool wantTxt = setup.SaveFormat != 1, wantHtml = setup.SaveFormat != 2;
                    try { Directory.CreateDirectory(dir); }
                    catch (Exception ex) { LogReportError(debugWin, $"Creating the folder {dir}", ex); dir = ReportFolder(); }
                    foreach (var f in finished)
                    {
                        string stem = UniqueReportStem(dir, $"{SafeFileName(molecule?.Name)}_{VdWAnalysisSetup.Tag(f.model)}_{stamp}", wantTxt, wantHtml);
                        try
                        {
                            if (wantTxt)
                            {
                                string p = stem + ".txt";
                                File.WriteAllText(p, f.txt ?? VdWAnalysisReport.GenerateTxtReport(f.results), new UTF8Encoding(true));
                                saved.Add(p);
                            }
                            if (wantHtml)
                            {
                                string p = stem + ".html";
                                File.WriteAllText(p, f.html ?? VdWAnalysisReport.GenerateHtmlReport(f.results), new UTF8Encoding(true));
                                saved.Add(p);
                            }
                        }
                        catch (Exception ex) { LogReportError(debugWin, $"Saving the report ({VdWAnalysisSetup.Label(f.model)})", ex); }
                    }
                    if (runs.Length > finished.Count)
                        debugWin.Log($"⚠️ {runs.Length - finished.Count} of {runs.Length} model(s) gave no report (see the messages above).", System.Drawing.Color.Orange);
                    foreach (var p in saved)
                        debugWin.Log($"✅ Report saved to: {p}", System.Drawing.Color.LightGreen);
                    SetStatus($"Reports saved: {saved.Count} file(s) in {dir}", $"Structures: {StructureStorage.Instance.StructureCount}", "💾");
                    MessageBox.Show(this,
                        $"Saved {saved.Count} file(s) in\n{dir}\n\n" + string.Join("\n", saved.Select(x => Path.GetFileName(x))) +
                        (runs.Length > finished.Count ? $"\n\n{runs.Length - finished.Count} model(s) gave no report: see the Debug window." : ""),
                        "VdW Analysis – reports saved", MessageBoxButtons.OK, MessageBoxIcon.Information);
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
                MessageBox.Show(this,
                    $"The VdW analysis stopped with an error:\n\n{ex.GetType().Name}: {ex.Message}\n\n" +
                    "Details (stack trace) are in the Debug window.",
                    "VdW Analysis Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                SetProgressIndeterminate(false);
                PostProgress(0);   // the bar is free again after the analysis (since 3.7.8)

                // Back to the user's grid and atom model; the next detection rebuilds the SDF for them.
                Flags.Instance.Resolution = userResolution;
                Flags.Instance.UseThermalMotion = userThermal;
                Flags.Instance.UseIsotropicAdp = userIso;
                Flags.Instance.SDFNeedsRebuild = true;
                if (detector != null)
                {
                    detector.UpdateRes(userResolution);
                    if (detector.Scanner != null)
                        detector.Scanner.VoxelSize = userResolution;

                    float currentVdw = Flags.Instance.VdWValue;
                    detector.RadiusMultiplier = currentVdw;
                    detector.UpdateVdwMultiplier(currentVdw);
                }

                // The analyzer meshes the cavities it displays with smoothing level 1 (fixed, so the
                // report does not depend on the display setting). The user's setting is kept and the
                // displayed cavities are re-meshed with it.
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

        /// <summary>File stem in <paramref name="dir"/> that overwrites no existing .txt or .html file (adds _2, _3, …).</summary>
        private static string UniqueReportStem(string dir, string stem, bool txt, bool html)
        {
            for (int k = 1; ; k++)
            {
                string s = Path.Combine(dir, k == 1 ? stem : stem + "_" + k.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if ((!txt || !File.Exists(s + ".txt")) && (!html || !File.Exists(s + ".html"))) return s;
            }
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
        private void SaveReportDialog(VdWAnalysisResults results, string txt = null, string html = null, Molecule molecule = null,
                                      string tag = "VdW", string title = "Save VdW Analysis Report")
        {
            var debugWin = GetDebugWindow();
            try
            {
                using var dialog = new SaveFileDialog
                {
                    Title = title,
                    FileName = $"{SafeFileName(molecule?.Name)}_{tag}_{DateTime.Now.ToString("yyyy-MM-dd_HH-mm", System.Globalization.CultureInfo.InvariantCulture)}",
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
