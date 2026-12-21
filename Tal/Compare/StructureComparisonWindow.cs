// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Structure comparison module: window (Calculate → Compare Structures...).

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using Tal.GUI;
using Tal.Hirshfeld;
using Tal.Utils;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Compare
{
    /// <summary>
    /// Compares two open structures (e.g. polymorphs): crystal packing similarity (cluster of N molecules,
    /// COMPACK-like) and the Hirshfeld fingerprint plots with their difference and the contact percentages.
    /// </summary>
    public class StructureComparisonWindow : DockContent
    {
        private sealed class DocItem
        {
            public MonoGameDocument Doc = null!;
            public override string ToString() => Doc.IsDisposed ? "(closed)" : Doc.Text;
        }

        private sealed class TypeItem
        {
            public int Index;
            public string Text = "";
            public override string ToString() => Text;
        }

        #region Fields

        private ComboBox _cmbA = null!, _cmbB = null!;
        private TabControl _tabs = null!;

        // packing similarity
        private ComboBox _cmbCentral = null!;
        private NumericUpDown _numCluster = null!, _numDistTol = null!, _numAngleTol = null!;
        private CheckBox _chkInversion = null!, _chkOnlyCentral = null!;
        private Button _btnCompare = null!, _btnSaveOverlay = null!;
        private Label _lblPackStatus = null!;
        private PackingOverlayView _view = null!;
        private TextBox _txtPack = null!;
        private PackingSimilarityResult? _packResult;
        private CancellationTokenSource? _packCts;
        private int _typesGeneration;

        // fingerprints
        private ComboBox _cmbTargetA = null!, _cmbTargetB = null!, _cmbRange = null!, _cmbSmooth = null!;
        private Button _btnFingerprint = null!, _btnSaveMaps = null!;
        private Label _lblFpStatus = null!;
        private ProgressBar _fpProgress = null!;
        private StatusProgress? _fpStatus;   // status-bar progress of the fingerprint run
        private PictureBox _picA = null!, _picB = null!, _picD = null!;
        private TextBox _txtFp = null!;
        private FingerprintRaw? _rawA, _rawB;
        private CancellationTokenSource? _fpCts;

        #endregion

        private readonly MonoGameDocument? _initialA;

        public StructureComparisonWindow(MonoGameDocument? activeDocument)
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            _initialA = activeDocument;
            Text = "Compare Structures";
            DockAreas = DockAreas.Document | DockAreas.Float;
            Font = new Font("Segoe UI", 9F);
            BuildUi();
            FormClosing += (s, e) => { _packCts?.Cancel(); _fpCts?.Cancel(); };
            Disposed += (s, e) => DisposeImages();

            ResumeLayout(true);
        }

        /// <summary>The structure lists are filled once the window has a handle (background results use BeginInvoke).</summary>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            RefreshDocuments(_initialA);
        }

        #region Documents

        /// <summary>Fills the structure lists; <paramref name="preferA"/> (the active document) goes to A.</summary>
        public void RefreshDocuments(MonoGameDocument? preferA)
        {
            var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            var docs = main?.GetOpenStructureDocuments() ?? new List<MonoGameDocument>();

            var oldA = (_cmbA.SelectedItem as DocItem)?.Doc;
            var oldB = (_cmbB.SelectedItem as DocItem)?.Doc;
            _cmbA.BeginUpdate();
            _cmbB.BeginUpdate();
            _cmbA.Items.Clear();
            _cmbB.Items.Clear();
            foreach (var d in docs)
            {
                _cmbA.Items.Add(new DocItem { Doc = d });
                _cmbB.Items.Add(new DocItem { Doc = d });
            }
            _cmbA.EndUpdate();
            _cmbB.EndUpdate();
            if (docs.Count == 0) return;

            var a = preferA != null && docs.Contains(preferA) ? preferA : (oldA != null && docs.Contains(oldA) ? oldA : docs[0]);
            var b = oldB != null && docs.Contains(oldB) && oldB != a ? oldB : docs.FirstOrDefault(d => d != a) ?? a;
            _cmbA.SelectedIndex = docs.IndexOf(a);
            _cmbB.SelectedIndex = docs.IndexOf(b);
        }

        private (Molecule? Mol, string Name) Selected(ComboBox cmb)
        {
            var doc = (cmb.SelectedItem as DocItem)?.Doc;
            if (doc == null || doc.IsDisposed) return (null, "");
            return (doc.GetMolecule(), doc.Text);
        }

        private void OnStructureChanged(bool isA)
        {
            if (isA) FillCentralTypes();
            FillTargets(isA ? _cmbTargetA : _cmbTargetB, Selected(isA ? _cmbA : _cmbB).Mol);
            if (isA) _rawA = null; else _rawB = null;
        }

        /// <summary>Molecule types of A for the "central molecule" list (found in the background).</summary>
        private void FillCentralTypes()
        {
            int gen = ++_typesGeneration;
            _cmbCentral.Items.Clear();
            _cmbCentral.Items.Add(new TypeItem { Index = -1, Text = "Largest molecule (automatic)" });
            _cmbCentral.SelectedIndex = 0;

            var (mol, name) = Selected(_cmbA);
            if (mol == null) return;
            PackingCrystal crystal;
            try { crystal = PackingCrystal.FromMolecule(mol, name); }
            catch { return; }

            Task.Run(() => { crystal.Build(CancellationToken.None); return crystal; })
                .ContinueWith(t =>
                {
                    if (t.IsFaulted || IsDisposed || gen != _typesGeneration) return;
                    try
                    {
                        BeginInvoke((Action)(() =>
                        {
                            if (gen != _typesGeneration) return;
                            foreach (var ty in t.Result.Types)
                                _cmbCentral.Items.Add(new TypeItem { Index = ty.Index, Text = ty.Label });
                        }));
                    }
                    catch (InvalidOperationException) { }
                }, TaskScheduler.Default);
        }

        private static void FillTargets(ComboBox cmb, Molecule? mol)
        {
            cmb.Items.Clear();
            if (mol == null) return;
            try
            {
                foreach (var info in HirshfeldTargetSelector.EnumerateMolecules(mol))
                    cmb.Items.Add(info.Label);
            }
            catch (Exception ex)
            {
                ProgressReporter.Log("[Compare] molecule list: " + ex.Message, Color.Orange);
            }
            if (cmb.Items.Count > 0) cmb.SelectedIndex = 0;
        }

        #endregion

        #region UI

        private void BuildUi()
        {
            var top = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 38,
                Padding = new Padding(6, 6, 6, 0),
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            _cmbA = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            _cmbB = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 260 };
            var btnRefresh = new Button { Text = "Refresh list", AutoSize = true };
            var btnSwap = new Button { Text = "Swap A ↔ B", AutoSize = true };
            top.Controls.Add(new Label { Text = "Structure A:", AutoSize = true, Margin = new Padding(3, 6, 3, 0), ForeColor = Color.SteelBlue, Font = new Font("Segoe UI", 9F, FontStyle.Bold) });
            top.Controls.Add(_cmbA);
            top.Controls.Add(new Label { Text = "Structure B:", AutoSize = true, Margin = new Padding(12, 6, 3, 0), ForeColor = Color.Chocolate, Font = new Font("Segoe UI", 9F, FontStyle.Bold) });
            top.Controls.Add(_cmbB);
            top.Controls.Add(btnSwap);
            top.Controls.Add(btnRefresh);
            btnRefresh.Click += (s, e) => RefreshDocuments(null);
            btnSwap.Click += (s, e) =>
            {
                int a = _cmbA.SelectedIndex, b = _cmbB.SelectedIndex;
                if (a < 0 || b < 0) return;
                _cmbA.SelectedIndex = b;
                _cmbB.SelectedIndex = a;
            };
            _cmbA.SelectedIndexChanged += (s, e) => OnStructureChanged(true);
            _cmbB.SelectedIndexChanged += (s, e) => OnStructureChanged(false);

            _tabs = new TabControl { Dock = DockStyle.Fill };
            _tabs.TabPages.Add(BuildPackingTab());
            _tabs.TabPages.Add(BuildFingerprintTab());

            Controls.Add(_tabs);
            Controls.Add(top);
        }

        private static FlowLayoutPanel OptionsPanel() => new FlowLayoutPanel
        {
            Dock = DockStyle.Left,
            Width = 250,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(8),
            BackColor = Color.FromArgb(245, 245, 250)
        };

        private static Label Caption(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 8, 3, 1) };

        private TabPage BuildPackingTab()
        {
            var page = new TabPage("Packing similarity");
            var opts = OptionsPanel();

            opts.Controls.Add(Caption("Central molecule (A):"));
            _cmbCentral = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 225 };
            opts.Controls.Add(_cmbCentral);

            opts.Controls.Add(Caption("Molecules in the cluster:"));
            _numCluster = new NumericUpDown { Minimum = 2, Maximum = 60, Value = 15, Width = 70 };
            opts.Controls.Add(_numCluster);

            opts.Controls.Add(Caption("Distance tolerance (%):"));
            _numDistTol = new NumericUpDown { Minimum = 5, Maximum = 60, Value = 20, Width = 70 };
            opts.Controls.Add(_numDistTol);

            opts.Controls.Add(Caption("Angle tolerance (°):"));
            _numAngleTol = new NumericUpDown { Minimum = 5, Maximum = 90, Value = 20, Width = 70 };
            opts.Controls.Add(_numAngleTol);

            _chkInversion = new CheckBox { Text = "Allow inversion (mirror image of B)", Checked = true, AutoSize = true, Margin = new Padding(3, 10, 3, 0) };
            _chkOnlyCentral = new CheckBox { Text = "Only molecules of the central compound", Checked = false, AutoSize = true };
            opts.Controls.Add(_chkInversion);
            opts.Controls.Add(_chkOnlyCentral);

            _btnCompare = new Button { Text = "Compare packing", Width = 160, Height = 30, Margin = new Padding(3, 14, 3, 3) };
            _btnCompare.Click += async (s, e) => await RunPackingAsync();
            opts.Controls.Add(_btnCompare);

            _btnSaveOverlay = new Button { Text = "Save overlay (.pdb)...", Width = 160, Enabled = false };
            _btnSaveOverlay.Click += (s, e) => SaveOverlay();
            opts.Controls.Add(_btnSaveOverlay);

            var btnCopy = new Button { Text = "Copy report", Width = 160 };
            btnCopy.Click += (s, e) => { if (_txtPack.TextLength > 0) Clipboard.SetText(_txtPack.Text); };
            opts.Controls.Add(btnCopy);

            _lblPackStatus = new Label { AutoSize = false, Width = 225, Height = 60, ForeColor = Color.DimGray, Margin = new Padding(3, 10, 3, 3) };
            opts.Controls.Add(_lblPackStatus);

            opts.Controls.Add(new Label
            {
                AutoSize = false, Width = 225, Height = 120, ForeColor = Color.DimGray,
                Text = "Blue: A, orange: B superposed on A. Strong colours: molecules in common, pale: not matched; " +
                       "thick: central molecules. Left drag rotates, right drag moves, wheel zooms. H atoms are ignored."
            });

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 58f));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 42f));
            _view = new PackingOverlayView { Dock = DockStyle.Fill };
            _txtPack = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = new Font("Consolas", 9F), BackColor = Color.White
            };
            right.Controls.Add(_view, 0, 0);
            right.Controls.Add(_txtPack, 0, 1);

            page.Controls.Add(right);
            page.Controls.Add(opts);
            return page;
        }

        private TabPage BuildFingerprintTab()
        {
            var page = new TabPage("Fingerprint difference");
            var opts = OptionsPanel();

            opts.Controls.Add(Caption("Molecule of A:"));
            _cmbTargetA = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 225 };
            opts.Controls.Add(_cmbTargetA);
            opts.Controls.Add(Caption("Molecule of B:"));
            _cmbTargetB = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 225 };
            opts.Controls.Add(_cmbTargetB);
            _cmbTargetA.SelectedIndexChanged += (s, e) => _rawA = null;
            _cmbTargetB.SelectedIndexChanged += (s, e) => _rawB = null;

            opts.Controls.Add(Caption("Plot range:"));
            _cmbRange = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 225 };
            _cmbRange.Items.AddRange(new object[] { "0.4–2.6 Å (standard)", "0.4–3.0 Å (extended)" });
            _cmbRange.SelectedIndex = 0;
            opts.Controls.Add(_cmbRange);

            opts.Controls.Add(Caption("Smoothing:"));
            _cmbSmooth = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 225 };
            _cmbSmooth.Items.AddRange(new object[] { "None", "Gaussian σ = 1 bin (0.01 Å)", "Gaussian σ = 2 bins (0.02 Å)" });
            _cmbSmooth.SelectedIndex = 1;
            opts.Controls.Add(_cmbSmooth);
            _cmbRange.SelectedIndexChanged += (s, e) => UpdateFingerprintDisplay();
            _cmbSmooth.SelectedIndexChanged += (s, e) => UpdateFingerprintDisplay();

            _btnFingerprint = new Button { Text = "Compute fingerprints", Width = 160, Height = 30, Margin = new Padding(3, 14, 3, 3) };
            _btnFingerprint.Click += async (s, e) => await RunFingerprintsAsync();
            opts.Controls.Add(_btnFingerprint);

            _btnSaveMaps = new Button { Text = "Save plots (.png)...", Width = 160, Enabled = false };
            _btnSaveMaps.Click += (s, e) => SaveMaps();
            opts.Controls.Add(_btnSaveMaps);

            var btnCopy = new Button { Text = "Copy table", Width = 160 };
            btnCopy.Click += (s, e) => { if (_txtFp.TextLength > 0) Clipboard.SetText(_txtFp.Text); };
            opts.Controls.Add(btnCopy);

            _fpProgress = new ProgressBar { Width = 225, Height = 14, Margin = new Padding(3, 10, 3, 2) };
            opts.Controls.Add(_fpProgress);
            _lblFpStatus = new Label { AutoSize = false, Width = 225, Height = 48, ForeColor = Color.DimGray };
            opts.Controls.Add(_lblFpStatus);

            opts.Controls.Add(new Label
            {
                AutoSize = false, Width = 225, Height = 130, ForeColor = Color.DimGray,
                Text = "Each surface is generated as in the Hirshfeld window (STO density, voxel 0.10 Å, iso 0.5; " +
                       "X–H distances are normalised first). Plots: x = d_i, y = d_e, % of the surface area per " +
                       "0.01 Å bin. Difference A − B: red = more in A, blue = more in B."
            });

            var right = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 2 };
            for (int i = 0; i < 3; i++) right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 33.33f));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 62f));
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 38f));
            _picA = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            _picB = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            _picD = new PictureBox { Dock = DockStyle.Fill, SizeMode = PictureBoxSizeMode.Zoom, BackColor = Color.White };
            right.Controls.Add(_picA, 0, 0);
            right.Controls.Add(_picB, 1, 0);
            right.Controls.Add(_picD, 2, 0);
            _txtFp = new TextBox
            {
                Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
                Font = new Font("Consolas", 9F), BackColor = Color.White
            };
            right.Controls.Add(_txtFp, 0, 1);
            right.SetColumnSpan(_txtFp, 3);

            page.Controls.Add(right);
            page.Controls.Add(opts);
            return page;
        }

        #endregion

        #region Packing similarity

        private async Task RunPackingAsync()
        {
            var (molA, nameA) = Selected(_cmbA);
            var (molB, nameB) = Selected(_cmbB);
            if (molA == null || molB == null)
            {
                MessageBox.Show(this, "Open two structures and choose them as A and B.", "Compare Structures",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            PackingCrystal a, b;
            try
            {
                a = PackingCrystal.FromMolecule(molA, nameA);
                b = PackingCrystal.FromMolecule(molB, nameB);
            }
            catch (Exception ex)
            {
                _lblPackStatus.Text = ex.Message;
                return;
            }

            var opt = new PackingSimilarityOptions
            {
                ClusterSize = (int)_numCluster.Value,
                DistanceTolerance = (double)_numDistTol.Value / 100.0,
                AngleTolerance = (double)_numAngleTol.Value,
                AllowInversion = _chkInversion.Checked,
                OnlyCentralCompound = _chkOnlyCentral.Checked,
                CentralTypeA = (_cmbCentral.SelectedItem as TypeItem)?.Index ?? -1
            };

            _packCts?.Cancel();
            _packCts = new CancellationTokenSource();
            var token = _packCts.Token;
            _btnCompare.Enabled = false;
            _lblPackStatus.Text = "Comparing...";
            var sw = System.Diagnostics.Stopwatch.StartNew();
            using var status = StatusProgress.Begin("Packing similarity");   // status bar (since 3.7.8)

            try
            {
                var res = await Task.Run(() =>
                {
                    status.Report(0.02f, "unit cell of " + nameA);
                    a.Build(token);
                    status.Report(0.10f, "unit cell of " + nameB);
                    b.Build(token);
                    return PackingSimilarity.Compare(a, b, opt, token, status.Range(0.2f, 1f, "matching the clusters"));
                }, token);

                _packResult = res;
                _txtPack.Text = PackingSimilarity.FormatReport(res);
                _view.SetResult(res);
                _btnSaveOverlay.Enabled = res.Error == null;
                _lblPackStatus.Text = res.Error != null
                    ? "No comparison possible (see the report)."
                    : string.Format(CultureInfo.InvariantCulture, "{0} of {1} molecules in common, RMSD = {2:0.000} Å ({3:0.0} s)",
                        res.Matched, res.ClusterSize, res.Rmsd, sw.Elapsed.TotalSeconds);
                ProgressReporter.Log("[Compare] " + nameA + " vs " + nameB + ": " + _lblPackStatus.Text, Color.Teal);
            }
            catch (OperationCanceledException)
            {
                _lblPackStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _lblPackStatus.Text = ex.Message;
                _txtPack.Text = ex.Message;
            }
            finally
            {
                if (!IsDisposed) _btnCompare.Enabled = true;
            }
        }

        /// <summary>
        /// PDB file with both clusters: chain A = structure A, chain B = structure B superposed on A;
        /// B-factor 1 = molecule in common, 0 = not matched; CONECT records for the bonds.
        /// </summary>
        private void SaveOverlay()
        {
            var r = _packResult;
            if (r == null || r.Error != null || r.A == null || r.B == null) return;

            using var dlg = new SaveFileDialog
            {
                Title = "Save packing overlay",
                Filter = "PDB file (*.pdb)|*.pdb",
                FileName = "packing_overlay.pdb"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("REMARK   1 TAL packing similarity overlay");
            sb.AppendLine("REMARK   1 CHAIN A: " + r.A.Name);
            sb.AppendLine("REMARK   1 CHAIN B: " + r.B.Name + " (superposed on A)");
            sb.AppendLine(string.Format(inv, "REMARK   1 {0} OF {1} MOLECULES IN COMMON, RMSD {2:0.000} A", r.Matched, r.ClusterSize, r.Rmsd));
            sb.AppendLine("REMARK   1 B-FACTOR 1.00 = MOLECULE IN COMMON, 0.00 = NOT MATCHED");

            var matchedA = new HashSet<PackingMolecule>(r.Rows.Where(x => x.Matched).Select(x => x.MoleculeA));
            var conect = new List<string>();
            int serial = 1;

            void WriteCluster(char chain, PackingCrystal crystal, IEnumerable<PackingMolecule> mols, Func<PackingMolecule, bool> matched)
            {
                int res = 1;
                foreach (var m in mols)
                {
                    var type = crystal.Types[m.Type];
                    int first = serial;
                    for (int i = 0; i < m.X.Length; i++)
                    {
                        string sym = ElementTable.GetSymbol(type.Z[i], "X");
                        string name = type.Names[i].Length > 4 ? type.Names[i].Substring(0, 4) : type.Names[i];
                        sb.AppendLine(string.Format(inv, "HETATM{0,5} {1,-4} {2,3} {3}{4,4}    {5,8:0.000}{6,8:0.000}{7,8:0.000}{8,6:0.00}{9,6:0.00}          {10,2}",
                            serial % 100000, name, "M" + (m.Type + 1).ToString("00", inv), chain, res % 10000,
                            m.X[i][0], m.X[i][1], m.X[i][2], 1.0, matched(m) ? 1.0 : 0.0, sym));
                        serial++;
                    }
                    for (int i = 0; i < type.Adjacency.Length; i++)
                    {
                        var bonded = type.Adjacency[i].Select(j => first + j).ToList();
                        for (int k = 0; k < bonded.Count; k += 4)
                            conect.Add(string.Format(inv, "CONECT{0,5}", first + i) +
                                       string.Concat(bonded.Skip(k).Take(4).Select(x => string.Format(inv, "{0,5}", x))));
                    }
                    res++;
                }
                sb.AppendLine("TER");
            }

            WriteCluster('A', r.A, r.ClusterA, m => matchedA.Contains(m));
            WriteCluster('B', r.B, r.ClusterB, m => r.MatchedB.Contains(m));
            foreach (string c in conect) sb.AppendLine(c);
            sb.AppendLine("END");

            try
            {
                File.WriteAllText(dlg.FileName, sb.ToString());
                ProgressReporter.Log("[Compare] overlay saved: " + dlg.FileName, Color.Teal);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save the file: " + ex.Message, "Compare Structures",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion

        #region Fingerprints

        private async Task RunFingerprintsAsync()
        {
            var (molA, nameA) = Selected(_cmbA);
            var (molB, nameB) = Selected(_cmbB);
            if (molA == null || molB == null)
            {
                MessageBox.Show(this, "Open two structures and choose them as A and B.", "Compare Structures",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            _fpCts?.Cancel();
            _fpCts = new CancellationTokenSource();
            var token = _fpCts.Token;
            _btnFingerprint.Enabled = false;
            int indexA = Math.Max(0, _cmbTargetA.SelectedIndex);
            int indexB = Math.Max(0, _cmbTargetB.SelectedIndex);

            using var status = StatusProgress.Begin("Fingerprints");   // status bar (since 3.7.8)
            _fpStatus = status;
            try
            {
                _rawA = await ComputeSurfaceAsync(molA, nameA, indexA, 0, token);
                _rawB = await ComputeSurfaceAsync(molB, nameB, indexB, 1, token);
                _fpProgress.Value = 100;
                _lblFpStatus.Text = "Done.";
                UpdateFingerprintDisplay();
            }
            catch (OperationCanceledException)
            {
                _lblFpStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _lblFpStatus.Text = ex.Message;
                ProgressReporter.Log("[Compare] fingerprints: " + ex.Message, Color.Red);
            }
            finally
            {
                _fpStatus = null;
                if (!IsDisposed) _btnFingerprint.Enabled = true;
            }
        }

        /// <summary>One Hirshfeld surface with the defaults of the Hirshfeld window; which = 0 (A) or 1 (B).</summary>
        private async Task<FingerprintRaw> ComputeSurfaceAsync(Molecule mol, string name, int targetIndex, int which,
                                                               CancellationToken token)
        {
            string side = which == 0 ? "A" : "B";
            FingerprintComparison.NormalizeHydrogens(mol);   // as the Hirshfeld window, before the target list
            MainForm.EnsureStoDatabaseLoaded();

            var targets = HirshfeldTargetSelector.EnumerateMolecules(mol);
            if (targets.Count == 0) throw new InvalidOperationException($"No molecule found in {name}.");
            var target = targets[Math.Min(targetIndex, targets.Count - 1)];

            var detector = new HirshfeldDetector(mol);
            var progress = new Action<string, float>((msg, p) =>
            {
                _fpStatus?.Report(0.5f * (which + Math.Clamp(p, 0f, 1f)), side + ": " + msg);
                if (IsDisposed) return;
                try
                {
                    BeginInvoke((Action)(() =>
                    {
                        _lblFpStatus.Text = side + ": " + msg;
                        _fpProgress.Value = Math.Clamp((int)((which + Math.Clamp(p, 0f, 1f)) * 50f), 0, 100);
                    }));
                }
                catch (InvalidOperationException) { }
            });

            bool ok = await Task.Run(() => detector.GenerateAsync(
                targetMolId: target.MoleculeId,
                voxelSize: 0.10f,
                sigmaMultiplier: 1.0f,
                useAnisotropic: false,
                isoLevel: 0.5f,
                margin: 3.0f,
                neighborCutoff: HirshfeldParameters.CUT_OFF,
                useSto: true,
                progress: progress,
                ct: token), token);

            var surface = detector.Surface;
            if (!ok || surface == null || !surface.IsValid)
                throw new InvalidOperationException($"The Hirshfeld surface of {name} could not be generated.");

            string label = $"{side}: {name} / {target.Label}";
            return await Task.Run(() => FingerprintRaw.FromSurface(surface, label), token);
        }

        private void UpdateFingerprintDisplay()
        {
            if (_rawA == null || _rawB == null) return;

            float max = _cmbRange.SelectedIndex == 1 ? 3.0f : 2.6f;
            double sigma = _cmbSmooth.SelectedIndex;   // 0, 1, 2 bins
            var ma = FingerprintMap.Build(_rawA, 0.4f, max, 0.01f, sigma);
            var mb = FingerprintMap.Build(_rawB, 0.4f, max, 0.01f, sigma);
            double scale = FingerprintComparison.DensityScale(ma, mb);
            double dscale = FingerprintComparison.DifferenceScale(ma, mb);

            DisposeImages();
            _picA.Image = FingerprintComparison.Render(ma, null, scale, "A: " + ShortName(_cmbA));
            _picB.Image = FingerprintComparison.Render(mb, null, scale, "B: " + ShortName(_cmbB));
            _picD.Image = FingerprintComparison.Render(ma, mb, dscale,
                string.Format(CultureInfo.InvariantCulture, "A − B (±{0:0.###} %/bin)", dscale));
            _txtFp.Text = FingerprintComparison.FormatReport(_rawA, _rawB, ma, mb, _cmbSmooth.Text);
            _btnSaveMaps.Enabled = true;
        }

        private static string ShortName(ComboBox cmb)
        {
            string s = cmb.SelectedItem?.ToString() ?? "";
            return s.Length > 40 ? s.Substring(0, 37) + "..." : s;
        }

        private void SaveMaps()
        {
            var imgs = new[] { _picA.Image, _picB.Image, _picD.Image };
            if (imgs.Any(i => i == null)) return;

            using var dlg = new SaveFileDialog
            {
                Title = "Save fingerprint plots",
                Filter = "PNG image (*.png)|*.png",
                FileName = "fingerprint_comparison.png"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            int w = imgs.Sum(i => i!.Width), h = imgs.Max(i => i!.Height);
            using var bmp = new Bitmap(w, h);
            using (var g = System.Drawing.Graphics.FromImage(bmp))   // Tal.Graphics (namespace) hides the bare name
            {
                g.Clear(Color.White);
                int x = 0;
                foreach (var i in imgs)
                {
                    g.DrawImage(i!, new Rectangle(x, 0, i!.Width, i.Height));
                    x += i.Width;
                }
            }
            try
            {
                bmp.Save(dlg.FileName, System.Drawing.Imaging.ImageFormat.Png);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not save the image: " + ex.Message, "Compare Structures",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void DisposeImages()
        {
            foreach (var p in new[] { _picA, _picB, _picD })
            {
                if (p == null) continue;
                var old = p.Image;
                p.Image = null;
                old?.Dispose();
            }
        }

        #endregion
    }

    /// <summary>Wire-frame view of the superposed clusters (GDI+, rotation with the mouse).</summary>
    internal sealed class PackingOverlayView : Control
    {
        private readonly List<(double[] P, double[] Q, Color C, float W)> _segments = new();
        private double[] _center = new double[3];
        private double _radius = 10;
        private double[,] _rot = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        private float _zoom = 1f;
        private PointF _pan;
        private Point _last;
        private MouseButtons _drag;
        private string _legend = "";

        public PackingOverlayView()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.White;
        }

        public void SetResult(PackingSimilarityResult r)
        {
            _segments.Clear();
            _legend = "";
            if (r.Error != null || r.A == null || r.B == null || r.ClusterA.Count == 0) { Invalidate(); return; }

            var matchedA = new HashSet<PackingMolecule>(r.Rows.Where(x => x.Matched).Select(x => x.MoleculeA));
            Color aStrong = Color.FromArgb(30, 90, 200), aPale = Color.FromArgb(150, 175, 215);
            Color bStrong = Color.FromArgb(235, 120, 20), bPale = Color.FromArgb(240, 195, 150);

            void Add(PackingCrystal crystal, PackingMolecule m, bool central, bool matched, Color strong, Color pale)
            {
                var adj = crystal.Types[m.Type].Adjacency;
                float w = central ? 3f : matched ? 1.8f : 1f;
                Color c = matched || central ? strong : pale;
                for (int i = 0; i < adj.Length; i++)
                    foreach (int j in adj[i])
                        if (j > i) _segments.Add((m.X[i], m.X[j], c, w));
                if (adj.Length == 1)   // single atom (ion, water O): short cross
                {
                    var p = m.X[0];
                    _segments.Add((new[] { p[0] - 0.3, p[1], p[2] }, new[] { p[0] + 0.3, p[1], p[2] }, c, w));
                    _segments.Add((new[] { p[0], p[1] - 0.3, p[2] }, new[] { p[0], p[1] + 0.3, p[2] }, c, w));
                }
            }

            // pale first, so that the matched molecules are drawn over them at equal depth
            for (int i = 0; i < r.ClusterB.Count; i++)
                Add(r.B, r.ClusterB[i], false, r.MatchedB.Contains(r.ClusterB[i]), bStrong, bPale);
            for (int i = 0; i < r.ClusterA.Count; i++)
                Add(r.A, r.ClusterA[i], i == 0, i == 0 || matchedA.Contains(r.ClusterA[i]), aStrong, aPale);
            // central B (superposed on the central A) drawn thick
            var centralB = r.Rows.Count > 0 ? r.Rows[0].MoleculeB : null;
            if (centralB != null) Add(r.B, centralB, true, true, bStrong, bPale);

            _center = (double[])r.ClusterA[0].Centroid.Clone();
            _radius = 4.0;
            foreach (var m in r.ClusterA)
                foreach (var x in m.X)
                    _radius = Math.Max(_radius, Geometry.Distance(x, _center));
            _zoom = 1f;
            _pan = PointF.Empty;
            _legend = string.Format(CultureInfo.InvariantCulture, "A (blue): {0}\nB (orange): {1}\n{2} of {3} molecules in common, RMSD {4:0.000} Å{5}",
                r.A.Name, r.B.Name, r.Matched, r.ClusterSize, r.Rmsd, r.Inverted ? " (B inverted)" : "");
            Invalidate();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            _drag = e.Button;
            _last = e.Location;
            Focus();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            _drag = MouseButtons.None;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            int dx = e.X - _last.X, dy = e.Y - _last.Y;
            _last = e.Location;
            if (_drag == MouseButtons.Left)
            {
                _rot = Mul(Rot(1, dx * 0.01), Mul(Rot(0, dy * 0.01), _rot));
                Invalidate();
            }
            else if (_drag == MouseButtons.Right || _drag == MouseButtons.Middle)
            {
                _pan = new PointF(_pan.X + dx, _pan.Y + dy);
                Invalidate();
            }
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.15f : 1f / 1.15f), 0.2f, 20f);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            if (_segments.Count == 0)
            {
                TextRenderer.DrawText(g, "Choose structures A and B and press \"Compare packing\".", Font,
                    new Point(10, 10), Color.Gray);
                return;
            }

            float scale = (float)(0.45 * Math.Min(Width, Height) / _radius) * _zoom;
            float cx = Width / 2f + _pan.X, cy = Height / 2f + _pan.Y;

            var items = new List<(PointF A, PointF B, double Z, Color C, float W)>(_segments.Count);
            double zmin = double.MaxValue, zmax = double.MinValue;
            foreach (var (p, q, c, w) in _segments)
            {
                var a = Project(p);
                var b = Project(q);
                double z = 0.5 * (a[2] + b[2]);
                zmin = Math.Min(zmin, z);
                zmax = Math.Max(zmax, z);
                items.Add((new PointF(cx + (float)a[0] * scale, cy - (float)a[1] * scale),
                           new PointF(cx + (float)b[0] * scale, cy - (float)b[1] * scale), z, c, w));
            }
            items.Sort((x, y) => x.Z.CompareTo(y.Z));   // far first (+z towards the viewer)

            double span = Math.Max(1e-6, zmax - zmin);
            foreach (var it in items)
            {
                double depth = (it.Z - zmin) / span;          // 0 far … 1 near
                double fade = 0.55 * (1 - depth);             // depth cue towards the background
                var col = Color.FromArgb(
                    (int)(it.C.R + (255 - it.C.R) * fade),
                    (int)(it.C.G + (255 - it.C.G) * fade),
                    (int)(it.C.B + (255 - it.C.B) * fade));
                using var pen = new Pen(col, it.W) { StartCap = LineCap.Round, EndCap = LineCap.Round };
                g.DrawLine(pen, it.A, it.B);
            }

            TextRenderer.DrawText(g, _legend, Font, new Point(8, 8), Color.FromArgb(60, 60, 60));
        }

        private double[] Project(double[] p)
        {
            double x = p[0] - _center[0], y = p[1] - _center[1], z = p[2] - _center[2];
            return new[]
            {
                _rot[0, 0] * x + _rot[0, 1] * y + _rot[0, 2] * z,
                _rot[1, 0] * x + _rot[1, 1] * y + _rot[1, 2] * z,
                _rot[2, 0] * x + _rot[2, 1] * y + _rot[2, 2] * z
            };
        }

        private static double[,] Rot(int axis, double angle)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return axis == 0
                ? new double[,] { { 1, 0, 0 }, { 0, c, -s }, { 0, s, c } }
                : new double[,] { { c, 0, s }, { 0, 1, 0 }, { -s, 0, c } };
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
            return r;
        }
    }
}
