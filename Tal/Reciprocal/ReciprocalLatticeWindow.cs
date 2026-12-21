// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Reciprocal lattice module: 3D viewer (Calculate → Reciprocal Lattice...).

using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using Tal.Hirshfeld;
using Tal.Utils;
using WeifenLuo.WinFormsUI.Docking;
using Color = Microsoft.Xna.Framework.Color;
using GdiColor = System.Drawing.Color;

namespace Tal.Reciprocal
{
    /// <summary>
    /// Rotatable 3D view of the reciprocal lattice of the structure: every point h k l inside the
    /// resolution sphere d* ≤ 1/d_min, drawn as a sphere whose size and colour follow the intensity —
    /// I_calc = |F_calc|² from the model, or F² ± σ from a SHELX .hkl file (with a translucent shell for
    /// the error, the scaled difference to the model and the absence check). Optional: axes a*, b*, c*,
    /// single layers (h, k or l = n), systematically absent points and the first Brillouin zone.
    /// </summary>
    public class ReciprocalLatticeWindow : DockContent
    {
        #region Fields — UI

        private readonly Panel _panel;
        private readonly Panel _controlsHost;
        private FlowLayoutPanel _controls = null!;

        private Label _lblSource = null!;
        private Label _lblStats = null!;
        private Label _lblInfo = null!;
        private Label _lblStatus = null!;
        private NumericUpDown _numDMin = null!;
        private CheckBox _chkMerge = null!;
        private CheckBox _chkFill = null!;
        private ComboBox _cmbIntensity = null!;
        private ComboBox _cmbSize = null!;
        private ComboBox _cmbColor = null!;
        private ComboBox _cmbError = null!;
        private ComboBox _cmbLayer = null!;
        private NumericUpDown _numLayer = null!;
        private TrackBar _trackSize = null!;
        private CheckBox _chkAbsent = null!;
        private CheckBox _chkWeak = null!;
        private CheckBox _chkAxes = null!;
        private CheckBox _chkBZ = null!;
        private CheckBox _chkLabels = null!;
        private CheckBox _chkPerspective = null!;

        #endregion

        #region Fields — data

        private Molecule _molecule;
        private ReciprocalLatticeInput? _input;
        private ReciprocalLatticeResult? _result;
        private List<HklObservation>? _observations;
        private string? _hklPath;
        private CancellationTokenSource? _cts;
        private int _calcGeneration;

        // reflections currently drawn (indices into _result.Reflections) and their sphere radii (Å⁻¹)
        private List<int> _shown = new List<int>();
        private List<float> _shownRadius = new List<float>();
        private float _maxRadius;   // Å⁻¹
        private int _hover = -1;

        #endregion

        #region Fields — graphics

        private GraphicsDevice? _device;
        private BasicEffect? _litEffect;
        private BasicEffect? _lineEffect;
        private SpriteBatch? _spriteBatch;
        private SpriteFont? _spriteFont;
        private ContentManager? _content;
        private bool _deviceReady;
        private bool _disposed;

        private readonly List<(VertexBuffer Vb, IndexBuffer Ib, int Verts, int Tris)> _sphereChunks = new();
        private readonly List<(VertexBuffer Vb, IndexBuffer Ib, int Verts, int Tris)> _shellChunks = new();
        private VertexBuffer? _lineVB;
        private int _lineVerts;
        private VertexBuffer? _bzFaceVB;
        private int _bzFaceTris;

        private System.Windows.Forms.Timer? _timer;
        private readonly FrameGate _frameGate = new FrameGate();

        // view
        private Matrix _rotation = Matrix.Identity;
        private float _zoom = 1f;
        private Vector2 _pan = Vector2.Zero;
        private System.Drawing.Point _lastMouse;
        private MouseButtons _dragButton = MouseButtons.None;

        private const float SceneRadius = 40f;     // world units of the resolution sphere
        private const float OrthoHalfHeight = 46f;
        private const int MaxDrawnSpheres = 60000;

        #endregion

        #region Constructor

        public ReciprocalLatticeWindow(Molecule molecule)
        {
            // The positions and sizes below are 96-DPI pixels: scale them with the display (125 %, 150 %),
            // otherwise the 9 pt text grows and runs into the next control.
            SuspendLayout();
            AutoScaleDimensions = new System.Drawing.SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;

            _molecule = molecule;
            Text = "Reciprocal Lattice";
            DockAreas = DockAreas.Document | DockAreas.Float;
            BackColor = XnaToGdi(Flags.Instance.color1);

            _controlsHost = new Panel
            {
                Dock = DockStyle.Right,
                Width = 290,
                BackColor = GdiColor.FromArgb(245, 245, 250)
            };
            BuildControls();

            _panel = new Panel { Dock = DockStyle.Fill, BackColor = XnaToGdi(Flags.Instance.color1) };
            _panel.HandleCreated += (s, e) => { if (!_deviceReady) InitializeGraphics(); };
            _panel.MouseDown += Panel_MouseDown;
            _panel.MouseMove += Panel_MouseMove;
            _panel.MouseUp += Panel_MouseUp;
            _panel.MouseWheel += Panel_MouseWheel;
            _panel.MouseEnter += (s, e) => _panel.Focus();

            Controls.Add(_panel);
            Controls.Add(_controlsHost);

            _timer = new System.Windows.Forms.Timer { Interval = 33 };
            _timer.Tick += (s, e) =>
            {
                // idle frame skipping (see FrameGate)
                if (!_frameGate.NeedsFrame(_panel)) return;
                RenderFrame();
                _frameGate.FrameDone(_panel);
            };
            _timer.Start();

            Disposed += (s, e) => CleanupAll();

            ResumeLayout(true);
        }

        /// <summary>First calculation once the window has a handle (the result is posted back with BeginInvoke).</summary>
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            StartCalculation();
        }

        /// <summary>Shows another structure (reopening the window from the menu with a different document).</summary>
        public void SetMolecule(Molecule molecule)
        {
            if (molecule == null) return;
            bool other = !ReferenceEquals(molecule, _molecule);
            _molecule = molecule;
            if (other)
            {
                _observations = null;
                _hklPath = null;
            }
            StartCalculation();
        }

        #endregion

        #region Controls

        private void BuildControls()
        {
            _controls = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                Padding = new Padding(8)
            };
            _controlsHost.Controls.Add(_controls);

            var tips = new ToolTip();
            Disposed += (s, e) => tips.Dispose();

