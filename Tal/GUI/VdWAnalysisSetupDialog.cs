// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Set-up dialog of the multi-scale VdW analysis (Cavity Report): voxel size, atom model
// (VdW spheres, thermal ellipsoids or both runs one after another) and the scale range f.

using System.Globalization;

namespace Tal.GUI
{
    public enum VdWAnalysisModel { VdWSpheres, ThermalEllipsoids, Both }

    public sealed class VdWAnalysisSetup
    {
        public float VoxelSize { get; set; } = 0.10f;
        public VdWAnalysisModel Model { get; set; } = VdWAnalysisModel.VdWSpheres;
        public float FMax { get; set; } = 2.00f;
        public float FMin { get; set; } = 1.00f;
        public float FStep { get; set; } = 0.05f;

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

        public bool[] ThermalRuns => Model switch
        {
            VdWAnalysisModel.VdWSpheres => new[] { false },
            VdWAnalysisModel.ThermalEllipsoids => new[] { true },
            _ => new[] { false, true }
        };
    }

    public sealed class VdWAnalysisSetupDialog : Form
    {
        // Kept for the session: the next Cavity Report opens with the last choice.
        private static VdWAnalysisSetup _last;

        private readonly NumericUpDown _h, _fMax, _fMin, _fStep;
        private readonly RadioButton _rbVdw, _rbAdp, _rbBoth;
        private readonly Label _info;
        private readonly long _currentVoxels;
        private readonly float _currentH;

        public VdWAnalysisSetup Setup { get; private set; }

        /// <param name="currentH">Voxel size of the current grid.</param>
        /// <param name="currentVoxels">Voxels of the current grid (0 = unknown).</param>
        /// <param name="hasAdp">The structure has anisotropic displacement parameters.</param>
        public VdWAnalysisSetupDialog(float currentH, long currentVoxels, bool hasAdp, bool thermalNow)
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
                Model = thermalNow && hasAdp ? VdWAnalysisModel.ThermalEllipsoids : VdWAnalysisModel.VdWSpheres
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
            var gb = new GroupBox { Text = "Atom model", AutoSize = true, Dock = DockStyle.Fill, Padding = new Padding(8) };
            var flow = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, Dock = DockStyle.Fill };
            _rbVdw = new RadioButton { Text = "VdW spheres only", AutoSize = true };
            _rbAdp = new RadioButton { Text = "Thermal ellipsoids (ADP) only", AutoSize = true };
            _rbBoth = new RadioButton { Text = "Both – VdW first, then ADP (two reports)", AutoSize = true };
            flow.Controls.AddRange(new Control[] { _rbVdw, _rbAdp, _rbBoth });
            if (!hasAdp)
            {
                _rbAdp.Enabled = _rbBoth.Enabled = false;
                flow.Controls.Add(new Label { Text = "No anisotropic displacement parameters in this structure.", AutoSize = true, ForeColor = Color.DimGray });
            }
            gb.Controls.Add(flow);
            table.Controls.Add(gb);
            table.SetColumnSpan(gb, 2);
            var model = hasAdp ? prev.Model : VdWAnalysisModel.VdWSpheres;
            (model == VdWAnalysisModel.ThermalEllipsoids ? _rbAdp : model == VdWAnalysisModel.Both ? _rbBoth : _rbVdw).Checked = true;

            // ── Scales ──
            _fMax = Num(1.00m, 3.00m, 0.05m, 2, prev.FMax);
            _fMin = Num(0.50m, 1.00m, 0.05m, 2, prev.FMin);
            _fStep = Num(0.01m, 0.50m, 0.01m, 2, prev.FStep);
            Row("Largest multiplier f_max:", _fMax);
            Row("Smallest multiplier f_min:", _fMin);
            Row("Step Δf:", _fStep);

            _info = new Label { AutoSize = true, MaximumSize = new Size(420, 0), Margin = new Padding(3, 10, 3, 6) };
            table.Controls.Add(_info);
            table.SetColumnSpan(_info, 2);

            var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
            var ok = new Button { Text = "Run", DialogResult = DialogResult.OK, AutoSize = true };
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
            foreach (var rb in new[] { _rbVdw, _rbAdp, _rbBoth })
                rb.CheckedChanged += (_, _) => UpdateInfo();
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
            Model = _rbBoth.Checked ? VdWAnalysisModel.Both : _rbAdp.Checked ? VdWAnalysisModel.ThermalEllipsoids : VdWAnalysisModel.VdWSpheres,
            FMax = (float)_fMax.Value,
            FMin = (float)_fMin.Value,
            FStep = (float)_fStep.Value
        };

        private void UpdateInfo()
        {
            var s = Read();
            var scales = s.BuildScales();
            int runs = s.ThermalRuns.Length;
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
