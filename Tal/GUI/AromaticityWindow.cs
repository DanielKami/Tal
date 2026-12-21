// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Advanced → Aromaticity (HOMA): geometric aromaticity of every
// symmetry-independent ring, optional TLS libration correction,
// perimeter / whole-system HOMA of fused ring systems.

using System.Globalization;
using System.Text;
using Tal.Calculate;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Forms
{
    public class AromaticityWindow : DockContent
    {
        private readonly NumericUpDown _numMaxRing;
        private readonly CheckBox _chkSkipSp3;
        private readonly CheckBox _chkLibration;
        private readonly CheckBox _chkFused;
        private readonly Button _btnCalc;
        private readonly Button _btnCopy;
        private readonly Button _btnSave;
        private readonly Label _lblSummary;
        private readonly DataGridView _grid;
        private readonly TextBox _txtDetails;
        private readonly Label _lblStatus;

        private Molecule? _molecule;
        private List<AromaticRingResult> _results = new List<AromaticRingResult>();

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public AromaticityWindow()
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            DockWindowConfig.SetupWindow(this, "⬡ Aromaticity (HOMA)");
            AutoScroll = true;

            int y = 8;

            var gbOpt = new GroupBox
            {
                Text = "Options",
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(352, 124),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            var lblMax = new Label { Text = "Max ring size", Location = new System.Drawing.Point(12, 25), AutoSize = true };
            _numMaxRing = new NumericUpDown
            {
                Location = new System.Drawing.Point(120, 22),
                Size = new System.Drawing.Size(60, 24),
                Minimum = 3,
                Maximum = 24,
                Value = 8
            };
            _chkSkipSp3 = new CheckBox
            {
                Text = "Skip rings with sp³ C/N (4 neighbours)",
                Location = new System.Drawing.Point(12, 50),
                AutoSize = true,
                Checked = true
            };
            _chkLibration = new CheckBox
            {
                Text = "Libration correction (TLS fit per ring system)",
                Location = new System.Drawing.Point(12, 72),
                AutoSize = true,
                Checked = true
            };
            _chkFused = new CheckBox
            {
                Text = "Fused systems: perimeter and whole-system HOMA",
                Location = new System.Drawing.Point(12, 94),
                AutoSize = true,
                Checked = true
            };
            gbOpt.Controls.Add(lblMax);
            gbOpt.Controls.Add(_numMaxRing);
            gbOpt.Controls.Add(_chkSkipSp3);
            gbOpt.Controls.Add(_chkLibration);
            gbOpt.Controls.Add(_chkFused);
            Controls.Add(gbOpt);
            y += 132;

            _btnCalc = new Button { Text = "Calculate", Location = new System.Drawing.Point(8, y), Size = new System.Drawing.Size(100, 30) };
            _btnCalc.Click += (s, e) => Calculate();
            _btnCopy = new Button { Text = "Copy table", Location = new System.Drawing.Point(116, y), Size = new System.Drawing.Size(100, 30), Enabled = false };
            _btnCopy.Click += (s, e) => CopyTable();
            _btnSave = new Button { Text = "Save CSV…", Location = new System.Drawing.Point(224, y), Size = new System.Drawing.Size(100, 30), Enabled = false };
            _btnSave.Click += (s, e) => SaveCsv();
            Controls.Add(_btnCalc);
            Controls.Add(_btnCopy);
            Controls.Add(_btnSave);
            y += 38;

            _lblSummary = new Label
            {
                AutoSize = false,
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(352, 34),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Text = "Press Calculate. Rings are found on the displayed (symmetry-expanded) structure."
            };
            Controls.Add(_lblSummary);
            y += 38;

            _grid = new DataGridView
            {
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(352, 250),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                MultiSelect = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells
            };
            _grid.Columns.Add("Sys", "Sys");
            _grid.Columns.Add("Kind", "Kind");
            _grid.Columns.Add("N", "n");
            _grid.Columns.Add("HOMA", "HOMA");
            _grid.Columns.Add("Sigma", "σ");
            _grid.Columns.Add("EN", "EN");
            _grid.Columns.Add("GEO", "GEO");
            _grid.Columns.Add("HOMAlib", "HOMA(lib)");
            _grid.Columns.Add("Delta", "max|Δ| Å²");
            _grid.Columns.Add("Plane", "max dev Å");
            _grid.Columns.Add("Copies", "Copies");
            _grid.Columns.Add("Ring", "Atoms");
            _grid.SelectionChanged += (s, e) => OnRowSelected();
            Controls.Add(_grid);
            y += 258;

            _txtDetails = new TextBox
            {
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(352, 230),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new System.Drawing.Font("Consolas", 8.5f)
            };
            Controls.Add(_txtDetails);

            _lblStatus = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Bottom,
                Height = 22,
                Text = "Ready."
            };
            Controls.Add(_lblStatus);

            ResumeLayout(true);
        }

        #region Calculation

        private void Calculate()
        {
            var main = MainForm.Instance ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            _molecule = main?.GetActiveMolecule();
            if (_molecule == null || _molecule.NumberOfAtoms == 0)
            {
                _lblStatus.Text = "No structure loaded.";
                return;
            }

            var opt = new AromaticityOptions
            {
                MaxRingSize = (int)_numMaxRing.Value,
                SkipSp3Rings = _chkSkipSp3.Checked,
                LibrationCorrection = _chkLibration.Checked,
                FusedSystems = _chkFused.Checked
            };

            Cursor = Cursors.WaitCursor;
            try
            {
                _results = AromaticityAnalyzer.Analyze(_molecule, opt, out string summary);
                _lblSummary.Text = summary;
                FillGrid();
                _lblStatus.Text = $"{_molecule.Name}: {_results.Count} entr{(_results.Count == 1 ? "y" : "ies")}.";
            }
            catch (Exception ex)
            {
                _results = new List<AromaticRingResult>();
                FillGrid();
                _lblStatus.Text = "Aromaticity failed: " + ex.Message;
                System.Diagnostics.Debug.WriteLine("[Aromaticity] " + ex);
            }
            finally
            {
                Cursor = Cursors.Default;
            }

            _btnCopy.Enabled = _btnSave.Enabled = _results.Count > 0;
        }

        private void FillGrid()
        {
            _grid.Rows.Clear();
            foreach (var r in _results)
            {
                int row = _grid.Rows.Add(
                    r.SystemId.ToString(Inv),
                    KindText(r.Kind),
                    r.Raw.Valid ? r.Raw.N.ToString(Inv) : r.Bonds.Count.ToString(Inv),
                    F(r.Raw.Valid ? r.Raw.Homa : double.NaN, "F3"),
                    F(r.Raw.Sigma, "F3"),
                    F(r.Raw.EN, "F3"),
                    F(r.Raw.GEO, "F3"),
                    F(r.Corrected != null && r.Corrected.Valid ? r.Corrected.Homa : double.NaN, "F3"),
                    F(r.MaxRigidBondDelta, "F4"),
                    F(r.MaxPlaneDeviation, "F3"),
                    r.Copies.ToString(Inv),
                    r.Name);
                _grid.Rows[row].Tag = r;

                if (!string.IsNullOrEmpty(r.Note))
                    _grid.Rows[row].DefaultCellStyle.ForeColor = System.Drawing.Color.DarkOrange;
                if (r.Kind != AromaticEntryKind.Ring)
                    _grid.Rows[row].DefaultCellStyle.BackColor = System.Drawing.Color.FromArgb(240, 244, 250);
            }
            _txtDetails.Text = _results.Count == 0 ? "" : "Select a row to see bond lengths and the TLS fit.";
        }

        #endregion

        #region Selection / details

        private void OnRowSelected()
        {
            if (_grid.SelectedRows.Count == 0) return;
            if (_grid.SelectedRows[0].Tag is not AromaticRingResult r) return;

            _txtDetails.Text = Details(r);
            HighlightAtoms(r.Atoms);
        }

        private void HighlightAtoms(List<int> atoms)
        {
            var m = _molecule;
            if (m?.atom == null) return;
            // the structure may have changed since Calculate
            var main = MainForm.Instance ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (!ReferenceEquals(main?.GetActiveMolecule(), m)) return;

            for (int i = 0; i < m.NumberOfAtoms; i++)
            {
                m.atom[i].selected = false;
                m.atom[i].SelectionOrder = 0;
            }
            int order = 0;
            foreach (int i in atoms)
            {
                if (i < 0 || i >= m.NumberOfAtoms) continue;
                m.atom[i].selected = true;
                m.atom[i].SelectionOrder = ++order;
            }
            m.NumberSelected = order;
            main?.GetActiveDocument()?.RefreshView();
        }

        private static string Details(AromaticRingResult r)
        {
            var sb = new StringBuilder();
            sb.AppendLine($"{KindText(r.Kind)}  (system {r.SystemId}, molecule {r.MoleculeInCell}, copies {r.Copies})");
            sb.AppendLine(r.Name);
            sb.AppendLine();

            if (r.Raw.Valid)
            {
                sb.AppendLine($"HOMA      = {Esd(r.Raw.Homa, r.Raw.Sigma)}");
                sb.AppendLine($"  EN      = {F(r.Raw.EN, "F4")}   GEO = {F(r.Raw.GEO, "F4")}   (HOMA = 1 − EN − GEO)");
            }
            else
            {
                sb.AppendLine("HOMA      : " + r.Raw.Message);
            }
            if (r.Corrected != null && r.Corrected.Valid)
            {
                sb.AppendLine($"HOMA(lib) = {Esd(r.Corrected.Homa, r.Corrected.Sigma)}");
                sb.AppendLine($"  EN      = {F(r.Corrected.EN, "F4")}   GEO = {F(r.Corrected.GEO, "F4")}");
            }
            sb.AppendLine($"Max deviation from mean plane: {F(r.MaxPlaneDeviation, "F3")} Å");
            sb.AppendLine();

            sb.AppendLine("Bond            type     R (Å)    σ (Å)   R_lib (Å)   Δ (Å²)");
            foreach (var b in r.Bonds)
            {
                sb.AppendLine(string.Format(Inv, "{0,-15} {1,-6} {2,8:F4} {3,8:F4} {4,10} {5,9}",
                    Trim(b.Label, 15), b.Type, b.R, b.Sigma, F(b.RCorrected, "F4"), F(b.RigidBondDelta, "F4")));
            }

            if (r.Tls != null)
            {
                sb.AppendLine();
                if (r.Tls.Ok)
                {
                    var lib = r.Tls.LibrationRmsDeg();
                    sb.AppendLine($"TLS: {r.Tls.NAtoms} atoms (ring system + first-shell non-H substituents)");
                    sb.AppendLine($"  wR(U) = {F(r.Tls.RFactor, "F3")}   rms ΔU = {F(r.Tls.RmsDeltaU, "F5")} Å²");
                    sb.AppendLine($"  rms librations = {F(lib[0], "F2")}°, {F(lib[1], "F2")}°, {F(lib[2], "F2")}°");
                    sb.AppendLine($"  conditioning = {r.Tls.Conditioning.ToString("E2", Inv)}");
                }
                else
                {
                    sb.AppendLine("TLS: " + r.Tls.Message);
                }
            }

            if (!string.IsNullOrEmpty(r.Note))
            {
                sb.AppendLine();
                sb.AppendLine("Note: " + r.Note);
            }
            return sb.ToString();
        }

        #endregion

        #region Export

        private string BuildCsv(char sep)
        {
            var sb = new StringBuilder();
            string[] head =
            {
                "System", "Kind", "Atoms", "n", "HOMA", "sigma", "EN", "GEO",
                "HOMA_lib", "EN_lib", "GEO_lib", "max_rigid_bond_delta_A2", "max_plane_dev_A",
                "TLS_wR", "copies", "molecule", "note"
            };
            sb.AppendLine(string.Join(sep, head));
            foreach (var r in _results)
            {
                var c = r.Corrected;
                string[] row =
                {
                    r.SystemId.ToString(Inv),
                    KindText(r.Kind),
                    Quote(r.Name, sep),
                    r.Bonds.Count.ToString(Inv),
                    F(r.Raw.Valid ? r.Raw.Homa : double.NaN, "F4"),
                    F(r.Raw.Sigma, "F4"),
                    F(r.Raw.EN, "F4"),
                    F(r.Raw.GEO, "F4"),
                    F(c != null && c.Valid ? c.Homa : double.NaN, "F4"),
                    F(c != null && c.Valid ? c.EN : double.NaN, "F4"),
                    F(c != null && c.Valid ? c.GEO : double.NaN, "F4"),
                    F(r.MaxRigidBondDelta, "F5"),
                    F(r.MaxPlaneDeviation, "F4"),
                    F(r.Tls != null && r.Tls.Ok ? r.Tls.RFactor : double.NaN, "F4"),
                    r.Copies.ToString(Inv),
                    r.MoleculeInCell.ToString(Inv),
                    Quote(r.Note, sep)
                };
                sb.AppendLine(string.Join(sep, row));
            }
            return sb.ToString();
        }

        private void CopyTable()
        {
            if (_results.Count == 0) return;
            try
            {
                Clipboard.SetText(BuildCsv('\t'));
                _lblStatus.Text = "Table copied (tab-separated).";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Copy failed: " + ex.Message;
            }
        }

        private void SaveCsv()
        {
            if (_results.Count == 0) return;
            using var dlg = new SaveFileDialog
            {
                Filter = "CSV (*.csv)|*.csv|All files (*.*)|*.*",
                FileName = (_molecule?.Name ?? "structure") + "_homa.csv"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                File.WriteAllText(dlg.FileName, BuildCsv(','), Encoding.UTF8);
                _lblStatus.Text = "Saved " + Path.GetFileName(dlg.FileName);
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Save failed: " + ex.Message;
            }
        }

        #endregion

        #region Formatting

        private static string KindText(AromaticEntryKind k) => k switch
        {
            AromaticEntryKind.Ring => "ring",
            AromaticEntryKind.Perimeter => "perimeter",
            _ => "system"
        };

        private static string F(double v, string fmt)
            => double.IsNaN(v) || double.IsInfinity(v) ? "—" : v.ToString(fmt, Inv);

        /// <summary>Crystallographic value(esd), e.g. 0.987(4).</summary>
        private static string Esd(double v, double s)
        {
            if (double.IsNaN(v)) return "—";
            if (double.IsNaN(s) || s <= 0) return v.ToString("F3", Inv);
            int dec = Math.Clamp((int)Math.Ceiling(-Math.Log10(s)) + (s * Math.Pow(10, Math.Ceiling(-Math.Log10(s))) < 2 ? 1 : 0), 1, 6);
            long digits = (long)Math.Round(s * Math.Pow(10, dec));
            return v.ToString("F" + dec, Inv) + "(" + digits.ToString(Inv) + ")";
        }

        private static string Trim(string s, int max)
            => s.Length <= max ? s : s.Substring(0, max - 1) + "…";

        private static string Quote(string s, char sep)
        {
            s ??= "";
            if (s.IndexOf(sep) >= 0 || s.Contains('"'))
                return "\"" + s.Replace("\"", "\"\"") + "\"";
            return s;
        }

        #endregion
    }
}
