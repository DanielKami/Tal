// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Window → Tests → Article tables: computes, for the structure of the active document, the tables of the
// article (static / isotropic / anisotropic models, grid resolution study, multi-scale descriptors).

using System.Globalization;
using WeifenLuo.WinFormsUI.Docking;

namespace Tal.Forms
{
    public class ArticleTablesWindow : DockContent
    {
        private readonly Label _lblStructure;
        private readonly TextBox _txtSteps;
        private readonly CheckBox _chkStatic, _chkIso, _chkAniso, _chkSweep, _chkDisorder;
        private readonly NumericUpDown _numRef, _numSweep;
        private readonly Button _btnRun, _btnCancel, _btnCopy, _btnSave;
        private readonly TextBox _out;
        private readonly Label _lblStatus;

        private CancellationTokenSource? _cts;
        private ArticleTablesResult? _last;
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public ArticleTablesWindow()
        {
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            DockWindowConfig.SetupWindow(this, "📑 Article Tables");
            AutoScroll = true;

            int y = 8;
            _lblStructure = new Label { Location = new System.Drawing.Point(10, y), Size = new System.Drawing.Size(560, 22), AutoEllipsis = true, ForeColor = System.Drawing.Color.DimGray };
            Controls.Add(_lblStructure);
            y += 28;

            Controls.Add(new Label { Text = "Grid steps h (Å)", Location = new System.Drawing.Point(10, y + 4), AutoSize = true });
            _txtSteps = new TextBox { Location = new System.Drawing.Point(150, y), Size = new System.Drawing.Size(200, 24), Text = "0.05, 0.10, 0.15, 0.20" };
            Controls.Add(_txtSteps);
            Controls.Add(new Label { Text = "Table A at h", Location = new System.Drawing.Point(370, y + 4), AutoSize = true });
            _numRef = new NumericUpDown { Location = new System.Drawing.Point(470, y), Size = new System.Drawing.Size(70, 24), DecimalPlaces = 2, Increment = 0.01m, Minimum = 0.03m, Maximum = 0.50m, Value = 0.10m };
            Controls.Add(_numRef);
            y += 32;

            Controls.Add(new Label { Text = "Models", Location = new System.Drawing.Point(10, y + 2), AutoSize = true });
            _chkStatic = new CheckBox { Text = "static", Location = new System.Drawing.Point(150, y), AutoSize = true, Checked = true };
            _chkIso = new CheckBox { Text = "isotropic (U_eq)", Location = new System.Drawing.Point(230, y), AutoSize = true, Checked = true };
            _chkAniso = new CheckBox { Text = "anisotropic (U_ij)", Location = new System.Drawing.Point(380, y), AutoSize = true, Checked = true };
            Controls.Add(_chkStatic); Controls.Add(_chkIso); Controls.Add(_chkAniso);
            y += 30;

            _chkSweep = new CheckBox { Text = "Descriptors: scale sweep f = 1.00–2.00 at h =", Location = new System.Drawing.Point(10, y), AutoSize = true, Checked = true };
            Controls.Add(_chkSweep);
            _numSweep = new NumericUpDown { Location = new System.Drawing.Point(370, y - 2), Size = new System.Drawing.Size(70, 24), DecimalPlaces = 2, Increment = 0.01m, Minimum = 0.03m, Maximum = 0.50m, Value = 0.10m };
            Controls.Add(_numSweep);
            y += 32;

            _chkDisorder = new CheckBox { Text = "Disorder: also every ordered configuration, combined by occupancy (Table D)", Location = new System.Drawing.Point(10, y), AutoSize = true, Checked = true };
            Controls.Add(_chkDisorder);
            y += 30;

            _btnRun = new Button { Text = "Compute tables", Location = new System.Drawing.Point(8, y), Size = new System.Drawing.Size(130, 30) };
            _btnRun.Click += async (s, e) => await RunAsync();
            _btnCancel = new Button { Text = "Cancel", Location = new System.Drawing.Point(146, y), Size = new System.Drawing.Size(80, 30), Enabled = false };
            _btnCancel.Click += (s, e) => _cts?.Cancel();
            _btnCopy = new Button { Text = "Copy tables", Location = new System.Drawing.Point(234, y), Size = new System.Drawing.Size(100, 30), Enabled = false };
            _btnCopy.Click += (s, e) => Copy();
            _btnSave = new Button { Text = "Save TXT + CSV…", Location = new System.Drawing.Point(342, y), Size = new System.Drawing.Size(130, 30), Enabled = false };
            _btnSave.Click += (s, e) => Save();
            Controls.Add(_btnRun); Controls.Add(_btnCancel); Controls.Add(_btnCopy); Controls.Add(_btnSave);
            y += 38;

            Controls.Add(new Label
            {
                Text = "Each model × grid step is a full cavity run; h = 0.05 Å needs ~8× the memory and time of 0.10 Å.",
                Location = new System.Drawing.Point(10, y), Size = new System.Drawing.Size(560, 20), ForeColor = System.Drawing.Color.DimGray
            });
            y += 24;

            _out = new TextBox
            {
                Location = new System.Drawing.Point(8, y),
                Size = new System.Drawing.Size(760, 420),
                Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left | AnchorStyles.Right,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new System.Drawing.Font("Consolas", 9f)
            };
            Controls.Add(_out);

            _lblStatus = new Label { Dock = DockStyle.Bottom, Height = 22, Text = "Ready." };
            Controls.Add(_lblStatus);

            RefreshSource();
            ResumeLayout(true);
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            if (_cts == null) RefreshSource();
        }

