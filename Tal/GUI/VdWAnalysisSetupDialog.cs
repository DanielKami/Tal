// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Set-up dialog of the multi-scale VdW analysis (Cavity Report): voxel size, the atom models to run
// (static VdW spheres, isotropic U_eq, anisotropic U_ij; one report each, run one after another)
// and the scale range f.

using System.Globalization;

namespace Tal.GUI
{
    /// <summary>Atom model of one run of the multi-scale analysis.</summary>
    public enum VdWRunModel { Static, Isotropic, Anisotropic }

    public sealed class VdWAnalysisSetup
    {
        public float VoxelSize { get; set; } = 0.10f;
        public bool RunStatic { get; set; } = true;
        public bool RunIsotropic { get; set; }
        public bool RunAnisotropic { get; set; }
        public float FMax { get; set; } = 2.00f;
        public float FMin { get; set; } = 1.00f;
        public float FStep { get; set; } = 0.05f;

        /// <summary>Folder where the reports of all selected models are saved automatically after the last run.</summary>
        public string SaveFolder { get; set; } = "";
        /// <summary>Report format: 0 = TXT + HTML, 1 = HTML, 2 = TXT.</summary>
        public int SaveFormat { get; set; }

        /// <summary>
        /// Scales from FMax down to FMin. f = 1.00 is always included: the analysis ends with the
        /// detection at f = 1.00 and the report refers to it (V at f = 1, channels, packing).
        /// </summary>
        public float[] BuildScales()
        {
            var list = new List<float>();
            int n = (int)Math.Floor((FMax - FMin) / FStep + 1e-4) + 1;
            for (int i = 0; i < n; i++)
                list.Add((float)Math.Round(FMax - i * FStep, 3));
            if (Math.Abs(list[^1] - FMin) > 1e-3)
                list.Add(FMin);
            if (!list.Any(f => Math.Abs(f - 1f) < 1e-3))
                list.Add(1f);
            return list.Distinct().OrderByDescending(f => f).ToArray();
        }

        /// <summary>Selected runs in the order static, isotropic, anisotropic.</summary>
        public VdWRunModel[] Runs
        {
            get
            {
                var l = new List<VdWRunModel>();
                if (RunStatic) l.Add(VdWRunModel.Static);
                if (RunIsotropic) l.Add(VdWRunModel.Isotropic);
                if (RunAnisotropic) l.Add(VdWRunModel.Anisotropic);
                return l.ToArray();
            }
        }

        /// <summary>Tag used in the report file name (as in earlier versions: VdW, ISO, ADP).</summary>
        public static string Tag(VdWRunModel m) => m switch
        {
            VdWRunModel.Static => "VdW",
            VdWRunModel.Isotropic => "ISO",
            _ => "ADP"
        };

        public static string Label(VdWRunModel m) => m switch
        {
            VdWRunModel.Static => "static (VdW spheres)",
            VdWRunModel.Isotropic => "isotropic (U_eq spheres)",
            _ => "anisotropic (U_ij ellipsoids)"
        };
    }

    public sealed class VdWAnalysisSetupDialog : Form
    {
        // Kept for the session: the next Cavity Report opens with the last choice.
        private static VdWAnalysisSetup _last;

        private readonly NumericUpDown _h, _fMax, _fMin, _fStep;
        private readonly CheckBox _cbStatic, _cbIso, _cbAniso;
        private readonly TextBox _folder;
        private readonly ComboBox _format;
        private readonly Button _ok;
        private readonly Label _info;
        private readonly long _currentVoxels;
        private readonly float _currentH;

        public VdWAnalysisSetup Setup { get; private set; }

        /// <param name="currentH">Voxel size of the current grid.</param>
        /// <param name="currentVoxels">Voxels of the current grid (0 = unknown).</param>
        /// <param name="hasAdp">The structure has anisotropic displacement parameters.</param>
        /// <param name="defaultFolder">Folder offered for the reports (folder of the structure file).</param>
        public VdWAnalysisSetupDialog(float currentH, long currentVoxels, bool hasAdp, bool thermalNow, string defaultFolder = "")
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            _currentH = currentH;
            _currentVoxels = currentVoxels;

            Text = "Cavity Report – VdW analysis settings";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            Padding = new Padding(10);
            Font = new Font("Segoe UI", 9f);

            var prev = _last ?? new VdWAnalysisSetup
            {
                VoxelSize = currentH > 0 ? currentH : 0.10f,
                RunStatic = !thermalNow,
                RunAnisotropic = thermalNow && hasAdp && !Flags.Instance.UseIsotropicAdp,
                RunIsotropic = thermalNow && (Flags.Instance.UseIsotropicAdp || !hasAdp)
            };