            var bold = new System.Drawing.Font("Segoe UI", 9F, System.Drawing.FontStyle.Bold);
            var normal = new System.Drawing.Font("Segoe UI", 8.5F);

            Label Title(string t) => new Label { Text = t, AutoSize = true, Font = bold, Margin = new Padding(3, 10, 3, 2) };
            Label Caption(string t) => new Label { Text = t, AutoSize = true, Font = normal, Margin = new Padding(3, 4, 3, 0) };
            ComboBox Combo(params string[] items)
            {
                var c = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 250, Font = normal };
                c.Items.AddRange(items);
                c.SelectedIndex = 0;
                return c;
            }
            CheckBox Check(string t, bool on) => new CheckBox { Text = t, Checked = on, AutoSize = true, Font = normal };

            // ── data ──
            _controls.Controls.Add(Title("Data"));
            _lblSource = new Label { AutoSize = false, Width = 255, Height = 34, Font = normal, Text = "Model: |F|² from the structure" };
            _controls.Controls.Add(_lblSource);

            var hklRow = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var btnLoad = new Button { Text = "Load .hkl...", Width = 110, Font = normal };
            var btnClear = new Button { Text = "Remove .hkl", Width = 110, Font = normal };
            btnLoad.Click += (s, e) => LoadHkl();
            btnClear.Click += (s, e) => { _observations = null; _hklPath = null; StartCalculation(); };
            hklRow.Controls.Add(btnLoad);
            hklRow.Controls.Add(btnClear);
            _controls.Controls.Add(hklRow);

            _chkMerge = Check("Merge symmetry equivalents", true);
            _chkFill = Check("Show merged value at all equivalents", true);
            _chkMerge.CheckedChanged += (s, e) => { _chkFill.Enabled = _chkMerge.Checked; if (_observations != null) StartCalculation(); };
            _chkFill.CheckedChanged += (s, e) => { if (_observations != null) StartCalculation(); };
            _controls.Controls.Add(_chkMerge);
            _controls.Controls.Add(_chkFill);

            _controls.Controls.Add(Caption("Resolution limit d_min (Å):"));
            _numDMin = new NumericUpDown
            {
                Minimum = 0.40M, Maximum = 20M, DecimalPlaces = 2, Increment = 0.05M, Value = 1.00M,
                Width = 90, Font = normal
            };
            _controls.Controls.Add(_numDMin);
            var btnCalc = new Button { Text = "Recalculate", Width = 110, Font = normal };
            btnCalc.Click += (s, e) => StartCalculation();
            _controls.Controls.Add(btnCalc);

            // ── appearance ──
            _controls.Controls.Add(Title("Reflections"));
            _controls.Controls.Add(Caption("Intensity shown:"));
            _cmbIntensity = Combo("Model: I_calc = |F_calc|²", "Measured: F² from .hkl");
            _cmbIntensity.SelectedIndexChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_cmbIntensity);

            _controls.Controls.Add(Caption("Size:"));
            _cmbSize = Combo("√I (radius ∝ |F|)", "∛I (volume ∝ I)", "I (radius ∝ I)", "Constant");
            _cmbSize.SelectedIndexChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_cmbSize);

            _controls.Controls.Add(Caption("Largest sphere:"));
            _trackSize = new TrackBar { Minimum = 5, Maximum = 100, Value = 60, TickFrequency = 10, Width = 250 };
            _trackSize.ValueChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_trackSize);

            _controls.Controls.Add(Caption("Colour:"));
            _cmbColor = Combo("Intensity (log scale)", "Intensity (linear)", "I/σ(I)", "(F²obs − k·F²calc)/σ",
                              "Layer (index along the layer axis)", "Single colour");
            _cmbColor.SelectedIndexChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_cmbColor);

            _controls.Controls.Add(Caption("Error shell (measured F²):"));
            _cmbError = Combo("Off", "F² + 1σ", "F² + 2σ", "F² + 3σ");
            _cmbError.SelectedIndex = 1;
            _cmbError.SelectedIndexChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_cmbError);

            _chkAbsent = Check("Show systematically absent points", false);
            _chkWeak = Check("Show weak reflections (F² < 3σ)", true);
            _chkAbsent.CheckedChanged += (s, e) => RebuildScene();
            _chkWeak.CheckedChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_chkAbsent);
            _controls.Controls.Add(_chkWeak);

            // ── layer ──
            _controls.Controls.Add(Title("Layer"));
            _cmbLayer = Combo("All reflections", "h = n  (0kl-type layer)", "k = n  (h0l-type layer)", "l = n  (hk0-type layer)");
            _cmbLayer.SelectedIndexChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_cmbLayer);
            _controls.Controls.Add(Caption("n:"));
            _numLayer = new NumericUpDown { Minimum = -99, Maximum = 99, Value = 0, Width = 70, Font = normal };
            _numLayer.ValueChanged += (s, e) => RebuildScene();
            _controls.Controls.Add(_numLayer);

            // ── scene ──
            _controls.Controls.Add(Title("Scene"));
            _chkAxes = Check("Axes a*, b*, c*", true);
            _chkBZ = Check("First Brillouin zone", false);
            _chkLabels = Check("h k l labels (up to 300 points)", false);
            _chkPerspective = Check("Perspective", false);
            foreach (var c in new[] { _chkAxes, _chkBZ, _chkLabels, _chkPerspective })
            {
                c.CheckedChanged += (s, e) => { RebuildScene(); };
                _controls.Controls.Add(c);
            }

            _controls.Controls.Add(Caption("View:"));
            var viewRow1 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            var viewRow2 = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0) };
            void ViewButton(FlowLayoutPanel row, string text, string tip, Action a)
            {
                var b = new Button { Text = text, Width = 58, Font = normal };
                b.Click += (s, e) => a();
                tips.SetToolTip(b, tip);
                row.Controls.Add(b);
            }
            ViewButton(viewRow1, "a*", "Look along a* (a* towards you)", () => SetViewAlong(0, reciprocal: true));
            ViewButton(viewRow1, "b*", "Look along b*", () => SetViewAlong(1, reciprocal: true));
            ViewButton(viewRow1, "c*", "Look along c*", () => SetViewAlong(2, reciprocal: true));
            ViewButton(viewRow1, "Reset", "Initial view", ResetView);
            ViewButton(viewRow2, "[100]", "Look down the direct axis a: the 0kl, 1kl, ... layers lie flat", () => SetViewAlong(0, reciprocal: false));
            ViewButton(viewRow2, "[010]", "Look down b: h0l-type layers lie flat", () => SetViewAlong(1, reciprocal: false));
            ViewButton(viewRow2, "[001]", "Look down c: hk0-type layers lie flat", () => SetViewAlong(2, reciprocal: false));
            _controls.Controls.Add(viewRow1);
            _controls.Controls.Add(viewRow2);

            // ── info ──
            _controls.Controls.Add(Title("Reflection under the cursor"));
            _lblInfo = new Label { AutoSize = false, Width = 255, Height = 118, Font = normal, Text = "—" };
            _controls.Controls.Add(_lblInfo);

            _controls.Controls.Add(Title("Statistics"));
            _lblStats = new Label { AutoSize = false, Width = 255, Height = 190, Font = normal, Text = "" };
            _controls.Controls.Add(_lblStats);

            _lblStatus = new Label { AutoSize = false, Width = 255, Height = 34, Font = normal, ForeColor = GdiColor.DimGray };
            _controls.Controls.Add(_lblStatus);

            var help = new Label
            {
                AutoSize = false, Width = 255, Height = 48, Font = normal, ForeColor = GdiColor.DimGray,
                Text = "Left drag: rotate · right/middle drag: move · wheel: zoom · point at a reflection for its data."
            };
            _controls.Controls.Add(help);
        }

        private void LoadHkl()
        {
            using var dlg = new OpenFileDialog
            {
                Title = "SHELX reflection file (HKLF 4: h k l F² σ(F²))",
                Filter = "SHELX reflections (*.hkl)|*.hkl|All files (*.*)|*.*"
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                var obs = HklFileReader.Read(dlg.FileName, out int skipped);
                if (obs.Count == 0)
                {
                    MessageBox.Show(this, "No reflections found in the file (expected h k l F² σ per line).",
                        "Reciprocal Lattice", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                _observations = obs;
                _hklPath = dlg.FileName;
                _cmbIntensity.SelectedIndex = 1;
                if (skipped > 0)
                    ProgressReporter.Log($"[Reciprocal] {skipped} line(s) of {Path.GetFileName(dlg.FileName)} not read", GdiColor.Orange);
                StartCalculation();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not read the file: " + ex.Message, "Reciprocal Lattice",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion

        #region Calculation

        /// <summary>Takes a new snapshot of the structure and recalculates on the thread pool.</summary>
        private void StartCalculation()
        {
            _cts?.Cancel();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            int generation = ++_calcGeneration;

            ReciprocalLatticeInput? input;
            try
            {
                input = ReciprocalLatticeInput.FromMolecule(_molecule);
            }
            catch (Exception ex)
            {
                _lblStatus.Text = "Cannot use this structure: " + ex.Message;
                return;
            }
            if (input == null)
            {
                _lblStatus.Text = "The unit cell of this structure cannot be used.";
                return;
            }
            _input = input;
            Text = "Reciprocal Lattice: " + input.Name;

            var opt = new ReciprocalLatticeOptions
            {
                DMin = (double)_numDMin.Value,
                MergeEquivalents = _chkMerge.Checked,
                FillEquivalents = _chkFill.Checked,
                Observations = _observations
            };

            double estimate = ReciprocalLatticeBuilder.EstimateCount(input, opt.DMin);
            if (estimate > ReciprocalLatticeBuilder.MaxLatticePoints)
            {
                _lblStatus.Text = string.Format(CultureInfo.InvariantCulture,
                    "About {0:N0} lattice points for d_min = {1:0.##} Å — increase d_min (limit {2:N0}).",
                    estimate, opt.DMin, ReciprocalLatticeBuilder.MaxLatticePoints);
                return;
            }

            _lblSource.Text = _observations == null
                ? "Model: |F|² from the structure"
                : $"Model + {Path.GetFileName(_hklPath)} ({_observations.Count:N0} reflections)";
            _lblStatus.Text = "Calculating...";

            var status = StatusProgress.Begin("Reciprocal lattice");   // status bar (since 3.7.8)
            Task.Run(() => ReciprocalLatticeBuilder.Build(input, opt, token,
                    status.Range(0f, 1f, "lattice points and |F|²"), estimate), token)
                .ContinueWith(t =>
                {
                    status.End();
                    if (_disposed || IsDisposed || generation != _calcGeneration) return;
                    void Apply()
                    {
                        if (_disposed || generation != _calcGeneration) return;
                        if (t.IsCanceled) return;
                        if (t.IsFaulted)
                        {
                            var ex = t.Exception?.GetBaseException();
                            _lblStatus.Text = "Error: " + ex?.Message;
                            return;
                        }
                        _result = t.Result;
                        _lblStatus.Text = _result.ModelError != null
                            ? "Model intensities unavailable: " + _result.ModelError
                            : "";
                        UpdateStats();
                        RebuildScene();
                        _frameGate.Invalidate();
                    }
                    try
                    {
                        if (IsHandleCreated) BeginInvoke((Action)Apply);
                    }
                    catch (InvalidOperationException) { }   // window closed meanwhile
                }, TaskScheduler.Default);
        }

        private void UpdateStats()
        {
            var r = _result;
            if (r == null) { _lblStats.Text = ""; return; }

            var inv = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format(inv, "|a*| {0:0.####}  |b*| {1:0.####}  |c*| {2:0.####} Å⁻¹",
                Len(r.AStar), Len(r.BStar), Len(r.CStar)));
            sb.AppendLine(string.Format(inv, "d* ≤ {0:0.###} Å⁻¹ (d ≥ {1:0.###} Å)", r.DStarMax, 1.0 / r.DStarMax));
            sb.AppendLine(string.Format(inv, "Lattice points: {0:N0}, absent: {1:N0}", r.LatticePoints, r.AbsentPoints));
            sb.AppendLine(string.Format(inv, "Unique reflections (Laue group): {0:N0}", r.UniqueReflections));
            if (r.HasObs)
            {
                sb.AppendLine(string.Format(inv, "Measured: {0:N0} read, {1:N0} beyond d_min", r.ObsRead, r.ObsBeyondLimit));
                sb.AppendLine(string.Format(inv, "Unique measured: {0:N0}, completeness {1:0.0} %",
                    r.ObsUniqueMerged, 100.0 * r.Completeness));
                sb.AppendLine(string.Format(inv, "Mean I/σ(I): {0:0.0}", r.MeanIOverSigma));
                if (r.HasModel)
                    sb.AppendLine(string.Format(inv, "Scale k (F²obs ≈ k·F²calc): {0:G4}", r.Scale));
                sb.AppendLine(string.Format(inv, "Absent but observed (I/σ > 3): {0}", r.AbsenceViolations));
                foreach (string v in r.AbsenceViolationList.Take(3))
                    sb.AppendLine("  " + v);
                if (r.AbsenceViolations > 0)
                    ProgressReporter.Log("[Reciprocal] systematically absent reflections observed (I/σ > 3):\n  " +
                        string.Join("\n  ", r.AbsenceViolationList), GdiColor.Orange);
            }
            _lblStats.Text = sb.ToString();
        }

        private static double Len(double[] v) => Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);

        #endregion

        #region Display mapping

        private bool ShowMeasured => _result != null && _result.HasObs && _cmbIntensity.SelectedIndex == 1;

        private double DisplayIntensity(ReciprocalReflection r) =>
            ShowMeasured ? (r.HasObs ? r.Iobs : 0.0) : r.Icalc;

        /// <summary>Fraction 0..1 of the largest radius for intensity i (iMax = largest shown intensity).</summary>
        private double SizeFraction(double i, double iMax)
        {
            const double minFrac = 0.12;
            if (_cmbSize.SelectedIndex == 3 || iMax <= 0) return 1.0;
            double x = Math.Max(0.0, i) / iMax;
            double f = _cmbSize.SelectedIndex switch
            {
                0 => Math.Sqrt(x),
                1 => Math.Cbrt(x),
                _ => x
            };
            return minFrac + (1.0 - minFrac) * Math.Min(f, 1.6);
        }

        private bool PassesLayer(ReciprocalReflection r)
        {
            int n = (int)_numLayer.Value;
            return _cmbLayer.SelectedIndex switch
            {
                1 => r.H == n,
                2 => r.K == n,
                3 => r.L == n,
                _ => true
            };
        }

        private Vector4 ColorFor(ReciprocalReflection r, double i, double iMax, bool weak, bool violation)
        {
            if (violation) return new Vector4(0.95f, 0.1f, 0.85f, 1f);          // magenta: absent but observed
            if (r.Absent) return new Vector4(0.55f, 0.55f, 0.55f, 1f);
            if (weak) return new Vector4(0.62f, 0.62f, 0.66f, 1f);

            switch (_cmbColor.SelectedIndex)
            {
                case 0:   // log intensity over 4 decades
                    {
                        double x = iMax > 0 && i > 0 ? Math.Log10(i / iMax) : -4.0;
                        return Viridis((float)((Math.Max(-4.0, x) + 4.0) / 4.0));
                    }
                case 1:
                    return Viridis((float)(iMax > 0 ? Math.Clamp(i / iMax, 0, 1) : 0));
                case 2:   // I/σ
                    {
                        if (!r.HasObs || r.SigmaObs <= 0) return new Vector4(0.6f, 0.6f, 0.6f, 1f);
                        return Viridis((float)Math.Clamp(r.Iobs / r.SigmaObs / 30.0, 0, 1));
                    }
                case 3:   // (Fo² − k Fc²)/σ, diverging, ±5
                    {
                        if (!r.HasObs || r.SigmaObs <= 0 || _result == null || !_result.HasModel)
                            return new Vector4(0.6f, 0.6f, 0.6f, 1f);
                        double z = (r.Iobs - _result.Scale * r.Icalc) / r.SigmaObs;
                        return Diverging((float)Math.Clamp(z / 5.0, -1, 1));
                    }
                case 4:   // layer index
                    {
                        int idx = _cmbLayer.SelectedIndex switch { 1 => r.H, 2 => r.K, _ => r.L };
                        return LayerPalette[((idx % LayerPalette.Length) + LayerPalette.Length) % LayerPalette.Length];
                    }
                default:
                    return new Vector4(0.30f, 0.55f, 0.90f, 1f);
            }
        }

        private static readonly Vector4[] LayerPalette =
        {
            new Vector4(0.12f, 0.47f, 0.71f, 1f), new Vector4(1.00f, 0.50f, 0.05f, 1f),
            new Vector4(0.17f, 0.63f, 0.17f, 1f), new Vector4(0.84f, 0.15f, 0.16f, 1f),
            new Vector4(0.58f, 0.40f, 0.74f, 1f), new Vector4(0.55f, 0.34f, 0.29f, 1f),
            new Vector4(0.89f, 0.47f, 0.76f, 1f), new Vector4(0.09f, 0.75f, 0.81f, 1f)
        };

        private static Vector4 Viridis(float t)
        {
            Vector3[] stops =
            {
                new Vector3(0.267f, 0.005f, 0.329f), new Vector3(0.229f, 0.322f, 0.546f),
                new Vector3(0.128f, 0.567f, 0.551f), new Vector3(0.369f, 0.789f, 0.383f),
                new Vector3(0.993f, 0.906f, 0.144f)
            };
            t = Math.Clamp(t, 0f, 1f) * (stops.Length - 1);
            int i = Math.Min((int)t, stops.Length - 2);
            var c = Vector3.Lerp(stops[i], stops[i + 1], t - i);
            return new Vector4(c, 1f);
        }

        private static Vector4 Diverging(float t)   // −1 blue, 0 light grey, +1 red
        {
            var blue = new Vector3(0.23f, 0.30f, 0.75f);
            var mid = new Vector3(0.87f, 0.87f, 0.87f);
            var red = new Vector3(0.71f, 0.02f, 0.15f);
            var c = t < 0 ? Vector3.Lerp(mid, blue, -t) : Vector3.Lerp(mid, red, t);
            return new Vector4(c, 1f);
        }

        #endregion

        #region Scene building

        /// <summary>Selects the shown reflections and rebuilds all vertex buffers (UI thread).</summary>
        private void RebuildScene()
        {
            _frameGate.Invalidate();
            _shown.Clear();
            _shownRadius.Clear();
            _hover = -1;
            if (_result == null || !_deviceReady || _device == null) return;

            var res = _result;
            bool measured = ShowMeasured;
            bool showAbsent = _chkAbsent.Checked;
            bool showWeak = _chkWeak.Checked;
            int errorSigma = _cmbError.SelectedIndex;   // 0 off, 1..3

            // nearest lattice spacing (Å⁻¹) → largest sphere radius
            double spacing = double.MaxValue;
            for (int h = -1; h <= 1; h++)
                for (int k = -1; k <= 1; k++)
                    for (int l = -1; l <= 1; l++)
                    {
                        if (h == 0 && k == 0 && l == 0) continue;
                        double x = h * res.AStar[0] + k * res.BStar[0] + l * res.CStar[0];
                        double y = h * res.AStar[1] + k * res.BStar[1] + l * res.CStar[1];
                        double z = h * res.AStar[2] + k * res.BStar[2] + l * res.CStar[2];
                        spacing = Math.Min(spacing, Math.Sqrt(x * x + y * y + z * z));
                    }
            _maxRadius = (float)(0.5 * spacing * _trackSize.Value / 100.0);

            // largest intensity among the candidates
            double iMax = 0;
            foreach (var r in res.Reflections)
            {
                if (r.Absent || !PassesLayer(r)) continue;
                if (measured && !r.HasObs) continue;
                iMax = Math.Max(iMax, DisplayIntensity(r));
            }

            var spheres = new List<(Vector3 P, float R, Vector4 C)>();
            var shells = new List<(Vector3 P, float R, Vector4 C)>();

            for (int idx = 0; idx < res.Reflections.Count; idx++)
            {
                var r = res.Reflections[idx];
                if (!PassesLayer(r)) continue;
                if (measured && !r.HasObs && !(r.Absent && showAbsent)) continue;

                bool violation = measured && r.Absent && r.HasObs && r.SigmaObs > 0 && r.Iobs / r.SigmaObs > 3.0;
                if (r.Absent && !showAbsent && !violation) continue;
                if (!measured && !r.Absent && !res.HasModel) continue;

                bool weak = measured && r.HasObs && r.SigmaObs > 0 && r.Iobs < 3.0 * r.SigmaObs;
                if (weak && !showWeak && !violation) continue;

                double i = DisplayIntensity(r);
                float radius = r.Absent && !violation
                    ? _maxRadius * 0.08f
                    : (float)(_maxRadius * SizeFraction(i, iMax));

                if (spheres.Count >= MaxDrawnSpheres) break;

                var pos = new Vector3((float)r.X, (float)r.Y, (float)r.Z);
                spheres.Add((pos, radius, ColorFor(r, i, iMax, weak, violation)));
                _shown.Add(idx);
                _shownRadius.Add(radius);

                if (measured && errorSigma > 0 && r.HasObs && r.SigmaObs > 0 && !(r.Absent && !violation))
                {
                    double iShell = Math.Max(0.0, r.Iobs) + errorSigma * r.SigmaObs;
                    float rs = (float)(_maxRadius * SizeFraction(iShell, iMax));
                    if (rs > radius * 1.02f)
                    {
                        var c = spheres[^1].C;
                        shells.Add((pos, rs, new Vector4(c.X, c.Y, c.Z, 0.22f)));
                    }
                }
            }

            if (spheres.Count >= MaxDrawnSpheres)
                _lblStatus.Text = $"Only the first {MaxDrawnSpheres:N0} points are drawn — choose a layer or a larger d_min.";

            int level = spheres.Count <= 6000 ? 1 : 0;
            BuildSphereChunks(_sphereChunks, spheres, level);
            BuildSphereChunks(_shellChunks, shells, level);
            BuildLines();
            BuildBrillouinFaces();
        }

        private float WorldScale => _result != null && _result.DStarMax > 0 ? SceneRadius / (float)_result.DStarMax : 1f;

        private void BuildSphereChunks(List<(VertexBuffer Vb, IndexBuffer Ib, int Verts, int Tris)> chunks,
                                       List<(Vector3 P, float R, Vector4 C)> spheres, int level)
        {
            foreach (var c in chunks) { c.Vb.Dispose(); c.Ib.Dispose(); }
            chunks.Clear();
            if (_device == null || spheres.Count == 0) return;

            Icosphere(level, out Vector3[] unit, out short[] tris);
            int vPer = unit.Length, iPer = tris.Length;
            int perChunk = Math.Max(1, Math.Min(60000 / vPer, 60000 / (iPer / 3)));
            float s = WorldScale;

            for (int start = 0; start < spheres.Count; start += perChunk)
            {
                int n = Math.Min(perChunk, spheres.Count - start);
                var verts = new VertexPositionNormalColor4[n * vPer];
                var idx = new ushort[n * iPer];   // 16-bit indices are unsigned on the GPU (up to 65535)

                for (int j = 0; j < n; j++)
                {
                    var (p, r, c) = spheres[start + j];
                    Vector3 center = p * s;
                    float rw = r * s;
                    int vb = j * vPer;
                    for (int v = 0; v < vPer; v++)
                        verts[vb + v] = new VertexPositionNormalColor4(center + unit[v] * rw, unit[v], c);
                    int ib = j * iPer;
                    for (int t = 0; t < iPer; t++)
                        idx[ib + t] = (ushort)(vb + tris[t]);
                }

                var vbo = new VertexBuffer(_device, typeof(VertexPositionNormalColor4), verts.Length, BufferUsage.WriteOnly);
                vbo.SetData(verts);
                var ibo = new IndexBuffer(_device, IndexElementSize.SixteenBits, idx.Length, BufferUsage.WriteOnly);
                ibo.SetData(idx);
                chunks.Add((vbo, ibo, verts.Length, idx.Length / 3));
            }
        }

        /// <summary>Unit icosphere: level 0 = icosahedron (12 vertices), each level splits every triangle in four.</summary>
        private static void Icosphere(int level, out Vector3[] vertices, out short[] indices)
        {
            float t = (1f + MathF.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
                new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
                new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1)
            };
            for (int i = 0; i < v.Count; i++) v[i] = Vector3.Normalize(v[i]);

            var f = new List<int>
            {
                0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11,
                1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8,
                3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9,
                4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1
            };

            for (int lv = 0; lv < level; lv++)
            {
                var mid = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int m)) return m;
                    v.Add(Vector3.Normalize((v[a] + v[b]) * 0.5f));
                    mid[key] = v.Count - 1;
                    return v.Count - 1;
                }
                var nf = new List<int>(f.Count * 4);
                for (int i = 0; i < f.Count; i += 3)
                {
                    int a = f[i], b = f[i + 1], c = f[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    nf.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                f = nf;
            }

            vertices = v.ToArray();
            indices = f.Select(x => (short)x).ToArray();
        }

        private void BuildLines()
        {
            _lineVB?.Dispose();
            _lineVB = null;
            _lineVerts = 0;
            if (_device == null || _result == null) return;

            var lines = new List<VertexPositionColor>();
            float s = WorldScale;

            if (_chkAxes.Checked)
            {
                var axes = new[] { (_result.AStar, Color.Red), (_result.BStar, new Color(0, 160, 0)), (_result.CStar, Color.Blue) };
                foreach (var (v, col) in axes)
                {
                    var dir = Vector3.Normalize(new Vector3((float)v[0], (float)v[1], (float)v[2]));
                    Vector3 tip = dir * SceneRadius * 1.12f;
                    lines.Add(new VertexPositionColor(Vector3.Zero, col));
                    lines.Add(new VertexPositionColor(tip, col));

                    // arrowhead: four short lines back from the tip
                    Vector3 up = Math.Abs(Vector3.Dot(dir, Vector3.UnitY)) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
                    Vector3 s1 = Vector3.Normalize(Vector3.Cross(dir, up));
                    Vector3 s2 = Vector3.Cross(dir, s1);
                    float hl = SceneRadius * 0.05f, hr = SceneRadius * 0.02f;
                    foreach (var side in new[] { s1, -s1, s2, -s2 })
                    {
                        lines.Add(new VertexPositionColor(tip, col));
                        lines.Add(new VertexPositionColor(tip - dir * hl + side * hr, col));
                    }
                }
            }

            if (_chkBZ.Checked)
            {
                var col = new Color(230, 160, 20);
                foreach (var face in _result.BrillouinZoneFaces)
                    for (int i = 0; i < face.Length; i++)
                    {
                        var a = face[i];
                        var b = face[(i + 1) % face.Length];
                        lines.Add(new VertexPositionColor(new Vector3((float)a[0], (float)a[1], (float)a[2]) * s, col));
                        lines.Add(new VertexPositionColor(new Vector3((float)b[0], (float)b[1], (float)b[2]) * s, col));
                    }
            }

            if (lines.Count == 0) return;
            _lineVB = new VertexBuffer(_device, typeof(VertexPositionColor), lines.Count, BufferUsage.WriteOnly);
            _lineVB.SetData(lines.ToArray());
            _lineVerts = lines.Count;
        }

        private void BuildBrillouinFaces()
        {
            _bzFaceVB?.Dispose();
            _bzFaceVB = null;
            _bzFaceTris = 0;
            if (_device == null || _result == null || !_chkBZ.Checked) return;

            var tris = new List<VertexPositionColor>();
            var col = new Color(240, 175, 40, 40);
            float s = WorldScale;
            foreach (var face in _result.BrillouinZoneFaces)
                for (int i = 1; i < face.Length - 1; i++)
                    foreach (var p in new[] { face[0], face[i], face[i + 1] })
                        tris.Add(new VertexPositionColor(new Vector3((float)p[0], (float)p[1], (float)p[2]) * s, col));

            if (tris.Count == 0) return;
            _bzFaceVB = new VertexBuffer(_device, typeof(VertexPositionColor), tris.Count, BufferUsage.WriteOnly);
            _bzFaceVB.SetData(tris.ToArray());
            _bzFaceTris = tris.Count / 3;
        }

        #endregion

        #region View

        private void ResetView()
        {
            // slightly tilted, so that all three axes are visible
            _rotation = Matrix.CreateRotationY(MathHelper.ToRadians(-25)) * Matrix.CreateRotationX(MathHelper.ToRadians(20));
            _zoom = 1f;
            _pan = Vector2.Zero;
            _frameGate.Invalidate();
        }

        /// <summary>
        /// Turns the scene so that the chosen axis points towards the viewer: a reciprocal axis (a*, b*, c*),
        /// or a direct axis [100], [010], [001] — looking down a direct axis puts the layers with that index
        /// constant (e.g. l = n for [001]) flat in the screen plane.
        /// </summary>
        private void SetViewAlong(int axis, bool reciprocal)
        {
            if (_input == null) return;
            double[] d = reciprocal
                ? (axis == 0 ? _input.AStar : axis == 1 ? _input.BStar : _input.CStar)
                : (axis == 0 ? _input.A : axis == 1 ? _input.B : _input.C);
            double[] u = reciprocal
                ? (axis == 2 ? _input.BStar : _input.CStar)
                : (axis == 2 ? _input.B : _input.C);

            var z = Vector3.Normalize(new Vector3((float)d[0], (float)d[1], (float)d[2]));
            var up = new Vector3((float)u[0], (float)u[1], (float)u[2]);
            up -= Vector3.Dot(up, z) * z;
            if (up.LengthSquared() < 1e-8f) up = Math.Abs(z.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            var y = Vector3.Normalize(up - Vector3.Dot(up, z) * z);
            var x = Vector3.Cross(y, z);

            // row-vector convention: v_view = v · R, columns of R = x, y, z
            _rotation = new Matrix(
                x.X, y.X, z.X, 0,
                x.Y, y.Y, z.Y, 0,
                x.Z, y.Z, z.Z, 0,
                0, 0, 0, 1);
            _pan = Vector2.Zero;
            _frameGate.Invalidate();
        }

        private void GetMatrices(out Matrix world, out Matrix view, out Matrix proj)
        {
            float aspect = _device != null && _device.Viewport.AspectRatio > 0.001f ? _device.Viewport.AspectRatio : 1f;
            Matrix pan = Matrix.CreateTranslation(_pan.X, _pan.Y, 0);

            if (_chkPerspective.Checked)
            {
                world = _rotation * pan;
                view = Matrix.CreateLookAt(new Vector3(0, 0, 110f / _zoom), Vector3.Zero, Vector3.Up);
                proj = Matrix.CreatePerspectiveFieldOfView(MathHelper.PiOver4, aspect, 0.5f, 3000f);
            }
            else
            {
                world = _rotation * Matrix.CreateScale(_zoom) * pan;
                view = Matrix.CreateLookAt(new Vector3(0, 0, 1000f), Vector3.Zero, Vector3.Up);
                proj = Matrix.CreateOrthographic(2 * OrthoHalfHeight * aspect, 2 * OrthoHalfHeight, 1f, 3000f);
            }
        }

        #endregion

        #region Mouse

        private void Panel_MouseDown(object? sender, MouseEventArgs e)
        {
            _dragButton = e.Button;
            _lastMouse = e.Location;
            _panel.Focus();
        }

        private void Panel_MouseUp(object? sender, MouseEventArgs e) => _dragButton = MouseButtons.None;

        private void Panel_MouseMove(object? sender, MouseEventArgs e)
        {
            int dx = e.X - _lastMouse.X, dy = e.Y - _lastMouse.Y;
            _lastMouse = e.Location;

            if (_dragButton == MouseButtons.Left)
            {
                const float k = 0.008f;
                _rotation *= Matrix.CreateRotationY(dx * k) * Matrix.CreateRotationX(dy * k);
                return;
            }
            if (_dragButton == MouseButtons.Right || _dragButton == MouseButtons.Middle)
            {
                float unitsPerPixel = 2 * OrthoHalfHeight / Math.Max(1, _panel.Height);
                _pan += new Vector2(dx * unitsPerPixel, -dy * unitsPerPixel);
                return;
            }

            PickReflection(e.X, e.Y);
        }

        private void Panel_MouseWheel(object? sender, MouseEventArgs e)
        {
            _zoom *= e.Delta > 0 ? 1.15f : 1f / 1.15f;
            _zoom = Math.Clamp(_zoom, 0.2f, 12f);
        }

        /// <summary>Finds the drawn reflection under the cursor (nearest to the viewer among the hits).</summary>
        private void PickReflection(int mx, int my)
        {
            if (_result == null || _device == null || _shown.Count == 0) return;

            GetMatrices(out var world, out var view, out var proj);
            Matrix wv = world * view;
            var vp = _device.Viewport;
            float s = WorldScale;

            int best = -1;
            float bestDepth = float.MaxValue;
            for (int j = 0; j < _shown.Count; j++)
            {
                var r = _result.Reflections[_shown[j]];
                var pv = Vector3.Transform(new Vector3((float)r.X, (float)r.Y, (float)r.Z) * s, wv);
                var c = vp.Project(pv, proj, Matrix.Identity, Matrix.Identity);
                if (c.Z < 0 || c.Z > 1) continue;

                float rw = _shownRadius[j] * s * (_chkPerspective.Checked ? 1f : _zoom);
                var edge = vp.Project(pv + new Vector3(rw, 0, 0), proj, Matrix.Identity, Matrix.Identity);
                float rpx = Math.Max(5f, Math.Abs(edge.X - c.X));

                float dx = c.X - mx, dy = c.Y - my;
                if (dx * dx + dy * dy > rpx * rpx) continue;
                if (c.Z < bestDepth) { bestDepth = c.Z; best = j; }
            }

            int hover = best >= 0 ? _shown[best] : -1;
            if (hover == _hover) return;
            _hover = hover;
            _lblInfo.Text = hover >= 0 ? DescribeReflection(_result.Reflections[hover]) : "—";
            _frameGate.Invalidate();
        }

        private string DescribeReflection(ReciprocalReflection r)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.AppendLine(string.Format(inv, "h k l = {0} {1} {2}{3}", r.H, r.K, r.L, r.Absent ? "  (systematically absent)" : ""));
            sb.AppendLine(string.Format(inv, "d = {0:0.####} Å, sinθ/λ = {1:0.####} Å⁻¹", r.D, r.SinThetaOverLambda));
            sb.AppendLine(string.Format(inv, "Multiplicity (Laue group): {0}", r.Multiplicity));
            if (_result != null && _result.HasModel && !r.Absent)
                sb.AppendLine(string.Format(inv, "|F_calc| = {0:0.##}, I_calc = {1:0.##}", r.Fcalc, r.Icalc));
            if (r.HasObs)
            {
                sb.AppendLine(string.Format(inv, "F²obs = {0:0.##} ± {1:0.##} ({2} meas.)", r.Iobs, r.SigmaObs, r.NObs));
                if (r.SigmaObs > 0)
                {
                    sb.Append(string.Format(inv, "I/σ = {0:0.#}", r.Iobs / r.SigmaObs));
                    if (_result != null && _result.HasModel && !r.Absent)
                        sb.Append(string.Format(inv, ", (F²obs − k·F²calc)/σ = {0:0.#}",
                            (r.Iobs - _result.Scale * r.Icalc) / r.SigmaObs));
                    sb.AppendLine();
                }
            }
            return sb.ToString();
        }

        #endregion

        #region Graphics

        private void InitializeGraphics()
        {
            if (_deviceReady) return;
            try
            {
                int w = Math.Max(_panel.Width, 1), h = Math.Max(_panel.Height, 1);
                var pp = new PresentationParameters
                {
                    IsFullScreen = false,
                    BackBufferWidth = w,
                    BackBufferHeight = h,
                    BackBufferFormat = SurfaceFormat.Color,
                    DepthStencilFormat = DepthFormat.Depth24Stencil8,
                    DeviceWindowHandle = _panel.Handle,
                    PresentationInterval = PresentInterval.Immediate,
                    MultiSampleCount = 4
                };
                _device = new GraphicsDevice(GraphicsAdapter.DefaultAdapter, GraphicsProfile.Reach, pp);

                var f = Flags.Instance;
                _litEffect = new BasicEffect(_device)
                {
                    VertexColorEnabled = true,
                    LightingEnabled = true,
                    PreferPerPixelLighting = false,
                    AmbientLightColor = Vector3.One * Math.Max(0.25f, f.AmbientIntensity),
                    DiffuseColor = Vector3.One,
                    SpecularColor = f.SpecularColor * 0.4f,
                    SpecularPower = f.SpecularPower
                };
                _litEffect.DirectionalLight0.Enabled = true;
                _litEffect.DirectionalLight0.Direction = Vector3.Normalize(new Vector3(-0.4f, -0.6f, -1f));
                _litEffect.DirectionalLight0.DiffuseColor = Vector3.One * f.DiffuseIntensity;
                _litEffect.DirectionalLight0.SpecularColor = f.SpecularColor * 0.4f;

                _lineEffect = new BasicEffect(_device) { VertexColorEnabled = true, LightingEnabled = false };
                _spriteBatch = new SpriteBatch(_device);
                LoadSpriteFont();

                _deviceReady = true;
                ResetView();
                RebuildScene();
            }
            catch (Exception ex)
            {
                ProgressReporter.Log("[Reciprocal] graphics init error: " + ex.Message, GdiColor.Red);
                MessageBox.Show(this, "Graphics init error: " + ex.Message, "Reciprocal Lattice",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadSpriteFont()
        {
            if (_device == null) return;
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? baseDir;
                string? contentPath = new[]
                {
                    Path.Combine(baseDir, "Content"), Path.Combine(exeDir, "Content"),
                    Path.Combine(baseDir, "..", "..", "..", "Content"), Path.Combine(exeDir, "..", "..", "..", "Content")
                }.FirstOrDefault(p => File.Exists(Path.Combine(p, "SpriteFont.xnb")));
                if (contentPath == null) return;

                var services = new ServiceContainer();
                services.AddService<IGraphicsDeviceService>(new SimpleGraphicsDeviceService(_device));
                _content = new ContentManager(services, Path.GetFullPath(contentPath));
                _spriteFont = _content.Load<SpriteFont>("SpriteFont");
            }
            catch (Exception ex)
            {
                ProgressReporter.Log("[Reciprocal] SpriteFont not loaded: " + ex.Message, GdiColor.Orange);
                _spriteFont = null;
            }
        }

        private void RenderFrame()
        {
            if (_disposed || !_deviceReady || _device == null || _device.IsDisposed) return;
            if (!_panel.IsHandleCreated || !_panel.Visible) return;

            try
            {
                var pp = _device.PresentationParameters;
                if (_panel.Width > 4 && _panel.Height > 4 &&
                    (Math.Abs(pp.BackBufferWidth - _panel.Width) > 4 || Math.Abs(pp.BackBufferHeight - _panel.Height) > 4))
                {
                    pp.BackBufferWidth = _panel.Width;
                    pp.BackBufferHeight = _panel.Height;
                    _device.Reset(pp);
                }

                _device.Clear(Flags.Instance.color1);
                if (_result == null || _litEffect == null || _lineEffect == null) { _device.Present(); return; }

                GetMatrices(out var world, out var view, out var proj);

                // opaque spheres
                _device.BlendState = BlendState.Opaque;
                _device.DepthStencilState = DepthStencilState.Default;
                _device.RasterizerState = RasterizerState.CullNone;   // winding-independent; depth test keeps the front
                _litEffect.World = world; _litEffect.View = view; _litEffect.Projection = proj;
                _litEffect.Alpha = 1f;
                DrawChunks(_sphereChunks, _litEffect);

                // lines (axes, Brillouin-zone edges)
                _lineEffect.World = world; _lineEffect.View = view; _lineEffect.Projection = proj;
                if (_lineVB != null && _lineVerts > 0)
                {
                    _device.SetVertexBuffer(_lineVB);
                    foreach (var pass in _lineEffect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0, _lineVerts / 2);
                    }
                }

                // translucent: error shells and zone faces (no depth writes)
                _device.BlendState = BlendState.AlphaBlend;
                _device.DepthStencilState = DepthStencilState.DepthRead;
                _device.RasterizerState = RasterizerState.CullNone;
                DrawChunks(_shellChunks, _litEffect);
                if (_bzFaceVB != null && _bzFaceTris > 0)
                {
                    _device.SetVertexBuffer(_bzFaceVB);
                    foreach (var pass in _lineEffect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.TriangleList, 0, _bzFaceTris);
                    }
                }

                DrawLabels(world, view, proj);

                _device.BlendState = BlendState.Opaque;
                _device.DepthStencilState = DepthStencilState.Default;
                _device.Present();
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine("[Reciprocal] render error: " + ex.Message);
            }
        }

        private void DrawChunks(List<(VertexBuffer Vb, IndexBuffer Ib, int Verts, int Tris)> chunks, BasicEffect effect)
        {
            if (_device == null) return;
            foreach (var (vb, ib, verts, tris) in chunks)
            {
                _device.SetVertexBuffer(vb);
                _device.Indices = ib;
                foreach (var pass in effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    _device.DrawIndexedPrimitives(PrimitiveType.TriangleList, 0, 0, tris);
                }
            }
        }

        private void DrawLabels(Matrix world, Matrix view, Matrix proj)
        {
            if (_spriteBatch == null || _spriteFont == null || _device == null || _result == null) return;

            var vp = _device.Viewport;
            var f = Flags.Instance;
            Color textColor = f.LabelColor;
            float scale = Math.Max(0.3f, f.LabelScale) * 0.8f;
            float s = WorldScale;

            var labels = new List<(Vector3 P, string Text, Color C)>();
            if (_chkAxes.Checked)
            {
                var axes = new[] { (_result.AStar, "a*", Color.Red), (_result.BStar, "b*", new Color(0, 160, 0)), (_result.CStar, "c*", Color.Blue) };
                foreach (var (v, t, c) in axes)
                    labels.Add((Vector3.Normalize(new Vector3((float)v[0], (float)v[1], (float)v[2])) * SceneRadius * 1.2f, t, c));
            }

            bool many = _shown.Count > 300;
            for (int j = 0; j < _shown.Count; j++)
            {
                int i = _shown[j];
                bool hovered = i == _hover;
                if (!hovered && (!_chkLabels.Checked || many)) continue;
                var r = _result.Reflections[i];
                string text = string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}", r.H, r.K, r.L);
                labels.Add((new Vector3((float)r.X, (float)r.Y, (float)r.Z) * s, text, hovered ? Color.OrangeRed : textColor));
            }
            if (labels.Count == 0) return;

            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
            try
            {
                foreach (var (p, text, c) in labels)
                {
                    var sp = vp.Project(p, proj, view, world);
                    if (sp.Z < 0 || sp.Z > 1) continue;
                    if (!FontHasAll(text)) continue;
                    var size = _spriteFont.MeasureString(text) * scale;
                    _spriteBatch.DrawString(_spriteFont, text, new Vector2(sp.X - size.X / 2, sp.Y - size.Y - 4),
                        c, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
                }
            }
            finally
            {
                _spriteBatch.End();
            }
        }

        private HashSet<char>? _fontChars;
        private bool FontHasAll(string text)
        {
            if (_spriteFont == null) return false;
            _fontChars ??= new HashSet<char>(_spriteFont.Characters);
            foreach (char ch in text) if (!_fontChars.Contains(ch)) return false;
            return true;
        }

        #endregion

        #region Cleanup

        private static GdiColor XnaToGdi(Color c) => GdiColor.FromArgb(c.A, c.R, c.G, c.B);

        private void CleanupAll()
        {
            _disposed = true;
            _cts?.Cancel();
            _timer?.Stop();
            _timer?.Dispose();
            _timer = null;

            foreach (var c in _sphereChunks) { c.Vb.Dispose(); c.Ib.Dispose(); }
            foreach (var c in _shellChunks) { c.Vb.Dispose(); c.Ib.Dispose(); }
            _sphereChunks.Clear();
            _shellChunks.Clear();
            _lineVB?.Dispose();
            _bzFaceVB?.Dispose();
            _spriteBatch?.Dispose();
            _content?.Dispose();
            _litEffect?.Dispose();
            _lineEffect?.Dispose();
            if (_device != null && !_device.IsDisposed) _device.Dispose();
            _device = null;
            _deviceReady = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _timer?.Stop();
            _cts?.Cancel();
            base.OnFormClosing(e);
        }

        #endregion
    }
}
