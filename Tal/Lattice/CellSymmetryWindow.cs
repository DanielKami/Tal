// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Lattice module: window (Calculate → Cell and Symmetry Check...).

using System.Drawing;
using Tal.GUI;
using Tal.Utils;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Lattice
{
    /// <summary>
    /// Niggli-reduced cell and lattice symmetry, search for missed symmetry (ADDSYM-like) and comparison
    /// of the cell with another open structure.
    /// </summary>
    public class CellSymmetryWindow : DockContent
    {
        private sealed class DocItem
        {
            public MonoGameDocument Doc = null!;
            public override string ToString() => Doc.IsDisposed ? "(closed)" : Doc.Text;
        }

        private readonly MonoGameDocument? _initial;
        private ComboBox _cmbStructure = null!, _cmbOther = null!;
        private NumericUpDown _numMetricTol = null!, _numDistTol = null!, _numFraction = null!, _numSymMetric = null!;
        private NumericUpDown _numLenTol = null!, _numAngTol = null!;
        private CheckBox _chkHydrogens = null!;
        private TextBox _txtReduced = null!, _txtMissed = null!, _txtCompare = null!;
        private Button _btnMissed = null!;
        private CancellationTokenSource? _cts;

        public CellSymmetryWindow(MonoGameDocument? active)
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            _initial = active;
            Text = "Cell and Symmetry Check";
            DockAreas = DockAreas.Document | DockAreas.Float;
            Font = new Font("Segoe UI", 9F);
            BuildUi();
            FormClosing += (s, e) => _cts?.Cancel();

            ResumeLayout(true);
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            RefreshDocuments(_initial);
        }

        public void RefreshDocuments(MonoGameDocument? prefer)
        {
            var main = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            var docs = main?.GetOpenStructureDocuments() ?? new List<MonoGameDocument>();
            var old = (_cmbStructure.SelectedItem as DocItem)?.Doc;
            var oldOther = (_cmbOther.SelectedItem as DocItem)?.Doc;

            _cmbStructure.Items.Clear();
            _cmbOther.Items.Clear();
            foreach (var d in docs)
            {
                _cmbStructure.Items.Add(new DocItem { Doc = d });
                _cmbOther.Items.Add(new DocItem { Doc = d });
            }
            if (docs.Count == 0) return;
            var a = prefer != null && docs.Contains(prefer) ? prefer : old != null && docs.Contains(old) ? old : docs[0];
            var b = oldOther != null && docs.Contains(oldOther) && oldOther != a ? oldOther : docs.FirstOrDefault(d => d != a) ?? a;
            _cmbStructure.SelectedIndex = docs.IndexOf(a);
            _cmbOther.SelectedIndex = docs.IndexOf(b);
        }

        private (Molecule? Mol, string Name) Selected(ComboBox cmb)
        {
            var doc = (cmb.SelectedItem as DocItem)?.Doc;
            if (doc == null || doc.IsDisposed) return (null, "");
            return (doc.GetMolecule(), doc.Text);
        }

        #region UI

        private void BuildUi()
        {
            var top = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 38, Padding = new Padding(6, 6, 6, 0), WrapContents = false };
            _cmbStructure = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 300 };
            var btnRefresh = new Button { Text = "Refresh list", AutoSize = true };
            btnRefresh.Click += (s, e) => RefreshDocuments(null);
            top.Controls.Add(new Label { Text = "Structure:", AutoSize = true, Margin = new Padding(3, 6, 3, 0), Font = new Font("Segoe UI", 9F, FontStyle.Bold) });
            top.Controls.Add(_cmbStructure);
            top.Controls.Add(btnRefresh);
            _cmbStructure.SelectedIndexChanged += (s, e) => RunReduced();

            var tabs = new TabControl { Dock = DockStyle.Fill };
            tabs.TabPages.Add(BuildReducedTab());
            tabs.TabPages.Add(BuildMissedTab());
            tabs.TabPages.Add(BuildCompareTab());

            Controls.Add(tabs);
            Controls.Add(top);
        }

        private static FlowLayoutPanel OptionsPanel() => new FlowLayoutPanel
        {
            Dock = DockStyle.Left, Width = 240, FlowDirection = FlowDirection.TopDown, WrapContents = false,
            AutoScroll = true, Padding = new Padding(8), BackColor = Color.FromArgb(245, 245, 250)
        };

        private static Label Caption(string t) => new Label { Text = t, AutoSize = true, Margin = new Padding(3, 8, 3, 1) };

        private static TextBox Report() => new TextBox
        {
            Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Both, WordWrap = false,
            Font = new Font("Consolas", 9F), BackColor = Color.White
        };

        private static Button CopyButton(TextBox box)
        {
            var b = new Button { Text = "Copy report", Width = 150 };
            b.Click += (s, e) => { if (box.TextLength > 0) Clipboard.SetText(box.Text); };
            return b;
        }

        private TabPage BuildReducedTab()
        {
            var page = new TabPage("Reduced cell");
            var opts = OptionsPanel();
            opts.Controls.Add(Caption("Lattice symmetry tolerance (°):"));
            _numMetricTol = new NumericUpDown { Minimum = 0.01M, Maximum = 5M, DecimalPlaces = 2, Increment = 0.1M, Value = 1.0M, Width = 80 };
            _numMetricTol.ValueChanged += (s, e) => RunReduced();
            opts.Controls.Add(_numMetricTol);
            var btn = new Button { Text = "Recalculate", Width = 150, Margin = new Padding(3, 12, 3, 3) };
            btn.Click += (s, e) => RunReduced();
            opts.Controls.Add(btn);
            _txtReduced = Report();
            opts.Controls.Add(CopyButton(_txtReduced));
            opts.Controls.Add(new Label
            {
                AutoSize = false, Width = 215, Height = 150, ForeColor = Color.DimGray,
                Text = "Niggli cell: the unique reduced primitive cell of the lattice (Křivý–Gruber). Lattice symmetry: " +
                       "operations of the reduced cell that keep its metric within the tolerance (Le Page-like); " +
                       "the two-fold axes are listed with their deviation."
            });
            page.Controls.Add(_txtReduced);
            page.Controls.Add(opts);
            return page;
        }

        private TabPage BuildMissedTab()
        {
            var page = new TabPage("Missed symmetry");
            var opts = OptionsPanel();
            opts.Controls.Add(Caption("Distance tolerance (Å):"));
            _numDistTol = new NumericUpDown { Minimum = 0.05M, Maximum = 1.0M, DecimalPlaces = 2, Increment = 0.05M, Value = 0.30M, Width = 80 };
            opts.Controls.Add(_numDistTol);
            opts.Controls.Add(Caption("Atoms that must match (%):"));
            _numFraction = new NumericUpDown { Minimum = 50, Maximum = 100, Value = 90, Width = 80 };
            opts.Controls.Add(_numFraction);
            opts.Controls.Add(Caption("Lattice metric tolerance (°):"));
            _numSymMetric = new NumericUpDown { Minimum = 0.01M, Maximum = 5M, DecimalPlaces = 2, Increment = 0.1M, Value = 1.0M, Width = 80 };
            opts.Controls.Add(_numSymMetric);
            _chkHydrogens = new CheckBox { Text = "Include H atoms", AutoSize = true, Margin = new Padding(3, 8, 3, 0) };
            opts.Controls.Add(_chkHydrogens);
            _btnMissed = new Button { Text = "Search", Width = 150, Height = 30, Margin = new Padding(3, 12, 3, 3) };
            _btnMissed.Click += async (s, e) => await RunMissedAsync();
            opts.Controls.Add(_btnMissed);
            _txtMissed = Report();
            opts.Controls.Add(CopyButton(_txtMissed));
            opts.Controls.Add(new Label
            {
                AutoSize = false, Width = 215, Height = 170, ForeColor = Color.DimGray,
                Text = "Every operation of the lattice symmetry, with every translation that maps an atom of the rarest element " +
                       "onto another, is applied to all atoms of the cell; it counts when enough atoms find an atom of the same " +
                       "element within the tolerance. New operations are compared with TAL's space-group table (origin shifts on a 1/24 grid)."
            });
            page.Controls.Add(_txtMissed);
            page.Controls.Add(opts);
            return page;
        }

        private TabPage BuildCompareTab()
        {
            var page = new TabPage("Compare cells");
            var opts = OptionsPanel();
            opts.Controls.Add(Caption("Compare with:"));
            _cmbOther = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 215 };
            opts.Controls.Add(_cmbOther);
            opts.Controls.Add(Caption("Length tolerance (%):"));
            _numLenTol = new NumericUpDown { Minimum = 0.1M, Maximum = 10M, DecimalPlaces = 1, Increment = 0.5M, Value = 2.0M, Width = 80 };
            opts.Controls.Add(_numLenTol);
            opts.Controls.Add(Caption("Angle tolerance (°):"));
            _numAngTol = new NumericUpDown { Minimum = 0.1M, Maximum = 10M, DecimalPlaces = 1, Increment = 0.5M, Value = 2.0M, Width = 80 };
            opts.Controls.Add(_numAngTol);
            var btn = new Button { Text = "Compare", Width = 150, Height = 30, Margin = new Padding(3, 12, 3, 3) };
            btn.Click += (s, e) => RunCompare();
            opts.Controls.Add(btn);
            _txtCompare = Report();
            opts.Controls.Add(CopyButton(_txtCompare));
            opts.Controls.Add(new Label
            {
                AutoSize = false, Width = 215, Height = 140, ForeColor = Color.DimGray,
                Text = "Both lattices are reduced to Niggli cells; the basis of the larger one is sought among the lattice vectors " +
                       "of the smaller one (same lattice, or a superlattice with a volume ratio up to 8)."
            });
            page.Controls.Add(_txtCompare);
            page.Controls.Add(opts);
            return page;
        }

        #endregion

        #region Actions

        private void RunReduced()
        {
            var (mol, name) = Selected(_cmbStructure);
            if (mol == null) { _txtReduced.Text = ""; return; }
            try
            {
                var cell = CellInfo.FromMolecule(mol, name);
                double tol = (double)_numMetricTol.Value;
                var r = LatticeTools.Reduce(cell, tol);
                _txtReduced.Text = LatticeTools.FormatReport(cell, r, tol);
            }
            catch (Exception ex)
            {
                _txtReduced.Text = "Error: " + ex.Message;
            }
        }

        private async Task RunMissedAsync()
        {
            var (mol, name) = Selected(_cmbStructure);
            if (mol == null) return;

            var opt = new MissedSymmetryOptions
            {
                DistanceTolerance = (double)_numDistTol.Value,
                MinFraction = (double)_numFraction.Value / 100.0,
                MetricToleranceDeg = (double)_numSymMetric.Value,
                IncludeHydrogens = _chkHydrogens.Checked
            };

            (CellInfo Cell, List<(int Z, double[] F)> Atoms, int SkippedDisorder) snap;
            try
            {
                snap = MissedSymmetry.Snapshot(mol, name, opt.IncludeHydrogens);
            }
            catch (Exception ex)
            {
                _txtMissed.Text = "Error: " + ex.Message;
                return;
            }

            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _btnMissed.Enabled = false;
            _txtMissed.Text = "Searching...";
            using var status = StatusProgress.Begin("Missed symmetry");   // status bar (since 3.7.8)
            try
            {
                var res = await Task.Run(() => MissedSymmetry.Search(snap.Cell, snap.Atoms, opt, token,
                    status.Range(0f, 1f, "testing the lattice operations")), token);
                _txtMissed.Text = MissedSymmetry.FormatReport(res, opt, snap.SkippedDisorder);
                int extra = res.Found.Count(f => !f.InCurrentGroup);
                ProgressReporter.Log($"[Symmetry] {name}: {res.Found.Count} operations found, {extra} new" +
                                     (res.Identified != null ? $" ({res.Identified})" : ""), extra > 0 ? Color.Orange : Color.Teal);
            }
            catch (OperationCanceledException)
            {
                _txtMissed.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _txtMissed.Text = "Error: " + ex.Message;
            }
            finally
            {
                if (!IsDisposed) _btnMissed.Enabled = true;
            }
        }

        private void RunCompare()
        {
            var (a, nameA) = Selected(_cmbStructure);
            var (b, nameB) = Selected(_cmbOther);
            if (a == null || b == null) { _txtCompare.Text = "Choose two open structures."; return; }
            try
            {
                _txtCompare.Text = CellComparison.Compare(CellInfo.FromMolecule(a, nameA), CellInfo.FromMolecule(b, nameB),
                    (double)_numLenTol.Value, (double)_numAngTol.Value);
            }
            catch (Exception ex)
            {
                _txtCompare.Text = "Error: " + ex.Message;
            }
        }

        #endregion
    }
}