            var table = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, Dock = DockStyle.Fill };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            NumericUpDown Num(decimal min, decimal max, decimal inc, int dec, float value) => new NumericUpDown
            {
                Minimum = min, Maximum = max, Increment = inc, DecimalPlaces = dec, Width = 90,
                Value = Math.Clamp((decimal)Math.Round(value, dec), min, max)
            };
            void Row(string label, Control c)
            {
                table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 12, 3) });
                table.Controls.Add(c);
            }

            // ── Grid ──
            _h = Num(0.03m, 0.30m, 0.01m, 3, prev.VoxelSize);
            Row("Voxel size h (Å):", _h);

            // ── Atom model ──
            var gb = new GroupBox { Text = "Atom models (one report each, computed one after another)", AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8) };
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
            _cbStatic = new CheckBox { Text = "Static: VdW spheres (report tag VdW)", AutoSize = true, Checked = prev.RunStatic };
            _cbIso = new CheckBox { Text = "Isotropic: spheres r_vdW + √U_eq (report tag ISO)", AutoSize = true, Checked = prev.RunIsotropic };
            _cbAniso = new CheckBox { Text = "Anisotropic: ellipsoids from U_ij (report tag ADP)", AutoSize = true, Checked = prev.RunAnisotropic && hasAdp };
            flow.Controls.AddRange(new Control[] { _cbStatic, _cbIso, _cbAniso });
            if (!hasAdp)
            {
                _cbAniso.Enabled = false;
                flow.Controls.Add(new Label { Text = "No anisotropic displacement parameters in this structure.", AutoSize = true, ForeColor = Color.DimGray });
            }
            flow.Controls.Add(new Label { Text = "The report of every selected model is saved automatically after the last run.", AutoSize = true, ForeColor = Color.DimGray });
            gb.Controls.Add(flow);
            table.Controls.Add(gb);
            table.SetColumnSpan(gb, 2);

            // ── Scales ──
            _fMax = Num(1.00m, 3.00m, 0.05m, 2, prev.FMax);
            _fMin = Num(0.50m, 1.00m, 0.05m, 2, prev.FMin);
            _fStep = Num(0.01m, 0.50m, 0.01m, 2, prev.FStep);
            Row("Largest multiplier f_max:", _fMax);
            Row("Smallest multiplier f_min:", _fMin);
            Row("Step Δf:", _fStep);

            // ── Saving: folder and format, chosen before the start ──
            var saveRow = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            _folder = new TextBox { Width = 300, Text = string.IsNullOrEmpty(prev.SaveFolder) || !Directory.Exists(prev.SaveFolder) ? defaultFolder : prev.SaveFolder };
            var browse = new Button { Text = "Browse…", AutoSize = true };
            browse.Click += (_, _) =>
            {
                using var fb = new FolderBrowserDialog { SelectedPath = Directory.Exists(_folder.Text) ? _folder.Text : "" };
                if (fb.ShowDialog(this) == DialogResult.OK) _folder.Text = fb.SelectedPath;
            };
            saveRow.Controls.AddRange(new Control[] { _folder, browse });
            Row("Save reports to:", saveRow);
            _format = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140 };
            _format.Items.AddRange(new object[] { "TXT + HTML", "HTML", "TXT" });
            _format.SelectedIndex = Math.Clamp(prev.SaveFormat, 0, 2);
            Row("Report format:", _format);

            _info = new Label { AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 10, 3, 6) };
            table.Controls.Add(_info);
            table.SetColumnSpan(_info, 2);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            var ok = _ok = new Button { Text = "Start", DialogResult = DialogResult.OK, AutoSize = true };
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
            var defaults = new Button { Text = "Article defaults", AutoSize = true };
            defaults.Click += (_, _) => { _fMax.Value = 2.00m; _fMin.Value = 1.00m; _fStep.Value = 0.05m; _h.Value = 0.10m; };
            buttons.Controls.AddRange(new Control[] { cancel, ok, defaults });
            table.Controls.Add(buttons);
            table.SetColumnSpan(buttons, 2);

            Controls.Add(table);
            AcceptButton = ok;
            CancelButton = cancel;

            foreach (var c in new Control[] { _h, _fMax, _fMin, _fStep })
                ((NumericUpDown)c).ValueChanged += (_, _) => UpdateInfo();
            foreach (var cb in new[] { _cbStatic, _cbIso, _cbAniso })
                cb.CheckedChanged += (_, _) => UpdateInfo();
            UpdateInfo();

            FormClosing += (_, e) =>
            {
                if (DialogResult != DialogResult.OK) return;
                Setup = Read();
                _last = Setup;
            };

            ResumeLayout(true);
        }

        private VdWAnalysisSetup Read() => new VdWAnalysisSetup
        {
            VoxelSize = (float)_h.Value,
            RunStatic = _cbStatic.Checked,
            RunIsotropic = _cbIso.Checked,
            RunAnisotropic = _cbAniso.Checked && _cbAniso.Enabled,
            FMax = (float)_fMax.Value,
            FMin = (float)_fMin.Value,
            FStep = (float)_fStep.Value,
            SaveFolder = _folder?.Text.Trim() ?? "",
            SaveFormat = _format?.SelectedIndex ?? 0
        };

        private void UpdateInfo()
        {
            var s = Read();
            var scales = s.BuildScales();
            int runs = s.Runs.Length;
            _ok.Enabled = runs > 0;
            var inv = CultureInfo.InvariantCulture;
            string grid = "grid size is known after the first detection";
            if (_currentVoxels > 0 && _currentH > 0)
            {
                double perScale = _currentVoxels * Math.Pow(_currentH / s.VoxelSize, 3);
                grid = string.Format(inv, "≈ {0:F1} M voxels per scale, {1:F0} M in total", perScale / 1e6,
                    perScale * scales.Length * runs / 1e6);
            }
            _info.Text = string.Format(inv, "{0} scales: {1}\n{2} run(s), {3}.",
                scales.Length, string.Join(", ", scales.Select(f => f.ToString("F2", inv))), runs, grid);
            _info.ForeColor = s.VoxelSize < 0.08f ? Color.DarkOrange : SystemColors.ControlText;
        }
    }
}
