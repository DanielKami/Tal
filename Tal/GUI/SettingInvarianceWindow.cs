// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Window → Setting Invariance Test: transforms a structure (the synthetic P2₁/c test structure
// or the structure of the active document) to another setting of its space group and compares
// all setting-independent quantities (SettingInvarianceCheck).

using System.Globalization;
using Tal.Diagnostics;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Forms
{
    public class SettingInvarianceWindow : DockContent
    {
        private readonly RadioButton _rbSynthetic;
        private readonly RadioButton _rbActive;
        private readonly Label _lblStructure;
        private readonly ComboBox _cbTarget;
        private readonly TextBox _txtScales;
        private readonly NumericUpDown _numStep;
        private readonly NumericUpDown _numTol;
        private readonly Button _btnRun;
        private readonly Button _btnCancel;
        private readonly Button _btnCopy;
        private readonly Label _lblSummary;
        private readonly Label _lblStatus;
        private readonly DataGridView _grid;

        private CancellationTokenSource? _cts;
        private InvarianceReport? _last;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public SettingInvarianceWindow()
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            DockWindowConfig.SetupWindow(this, "🧪 Setting Invariance Test");
            AutoScroll = true;
            int y = 8;

            var gb = new GroupBox
            {
                Text = "Structure",
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(380, 96),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right
            };
            _rbSynthetic = new RadioButton { Text = "Synthetic P2₁/c test structure (6 atoms, ADPs)", Location = new System.Drawing.Point(12, 20), AutoSize = true, Checked = true };
            _rbActive = new RadioButton { Text = "Structure of the active document", Location = new System.Drawing.Point(12, 42), AutoSize = true };
            _lblStructure = new Label { Location = new System.Drawing.Point(30, 66), Size = new System.Drawing.Size(340, 22), AutoEllipsis = true, ForeColor = System.Drawing.Color.DimGray };
            _rbSynthetic.CheckedChanged += (s, e) => RefreshSource();
            _rbActive.CheckedChanged += (s, e) => RefreshSource();
            gb.Controls.Add(_rbSynthetic);
            gb.Controls.Add(_rbActive);
            gb.Controls.Add(_lblStructure);
            Controls.Add(gb);
            y += 104;

            Controls.Add(new Label { Text = "Target setting", Location = new System.Drawing.Point(10, y + 4), AutoSize = true });
            _cbTarget = new ComboBox { Location = new System.Drawing.Point(130, y), Size = new System.Drawing.Size(150, 24), DropDownStyle = ComboBoxStyle.DropDownList };
            Controls.Add(_cbTarget);
            y += 30;

            Controls.Add(new Label { Text = "Scales f", Location = new System.Drawing.Point(10, y + 4), AutoSize = true });
            _txtScales = new TextBox { Location = new System.Drawing.Point(130, y), Size = new System.Drawing.Size(150, 24), Text = "1.0, 1.3, 1.7" };
            Controls.Add(_txtScales);
            y += 30;

            Controls.Add(new Label { Text = "Grid step (Å)", Location = new System.Drawing.Point(10, y + 4), AutoSize = true });
            _numStep = new NumericUpDown { Location = new System.Drawing.Point(130, y), Size = new System.Drawing.Size(70, 24), DecimalPlaces = 3, Increment = 0.01m, Minimum = 0.05m, Maximum = 0.50m, Value = 0.12m };
            Controls.Add(_numStep);
            Controls.Add(new Label { Text = "Tolerance (%)", Location = new System.Drawing.Point(210, y + 4), AutoSize = true });
            _numTol = new NumericUpDown { Location = new System.Drawing.Point(300, y), Size = new System.Drawing.Size(60, 24), DecimalPlaces = 2, Increment = 0.1m, Minimum = 0.01m, Maximum = 10m, Value = 0.50m };
            Controls.Add(_numTol);
            y += 34;

            _btnRun = new Button { Text = "Run test", Location = new System.Drawing.Point(8, y), Size = new System.Drawing.Size(100, 30) };
            _btnRun.Click += async (s, e) => await RunAsync();
            _btnCancel = new Button { Text = "Cancel", Location = new System.Drawing.Point(116, y), Size = new System.Drawing.Size(80, 30), Enabled = false };
            _btnCancel.Click += (s, e) => _cts?.Cancel();
            _btnCopy = new Button { Text = "Copy report", Location = new System.Drawing.Point(204, y), Size = new System.Drawing.Size(100, 30), Enabled = false };
            _btnCopy.Click += (s, e) => CopyReport();
            Controls.Add(_btnRun);
            Controls.Add(_btnCancel);
            Controls.Add(_btnCopy);
            y += 38;

            _lblSummary = new Label
            {
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(380, 26),
                Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right,
                Font = new System.Drawing.Font(Font.FontFamily, 10f, System.Drawing.FontStyle.Bold),
                Text = ""
            };
            Controls.Add(_lblSummary);
            y += 30;

            _grid = new DataGridView
            {
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(380, 360),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                ReadOnly = true,
                AllowUserToAddRows = false,
                AllowUserToDeleteRows = false,
                RowHeadersVisible = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.DisplayedCells
            };
            _grid.Columns.Add("Q", "Quantity");
            _grid.Columns.Add("O", "Original");
            _grid.Columns.Add("T", "Transformed");
            _grid.Columns.Add("D", "Δ");
            _grid.Columns.Add("R", "Result");
            _grid.Columns.Add("N", "Note");
            Controls.Add(_grid);

            _lblStatus = new Label { Dock = DockStyle.Bottom, Height = 22, Text = "Ready." };
            Controls.Add(_lblStatus);

            RefreshSource();

            ResumeLayout(true);
        }

        private StructureData? Source()
        {
            if (_rbSynthetic.Checked) return SettingInvarianceCheck.SyntheticP21c();
            var main = MainForm.Instance ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            return main?.GetActiveStructureData();
        }

        private void RefreshSource()
        {
            var s = Source();
            _cbTarget.Items.Clear();
            if (s == null)
            {
                _lblStructure.Text = "No structure in the active document.";
                return;
            }
            _lblStructure.Text = $"{s.Name} — {s.SpaceGroupName} (No. {s.SpaceGroup}), {s.Atoms.Count} atoms";
            foreach (var n in SettingInvarianceCheck.OtherSettings(s))
                _cbTarget.Items.Add(n);
            if (_cbTarget.Items.Count > 0)
            {
                int iN = -1;
                for (int i = 0; i < _cbTarget.Items.Count; i++)
                    if (_cbTarget.Items[i]!.ToString()!.Replace(" ", "").Contains("21/n")) { iN = i; break; }
                _cbTarget.SelectedIndex = iN >= 0 ? iN : 0;
            }
            else
            {
                _lblStructure.Text += " — no other setting of this space group";
            }
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (_rbActive.Checked && _cts == null) RefreshSource();
        }

        private async Task RunAsync()
        {
            var s = Source();
            if (s == null) { _lblStatus.Text = "No structure."; return; }
            if (_cbTarget.SelectedItem == null) { _lblStatus.Text = "No target setting."; return; }

            double[] scales;
            try
            {
                scales = _txtScales.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => double.Parse(x, Inv)).ToArray();
                if (scales.Length == 0) throw new FormatException();
            }
            catch
            {
                _lblStatus.Text = "Scales: numbers separated by ', ' (e.g. 1.0, 1.3, 1.7).";
                return;
            }

            string target = _cbTarget.SelectedItem.ToString()!;
            double step = (double)_numStep.Value;
            double tol = (double)_numTol.Value / 100.0;

            _cts = new CancellationTokenSource();
            _btnRun.Enabled = false;
            _btnCancel.Enabled = true;
            _btnCopy.Enabled = false;
            _grid.Rows.Clear();
            _lblSummary.Text = "Running…";
            _lblSummary.ForeColor = System.Drawing.SystemColors.ControlText;
            // status bar (since 3.7.8): the check reports 1 + 2 per scale + 2 steps
            using var status = Tal.Utils.StatusProgress.Begin("Setting invariance");
            int steps = 0, totalSteps = 3 + 2 * scales.Length;
            var progress = new Progress<string>(m =>
            {
                _lblStatus.Text = m;
                status.Report((float)++steps / totalSteps, m);
            });
            var token = _cts.Token;

            try
            {
                _last = await Task.Run(() => SettingInvarianceCheck.Run(s, target, scales, step, tol, progress, token));
                ShowReport(_last);
            }
            catch (OperationCanceledException)
            {
                _lblSummary.Text = "Cancelled.";
                _lblStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                _lblSummary.Text = "Error";
                _lblSummary.ForeColor = System.Drawing.Color.Firebrick;
                _lblStatus.Text = ex.Message;
            }
            finally
            {
                _cts.Dispose();
                _cts = null;
                _btnRun.Enabled = true;
                _btnCancel.Enabled = false;
            }
        }

        private void ShowReport(InvarianceReport r)
        {
            _grid.Rows.Clear();
            foreach (var row in r.Rows)
            {
                string res = row.Pass.HasValue ? (row.Pass.Value ? "PASS" : "FAIL") : "info";
                int i = _grid.Rows.Add(row.Quantity, row.Original, row.Transformed, row.Deviation, res, row.Note);
                if (row.Pass == false)
                    _grid.Rows[i].DefaultCellStyle.BackColor = System.Drawing.Color.MistyRose;
                else if (row.Pass == true)
                    _grid.Rows[i].Cells[4].Style.ForeColor = System.Drawing.Color.DarkGreen;
                else
                    _grid.Rows[i].DefaultCellStyle.ForeColor = System.Drawing.Color.DimGray;
            }
            _lblSummary.Text = r.Success ? r.Message : "Not run: " + r.Message;
            _lblSummary.ForeColor = r.AllPass ? System.Drawing.Color.DarkGreen : System.Drawing.Color.Firebrick;
            _lblStatus.Text = string.Format(Inv, "{0} → {1}, transform {2}, h = {3:F3} Å, {4:F1} s", r.SourceSetting, r.TargetSetting, r.Transform, r.GridStep, r.Seconds);
            _btnCopy.Enabled = r.Success;
        }

        private void CopyReport()
        {
            if (_last == null) return;
            try
            {
                Clipboard.SetText(SettingInvarianceCheck.ToText(_last));
                _lblStatus.Text = "Report copied.";
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Copy failed: " + ex.Message;
            }
        }
    }
}
