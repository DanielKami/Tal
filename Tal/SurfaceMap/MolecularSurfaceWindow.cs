// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Molecular surface module: settings window (Calculate → Molecular Surface...).

using System.Drawing;
using System.Globalization;
using Tal.Cavity;
using Tal.Forms;
using Tal.GUI;
using Tal.Utils;
using WeifenLuo.WinFormsUI.Docking;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace Tal.SurfaceMap
{
    /// <summary>
    /// Molecular surface of the structure in the active view: a Gaussian "blob" over the van der Waals
    /// spheres (optionally scaled and with a probe radius), coloured by an atomic property (element,
    /// molecule, charge, hydrophobicity, ESP, occupancy, radius, atomic number) and drawn in the structure
    /// view, with a colour legend there. Window organised like the Cavity Settings window.
    /// </summary>
    public class MolecularSurfaceWindow : DockContent
    {
        private Label _lblStructure = null!, _lblStatus = null!, _lblOpacity = null!;
        private NumericUpDown _numScale = null!, _numProbe = null!, _numKappa = null!, _numVoxel = null!;
        private CheckBox _chkHydrogens = null!, _chkVisibleOnly = null!, _chkSharp = null!, _chkShow = null!, _chkLegend = null!;
        private ComboBox _cmbProperty = null!;
        private TrackBar _trkOpacity = null!;
        private Button _btnGenerate = null!, _btnRemove = null!, _btnColor = null!;

        private MonoGameDocument? _doc;
        private List<BlobAtom>? _atoms;
        private List<int>? _atomIndex;   // index in molecule.atom for each blob atom
        private BlobMesh? _mesh;
        private float _kappaUsed = 4f;
        private SurfaceLegendInfo? _legend;
        private XnaVector4 _singleColor = new XnaVector4(0.55f, 0.75f, 0.95f, 1f);
        private CancellationTokenSource? _cts;
        private int _recolorSeq;   // only the latest recolouring is applied

        public MolecularSurfaceWindow()
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            DockWindowConfig.SetupWindow(this, "Molecular Surface");
            Font = new Font("Segoe UI", 9F);
            BuildUi();
            ChargeModelSwitch.Changed += OnChargeModelChanged;
            Disposed += (s, e) => { ChargeModelSwitch.Changed -= OnChargeModelChanged; _cts?.Cancel(); };

            ResumeLayout(true);
        }

        #region UI

        private void BuildUi()
        {
            var flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true,
                Padding = new Padding(8)
            };
            Controls.Add(flow);

            Label Title(string t) => new Label { Text = t, AutoSize = true, Font = new Font("Segoe UI", 9F, FontStyle.Bold), Margin = new Padding(3, 12, 3, 2) };
            Label Caption(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 6, 3, 1) };
            NumericUpDown Num(decimal min, decimal max, decimal value, int decimals, decimal inc) =>
                new NumericUpDown { Minimum = min, Maximum = max, Value = value, DecimalPlaces = decimals, Increment = inc, Width = 90 };

            _lblStructure = new Label { AutoSize = true, ForeColor = Color.DimGray, Margin = new Padding(3, 0, 3, 4), Text = "Structure: (active window)" };
            flow.Controls.Add(_lblStructure);

            // ── surface ──
            flow.Controls.Add(Title("Surface (blob over the vdW spheres)"));
            flow.Controls.Add(Caption("Radius scale (× r_vdW):"));
            _numScale = Num(0.50M, 2.00M, 1.00M, 2, 0.05M);
            flow.Controls.Add(_numScale);
            flow.Controls.Add(Caption("Probe radius (Å, 1.4 ≈ solvent-accessible):"));
            _numProbe = Num(0.00M, 2.00M, 0.00M, 2, 0.10M);
            flow.Controls.Add(_numProbe);
            flow.Controls.Add(Caption("Sharpness κ (small = smooth blob, large = spheres):"));
            _numKappa = Num(1.0M, 10.0M, 4.0M, 1, 0.5M);
            flow.Controls.Add(_numKappa);
            flow.Controls.Add(Caption("Grid spacing (Å):"));
            _numVoxel = Num(0.15M, 0.80M, 0.30M, 2, 0.05M);
            flow.Controls.Add(_numVoxel);
            _chkHydrogens = new CheckBox { Text = "Include H atoms", Checked = true, AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
            _chkVisibleOnly = new CheckBox { Text = "Only atoms shown in the view", Checked = true, AutoSize = true };
            flow.Controls.Add(_chkHydrogens);
            flow.Controls.Add(_chkVisibleOnly);

            var row = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 10, 0, 0) };
            _btnGenerate = new Button { Text = "Generate surface", Width = 130, Height = 30 };
            _btnRemove = new Button { Text = "Remove", Width = 80, Height = 30, Enabled = false };
            _btnGenerate.Click += async (s, e) => await GenerateAsync();
            _btnRemove.Click += (s, e) => RemoveSurface();
            row.Controls.Add(_btnGenerate);
            row.Controls.Add(_btnRemove);
            flow.Controls.Add(row);

            // ── colouring ──
            flow.Controls.Add(Title("Colouring"));
            flow.Controls.Add(Caption("Property:"));
            _cmbProperty = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 240 };
            _cmbProperty.Items.AddRange(new object[]
            {
                "Element colours", "Molecule", "Charge", "Hydrophobicity", "ESP from partial charges",
                "Occupancy", "vdW radius", "Atomic number", "Single colour"
            });
            _cmbProperty.SelectedIndex = (int)SurfaceProperty.Element;
            _cmbProperty.SelectedIndexChanged += async (s, e) => await RecolorAsync();
            flow.Controls.Add(_cmbProperty);
            UpdatePropertyNames();

            _chkSharp = new CheckBox { Text = "Sharp atom patches (less blending)", AutoSize = true, Margin = new Padding(3, 6, 3, 0) };
            _chkSharp.CheckedChanged += async (s, e) => await RecolorAsync();
            flow.Controls.Add(_chkSharp);

            _btnColor = new Button { Text = "Single colour...", Width = 130 };
            _btnColor.Click += async (s, e) =>
            {
                using var dlg = new ColorDialog
                {
                    Color = Color.FromArgb((int)(255 * _singleColor.X), (int)(255 * _singleColor.Y), (int)(255 * _singleColor.Z))
                };
                if (dlg.ShowDialog(this) != DialogResult.OK) return;
                _singleColor = new XnaVector4(dlg.Color.R / 255f, dlg.Color.G / 255f, dlg.Color.B / 255f, 1f);
                _cmbProperty.SelectedIndex = (int)SurfaceProperty.SingleColor;
                await RecolorAsync();
            };
            flow.Controls.Add(_btnColor);

            // ── display ──
            flow.Controls.Add(Title("Display"));
            _chkShow = new CheckBox { Text = "Show surface", Checked = true, AutoSize = true };
            _chkShow.CheckedChanged += (s, e) =>
            {
                _doc?.GetCavityRenderer()?.ShowMolecularSurfaces(_chkShow.Checked && _mesh != null);
                _doc?.RefreshView();
            };
            flow.Controls.Add(_chkShow);
            _lblOpacity = Caption("Opacity: 100 %");
            flow.Controls.Add(_lblOpacity);
            _trkOpacity = new TrackBar { Minimum = 10, Maximum = 100, Value = 100, TickFrequency = 10, Width = 220 };
            _trkOpacity.ValueChanged += (s, e) =>
            {
                _lblOpacity.Text = $"Opacity: {_trkOpacity.Value} %";
                var r = _doc?.GetCavityRenderer();
                if (r != null) r.MolecularSurfaceAlpha = _trkOpacity.Value / 100f;
                _doc?.RefreshView();
            };
            flow.Controls.Add(_trkOpacity);
            _chkLegend = new CheckBox { Text = "Show colour legend in the view", Checked = true, AutoSize = true };
            _chkLegend.CheckedChanged += (s, e) => ApplyLegend();
            flow.Controls.Add(_chkLegend);

            _lblStatus = new Label { AutoSize = false, Width = 240, Height = 120, ForeColor = Color.DimGray, Margin = new Padding(3, 12, 3, 3) };
            flow.Controls.Add(_lblStatus);
        }

        /// <summary>
        /// The charges were recalculated (UI thread): rename the entries and, for a charge or ESP colouring,
        /// take the new charges into the existing surface.
        /// </summary>
        private async void OnChargeModelChanged(int model)
        {
            if (IsDisposed) return;
            try
            {
                // new charges first, so that any recolouring started below uses them
                var mol = _doc?.GetMolecule();
                bool updated = false;
                if (_atoms != null && _atomIndex != null && mol != null && !_doc!.IsDisposed)
                {
                    for (int k = 0; k < _atoms.Count && k < _atomIndex.Count; k++)
                    {
                        int i = _atomIndex[k];
                        if (i >= 0 && i < mol.NumberOfAtoms) _atoms[k].Charge = mol.atom[i].charge;
                    }
                    updated = true;
                }
                UpdatePropertyNames();
                var property = (SurfaceProperty)Math.Max(0, _cmbProperty.SelectedIndex);
                if (updated && (property == SurfaceProperty.Charge || property == SurfaceProperty.Esp))
                    await RecolorAsync();
            }
            catch (Exception ex)
            {
                ProgressReporter.Log("[Surface] charge model update failed: " + ex.Message, Color.OrangeRed);
            }
        }

        private static string ChargeModelName => Molecule.SelectedChargeMethod == Molecule.ChargeMethod.SQE ? "SQE" : "Gasteiger";

        /// <summary>Names the charge model in the charge and ESP entries.</summary>
        private void UpdatePropertyNames()
        {
            int sel = _cmbProperty.SelectedIndex;
            _cmbProperty.BeginUpdate();
            _cmbProperty.Items[(int)SurfaceProperty.Charge] = $"Charge ({ChargeModelName})";
            _cmbProperty.Items[(int)SurfaceProperty.Esp] = $"ESP from {ChargeModelName} partial charges";
            _cmbProperty.EndUpdate();
            if (_cmbProperty.SelectedIndex != sel) _cmbProperty.SelectedIndex = sel;
        }

        #endregion

        #region Surface

        /// <summary>Atoms of the active structure window (UI thread).</summary>
        private static List<BlobAtom> CollectAtoms(Molecule mol, float scale, float probe, bool withH, bool visibleOnly,
                                                   List<int> index)
        {
            var list = new List<BlobAtom>();
            int nColors = VdwParameters.color.Length;
            for (int i = 0; i < mol.NumberOfAtoms; i++)
            {
                var a = mol.atom[i];
                if (visibleOnly && !a.show) continue;
                if (a.AtomicNumber <= 0) continue;
                if (!withH && a.AtomicNumber == 1) continue;
                float rv = VdwParameters.GetRadius(a.AtomicNumber);
                if (!(rv > 0.1f)) rv = 1.7f;
                list.Add(new BlobAtom
                {
                    Position = a.Coordinate,
                    VdwRadius = rv,
                    Radius = scale * rv + probe,
                    Z = a.AtomicNumber,
                    Charge = a.charge,
                    Hydrophobicity = a.Hydrophobicity,
                    Occupancy = a.occupancy,
                    Molecule = a.IndividualMoleculeInCell,
                    ElementColor = a.AtomicNumber < nColors ? VdwParameters.color[a.AtomicNumber] : new XnaVector3(0.8f)
                });
                index.Add(i);
            }
            return list;
        }

        private async Task GenerateAsync()
        {
            var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            var doc = main?.GetActiveDocument();
            var mol = doc?.GetMolecule();
            if (doc == null || mol == null || mol.NumberOfAtoms == 0)
            {
                _lblStatus.Text = "Open a structure first (the surface is made for the active structure window).";
                return;
            }
            var renderer = doc.GetCavityRenderer();
            if (renderer == null)
            {
                _lblStatus.Text = "The 3D view is not ready yet; try again in a moment.";
                return;
            }

            // a surface shown in another window is removed first
            if (_doc != null && !ReferenceEquals(_doc, doc) && !_doc.IsDisposed)
            {
                _doc.GetCavityRenderer()?.ClearMolecularSurfaces();
                var old = _doc.GetCavityRenderer();
                if (old != null) old.MolecularSurfaceLegend = null;
                _doc.RefreshView();
            }

            var atomIndex = new List<int>();
            var atoms = CollectAtoms(mol, (float)_numScale.Value, (float)_numProbe.Value, _chkHydrogens.Checked, _chkVisibleOnly.Checked,
                                     atomIndex);
            if (atoms.Count == 0)
            {
                _lblStatus.Text = "No atoms to wrap (check the options and the visible atoms).";
                return;
            }

            var opt = new BlobOptions
            {
                RadiusScale = (float)_numScale.Value,
                Probe = (float)_numProbe.Value,
                Kappa = (float)_numKappa.Value,
                Voxel = (float)_numVoxel.Value
            };
            var property = (SurfaceProperty)Math.Max(0, _cmbProperty.SelectedIndex);
            bool sharp = _chkSharp.Checked;
            var single = _singleColor;
            string model = ChargeModelName;

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _btnGenerate.Enabled = false;
            _lblStatus.Text = $"Building the surface of {atoms.Count} atoms...";
            _lblStructure.Text = "Structure: " + doc.Text;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var status = StatusProgress.Begin("Molecular surface");   // status bar (since 3.7.8)

            try
            {
                var (mesh, coloring) = await Task.Run(() =>
                {
                    var m = MolecularBlob.Build(atoms, opt, token, status.Range(0f, 0.8f, $"surface of {atoms.Count} atoms"));
                    var c = MolecularBlob.Colorize(m, atoms, property, opt.Kappa, sharp, single, model, token,
                        status.Range(0.8f, 1f, "colouring"));
                    return (m, c);
                }, token);

                if (mesh.Vertices.Count == 0)
                {
                    _lblStatus.Text = "The surface is empty.";
                    return;
                }

                _doc = doc;
                _atoms = atoms;
                _atomIndex = atomIndex;
                _mesh = mesh;
                _kappaUsed = opt.Kappa;
                _legend = coloring.Legend;

                var ms = new MolecularSurface
                {
                    MoleculeId = 0,
                    AtomCount = atoms.Count,
                    SurfaceArea = mesh.Area,
                    Volume = mesh.Volume,
                    Vertices = mesh.Vertices.Select(v => new System.Numerics.Vector3(v.X, v.Y, v.Z)).ToList(),
                    Indices = new List<int>(mesh.Indices),
                    VertexColors4 = coloring.Colors
                };
                renderer.SetMolecularSurfaces(new List<MolecularSurface> { ms });
                renderer.MolecularSurfaceAlpha = _trkOpacity.Value / 100f;
                renderer.ShowMolecularSurfaces(_chkShow.Checked);
                ApplyLegend();
                _btnRemove.Enabled = true;

                _lblStatus.Text = string.Format(CultureInfo.InvariantCulture,
                    "{0} atoms, {1:N0} vertices, {2:N0} triangles\nArea {3:0.0} Å², volume {4:0.0} Å³\nGrid {5:0.00} Å ({6:N0} points), {7:0.0} s\n{8}",
                    atoms.Count, mesh.Vertices.Count, mesh.TriangleCount, mesh.Area, mesh.Volume, mesh.VoxelUsed, mesh.GridPoints,
                    sw.Elapsed.TotalSeconds, coloring.Summary);
                if (mesh.VoxelUsed > opt.Voxel * 1.01f)
                    _lblStatus.Text += string.Format(CultureInfo.InvariantCulture, "\n(grid made coarser than {0:0.00} Å to stay within the memory limit)", opt.Voxel);
                ProgressReporter.Log("[Surface] " + _lblStatus.Text.Replace('\n', ' '), Color.Teal);
                doc.RefreshView();
            }
            catch (OperationCanceledException)
            {
                _lblStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Error: " + ex.Message;
            }
            finally
            {
                if (!IsDisposed) _btnGenerate.Enabled = true;
            }
        }

        private async Task RecolorAsync()
        {
            if (_mesh == null || _atoms == null || _doc == null || _doc.IsDisposed) return;
            var renderer = _doc.GetCavityRenderer();
            if (renderer == null) return;

            var mesh = _mesh;
            var atoms = _atoms;
            var property = (SurfaceProperty)Math.Max(0, _cmbProperty.SelectedIndex);
            bool sharp = _chkSharp.Checked;
            var single = _singleColor;
            float kappa = _kappaUsed;
            string model = ChargeModelName;
            int seq = ++_recolorSeq;
            using var status = property == SurfaceProperty.Esp ? StatusProgress.Begin("Molecular surface ESP") : null;
            try
            {
                var coloring = await Task.Run(() => MolecularBlob.Colorize(mesh, atoms, property, kappa, sharp, single, model,
                    CancellationToken.None, status?.Range(0f, 1f, "potential at the vertices")));
                if (!ReferenceEquals(mesh, _mesh) || seq != _recolorSeq || IsDisposed) return;   // superseded meanwhile
                renderer.SetMolecularSurfaceColors(coloring.Colors);
                _legend = coloring.Legend;
                ApplyLegend();
                string[] lines = _lblStatus.Text.Split('\n');
                if (lines.Length >= 4) { lines[3] = coloring.Summary; _lblStatus.Text = string.Join("\n", lines); }
                _doc.RefreshView();
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Colouring error: " + ex.Message;
            }
        }

        private void ApplyLegend()
        {
            var renderer = _doc?.GetCavityRenderer();
            if (renderer == null) return;
            renderer.MolecularSurfaceLegend = _chkLegend.Checked && _mesh != null ? _legend : null;
            _doc?.RefreshView();
        }

        private void RemoveSurface()
        {
            var renderer = _doc?.GetCavityRenderer();
            if (renderer != null)
            {
                renderer.ClearMolecularSurfaces();
                renderer.MolecularSurfaceLegend = null;
            }
            _doc?.RefreshView();
            _mesh = null;
            _atoms = null;
            _atomIndex = null;
            _legend = null;
            _btnRemove.Enabled = false;
            _lblStatus.Text = "Surface removed.";
        }

        #endregion
    }
}
