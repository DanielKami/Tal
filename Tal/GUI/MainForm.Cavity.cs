// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// MainForm partial — cavity detection orchestration and UI glue.

using System.Diagnostics;
using Tal.Cavity;
using Tal.Forms;
using Tal.GUI;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal
{
    public partial class MainForm
    {
        #region Cavity Detection

        /// <summary>
        /// True while a cavity detection or a VdW scaling analysis is running. Both share the
        /// document's CavityDetector (SDF grids, scanner atoms), so a second run must not start
        /// before the first one has finished.
        /// </summary>
        private bool _cavityJobRunning;

        public bool IsCavityJobRunning => _cavityJobRunning;

        /// <summary>
        /// Returns the document's CavityDetector, creating it (base SDF radius, current resolution)
        /// when it does not exist yet. Returns null and sets the status when no molecule is loaded.
        /// </summary>
        private CavityDetector GetOrCreateCavityDetector(MonoGameDocument doc, string noMoleculeMessage, string logTag)
        {
            // The cavity analysis needs the whole unit cell. When symmetry operations are switched off in
            // Display Options, SymetryEquivalents holds only part of the cell: rebuild it with all operations.
            var en = Flags.Instance.EnabledSymmetryOps;
            var mol0 = doc.GetMolecule();
            if (mol0 != null && en != null && en.Any(b => !b))
            {
                int n = mol0.EnsureFullUnitCellForCalculations();
                Flags.Instance.SDFNeedsRebuild = true;
                Debug.WriteLine($"[{logTag}] partial symmetry selection: full unit cell rebuilt ({n} atoms)");
            }

            var detector = doc.GetCavityDetector();
            if (detector != null) return detector;

            var molecule_ = doc.GetMolecule();
            if (molecule_ == null || molecule_.NumberOfAtoms == 0)
            {
                SetStatus(noMoleculeMessage, "Structures: 0", "⚠️");
                return null;
            }

            SetStatus("Initializing cavity detector...", "Structures: 0", "⏳");

            detector = new CavityDetector(molecule_);
            detector.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
            detector.UpdateVdwMultiplier(CavityDetector.BASE_SDF_RADIUS);
            detector.UpdateRes(Flags.Instance.Resolution);

            if (detector.Scanner != null)
            {
                detector.Scanner.VoxelSize = Flags.Instance.Resolution;
                detector.Scanner.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
            }

            doc.SetCavityDetector(detector);

            Debug.WriteLine($"[{logTag}] CavityDetector created");
            return detector;
        }

        public async Task RunCavityDetection()
        {
            if (_cavityJobRunning)
            {
                SetStatus("Cavity calculation already running — please wait",
                          $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
                return;
            }

            _cavityJobRunning = true;
            try
            {
                await RunCavityDetectionCore();
            }
            finally
            {
                _cavityJobRunning = false;
            }
        }

        private async Task RunCavityDetectionCore()
        {
            var doc = GetActiveDocument();
            if (doc == null)
            {
                SetStatus("No active document", "Structures: 0", "⚠️");
                return;
            }

            // ═══════════════════════════════════════════════════════════
            // 1. DETECTOR — if present, reuse; otherwise create
            // ═══════════════════════════════════════════════════════════
            var detector = GetOrCreateCavityDetector(
                doc, "No molecule loaded — open a structure first", "RunCavityDetection");
            if (detector == null) return;

            // ═══════════════════════════════════════════════════════════
            // 2. HELPERS — if present, reuse; otherwise create
            // ═══════════════════════════════════════════════════════════
            var helpers = doc.GetCavityHelpers();

            if (helpers == null)
            {
                var molecule_ = doc.GetMolecule();
                if (molecule_ == null)
                {
                    SetStatus("No molecule loaded", "Structures: 0", "⚠️");
                    return;
                }

                helpers = new CavityHelpers(molecule_);
                doc.SetCavityHelpers(helpers);

                Debug.WriteLine("[RunCavityDetection] CavityHelpers created");
            }

            // ═══════════════════════════════════════════════════════════
            // 3. RENDERER — retry loop (GraphicsDevice may not be ready yet)
            // ═══════════════════════════════════════════════════════════
            var renderer = doc.GetCavityRenderer();

            if (renderer == null)
            {
                SetStatus("Initializing cavity renderer...", "Structures: 0", "⏳");

                for (int attempt = 0; attempt < 15; attempt++)
                {
                    await Task.Delay(200);

                    renderer = doc.GetCavityRenderer();
                    if (renderer != null)
                    {
                        Debug.WriteLine(
                            $"[RunCavityDetection] CavityRenderer ready after {(attempt + 1) * 200} ms");
                        break;
                    }
                }

                if (renderer == null)
                {
                    SetStatus("Cavity renderer not initialized — try again in a moment",
                              "Structures: 0", "⚠️");
                    return;
                }
            }

            SetStatus("Calculating cavities...", "Structures: 0", "⏳");

            // status-bar progress (since 3.7.8): detection 0–75 %, meshes 75–97 %, colours to 100 %
            using var progress = Tal.Utils.StatusProgress.Begin("Cavities");
            var previousHandler = detector.ProgressChanged;
            detector.ProgressChanged = (msg, percent) =>
            {
                previousHandler?.Invoke(msg, percent);
                progress.Report(0.75f * Math.Clamp(percent, 0f, 100f) / 100f, msg);
            };

            try
            {
                SetStatus("Detecting cavities...", "Structures: 0", "⏳");

                // ⭐ Heavy detection in the background — do NOT block the UI thread
                bool success;
                try
                {
                    success = await Task.Run(async () =>
                    {
                        return await detector.DetectVoidsAsync(Flags.Instance.VdWValue);
                    });
                }
                finally
                {
                    detector.ProgressChanged = previousHandler;
                }

                if (success && detector.HasCavities)
                {
                    var cavities = detector.GetCavities();
                    helpers.SetCavities(cavities);

                    SetStatus($"Found {cavities.Count} cavities, generating mesh...",
                              $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");

                    // Use the same mapping as the Cavity Settings "Smoothing" control (Flags.smuth)
                    int smoothLevel = Math.Clamp(Flags.Instance.smuth, 0, 10);
                    var meshParams = CavityRenderer.GetMeshParametersForSmoothingLevel(smoothLevel);
                    System.Diagnostics.Debug.WriteLine(
                        $"[RunCavityDetection] mesh smoothing level={smoothLevel} " +
                        $"(iter={meshParams.SmoothingIterations}, factor={meshParams.SmoothingFactor})");

                    var cavitiesToMesh = cavities.Where(c => c.Volume > 1.0f).ToList();

                    if (cavitiesToMesh.Count > 0)
                    {
                        SetStatus($"Generating mesh for {cavitiesToMesh.Count} cavities...",
                                  $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");

                        // Off the UI thread (Parallel.For inside) — same as CavityRenderer does.
                        // The new meshes are handed to the renderer only after this completes.
                        var meshProgress = progress.Range(0.75f, 0.97f, $"meshes of {cavitiesToMesh.Count} cavities");
                        await Task.Run(() => MarchingCubesMeshGenerator.GenerateAllMeshesParallel(
                            cavitiesToMesh,
                            helpers,
                            meshParams,
                            progress: meshProgress
                        ));
                    }

                    doc.UpdateCavityData(cavitiesToMesh);

                    var settingsWin = Application.OpenForms
                        .OfType<CavitySettingsWindow>().FirstOrDefault();

                    if (settingsWin != null)
                    {
                        var mode = settingsWin.GetSelectedDrawMode();
                        renderer.CurrentDrawMode = mode;

                        if (mode == CavityRenderer.DrawMode.CavityColorMap)
                        {
                            // v3.74: the old code only set mapper.CurrentProperty on the mapper of the
                            // PREVIOUS detection. The new cavities were never coloured (grey surface) and
                            // a later "apply property" reused that stale mapper because its
                            // CurrentProperty already matched. Build a fresh mapper bound to the new
                            // cavities and actually apply the property.
                            var propertyType = settingsWin.GetSelectedPropertyType();
                            var mol = doc.GetMolecule();
                            try { doc.GetPropertyMapper()?.Dispose(); } catch { /* ignore */ }
                            var mapper = new CavityPropertyMapper(mol, renderer.GetCavities());
                            doc.SetPropertyMapper(mapper);

                            if (mol != null)
                            {
                                if (propertyType == CavityPropertyMapper.PropertyType.Charge
                                    && mol.ChargeMin < mol.ChargeMax)
                                    ColorManager.SetDynamicRange(ColorManager.PropertyType.Charge,
                                        mol.ChargeMin, mol.ChargeMax);
                                else if (propertyType == CavityPropertyMapper.PropertyType.Hydrophobicity
                                    && mol.HydrophobicityMin < mol.HydrophobicityMax)
                                    ColorManager.SetDynamicRange(ColorManager.PropertyType.Hydrophobicity,
                                        mol.HydrophobicityMin, mol.HydrophobicityMax);
                            }

                            mapper.Progress = progress.Range(0.97f, 1f, "property colours");
                            await mapper.ApplyPropertyToCavitiesAsync(propertyType);
                            mapper.Progress = null;
                            renderer.CopyColorsToRenderCavities();
                            renderer.InvalidateNormalsCache();
                            renderer.UpdateCavityColors();
                        }
                    }
                    else
                    {
                        renderer.CurrentDrawMode = CavityRenderer.DrawMode.MarchingCubesMesh;
                    }

                    renderer.ForceRefresh();
                    doc.RefreshView();

                    // ⭐ Reset Progressive AA — new geometry jam
                    InvalidateScene3D();




                    progress.End();
                    SetStatus($"Found {cavities.Count} cavities, mesh generated, {renderer.CavityCount} rendered",
                              $"Structures: {StructureStorage.Instance.StructureCount}", "✅");
                }
                else
                {
                    SetStatus("No cavities found", "Structures: 0", "ℹ️");
                }
            }
            catch (Exception ex)
            {
                SetStatus($"Error: {ex.Message}", "Structures: 0", "❌");
                Debug.WriteLine($"[Cavity] Error: {ex.Message}");
                Debug.WriteLine($"[Cavity] Stack: {ex.StackTrace}");
            }
        }

        public void RefreshRepeatedCavities()
        {
            var doc = GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            renderer.BuildRepeatedCavities();
            doc.RefreshView();

            // ⭐ Reset Progressive AA + refresh the scene
            InvalidateScene3D();

            SetStatus($"Cavities rebuilt: {renderer.CavityCount} cavities",
                      $"Structures: {StructureStorage.Instance.StructureCount}", "🔄");
        }

        public void RefreshCavitiesAfterPacking()
        {
            var doc = GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            var molecule = doc.GetMolecule();
            if (molecule == null) return;

            renderer.BuildRepeatedCavities();
            renderer.SetMoleculeShift(molecule.MoleculeShift);
             
            InvalidateScene3D();

            SetStatus($"Cavities rebuilt with packing: {renderer.CavityCount} cavities",
                      $"Structures: {StructureStorage.Instance.StructureCount}", "📦");
        }

        public void RefreshCavitiesAfterStructureChange()
        {
            var doc = GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            var molecule = doc.GetMolecule();
            if (molecule == null) return;

            renderer.BuildRepeatedCavities();
            renderer.SetMoleculeShift(molecule.MoleculeShift);
            InvalidateScene3D();

            SetStatus($"Cavities rebuilt: {renderer.CavityCount} cavities",
                      $"Structures: {StructureStorage.Instance.StructureCount}", "🔄");
        }

        #endregion

        #region Cavity Buttons

        private async void BtnCavity_Click(object sender, EventArgs e)
        {
            // async void: an exception escaping here would terminate the application
            try
            {
                await RunCavityDetection();
            }
            catch (Exception ex)
            {
                SetStatus($"Error: {ex.Message}", "Structures: 0", "❌");
                Debug.WriteLine($"[Cavity] Error: {ex}");
            }
        }

        private async void BtnCavityReport_Click(object sender, EventArgs e)
        {
            if (_cavityJobRunning)
            {
                SetStatus("Cavity calculation already running — please wait",
                          $"Structures: {StructureStorage.Instance.StructureCount}", "⏳");
                return;
            }

            _cavityJobRunning = true;
            try
            {
                var doc = GetActiveDocument();
                if (doc == null)
                {
                    SetStatus("No active document", "Structures: 0", "⚠️");
                    return;
                }

                // ═══════════════════════════════════════════════════════════
                // 1. DETECTOR — if present, reuse; otherwise create
                // ═══════════════════════════════════════════════════════════
                var detector = GetOrCreateCavityDetector(doc, "No molecule loaded", "CavityReport");
                if (detector == null) return;

                SetStatus("Starting VdW analysis...", "Structures: 0", "⏳");

                var molecule = doc.GetMolecule();
                if (molecule == null)
                {
                    SetStatus("No molecule loaded", "Structures: 0", "⚠️");
                    return;
                }

                // ⭐ Debug window — show and activate
                var debugWin = GetDebugWindow();
                if (debugWin.IsHidden) debugWin.Show();
                debugWin.Activate();

                await RunVdWAnalysisAsync(molecule, detector, debugWin);
            }
            catch (Exception ex)
            {
                SetStatus($"Report error: {ex.Message}", "Structures: 0", "❌");
                Debug.WriteLine($"[CavityReport] Error: {ex.Message}");
                Debug.WriteLine($"[CavityReport] Stack: {ex.StackTrace}");
            }
            finally
            {
                _cavityJobRunning = false;
            }
        }

        #endregion
    }
}
