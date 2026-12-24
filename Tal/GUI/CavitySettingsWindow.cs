// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection settings window.

using System;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Tal.Cavity;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Forms
{
    /// <summary>
    /// Dockable window for configuring cavity detection, display settings,
    /// and property mapping for molecular cavities.
    /// </summary>
    public partial class CavitySettingsWindow : DockContent
    {
        #region Constructor

        /// <summary>
        /// Initializes a new instance of the CavitySettingsWindow.
        /// </summary>
        public CavitySettingsWindow()
        {
            InitializeComponent();
            BuildChannelGroup();
            DockWindowConfig.SetupWindow(this, "🕳️ Cavity Settings");

            LoadFromFlags();
            UpdateControlsState();

            ChargeModelSwitch.Changed += OnChargeModelChanged;
            this.Disposed += (s, e) => { ChargeModelSwitch.Changed -= OnChargeModelChanged; _contrastTimer.Stop(); _contrastTimer.Dispose(); };
        }

        #endregion

        #region Validation Methods

        /// <summary>
        /// Gets mesh parameters based on smoothing value.
        /// </summary>
        /// <param name="smoothingValue">Smoothing level (0-10).</param>
        /// <returns>MeshParameters for the specified smoothing level.</returns>
        /// <summary>Uses the shared 0–10 mapping (same as detection and regenerate).</summary>
        private MeshParameters GetMeshParametersFromSmoothing(int smoothingValue)
            => CavityRenderer.GetMeshParametersForSmoothingLevel(Math.Clamp(smoothingValue, 0, 10));



        private float ValidateResolution(float value) => Math.Clamp(value, 0.05f, 0.20f);
        private float ValidateVdwMultiplier(float value) => Math.Clamp(value, 0.05f, 3.0f);
        private int ValidateTransparency(int value) => Math.Clamp(value, 0, 10);
        private int ValidateSmoothing(int value) => Math.Clamp(value, 0, 10);
        private int ValidatePropertyType(int value) => Math.Clamp(value, 0, 4);

        #endregion

        private readonly ToolTip _voxelToolTip = new ToolTip();
        private bool _loadingProjection;
        private readonly System.Windows.Forms.Timer _contrastTimer = new System.Windows.Forms.Timer { Interval = 200 };

        #region State Management

        /// <summary>
        /// Loads settings from Flags into UI controls.
        /// </summary>
        private void LoadFromFlags()
        {
            var flags = Flags.Instance;

            this.chkEnableCavity.Checked = flags.ShowCavities;

            float resolution = ValidateResolution(flags.Resolution);
            this.numResolution.Value = (decimal)resolution;

            float vdwMultiplier = ValidateVdwMultiplier(flags.VdWValue);
            this.numVdwMultiplier.Value = (decimal)vdwMultiplier;

            int transparency = ValidateTransparency(flags.transparency);
            this.trackTransparency.Value = transparency;
            this.lblTransparencyValue.Text = (transparency / 10.0f).ToString("F1");

            int smoothing = ValidateSmoothing(flags.smuth);
            this.numSmoothing.Value = smoothing;

            this.chkUseThermalMotion.Checked = flags.UseThermalMotion;
            this.chkIsotropicAdp.Checked = flags.UseIsotropicAdp;
            this.chkMicroTuneVoxel.Checked = flags.MicroTuneVoxelSize;
            this.numMicroTuneRange.Value = (decimal)Math.Clamp(flags.MicroTuneRangePercent, 0f, 20f);

            const string microTip =
                "Resolution is the nominal voxel edge. Micro-tuning picks the number of voxels along a, b, c\n" +
                "so that the voxel is as cube-like as possible (edges a, b, c as equal as possible).";
            const string rangeTip =
                "Maximum allowed deviation of each voxel edge (a, b, c) from the nominal Resolution, in percent.\n" +
                "0 % = plain rounding of |axis| / Resolution. A wider range lets the program find a more cube-like\n" +
                "voxel; once the best combination fits inside the range, widening it further changes nothing.\n" +
                "The panel 'Voxel edges' below shows the resulting edges and N for the current settings.";
            _voxelToolTip.SetToolTip(this.chkMicroTuneVoxel, microTip);
            _voxelToolTip.SetToolTip(this.chkIsotropicAdp,
                "Thermally expanded model, isotropic variant: every atom is a sphere of radius\n" +
                "f·r_vdW + √U_eq + r_probe with U_eq = tr(U_cart)/3, also atoms with full Uij.\n" +
                "Off: anisotropic variant (ellipsoids from Uij, spheres from Uiso).");
            _voxelToolTip.SetToolTip(this.numMicroTuneRange, rangeTip);
            _voxelToolTip.SetToolTip(this.lblMicroTuneRange, rangeTip);

            int drawMode = flags.CavityDrawMode;
            switch (drawMode)
            {
                case 0: this.rbHidden.Checked = true; break;
                case 1: this.rbNormal.Checked = true; break;
                case 2: this.rbPropertyMap.Checked = true; break;
                case 3: this.rbTopology.Checked = true; break;
                case 4: this.rbChannelPaths.Checked = true; break;
                case 5: this.rbSphereFits.Checked = true; break;
                default: this.rbNormal.Checked = true; break;
            }

            int propType = ValidatePropertyType(flags.CavityPropertyType);
            this.cmbPropertyType.SelectedIndex = propType;

            _loadingProjection = true;
            this.cmbWeighting.SelectedIndex = flags.CavityPropertyWeighting == 0 ? 0 : 1;
            int contrast = Math.Clamp(flags.CavityColorContrastPercent, this.trkColorContrast.Minimum, this.trkColorContrast.Maximum);
            this.trkColorContrast.Value = contrast;
            this.lblColorContrastValue.Text = contrast + "%";
            this.cmbChargeModel.SelectedIndex = flags.ChargeModel == 1 ? 1 : 0;
            _loadingProjection = false;

            const string weightTip =
                "Weights of the weighted average used to project atomic charge, hydrophobicity and the other\n" +
                "atomic properties onto the cavity:  P(r) = sum P_i w(d_i) / sum w(d_i), atoms within 3 A.\n" +
                "1/d²: w = 1/(d² + 1e-6)  (default; Shepard weighting, Eq. 9a of the article)\n" +
                "1/d: w = 1/sqrt(d² + 1e-6)  (smoother blend, for comparison).\n" +
                "The property map is recomputed at once; the per-voxel descriptors used in the reports are\n" +
                "computed during detection, so run the detection again to refresh them.";
            const string chargeTip =
                "SQE: split-charge equilibration (Nistor, Verstraelen et al.) - charge transfer along bonds\n" +
                "with a bond-specific electronegativity difference and hardness; the total charge is conserved.\n" +
                "Gasteiger (PEOE): iterative partial equalization of orbital electronegativity.";
            _voxelToolTip.SetToolTip(this.cmbWeighting, weightTip);
            string contrastTip = "Contrast of the property-map colour scale on the cavity (100% = default). " +
                "Increase it when the projected values are small (e.g. alternating charges averaged over 3 Å), decrease it to avoid saturation.";
            _voxelToolTip.SetToolTip(this.trkColorContrast, contrastTip);
            _voxelToolTip.SetToolTip(this.lblColorContrast, contrastTip);
            _contrastTimer.Tick += async (s, e) =>
            {
                _contrastTimer.Stop();
                await ReapplyPropertyMapAsync();
            };
            _voxelToolTip.SetToolTip(this.lblWeighting, weightTip);
            _voxelToolTip.SetToolTip(this.cmbChargeModel, chargeTip);
            _voxelToolTip.SetToolTip(this.lblChargeModel, chargeTip);

            UpdateStatus();
        }

        /// <summary>
        /// Saves settings from UI controls to Flags.
        /// </summary>
        private void SaveToFlags()
        {
            var flags = Flags.Instance;

            float resolution = (float)this.numResolution.Value;
            flags.Resolution = ValidateResolution(resolution);

            float vdwMultiplier = (float)this.numVdwMultiplier.Value;
            flags.VdWValue = ValidateVdwMultiplier(vdwMultiplier);

            int transparency = this.trackTransparency.Value;
            flags.transparency = ValidateTransparency(transparency);

            int smoothing = (int)this.numSmoothing.Value;
            flags.smuth = ValidateSmoothing(smoothing);

            flags.UseThermalMotion = this.chkUseThermalMotion.Checked;
            flags.UseIsotropicAdp = this.chkIsotropicAdp.Checked;
            flags.MicroTuneVoxelSize = this.chkMicroTuneVoxel.Checked;
            flags.MicroTuneRangePercent = (float)this.numMicroTuneRange.Value;
            flags.ShowCavities = this.chkEnableCavity.Checked;

            if (this.rbHidden.Checked) flags.CavityDrawMode = 0;
            else if (this.rbNormal.Checked) flags.CavityDrawMode = 1;
            else if (this.rbPropertyMap.Checked) flags.CavityDrawMode = 2;
            else if (this.rbTopology.Checked) flags.CavityDrawMode = 3;
            else if (this.rbChannelPaths.Checked) flags.CavityDrawMode = 4;
            else if (this.rbSphereFits.Checked) flags.CavityDrawMode = 5;

            int propType = this.cmbPropertyType.SelectedIndex;
            flags.CavityPropertyType = ValidatePropertyType(propType);
        }

        /// <summary>
        /// Updates the enabled state of controls based on current settings.
        /// </summary>
        private void UpdateControlsState()
        {
            bool enabled = this.chkEnableCavity.Checked;

            this.grpDetection.Enabled = enabled;
            this.numResolution.Enabled = enabled;
            this.numVdwMultiplier.Enabled = enabled;
            this.trackTransparency.Enabled = enabled;
            this.numSmoothing.Enabled = enabled;
            this.chkUseThermalMotion.Enabled = enabled;
            this.chkIsotropicAdp.Enabled = enabled && this.chkUseThermalMotion.Checked;
            this.chkMicroTuneVoxel.Enabled = enabled;
            this.numMicroTuneRange.Enabled = enabled && this.chkMicroTuneVoxel.Checked;
            this.lblMicroTuneRange.Enabled = this.numMicroTuneRange.Enabled;
            this.btnDetectCavities.Enabled = enabled;
            this.btnClearCavities.Enabled = enabled;

            this.grpDisplayMode.Enabled = enabled;
            this.grpProjection.Enabled = enabled;
            this.rbHidden.Enabled = enabled;
            this.rbNormal.Enabled = enabled;
            this.rbPropertyMap.Enabled = enabled;
            this.rbTopology.Enabled = enabled;
            this.rbChannelPaths.Enabled = enabled;
            this.rbSphereFits.Enabled = enabled;
            if (_grpChannels != null) _grpChannels.Enabled = enabled;

            bool isPropertyMap = this.rbPropertyMap.Checked && enabled;
            this.cmbPropertyType.Enabled = isPropertyMap;

            this.btnExportReport.Enabled = enabled;

            UpdateStatus();
        }

        /// <summary>
        /// Shows the voxel edge along a, b, c, the number of voxels N per axis and the deviation from the
        /// nominal voxel size, one axis per line.
        /// With a structure loaded the values are computed live from the CURRENT controls (resolution,
        /// micro-tuning on/off, max deviation) with the same code the detection uses, so changing the
        /// controls updates this panel immediately. Without a structure the values of the last detection
        /// (CellParameters) are shown instead.
        /// </summary>
        private void UpdateVoxelEdges()
        {
            string Line(string name, float edge, int n, float nom)
            {
                string dev = nom > 0f ? $"{(edge / nom - 1f) * 100f,7:+0.00;-0.00;0.00}%" : "";
                return $"{name}  {edge:F4}  N={n,-4} {dev}";
            }

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var molecule = mainForm?.GetActiveDocument()?.GetMolecule();

            if (CavityDetector.TryGetCellAxisLengths(molecule, out float lenA, out float lenB, out float lenC))
            {
                float nom = Flags.Instance.Resolution > 0f ? Flags.Instance.Resolution : (float)this.numResolution.Value;
                var (na, nb, nc) = CavityDetector.ChooseCellDivisions(
                    lenA, lenB, lenC, nom,
                    this.chkMicroTuneVoxel.Checked, (float)this.numMicroTuneRange.Value);

                this.grpVoxelEdges.Text = "Voxel edges (Å) - current settings";
                this.lblVoxelEdges.Text =
                    Line("a", lenA / na, na, nom) + "\r\n" +
                    Line("b", lenB / nb, nb, nom) + "\r\n" +
                    Line("c", lenC / nc, nc, nom);
                return;
            }

            if (!CellParameters.IsInitialized || CellParameters.GetCountA() <= 0)
            {
                this.grpVoxelEdges.Text = "Voxel edges (Å)";
                this.lblVoxelEdges.Text = "a   -\r\nb   -\r\nc   -";
                return;
            }

            float nomLast = CellParameters.VoxelSize;
            this.grpVoxelEdges.Text = "Voxel edges (Å) - last detection";
            this.lblVoxelEdges.Text =
                Line("a", CellParameters.GetStepX_Angstroms(), CellParameters.GetCountA(), nomLast) + "\r\n" +
                Line("b", CellParameters.GetStepY_Angstroms(), CellParameters.GetCountB(), nomLast) + "\r\n" +
                Line("c", CellParameters.GetStepZ_Angstroms(), CellParameters.GetCountC(), nomLast);
        }

        /// <summary>
        /// Updates the status display with current cavity information.
        /// </summary>
        private void UpdateStatus()
        {
            UpdateVoxelEdges();

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null)
            {
                this.lblCavityCount.Text = "Cavities: 0";
                lstCavityVisibility.Items.Clear();
                lstCavityVisibility.Tag = null;
                return;
            }

            var renderer = doc.GetCavityRenderer();
            if (renderer == null)
            {
                this.lblCavityCount.Text = "Cavities: 0";
                return;
            }

            int count = renderer.CavityCount;
            this.lblCavityCount.Text = $"Cavities: {count}";
            // actual (possibly micro-tuned) voxel edges a, b, c shown on hover
            _voxelToolTip.SetToolTip(this.lblCavityCount,
                CellParameters.IsInitialized
                    ? "Voxel edges (actual): " + CellParameters.GetVoxelEdgeSummary()
                    : "Voxel edges: run detection first");
            this.lblStatus.Text = this.chkEnableCavity.Checked ?
                $"✅ Cavity display ON - {count} cavities" :
                "⛔ Cavity display OFF";
        }

        #endregion

        #region Event Handlers - Main Toggle

        private void ChkEnableCavity_CheckedChanged(object sender, EventArgs e)
        {
            SaveToFlags();
            UpdateControlsState();

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            if (this.chkEnableCavity.Checked)
            {
                renderer.CurrentDrawMode = GetDrawModeFromRadio();
                renderer.ForceRefresh();
                doc.RefreshView();
                this.lblStatus.Text = $"✅ Cavity display ON - {renderer.CavityCount} cavities";
            }
            else
            {
                renderer.CurrentDrawMode = CavityRenderer.DrawMode.Hidden;
                renderer.ForceRefresh();
                doc.RefreshView();
                this.lblStatus.Text = "⛔ Cavity display OFF";
            }

            mainForm.SetStatus(
                this.chkEnableCavity.Checked ? "Cavity display enabled" : "Cavity display disabled",
                $"Structures: {StructureStorage.Instance.StructureCount}",
                this.chkEnableCavity.Checked ? "✅" : "⛔"
            );

            // ⭐ Reset Progressive AA + refresh the scene
            Flags.Instance.VisualRevision++;

        }

        #endregion

        #region Event Handlers - Parameters

        private void NumResolution_ValueChanged(object sender, EventArgs e)
        {
            var flags = Flags.Instance;
            float resolution = (float)this.numResolution.Value;
            flags.Resolution = ValidateResolution(resolution);
            flags.SDFNeedsRebuild = true;

            if (resolution != flags.Resolution)
            {
                this.numResolution.Value = (decimal)flags.Resolution;
            }

            this.lblStatus.Text = $"Resolution changed to {flags.Resolution:F2} Å (rebuild needed)";
            UpdateVoxelEdges();
        }

        private void NumVdwMultiplier_ValueChanged(object sender, EventArgs e)
        {
            var flags = Flags.Instance;
            float vdwMultiplier = (float)this.numVdwMultiplier.Value;
            flags.VdWValue = ValidateVdwMultiplier(vdwMultiplier);
            flags.SDFNeedsRebuild = true;

            if (vdwMultiplier != flags.VdWValue)
            {
                this.numVdwMultiplier.Value = (decimal)flags.VdWValue;
            }

            this.lblStatus.Text = $"VdW multiplier changed to {flags.VdWValue:F2} (rebuild needed)";
        }

        private void TrackTransparency_ValueChanged(object sender, EventArgs e)
        {
            float value = this.trackTransparency.Value / 10.0f;
            this.lblTransparencyValue.Text = value.ToString("F1");

            var flags = Flags.Instance;
            flags.transparency = ValidateTransparency(this.trackTransparency.Value);

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            renderer.Transparency = value;

            Flags.Instance.VisualRevision++;
            doc.RefreshView();
        }

        private void NumSmoothing_ValueChanged(object sender, EventArgs e)
        {
            int smoothing = (int)this.numSmoothing.Value;
            Flags.Instance.smuth = ValidateSmoothing(smoothing);

            if (smoothing != Flags.Instance.smuth)
            {
                this.numSmoothing.Value = Flags.Instance.smuth;
            }

            RegenerateCavityMesh();
            // ⭐ Reset Progressive AA + refresh the scene
            Flags.Instance.VisualRevision++;

            this.lblStatus.Text = $"Smoothing set to {Flags.Instance.smuth} - mesh regenerated";
        }

        private void ChkUseThermalMotion_CheckedChanged(object sender, EventArgs e)
        {
            var flags = Flags.Instance;
            flags.UseThermalMotion = this.chkUseThermalMotion.Checked;
            flags.SDFNeedsRebuild = true;
            this.chkIsotropicAdp.Enabled = this.chkEnableCavity.Checked && this.chkUseThermalMotion.Checked;
            this.lblStatus.Text = this.chkUseThermalMotion.Checked ?
                "Thermal motion enabled (rebuild needed)" :
                "Thermal motion disabled (rebuild needed)";
        }

        private void ChkIsotropicAdp_CheckedChanged(object sender, EventArgs e)
        {
            var flags = Flags.Instance;
            flags.UseIsotropicAdp = this.chkIsotropicAdp.Checked;
            flags.SDFNeedsRebuild = true;
            this.lblStatus.Text = this.chkIsotropicAdp.Checked ?
                "Isotropic U_eq for all atoms (rebuild needed)" :
                "Anisotropic Uij where available (rebuild needed)";
        }

        private void NumMicroTuneRange_ValueChanged(object sender, EventArgs e)
        {
            var flags = Flags.Instance;
            flags.MicroTuneRangePercent = (float)this.numMicroTuneRange.Value;
            flags.SDFNeedsRebuild = true;
            this.lblStatus.Text = $"Micro-tuning max deviation set to ±{flags.MicroTuneRangePercent:F1}% (rebuild needed)";
            UpdateVoxelEdges();
        }

        private void ChkMicroTuneVoxel_CheckedChanged(object sender, EventArgs e)
        {
            var flags = Flags.Instance;
            flags.MicroTuneVoxelSize = this.chkMicroTuneVoxel.Checked;
            this.numMicroTuneRange.Enabled = this.chkMicroTuneVoxel.Checked;
            this.lblMicroTuneRange.Enabled = this.numMicroTuneRange.Enabled;
            flags.SDFNeedsRebuild = true;
            this.lblStatus.Text = this.chkMicroTuneVoxel.Checked ?
                "Voxel micro-tuning enabled (rebuild needed)" :
                "Voxel micro-tuning disabled (rebuild needed)";
            UpdateVoxelEdges();
        }

        #endregion

        #region Event Handlers - Display Mode

        private async void RbDisplayMode_CheckedChanged(object sender, EventArgs e)
        {
            var radio = sender as RadioButton;
            if (radio == null || !radio.Checked) return;

            this.cmbPropertyType.Enabled = this.rbPropertyMap.Checked && this.chkEnableCavity.Checked;

            if (!this.chkEnableCavity.Checked) return;

            SaveToFlags();

            if (this.rbPropertyMap.Checked)
            {
                await RegenerateAndApplyPropertyMapAsync();
            }
            else if (this.rbChannelPaths.Checked)
            {
                await EnsureCrystalChannelsAsync();
                // the older paths of every cavity are drawn only when there are no crystal channels;
                // otherwise they are needed by the report alone and calculated there (since 3.7.9)
                var shown = (Application.OpenForms["MainForm"] as MainForm)?.GetActiveDocument()?.GetCavityRenderer();
                if (shown == null || !shown.HasCrystalChannels) await CalculateChannelsForCavitiesAsync();
                ApplyDisplayMode();
            }
            else
            {
                ApplyDisplayMode();
            }
            // ⭐ Reset Progressive AA + refresh the scene
            Flags.Instance.VisualRevision++;
        }

        private async void CmbPropertyType_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!this.chkEnableCavity.Checked) return;
            if (!this.rbPropertyMap.Checked) return;

            SaveToFlags();
            await ApplyCavityPropertyAsync(GetSelectedPropertyType());

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm != null)
            {
                var doc = mainForm.GetActiveDocument();
                if (doc != null)
                {
                    var renderer = doc.GetCavityRenderer();
                    if (renderer != null)
                    {
                        renderer.ForceRefresh();
                        doc.RefreshView();
                    }
                }
            }

            // ⭐ Reset Progressive AA + refresh the scene
            Flags.Instance.VisualRevision++;
        }

        private async void CmbWeighting_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loadingProjection) return;
            Flags.Instance.CavityPropertyWeighting = this.cmbWeighting.SelectedIndex == 0 ? 0 : 1;
            await ReapplyPropertyMapAsync();
        }

        private void CmbChargeModel_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_loadingProjection) return;
            // recalculates the charges, redraws the atoms and raises Changed (handled below)
            ChargeModelSwitch.Change(this.cmbChargeModel.SelectedIndex);
        }

        private async void OnChargeModelChanged(int model)
        {
            if (this.IsDisposed) return;

            // keep the list in sync when the model was changed in another window
            _loadingProjection = true;
            this.cmbChargeModel.SelectedIndex = model == 1 ? 1 : 0;
            _loadingProjection = false;

            // descriptors (reports) must follow the selected charge model, whatever property is displayed
            await ReapplyPropertyMapAsync();
        }

        private void TrkColorContrast_ValueChanged(object sender, EventArgs e)
        {
            this.lblColorContrastValue.Text = this.trkColorContrast.Value + "%";
            if (_loadingProjection) return;
            Flags.Instance.CavityColorContrastPercent = this.trkColorContrast.Value;
            // debounce: re-map once the slider rests
            _contrastTimer.Stop();
            _contrastTimer.Start();
        }

        /// <summary>
        /// Recomputes the per-voxel descriptors (charge, hydrophobicity, Z_eff) of all cavities with the currently
        /// selected charge model and distance weighting - no re-detection needed.
        /// </summary>
        private void RecomputeCavityDescriptors()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var renderer = doc?.GetCavityRenderer();
            var molecule = doc?.GetMolecule();
            if (renderer == null || molecule == null) return;
            foreach (var cav in renderer.GetCavities())
                CavityDetector.ComputeVoxelAtomProperties(cav, molecule);
        }

        /// <summary>Re-applies the current property map after the weighting or the charge model changed.</summary>
        private async Task ReapplyPropertyMapAsync()
        {
            RecomputeCavityDescriptors();
            if (this.chkEnableCavity.Checked && this.rbPropertyMap.Checked)
            {
                await ApplyCavityPropertyAsync(GetSelectedPropertyType());
            }

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var renderer = doc?.GetCavityRenderer();
            if (renderer != null) renderer.ForceRefresh();
            doc?.RefreshView();

            Flags.Instance.VisualRevision++;
        }

        #endregion

        #region Display Mode Management

        /// <summary>
        /// Gets the draw mode from the selected radio button.
        /// </summary>
        /// <returns>The selected CavityRenderer.DrawMode.</returns>
        private CavityRenderer.DrawMode GetDrawModeFromRadio()
        {
            if (this.rbHidden.Checked) return CavityRenderer.DrawMode.Hidden;
            if (this.rbNormal.Checked) return CavityRenderer.DrawMode.MarchingCubesMesh;
            if (this.rbPropertyMap.Checked) return CavityRenderer.DrawMode.CavityColorMap;
            if (this.rbTopology.Checked) return CavityRenderer.DrawMode.TopologyColorMap;
            if (this.rbChannelPaths.Checked) return CavityRenderer.DrawMode.ChannelPathsOverlay;
            if (this.rbSphereFits.Checked) return CavityRenderer.DrawMode.SphereFitsOnly;
            return CavityRenderer.DrawMode.MarchingCubesMesh;
           
        }

        /// <summary>
        /// Gets the currently selected draw mode.
        /// </summary>
        /// <returns>The selected CavityRenderer.DrawMode.</returns>
        public CavityRenderer.DrawMode GetSelectedDrawMode()
        {
            return GetDrawModeFromRadio();
        }

        /// <summary>
        /// Applies the current display mode to the cavity renderer.
        /// </summary>
        private void ApplyDisplayMode()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            var mode = GetDrawModeFromRadio();
            renderer.CurrentDrawMode = mode;
            renderer.ForceRefresh();

            // Keep the UI index (0..5). Casting the enum stored 8 for Channel Paths
            // and the next load no longer matched rbChannelPaths.

            // ⭐ Reset Progressive AA + refresh documents 3D
            Flags.Instance.VisualRevision++;
            mainForm.RefreshAllDocuments();
            mainForm.RefreshMorphologyDocuments();

            string modeName = mode.ToString();
            this.lblStatus.Text = $"Display mode: {modeName}";
            mainForm.SetStatus($"Cavity mode: {modeName}", $"Structures: {StructureStorage.Instance.StructureCount}", "🎨");
        }

        #endregion

        #region Property Mapping

        /// <summary>
        /// Gets the selected property type.
        /// </summary>
        /// <returns>The selected CavityPropertyMapper.PropertyType.</returns>
        public CavityPropertyMapper.PropertyType GetSelectedPropertyType()
        {
            int index = this.cmbPropertyType.SelectedIndex;
            return (CavityPropertyMapper.PropertyType)(index + 1);
        }

        // Property mapping runs one at a time. Requests arriving while a mapping is in progress
        // (contrast slider, weighting, charge model, property list) wait; when several pile up only
        // the newest one runs - it reads the current settings, so the final colours are up to date.
        private readonly SemaphoreSlim _propertyMapGate = new SemaphoreSlim(1, 1);
        private int _propertyMapRequest;

        /// <summary>
        /// Applies cavity property mapping (serialized, newest request wins).
        /// </summary>
        /// <param name="propertyType">The property type to map.</param>
        private async Task ApplyCavityPropertyAsync(CavityPropertyMapper.PropertyType propertyType)
        {
            int request = ++_propertyMapRequest;   // UI thread only
            await _propertyMapGate.WaitAsync();
            try
            {
                // a newer request is already queued behind this one - it will do the mapping
                if (request != _propertyMapRequest) return;
                if (this.IsDisposed) return;

                await ApplyCavityPropertyCoreAsync(propertyType);
            }
            finally
            {
                _propertyMapGate.Release();
            }
        }

        private async Task ApplyCavityPropertyCoreAsync(CavityPropertyMapper.PropertyType propertyType)
        {
            System.Diagnostics.Debug.WriteLine("[CavitySettings] ========== APPLY PROPERTY START ==========");
            System.Diagnostics.Debug.WriteLine($"[CavitySettings] PropertyType: {propertyType}");

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            if (!renderer.HasCavities)
            {
                this.lblStatus.Text = "⚠️ No cavities to map properties - run detection first";
                return;
            }

            var cavities = renderer.GetCavities();

            // Check if cavities have mesh
            bool hasMesh = cavities.Any(c => c.TrianglesGenerated && c.Vertices != null && c.Vertices.Count > 0);

            if (!hasMesh)
            {
                this.lblStatus.Text = "🔄 No mesh found - generating...";
                this.Refresh();

                await renderer.RegenerateMeshWithSmoothingAsync(Flags.Instance.smuth);

                cavities = renderer.GetCavities();
                hasMesh = cavities.Any(c => c.TrianglesGenerated && c.Vertices != null && c.Vertices.Count > 0);

                if (!hasMesh)
                {
                    this.lblStatus.Text = "⚠️ Failed to generate mesh";
                    return;
                }
            }

            int totalVertices = 0;
            foreach (var c in cavities)
            {
                if (c.Vertices != null)
                    totalVertices += c.Vertices.Count;
            }

            if (totalVertices == 0)
            {
                this.lblStatus.Text = "⚠️ No mesh vertices - run detection first";
                return;
            }

            // Update ColorManager range from molecule
            var molecule = doc.GetMolecule();
            if (molecule != null)
            {
                if (propertyType == CavityPropertyMapper.PropertyType.Charge)
                {
                    if (molecule.ChargeMin < molecule.ChargeMax)
                    {
                        ColorManager.SetDynamicRange(
                            ColorManager.PropertyType.Charge,
                            molecule.ChargeMin,
                            molecule.ChargeMax
                        );
                    }
                }
                else if (propertyType == CavityPropertyMapper.PropertyType.Hydrophobicity)
                {
                    if (molecule.HydrophobicityMin < molecule.HydrophobicityMax)
                    {
                        ColorManager.SetDynamicRange(
                            ColorManager.PropertyType.Hydrophobicity,
                            molecule.HydrophobicityMin,
                            molecule.HydrophobicityMax
                        );
                    }
                }
            }

            // Create or update property mapper
            var mapper = doc.GetPropertyMapper();
            if (mapper == null || mapper.CurrentProperty != propertyType)
            {
                mapper = new CavityPropertyMapper(molecule, cavities);
                doc.SetPropertyMapper(mapper);
            }

            string propertyName = GetPropertyTypeName(propertyType);
            this.lblStatus.Text = $"🔄 Applying {propertyName}...";
            this.Refresh();

            using var status = Tal.Utils.StatusProgress.Begin("Cavity colours");   // status bar (since 3.7.8)
            try
            {
                mapper.Progress = status.Range(0f, 1f, propertyName);
                try { await mapper.ApplyPropertyToCavitiesAsync(propertyType); }
                finally { mapper.Progress = null; }

                renderer.CopyColorsToRenderCavities();
                renderer.InvalidateNormalsCache();
                renderer.UpdateCavityColors();

                renderer.ForceRefresh();
                doc.RefreshView();

                int coloredCavities = 0;
                int coloredVertices = 0;
                var renderCavities = renderer.GetRenderCavities();

                foreach (var rc in renderCavities)
                {
                    if (rc.VertexColors4 != null && rc.VertexColors4.Length > 0)
                    {
                        coloredCavities++;
                        coloredVertices += rc.VertexColors4.Length;
                    }
                }

                int cavityCount = renderer.CavityCount;
                this.lblStatus.Text = $"✅ Applied {propertyName} to {coloredCavities}/{cavityCount} cavities ({coloredVertices} vertices)";
                this.lblCavityCount.Text = $"Cavities: {cavityCount}";

                mainForm.SetStatus(
                    $"Cavity property: {propertyName} - {coloredCavities}/{cavityCount} cavities",
                    $"Structures: {StructureStorage.Instance.StructureCount}",
                    coloredCavities > 0 ? "🌈" : "⚠️"
                );
            }
            catch (Exception ex)
            {
                this.lblStatus.Text = $"❌ Error: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[CavitySettings] ❌ Apply property error: {ex.Message}");
            }
        }

        /// <summary>
        /// Gets the display name for a property type.
        /// </summary>
        private string GetPropertyTypeName(CavityPropertyMapper.PropertyType type)
        {
            switch (type)
            {
                case CavityPropertyMapper.PropertyType.None: return "None";
                case CavityPropertyMapper.PropertyType.Charge: return "Charge";
                case CavityPropertyMapper.PropertyType.Hydrophobicity: return "Hydrophobicity";
                case CavityPropertyMapper.PropertyType.AtomicNumber: return "Atomic Number";
                case CavityPropertyMapper.PropertyType.VdWRadius: return "VdW Radius";
                case CavityPropertyMapper.PropertyType.Occupancy: return "Occupancy";
                default: return "Unknown";
            }
        }

        #endregion

        #region Mesh Regeneration

        /// <summary>
        /// Regenerates the cavity mesh with property mapping.
        /// </summary>
        private async Task RegenerateAndApplyPropertyMapAsync()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            if (!renderer.HasCavities)
            {
                this.lblStatus.Text = "⚠️ No cavities - run detection first";
                return;
            }

            var propertyType = GetSelectedPropertyType();

            // Check if mesh exists
            var cavities = renderer.GetCavities();
            bool needsMesh = true;

            if (cavities != null && cavities.Count > 0)
            {
                var first = cavities.FirstOrDefault(c => c.TrianglesGenerated && c.Vertices != null && c.Vertices.Count > 0);
                if (first != null)
                {
                    needsMesh = false;
                }
            }

            if (needsMesh)
            {
                this.lblStatus.Text = "🔄 Generating mesh...";
                this.Refresh();

                await renderer.RegenerateMeshWithSmoothingAsync(Flags.Instance.smuth);
                renderer.ForceRefresh();
                doc.RefreshView();

                cavities = renderer.GetCavities();
            }

            // Update ColorManager range from molecule
            var molecule = doc.GetMolecule();
            if (molecule != null)
            {
                if (propertyType == CavityPropertyMapper.PropertyType.Charge)
                {
                    if (molecule.ChargeMin < molecule.ChargeMax)
                    {
                        ColorManager.SetDynamicRange(
                            ColorManager.PropertyType.Charge,
                            molecule.ChargeMin,
                            molecule.ChargeMax
                        );
                    }
                }
                else if (propertyType == CavityPropertyMapper.PropertyType.Hydrophobicity)
                {
                    if (molecule.HydrophobicityMin < molecule.HydrophobicityMax)
                    {
                        ColorManager.SetDynamicRange(
                            ColorManager.PropertyType.Hydrophobicity,
                            molecule.HydrophobicityMin,
                            molecule.HydrophobicityMax
                        );
                    }
                }
            }

            // Apply property mapping
            await ApplyCavityPropertyAsync(propertyType);

            // Set display mode
            renderer.CurrentDrawMode = CavityRenderer.DrawMode.CavityColorMap;
            renderer.ForceRefresh();
            doc.RefreshView();

            string propertyName = GetPropertyTypeName(propertyType);
            this.lblStatus.Text = $"Property map: {propertyName}";
            mainForm.SetStatus($"Cavity property: {propertyName}", $"Structures: {StructureStorage.Instance.StructureCount}", "🌈");
        }

        /// <summary>
        /// Regenerates the cavity mesh with current smoothing settings.
        /// </summary>
        private async void RegenerateCavityMesh()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            if (!renderer.HasCavities)
            {
                this.lblStatus.Text = "⚠️ No cavities to smooth - run detection first";
                return;
            }

            int smoothingValue = Flags.Instance.smuth;
            this.lblStatus.Text = $"🔄 Regenerating mesh with smoothing={smoothingValue}...";
            this.Refresh();

            try
            {
                await renderer.RegenerateMeshWithSmoothingAsync(smoothingValue);

                // The new mesh has no vertex colours: keep the selected display mode
                // and re-apply the property map instead of falling back to the plain mesh.
                foreach (var cav in renderer.GetCavities())
                    cav.LastMappedProperty = CavityPropertyMapper.PropertyType.None;

                if (this.rbPropertyMap.Checked)
                    await ApplyCavityPropertyAsync(GetSelectedPropertyType());

                renderer.CurrentDrawMode = GetDrawModeFromRadio();
                renderer.ForceRefresh();
                doc.RefreshView();

                int triCount = renderer.GetTotalMarchingCubesTriangles();
                int cavityCount = renderer.CavityCount;

                this.lblStatus.Text = $"✅ Mesh regenerated: {triCount:N0} triangles, {cavityCount} cavities (smoothing={smoothingValue})";
                this.lblCavityCount.Text = $"Cavities: {cavityCount}";

                mainForm.SetStatus(
                    $"Cavity mesh regenerated with smoothing={smoothingValue}",
                    $"Structures: {StructureStorage.Instance.StructureCount}",
                    "🔄"
                );
            }
            catch (Exception ex)
            {
                this.lblStatus.Text = $"❌ Error: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[CavitySettings] ❌ Regenerate mesh error: {ex.Message}");
            }
        }

        #endregion

        #region Channel Calculation

        /// <summary>
        /// Calculates channels for all cavities.
        /// </summary>
        private async Task CalculateChannelsForCavitiesAsync()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            var cavities = renderer.GetCavities();
            if (cavities == null || cavities.Count == 0)
            {
                this.lblStatus.Text = "⚠️ No cavities to analyze channels";
                return;
            }

            var cavitiesWithMesh = cavities.Where(c => c.TrianglesGenerated && c.Vertices != null && c.Vertices.Count > 0).ToList();
            if (cavitiesWithMesh.Count == 0)
            {
                this.lblStatus.Text = "⚠️ No cavities with mesh - run detection first";
                return;
            }

            bool hasChannels = cavitiesWithMesh.Any(c => c.CrystalChannelResults != null && c.CrystalChannelResults.Count > 0);
            if (hasChannels)
            {
                renderer.UpdateCrystalChannelPaths();
                return;
            }

            this.lblStatus.Text = $"🔄 Calculating channels for {cavitiesWithMesh.Count} cavities...";
            this.Refresh();
            using var status = Tal.Utils.StatusProgress.Begin("Channel paths per cavity");   // status bar (since 3.7.8)

            try
            {
                await Task.Run(() =>
                {
                    int cavityNo = 0;
                    foreach (var cavity in cavitiesWithMesh)
                    {
                        status.Report((float)cavityNo++ / cavitiesWithMesh.Count, $"cavity {cavityNo} of {cavitiesWithMesh.Count}");
                        try
                        {
                            var pathFinder = new CavityPathFinder(cavity, 0.5f);
                            pathFinder.EnableDetailedLogging = true;
                            pathFinder.MaxPathLength = 50000;
                            pathFinder.MaxStartPoints = 20;
                            pathFinder.SmoothingIterations = 3;

                            var results = pathFinder.AnalyzeAllChannels();
                            cavity.CrystalChannelResults = results;
                        }
                        catch (Exception ex)
                        {
                            System.Diagnostics.Debug.WriteLine($"[CavitySettings] Error analyzing cavity {cavity.Id}: {ex.Message}");
                        }
                    }
                });

                renderer.UpdateCrystalChannelPaths();
                renderer.ForceRefresh();

                // ⭐ Reset Progressive AA + refresh the scene
                Flags.Instance.VisualRevision++;

                var doc2 = mainForm.GetActiveDocument();
                if (doc2 != null) doc2.RefreshView();

                int totalChannels = cavitiesWithMesh.Sum(c => c.CrystalChannelResults?.Count(r => r.Value?.IsConnected == true) ?? 0);
                this.lblStatus.Text = $"✅ Channels calculated: {totalChannels} channels in {cavitiesWithMesh.Count} cavities";
                mainForm.SetStatus($"Channels: {totalChannels} found", $"Structures: {StructureStorage.Instance.StructureCount}", "🔀");
            }
            catch (Exception ex)
            {
                this.lblStatus.Text = $"❌ Error calculating channels: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[CavitySettings] ❌ Error: {ex.Message}");
            }
        }

        #endregion

        #region Event Handlers - Buttons

        private async void BtnDetectCavities_Click(object sender, EventArgs e)
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            this.btnDetectCavities.Enabled = false;
            this.btnClearCavities.Enabled = false;
            this.lblStatus.Text = "🔄 Detecting cavities...";
            this.Refresh();


            this.rbHidden.Checked =false;
            this.rbNormal.Checked = true;
            this.rbPropertyMap.Checked = false;
            this.rbTopology.Checked = false;
            this.rbChannelPaths.Checked = false;
            this.rbSphereFits.Checked = false;

            try
            {
                await mainForm.RunCavityDetection();

                var doc = mainForm.GetActiveDocument();
                if (doc != null)
                {
                    var renderer = doc.GetCavityRenderer();
                    var molecule = doc.GetMolecule();

                    if (renderer != null && renderer.HasCavities)
                    {
                        // Update ColorManager range from molecule
                        if (molecule != null)
                        {
                            if (molecule.ChargeMin < molecule.ChargeMax)
                            {
                                ColorManager.SetDynamicRange(
                                    ColorManager.PropertyType.Charge,
                                    molecule.ChargeMin,
                                    molecule.ChargeMax
                                );
                            }

                            if (molecule.HydrophobicityMin < molecule.HydrophobicityMax)
                            {
                                ColorManager.SetDynamicRange(
                                    ColorManager.PropertyType.Hydrophobicity,
                                    molecule.HydrophobicityMin,
                                    molecule.HydrophobicityMax
                                );
                            }
                        }

                        // Update property mapper with new cavities
                        var cavities = renderer.GetCavities();
                        var mapper = new CavityPropertyMapper(molecule, cavities);
                        doc.SetPropertyMapper(mapper);

                        // Apply property map if enabled
                        if (this.rbPropertyMap.Checked && this.chkEnableCavity.Checked)
                        {
                            var propertyType = GetSelectedPropertyType();
                            await ApplyCavityPropertyAsync(propertyType);
                        }
                        else
                        {
                            renderer.CurrentDrawMode = GetDrawModeFromRadio();
                            renderer.ForceRefresh();
                            doc.RefreshView();
                        }

                        int count = renderer.CavityCount;
                        int triCount = renderer.GetTotalMarchingCubesTriangles();
                        PopulateCavityVisibilityList();
                        UpdateVoxelEdges();
                        this.lblCavityCount.Text = $"Cavities: {count}";
                        this.lblStatus.Text = $"✅ Detection complete: {count} cavities, {triCount:N0} triangles";

                        mainForm.SetStatus(
                            $"Cavities detected: {count}",
                            $"Structures: {StructureStorage.Instance.StructureCount}",
                            "🔬"
                        );
                    }
                    else
                    {
                        this.lblStatus.Text = "⚠️ No cavities detected";
                        this.lblCavityCount.Text = "Cavities: 0";
                        lstCavityVisibility.Items.Clear();
                        lstCavityVisibility.Tag = null;
                    }
                }
            }
            catch (Exception ex)
            {
                this.lblStatus.Text = $"❌ Error: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[CavitySettings] ❌ Detection error: {ex.Message}");
                mainForm.SetStatus($"Error: {ex.Message}", "", "❌");
            }
            finally
            {
                this.btnDetectCavities.Enabled = true;
                this.btnClearCavities.Enabled = true;
            }
        }

        private void BtnClearCavities_Click(object sender, EventArgs e)
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            // Detection / VdW analysis is still using the detector on a worker thread
            if (mainForm.IsCavityJobRunning)
            {
                this.lblStatus.Text = "⏳ Cavity calculation running — clear after it finishes";
                return;
            }

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            try
            {
                // ⭐ Dispose old mapper before removal
                var oldMapper = doc.GetPropertyMapper();
                if (oldMapper != null)
                {
                    try { oldMapper.Dispose(); } catch { /* ignore */ }
                    doc.SetPropertyMapper(null);
                }

                // ⭐ Clear renderer
                renderer.Clear();
                renderer.CurrentDrawMode = CavityRenderer.DrawMode.Hidden;

                // ⭐ Clear detector and helpers
                var detector = doc.GetCavityDetector();
                if (detector != null)
                {
                    try { detector.Clear(); } catch { /* ignore */ }
                }

                var helpers = doc.GetCavityHelpers();
                if (helpers != null)
                {
                    try { helpers.ClearCavities(); } catch { /* ignore */ }
                }

                // ⭐ Reset ColorManager
                ColorManager.ResetDynamicRange();

                // ⭐ Restore flags to defaults
                Flags.Instance.CavityDrawMode = 0;
                Flags.Instance.CavityPropertyType = 0;
                Flags.Instance.SDFNeedsRebuild = false;
                Flags.Instance.ForceSDFRecalculation = false;

                // ⭐ Refresh
                doc.RefreshView();
                Flags.Instance.VisualRevision++;

                this.lblCavityCount.Text = "Cavities: 0";
                this.lblStatus.Text = "🧹 Cavities cleared";

                mainForm.SetStatus("Cavities cleared", $"Structures: {StructureStorage.Instance.StructureCount}", "🧹");
            }
            catch (Exception ex)
            {
                this.lblStatus.Text = $"❌ Clear error: {ex.Message}";
                System.Diagnostics.Debug.WriteLine($"[CavitySettings] ❌ Clear error: {ex.Message}");
            }
        }

        private async void BtnExportReport_Click(object sender, EventArgs e)
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            if (mainForm == null) return;

            var doc = mainForm.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            if (renderer.CavityCount == 0)
            {
                this.lblStatus.Text = "⚠️ No cavities to export";
                return;
            }

            var molecule = doc.GetMolecule();
            var detector = doc.GetCavityDetector();
            var helpers = doc.GetCavityHelpers();
            var cavities = renderer.GetCavities();

            if (molecule == null || detector == null)
            {
                this.lblStatus.Text = "⚠️ Missing molecule or detector";
                return;
            }

            // channel directions of the single cavities (skipped when they are known already)
            if (renderer.HasCrystalChannels)
            {
                this.btnExportReport.Enabled = false;
                try { await CalculateChannelsForCavitiesAsync(); }
                finally { if (!IsDisposed) this.btnExportReport.Enabled = true; }
                if (IsDisposed) return;
            }

            string report = CavitySingleRunReport.Generate(molecule, detector, cavities, helpers);
            var crystalChannels = renderer.GetCrystalChannels();
            if (crystalChannels.Count > 0) report += ChannelReportSection(crystalChannels);

            using (var dialog = new SaveFileDialog())
            {
                dialog.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
                dialog.Title = "Export Cavity Report";
                dialog.FileName = $"cavity_report_{molecule.Name ?? "structure"}_{DateTime.Now:yyyyMMdd_HHmmss}";

                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    try
                    {
                        File.WriteAllText(dialog.FileName, report, Encoding.UTF8);
                        this.lblStatus.Text = $"📊 Report exported: {Path.GetFileName(dialog.FileName)}";
                        mainForm.SetStatus("Cavity report exported",
                            $"Structures: {StructureStorage.Instance.StructureCount}", "📊");
                    }
                    catch (Exception ex)
                    {
                        this.lblStatus.Text = $"❌ Export error: {ex.Message}";
                    }
                }
            }
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Updates the window from Flags settings.
        /// </summary>
        public void UpdateFromFlags()
        {
            LoadFromFlags();
            UpdateControlsState();
        }

        /// <summary>
        /// Refreshes the status display.
        /// </summary>
        public void RefreshStatus()
        {
            UpdateStatus();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // ⭐ Reset ColorManager when closing windows
            try
            {
                ColorManager.ResetDynamicRange();
            }
            catch { /* ignore */ }

            base.OnFormClosing(e);
        }
        #endregion

        #region Per-cavity visibility

        private bool _loadingCavityList;

        /// <summary>Fill checkbox list from cavities currently in the renderer.</summary>
        private void PopulateCavityVisibilityList()
        {
            _loadingCavityList = true;
            try
            {
                lstCavityVisibility.Items.Clear();
                var mainForm = Application.OpenForms["MainForm"] as MainForm;
                var doc = mainForm?.GetActiveDocument();
                var renderer = doc?.GetCavityRenderer();
                if (renderer == null) return;

                var cavities = renderer.GetCavities();
                if (cavities == null || cavities.Count == 0) return;

                // Stable order by Id
                foreach (var c in cavities.OrderBy(x => x.Id))
                {
                    string label = $"#{c.Id}  V={c.Volume:F1} Å³";
                    if (c.IsExterior) label += "  (ext)";
                    int idx = lstCavityVisibility.Items.Add(label);
                    lstCavityVisibility.SetItemChecked(idx, c.Visible);
                    // Tag via parallel: store id in item - CheckedListBox doesn't support Tag per item easily;
                    // encode id in front and parse, or keep list of ids
                }
                // Store ids in Tag of the list for lookup
                lstCavityVisibility.Tag = cavities.OrderBy(x => x.Id).Select(c => c.Id).ToList();
            }
            finally
            {
                _loadingCavityList = false;
            }
        }

        private void LstCavityVisibility_ItemCheck(object sender, ItemCheckEventArgs e)
        {
            if (_loadingCavityList) return;

            // Use NewValue — GetItemChecked is still the OLD state during ItemCheck
            bool visible = (e.NewValue == CheckState.Checked);
            int cavityId = ResolveCavityIdAtIndex(e.Index);
            if (cavityId < 0) return;

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var renderer = doc?.GetCavityRenderer();
            if (renderer == null) return;

            renderer.SetCavityVisible(cavityId, visible);
            renderer.ForceRefresh();
            doc.RefreshView();
            Flags.Instance.VisualRevision++;
        }

        private int ResolveCavityIdAtIndex(int index)
        {
            var ids = lstCavityVisibility.Tag as System.Collections.Generic.List<int>;
            if (ids != null && index >= 0 && index < ids.Count)
                return ids[index];

            string s = lstCavityVisibility.Items[index]?.ToString() ?? "";
            // "#12  V=..."
            if (s.StartsWith("#"))
            {
                int end = 1;
                while (end < s.Length && char.IsDigit(s[end])) end++;
                if (end > 1 && int.TryParse(s.Substring(1, end - 1), out int id))
                    return id;
            }
            return -1;
        }

        private void ApplyCavityVisibilityFromList()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var renderer = doc?.GetCavityRenderer();
            if (renderer == null) return;

            for (int i = 0; i < lstCavityVisibility.Items.Count; i++)
            {
                int id = ResolveCavityIdAtIndex(i);
                if (id < 0) continue;
                renderer.SetCavityVisible(id, lstCavityVisibility.GetItemChecked(i));
            }

            renderer.ForceRefresh();
            doc.RefreshView();
            Flags.Instance.VisualRevision++;
        }

        private void BtnCavitiesAll_Click(object sender, EventArgs e)
        {
            _loadingCavityList = true;
            for (int i = 0; i < lstCavityVisibility.Items.Count; i++)
                lstCavityVisibility.SetItemChecked(i, true);
            _loadingCavityList = false;

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var r = doc?.GetCavityRenderer();
            r?.SetAllCavitiesVisible(true);
            r?.ForceRefresh();
            doc?.RefreshView();
            Flags.Instance.VisualRevision++;
        }

        private void BtnCavitiesNone_Click(object sender, EventArgs e)
        {
            _loadingCavityList = true;
            for (int i = 0; i < lstCavityVisibility.Items.Count; i++)
                lstCavityVisibility.SetItemChecked(i, false);
            _loadingCavityList = false;

            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var r = doc?.GetCavityRenderer();
            r?.SetAllCavitiesVisible(false);
            r?.ForceRefresh();
            doc?.RefreshView();
            Flags.Instance.VisualRevision++;
        }

        #endregion


    }
}