        private void RefreshSource()
        {
            var main = MainForm.Instance ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            var s = main?.GetActiveStructureData();
            _lblStructure.Text = s == null
                ? "No structure in the active document."
                : $"{s.Name} — {s.SpaceGroupName}, {s.Atoms.Count} atoms" + (s.Temperature > 0 ? $", T = {s.Temperature:F0} K" : ", T not given");
        }

        private async Task RunAsync()
        {
            var main = MainForm.Instance ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (main == null) return;

            float[] steps;
            try
            {
                steps = _txtSteps.Text.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(x => float.Parse(x, Inv)).Where(x => x >= 0.03f && x <= 0.5f).Distinct().OrderBy(x => x).ToArray();
                if (steps.Length == 0) throw new FormatException();
            }
            catch
            {
                _lblStatus.Text = "Grid steps: numbers between 0.03 and 0.5 separated by ', ' (e.g. 0.05, 0.10, 0.15, 0.20).";
                return;
            }
            var models = new List<ArticleModel>();
            if (_chkStatic.Checked) models.Add(ArticleModel.Static);
            if (_chkIso.Checked) models.Add(ArticleModel.Isotropic);
            if (_chkAniso.Checked) models.Add(ArticleModel.Anisotropic);
            if (models.Count == 0) { _lblStatus.Text = "Choose at least one model."; return; }

            var opt = new ArticleTablesOptions
            {
                GridSteps = steps,
                Models = models.ToArray(),
                ReferenceStep = (float)_numRef.Value,
                Sweep = _chkSweep.Checked,
                Disorder = _chkDisorder.Checked,
                SweepStep = (float)_numSweep.Value
            };

            _cts = new CancellationTokenSource();
            _btnRun.Enabled = false; _btnCancel.Enabled = true; _btnCopy.Enabled = false; _btnSave.Enabled = false;
            _out.Text = "";
            var progress = new Progress<string>(m => _lblStatus.Text = m);
            try
            {
                _last = await main.RunArticleTablesAsync(opt, progress, _cts.Token);
                if (_last != null)
                {
                    _out.Text = _last.Text.Replace("\n", "\r\n").Replace("\r\r\n", "\r\n");
                    _btnCopy.Enabled = _btnSave.Enabled = true;
                }
            }
            catch (OperationCanceledException) { _lblStatus.Text = "Cancelled."; }
            catch (Exception ex) { _lblStatus.Text = "Error: " + ex.Message; }
            finally
            {
                _cts.Dispose(); _cts = null;
                _btnRun.Enabled = true; _btnCancel.Enabled = false;
            }
        }

        private void Copy()
        {
            if (_last == null) return;
            try { Clipboard.SetText(_last.Text); _lblStatus.Text = "Tables copied."; }
            catch (Exception ex) { _lblStatus.Text = "Copy failed: " + ex.Message; }
        }

        private void Save()
        {
            if (_last == null) return;
            var main = MainForm.Instance ?? Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            string name = main?.GetActiveStructureData()?.Name ?? "structure";
            foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            using var dlg = new SaveFileDialog
            {
                Title = "Save article tables (TXT; a CSV with the same name is written next to it)",
                FileName = $"{name}_article_tables_{DateTime.Now:yyyy-MM-dd_HH-mm}",
                Filter = "Text (*.txt)|*.txt",
                DefaultExt = "txt",
                AddExtension = true
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            try
            {
                File.WriteAllText(dlg.FileName, _last.Text, System.Text.Encoding.UTF8);
                File.WriteAllText(Path.ChangeExtension(dlg.FileName, ".csv"), _last.Csv, System.Text.Encoding.UTF8);
                _lblStatus.Text = "Saved: " + Path.GetFileName(dlg.FileName) + " + .csv";
            }
            catch (Exception ex) { _lblStatus.Text = "Save failed: " + ex.Message; }
        }
    }
}
