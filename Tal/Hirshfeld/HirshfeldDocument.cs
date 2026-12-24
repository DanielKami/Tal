// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Hirshfeld surface module: HirshfeldDocument.

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Content;
using Microsoft.Xna.Framework.Graphics;
using System.Reflection.Metadata;
using Tal.DrawMethods;
using Tal.Hirshfeld.Sto;
using Tal.Utils;
using WeifenLuo.WinFormsUI.Docking;
using Color = Microsoft.Xna.Framework.Color;
using GdiColor = System.Drawing.Color;

namespace Tal.Hirshfeld
{
    public partial class HirshfeldDocument : DockContent
    {
        #region Graphics fields

        private GraphicsDevice _device;
        private BasicEffect _effect;
        private BasicEffect _atomEffect;
        private BasicEffect _surfaceEffect;
        private Effect _hirshfeldSurfaceEffect;

        private Camera _camera;
        private SpriteBatch _spriteBatch;
        private SpriteFont _spriteFont;
        private ContentManager _content;
        private Texture2D _pixelTexture;

        private System.Windows.Forms.Timer _timer;
        private readonly FrameGate _frameGate = new FrameGate();
        private bool _deviceReady = false;
        private bool _disposed = false;

        private VertexBuffer _surfaceVB;
        private int _surfaceVertCount;

        private IndexBuffer _surfaceIBOpaque;
        private IndexBuffer _surfaceIBTransparent;
        private int _surfaceIndexCount;

        private VertexPositionNormalColor4[] _surfaceVertexDataCache;

        private VertexBuffer _wireframeVB;
        private int _wireframeVertCount;

        private VertexBuffer _axesVB;
        private int _axesVertCount;

        private VertexBuffer _cellVB;
        private int _cellVertCount;

        private Model _smallBall;
        private Model _bigBall;
        private Model _smallRod;

        private Matrix[] _smallBallTransforms;
        private Matrix[] _bigBallTransforms;
        private Matrix[] _smallRodTransforms;

        private ModelMesh[] _smallBallMeshes;
        private ModelMesh[] _bigBallMeshes;
        private ModelMesh[] _smallRodMeshes;

        private Matrix _lastSortMatrix = Matrix.Identity;
        private (int index, float z)[] _zDepthCache;
        private bool _sortDirty = true;

        private int[] _sortedIndices;
        private bool _indicesSorted = false;

        private float _lastSortYaw = 0f;
        private float _lastSortPitch = 0f;
        private const float SORT_ANGLE_THRESHOLD_DEG = 5f;

        private DepthStencilState _depthReadNoWrite;
        private DepthStencilState _depthDefaultWrite;

        #endregion

        #region Application state

        private HirshfeldSurface _surface;
        private Molecule _molecule;
        private int _targetMolId = 0;

        // Target molecule of the surface the current view was set up for (-1: none). A new surface of the
        // same molecule keeps the orientation the user chose — also while it was being calculated.
        private int _viewMolId = -1;

        private float _sceneScale = 1.0f;
        private float _zoomFactor = 1.0f;

        private byte _alphaValue = 200;
        private bool _showMesh = true;
        private bool _showWireframe = false;
        private bool _showMolecule = true;
        private bool _showAxes = false;
        private bool _showCell = false;

        private HirshfeldPropertyMode _propertyMode = HirshfeldPropertyMode.DNorm;
        private bool _dirtyVertexColors = true;

        // ⭐ Pre-blur REMOVED — always disabled (blur = 0).
        // Fields _blurLevel i BLUR_MAX removed.

        // ⭐ d_norm scale — controls Flags.HirshfeldDNormScale
        private float _dNormScaleFactor = 1.0f;
        private const float DNORM_SCALE_MIN = 0.2f;
        private const float DNORM_SCALE_MAX = 3.0f;

        // ⭐ White band REMOVED — always 0. Pole _whiteBandFactor removed.

        // ⭐ Used by the DE/DI palettes
        // d_e / d_i colour range of the current surface (1st and 99th percentile), since 3.7.8
        private float[] _rangeDe, _rangeDi;
        private float _deLo = 0.8f, _deHi = 2.6f, _diLo = 0.8f, _diHi = 2.6f;

        private CancellationTokenSource _cts;
        private bool _isGenerating = false;

        // ⭐ Advanced panel — stan
        private bool _advancedVisible = false;

        private HirshfeldFingerprintWindow _fingerprintWindow;

        private Vector3 _lastMoleculeShift = new Vector3(float.NaN, float.NaN, float.NaN);

        private (int binDe, int binDi)[] _vertexBins;
        private (int binDe, int binDi) _highlightedBin = (-1, -1);

        /// <summary>Centres (surface coordinates) of the patches of the highlighted fingerprint bin - a ring is drawn around each.</summary>
        private readonly List<Vector3> _highlightCenters = new List<Vector3>();

        private HirshfeldAtomDistanceDiagnostics _lastDiagnostics;

        private HashSet<string> _activeContactFilter;
        private string[] _contactTypes;

        #endregion

        #region Debug helpers

        private static void LogInfo(string msg) => ProgressReporter.Log(msg, GdiColor.White);
        private static void LogWarn(string msg) => ProgressReporter.Log(msg, GdiColor.Orange);
        private static void LogError(string msg) => ProgressReporter.Log(msg, GdiColor.Red);
        private static void LogSuccess(string msg) => ProgressReporter.Log(msg, GdiColor.LightGreen);

        private static GdiColor XnaToGdi(Color c) => GdiColor.FromArgb(c.A, c.R, c.G, c.B);

        #endregion

        #region d_norm definition

        private System.Windows.Forms.Label _lblDNormMode;
        private System.Windows.Forms.ComboBox _cmbDNormMode;

        /// <summary>
        /// Adds the "d_norm definition" selector: soft-min over the 8 nearest atoms on each side (smooth,
        /// default) or the nearest atoms only (CrystalExplorer). Both are computed with the surface, so
        /// switching only recolours it. Since 3.7.8 it sits at the top of the Advanced settings (hidden with
        /// them) and its caption sizes itself, so it no longer overlaps the list at higher display scaling.
        /// </summary>
        private void CreateDNormModeSelector()
        {
            var title = new System.Windows.Forms.Label
            {
                AutoSize = true,
                Font = _cmbPropertyMode.Font,
                Margin = new System.Windows.Forms.Padding(3, 8, 3, 2),
                Name = "_lblDNormModeTitle",
                Text = "d_norm definition:"
            };

            var cmb = new System.Windows.Forms.ComboBox
            {
                DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList,
                Font = _cmbPropertyMode.Font,
                FormattingEnabled = true,
                Margin = new System.Windows.Forms.Padding(3, 0, 3, 6),
                Name = "_cmbDNormMode",
                Width = _cmbPropertyMode.Width
            };
            _lblDNormMode = title;
            _cmbDNormMode = cmb;
            cmb.Items.AddRange(new object[]
            {
                "Soft-min, 8 nearest atoms (current, default)",
                "Nearest atoms (CrystalExplorer)"
            });
            cmb.SelectedIndex = Flags.Instance.HirshfeldDNormMode == 1 ? 1 : 0;

            int at = _controls.Controls.GetChildIndex(_lblDensityModelTitle);
            _controls.Controls.Add(title);
            _controls.Controls.SetChildIndex(title, at);
            _controls.Controls.Add(cmb);
            _controls.Controls.SetChildIndex(cmb, at + 1);

            var tip = new System.Windows.Forms.ToolTip();
            Disposed += (s, e) => tip.Dispose();
            tip.SetToolTip(cmb,
                "Soft-min: exponentially weighted mean of (d − r_vdW)/r_vdW over the 8 nearest atoms on each side — smooth, no steps.\n" +
                "Nearest atoms: (d_i − r_i)/r_i + (d_e − r_e)/r_e for the nearest inner and outer atom, as in CrystalExplorer;\n" +
                "where the nearest atom changes, the two values are blended over ≈ 0.15 Å (no steps).");

            cmb.SelectedIndexChanged += (s, e) =>
            {
                int mode = cmb.SelectedIndex == 1 ? 1 : 0;
                if (Flags.Instance.HirshfeldDNormMode == mode) return;
                Flags.Instance.HirshfeldDNormMode = mode;

                if (_surface != null && _surface.SelectDNorm(mode))
                    _dirtyVertexColors = true;
            };
        }

        #endregion

        #region Colour map and legend

        private string _chargeModelName = "SQE";
        private bool _showLegend = true;

        /// <summary>
        /// Adds the "Colour map" list (one colour scale for every property) and the "Legend" check box
        /// below the property list (since 3.7.8).
        /// </summary>
        private void CreateColorMapSelector()
        {
            // captions size themselves (AutoSize), with a gap below the list above: a fixed 15 px label was
            // overlapped by the list at display scaling above 100 %
            var title = new System.Windows.Forms.Label
            {
                AutoSize = true,
                Font = _cmbPropertyMode.Font,
                Margin = new System.Windows.Forms.Padding(3, 8, 3, 2),
                Name = "_lblColorMapTitle",
                Text = "Colour map:"
            };
            var cmb = new System.Windows.Forms.ComboBox
            {
                DropDownStyle = System.Windows.Forms.ComboBoxStyle.DropDownList,
                Font = _cmbPropertyMode.Font,
                FormattingEnabled = true,
                Margin = new System.Windows.Forms.Padding(3, 0, 3, 2),
                Name = "_cmbColorMap",
                Width = _cmbPropertyMode.Width
            };
            cmb.Items.AddRange(new object[]
            {
                "Red – white – blue (low → high)",
                "Green – yellow – red (low → high)",
                "Rainbow: red – yellow – green – blue"
            });
            cmb.SelectedIndex = Math.Clamp(Flags.Instance.HirshfeldColorMap, 0, cmb.Items.Count - 1);
            var chk = new System.Windows.Forms.CheckBox
            {
                AutoSize = true,
                Checked = _showLegend,
                Font = _cmbPropertyMode.Font,
                Margin = new System.Windows.Forms.Padding(3, 0, 3, 6),
                Name = "_chkLegend",
                Text = "Show colour legend in the view"
            };

            int at = _controls.Controls.GetChildIndex(_cmbPropertyMode) + 1;
            _controls.Controls.Add(title);
            _controls.Controls.SetChildIndex(title, at);
            _controls.Controls.Add(cmb);
            _controls.Controls.SetChildIndex(cmb, at + 1);
            _controls.Controls.Add(chk);
            _controls.Controls.SetChildIndex(chk, at + 2);

            cmb.SelectedIndexChanged += (s, e) =>
            {
                Flags.Instance.HirshfeldColorMap = cmb.SelectedIndex;
                _dirtyVertexColors = true;
            };
            chk.CheckedChanged += (s, e) => _showLegend = chk.Checked;
        }

        /// <summary>
        /// Colour of a normalised value u (0 = low end, 1 = high end of the property scale) in the colour map
        /// chosen in the window: red–white–blue, green–yellow–red or rainbow red → blue.
        /// </summary>
        private static void MapColor(float u, out byte r, out byte g, out byte b)
        {
            u = Math.Clamp(u, 0f, 1f);
            switch (Flags.Instance.HirshfeldColorMap)
            {
                case 1:   // green (0, 200, 0) → yellow → red
                    if (u < 0.5f)
                    {
                        float t = (0.5f - u) * 2f;
                        r = (byte)(255 * (1f - t)); g = (byte)(255 - 55 * t); b = 0;
                    }
                    else
                    {
                        float t = (u - 0.5f) * 2f;
                        r = 255; g = (byte)(255 * (1f - t)); b = 0;
                    }
                    break;
                case 2:
                    RainbowRedToBlue(u, out r, out g, out b);
                    break;
                default:  // red → white → blue
                    if (u < 0.5f)
                    {
                        float t = (0.5f - u) * 2f;
                        r = 255; g = (byte)(255 * (1f - t)); b = (byte)(255 * (1f - t));
                    }
                    else
                    {
                        float t = (u - 0.5f) * 2f;
                        r = (byte)(255 * (1f - t)); g = (byte)(255 * (1f - t)); b = 255;
                    }
                    break;
            }
        }

        /// <summary>
        /// Scale of the current property: the values at the low and high end (u = 0 and 1), the title and the
        /// meaning of both ends, for the colours and for the legend. False for the base colour.
        /// </summary>
        private bool GetPropertyScale(out float lo, out float hi, out string title, out string loNote, out string hiNote)
        {
            lo = 0f; hi = 1f; title = ""; loNote = ""; hiNote = "";
            if (_surface == null) return false;
            switch (_propertyMode)
            {
                case HirshfeldPropertyMode.DNorm:
                    {
                        float s = Math.Max(1e-4f, Math.Min(Flags.Instance.HirshfeldDNormScale, Flags.Instance.HirshfeldDNormColorClamp));
                        lo = -s; hi = s;
                        title = Flags.Instance.HirshfeldDNormMode == 1 ? "d_norm (nearest atoms)" : "d_norm";
                        loNote = "shorter than vdW"; hiNote = "longer than vdW";
                        return true;
                    }
                case HirshfeldPropertyMode.DE:
                case HirshfeldPropertyMode.DI:
                    {
                        EnsureDistanceRanges();
                        bool de = _propertyMode == HirshfeldPropertyMode.DE;
                        lo = de ? _deLo : _diLo; hi = de ? _deHi : _diHi;
                        if (hi - lo < 1e-3f) { lo -= 0.1f; hi += 0.1f; }
                        title = de ? "d_e (A)" : "d_i (A)";
                        loNote = "short"; hiNote = "long";
                        return true;
                    }
                case HirshfeldPropertyMode.Esp:
                    {
                        float range = MathF.Max(MathF.Abs(_surface.EspMin), MathF.Abs(_surface.EspMax));
                        if (range < 1e-6f) range = 0.05f;
                        lo = -range; hi = range;
                        title = $"ESP (au) of {_chargeModelName} charges{StaleModelNote()}";
                        loNote = "negative"; hiNote = "positive";
                        return true;
                    }
                case HirshfeldPropertyMode.Charge:
                    {
                        float half = MathF.Max(MathF.Abs(_surface.ChargeMin), MathF.Abs(_surface.ChargeMax));
                        if (half < 1e-4f) half = 0.5f;
                        lo = -half; hi = half;
                        title = $"Charge (e), {_chargeModelName}{StaleModelNote()}";
                        loNote = "negative"; hiNote = "positive";
                        return true;
                    }
                case HirshfeldPropertyMode.Hydrophobicity:
                    {
                        float half = MathF.Max(MathF.Abs(_surface.HydrophobicityMin), MathF.Abs(_surface.HydrophobicityMax));
                        if (half < 1e-4f) half = 0.5f;
                        lo = -half; hi = half;
                        title = "Hydrophobicity";
                        loNote = "hydrophilic"; hiNote = "hydrophobic";
                        return true;
                    }
                default:
                    return false;
            }
        }

        /// <summary>
        /// The charges of a surface are those of the model selected when it was generated; after the model is
        /// changed the legend says so until the surface is generated again (3.8.3).
        /// </summary>
        private string StaleModelNote()
        {
            string now = Molecule.SelectedChargeMethod == Molecule.ChargeMethod.SQE ? "SQE" : "Gasteiger";
            return now == _chargeModelName ? "" : $" (model is now {now}: Generate again)";
        }

        /// <summary>
        /// Direction of the colour map for signed properties (3.8.3): ESP, charge and hydrophobicity are drawn
        /// with negative values blue and positive values red, as the cavity property maps of TAL, in the maps
        /// red–white–blue and rainbow (the map is read from the high end). d_norm, d_e and d_i keep the order
        /// of the map (d_norm: short contacts red), and green–yellow–red is never reversed.
        /// </summary>
        private float OrientU(float u)
        {
            bool signed = _propertyMode == HirshfeldPropertyMode.Esp
                       || _propertyMode == HirshfeldPropertyMode.Charge
                       || _propertyMode == HirshfeldPropertyMode.Hydrophobicity;
            return signed && Flags.Instance.HirshfeldColorMap != 1 ? 1f - u : u;
        }

        /// <summary>Value of the current property at a vertex (NaN when there is none).</summary>
        private float PropertyValue(int i)
        {
            static float At(float[] a, int k) => a != null && k < a.Length ? a[k] : float.NaN;
            return _propertyMode switch
            {
                HirshfeldPropertyMode.DNorm => At(_surface.DNorm, i),
                HirshfeldPropertyMode.DE => At(_surface.DE, i),
                HirshfeldPropertyMode.DI => At(_surface.DI, i),
                HirshfeldPropertyMode.Esp => At(_surface.Esp, i),
                HirshfeldPropertyMode.Charge => At(_surface.Charge, i),
                HirshfeldPropertyMode.Hydrophobicity => At(_surface.Hydrophobicity, i),
                _ => float.NaN
            };
        }

        /// <summary>
        /// Colour legend in the lower right corner of the view (since 3.7.8), as the colour scale of the main
        /// structure window: title, gradient of the chosen colour map, values of both ends and the middle, and
        /// the meaning of the ends.
        /// </summary>
        private void DrawColorLegend()
        {
            if (!_showLegend || !_showMesh || _spriteBatch == null || _spriteFont == null || _pixelTexture == null) return;
            if (!GetPropertyScale(out float lo, out float hi, out string title, out string loNote, out string hiNote)) return;

            var vp = _device.Viewport;
            // text about 1/38 of the view height (22 px in a 840 px view, 18 … 34 px); until 3.8.3 a fixed 15 px
            float textPx = Math.Clamp(vp.Height / 38f, 18f, 34f);
            float scale = textPx / Math.Max(1f, _spriteFont.LineSpacing);
            float small = scale * 0.85f;
            int barW = (int)Math.Clamp(vp.Width * 0.32f, 220f, 460f);
            int barH = (int)(textPx * 1.1f);
            int pad = (int)(textPx * 0.6f);
            float lineH = _spriteFont.LineSpacing * scale;
            float smallH = _spriteFont.LineSpacing * small;

            int x = vp.Width - barW - pad - 16;
            int panelH = (int)(pad + lineH + 4 + barH + 4 + lineH + smallH + pad);
            int top = vp.Height - panelH - 16;
            int barY = (int)(top + pad + lineH + 4);

            string F(float v) => Math.Abs(hi - lo) < 0.05f
                ? v.ToString("+0.0000;-0.0000;0", System.Globalization.CultureInfo.InvariantCulture)
                : v.ToString("+0.00;-0.00;0", System.Globalization.CultureInfo.InvariantCulture);
            bool symmetric = Math.Abs(lo + hi) < 1e-6f;
            string loText = symmetric ? F(lo) : lo.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            string hiText = symmetric ? F(hi) : hi.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);
            string midText = symmetric ? "0" : (0.5f * (lo + hi)).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            try
            {
                _spriteBatch.Draw(_pixelTexture, new Microsoft.Xna.Framework.Rectangle(x - pad, top, barW + 2 * pad, panelH), new Color(0, 0, 0, 150));

                const int segments = 64;
                for (int i = 0; i < segments; i++)
                {
                    int x0 = x + barW * i / segments, x1 = x + barW * (i + 1) / segments;
                    MapColor(OrientU((i + 0.5f) / segments), out byte r, out byte g, out byte b);
                    _spriteBatch.Draw(_pixelTexture, new Microsoft.Xna.Framework.Rectangle(x0, barY, Math.Max(1, x1 - x0), barH), new Color(r, g, b));
                }
                var edge = new Color(255, 255, 255, 200);
                _spriteBatch.Draw(_pixelTexture, new Microsoft.Xna.Framework.Rectangle(x, barY - 1, barW, 1), edge);
                _spriteBatch.Draw(_pixelTexture, new Microsoft.Xna.Framework.Rectangle(x, barY + barH, barW, 1), edge);
                _spriteBatch.Draw(_pixelTexture, new Microsoft.Xna.Framework.Rectangle(x - 1, barY - 1, 1, barH + 2), edge);
                _spriteBatch.Draw(_pixelTexture, new Microsoft.Xna.Framework.Rectangle(x + barW, barY - 1, 1, barH + 2), edge);

                void DrawLabel(string t, float px, float py, float sc, float align)
                {
                    t = FontSafe(t);
                    if (t.Length == 0) return;
                    var size = _spriteFont.MeasureString(t) * sc;
                    _spriteBatch.DrawString(_spriteFont, t, new Vector2(px - size.X * align, py), Color.White,
                        0f, Vector2.Zero, sc, SpriteEffects.None, 0f);
                }

                DrawLabel(title, x + barW / 2f, top + pad, scale, 0.5f);
                float labelY = barY + barH + 4;
                DrawLabel(loText, x, labelY, scale, 0f);
                DrawLabel(midText, x + barW / 2f, labelY, scale, 0.5f);
                DrawLabel(hiText, x + barW, labelY, scale, 1f);
                DrawLabel(loNote, x, labelY + lineH, small, 0f);
                DrawLabel(hiNote, x + barW, labelY + lineH, small, 1f);
            }
            finally
            {
                _spriteBatch.End();
                _device.DepthStencilState = _depthDefaultWrite;
                _device.BlendState = BlendState.Opaque;
            }
        }

        /// <summary>Replaces characters missing in the sprite font (e.g. −, Å) by plain ones.</summary>
        private string FontSafe(string text)
        {
            if (_spriteFont == null || string.IsNullOrEmpty(text)) return text ?? "";
            var chars = _spriteFont.Characters;
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (chars.Contains(c)) { sb.Append(c); continue; }
                sb.Append(c switch { '−' => '-', 'Å' => 'A', '–' => '-', '→' => '>', _ => '?' });
            }
            return sb.ToString();
        }

        #endregion

        #region Constructor

        public HirshfeldDocument(string title = "Hirshfeld Surface")
        {
            InitializeComponent();

            EnsureDefaults();

            Text = title;

            BackColor = XnaToGdi(Flags.Instance.color1);
            _panel.BackColor = XnaToGdi(Flags.Instance.color1);

            _panel.HandleCreated += (s, e) =>
            {
                if (!_deviceReady) InitializeGraphics();

                if (_lblTransparencyValue != null && _trackTransparency != null)
                    _lblTransparencyValue.Text = $"{_trackTransparency.Value} / 255";

                // ── d_norm scale ──
                if (_lblDNormScaleValue != null && _trackDNormScale != null)
                {
                    float v = Math.Clamp(Flags.Instance.HirshfeldDNormScale,
                                         DNORM_SCALE_MIN, DNORM_SCALE_MAX);

                    float t = (v - DNORM_SCALE_MIN) / (DNORM_SCALE_MAX - DNORM_SCALE_MIN);
                    _trackDNormScale.Value = (int)Math.Clamp(t * 100f, 0, 100);

                    _dNormScaleFactor = v;
                    _lblDNormScaleValue.Text = $"{_dNormScaleFactor:F2}×";
                }
            };

            _panel.MouseDown += Panel_MouseDown;
            _panel.MouseMove += Panel_MouseMove;
            _panel.MouseUp += Panel_MouseUp;
            _panel.MouseWheel += Panel_MouseWheel;

            _btnUseSelection.Click += (s, e) => UseCurrentSelection();
            _btnGenerate.Click += async (s, e) => await GenerateAsync();
            _btnClear.Click += (s, e) => ClearSurface();
            _btnSavePly.Click += (s, e) => SavePly();
            _btnExportPng.Click += (s, e) => SavePng();
            CreatePovButton();   // "Save POV-Ray (.pov)" under "Save png" (3.8.3)
            Tal.Forms.ChargeModelSwitch.Changed += OnChargeModelSwitched;
            Disposed += (s, e) => Tal.Forms.ChargeModelSwitch.Changed -= OnChargeModelSwitched;
            _btnFingerprint.Click += (s, e) => ShowFingerprintWindow();
            _btnShowDiagnostics.Click += (s, e) => OpenDiagnosticsInDebugWindow();

            _numVoxelSize.ValueChanged += (s, e) => { };
            _numMargin.ValueChanged += (s, e) => { };

            _cmbPropertyMode.SelectedIndexChanged += (s, e) =>
            {
                int index = _cmbPropertyMode.SelectedIndex;
                if (index < 0 || index >= PropertyListOrder.Length) return;
                _propertyMode = PropertyListOrder[index];
                _dirtyVertexColors = true;
            };

            _trackTransparency.Scroll += (s, e) =>
            {
                byte newAlpha = (byte)_trackTransparency.Value;
                bool wasTransparent = _alphaValue < 240;
                bool nowTransparent = newAlpha < 240;

                _alphaValue = newAlpha;
                _lblTransparencyValue.Text = $"{_alphaValue} / 255";
                _dirtyVertexColors = true;

                if (wasTransparent != nowTransparent)
                {
                    _indicesSorted = false;
                }
            };

            // ⭐ d_norm scale
            _trackDNormScale.Scroll += (s, e) =>
            {
                float t = _trackDNormScale.Value / 100f;
                _dNormScaleFactor = DNORM_SCALE_MIN
                                  + t * (DNORM_SCALE_MAX - DNORM_SCALE_MIN);

                Flags.Instance.HirshfeldDNormScale = _dNormScaleFactor;
                _lblDNormScaleValue.Text = $"{_dNormScaleFactor:F2}×";

                _dirtyVertexColors = true;
            };

            // ⭐ White band REMOVED — _trackWhiteBand no longer exists

            CreateDNormModeSelector();
            CreateColorMapSelector();
            UpdatePropertyModeLabels();

            // ⭐ Advanced settings: the density settings (model, voxel size, sigma multiplier, iso level,
            // grid margin, density mode — defaults: spherical, 0.10 Å, 1.00, 0.50, 3.0 Å, STO) and the
            // STO table panel are hidden until "Advanced settings" is ticked (since 3.7.6).
            var advancedControls = new System.Windows.Forms.Control[]
            {
                _lblDNormMode, _cmbDNormMode,
                _lblDensityModelTitle, _cmbDensityModel,
                _lblVoxelSizeTitle, _numVoxelSize,
                _lblSigmaMultTitle, _numSigmaMult,
                _lblIsoLevelTitle, _numIsoLevel,
                _lblMarginTitle, _numMargin,
                _lblDensityModeTitle, _cmbDensityMode,
                _pnlAdvanced
            };
            foreach (var c in advancedControls)
                c.Visible = _advancedVisible;

            _chkAdvanced.CheckedChanged += (s, e) =>
            {
                _advancedVisible = _chkAdvanced.Checked;
                _controls.SuspendLayout();
                foreach (var c in advancedControls)
                    c.Visible = _advancedVisible;
                _controls.ResumeLayout(true);

                // ⭐ Refresh system FlowLayoutPanel
                if (_advancedVisible)
                    _controls.ScrollControlIntoView(_pnlAdvanced);
            };

            // Load the current STO values into the Advanced controls
            _numAdvStep.Value = Math.Clamp(
                (decimal)StoDensityLut.DefaultStep,
                _numAdvStep.Minimum, _numAdvStep.Maximum);

            _numAdvExpCutoff.Value = Math.Clamp(
                (decimal)StoDensityLut.ExpCutoff,
                _numAdvExpCutoff.Minimum, _numAdvExpCutoff.Maximum);

            _numAdvMaxRMax.Value = Math.Clamp(
                (decimal)StoDensityLut.MaxRMax,
                _numAdvMaxRMax.Minimum, _numAdvMaxRMax.Maximum);

            _btnAdvRebuild.Click += async (s, e) => await RebuildLutAndRegenerateAsync();

            _chkShowMesh.CheckedChanged += (s, e) => _showMesh = _chkShowMesh.Checked;
            _chkShowWireframe.CheckedChanged += (s, e) =>
            {
                _showWireframe = _chkShowWireframe.Checked;
                RebuildWireframeBuffer();
            };
            _chkShowMolecule.CheckedChanged += (s, e) =>
            {
                _showMolecule = _chkShowMolecule.Checked;
                _sortDirty = true;
            };
            _chkShowAxes.CheckedChanged += (s, e) =>
            {
                _showAxes = _chkShowAxes.Checked;
                RebuildAxesBuffer();
            };
            _chkShowCell.CheckedChanged += (s, e) =>
            {
                _showCell = _chkShowCell.Checked;
                RebuildCellBuffer();
            };

            KeyPreview = true;
            KeyDown += (s, e) =>
            {
                if (e.Control && e.KeyCode == Keys.S)
                {
                    SavePng();
                    e.Handled = true;
                }
            };

            _timer = new System.Windows.Forms.Timer { Interval = 33 };
            _timer.Tick += (s, e) =>
            {
                // idle frame skipping (see FrameGate): no full redraw every 33 ms when nothing changed
                if (!_frameGate.NeedsFrame(_panel, _camera)) return;
                RenderFrame();
                _frameGate.FrameDone(_panel, _camera);
            };
            _timer.Start();

            Disposed += (s, e) => CleanupAll();
        }

        /// <summary>
        /// ⭐ Ensures controls have sensible default values
        /// (in case the designer did not set them).
        /// </summary>
        private void EnsureDefaults()
        {
            // ComboBox: Density model
            if (_cmbDensityModel != null
                && _cmbDensityModel.SelectedIndex < 0
                && _cmbDensityModel.Items.Count > 0)
            {
                _cmbDensityModel.SelectedIndex = 0;
            }

            // ComboBox: Density mode
            if (_cmbDensityMode != null
                && _cmbDensityMode.SelectedIndex < 0
                && _cmbDensityMode.Items.Count > 0)
            {
                _cmbDensityMode.SelectedIndex = 0;
            }

            // ComboBox: Property mode
            if (_cmbPropertyMode != null
                && _cmbPropertyMode.SelectedIndex < 0
                && _cmbPropertyMode.Items.Count > 0)
            {
                _cmbPropertyMode.SelectedIndex = 1;
            }

            // Numeric: Voxel size
            if (_numVoxelSize != null && _numVoxelSize.Value < 0.01m)
                _numVoxelSize.Value = 0.10m;

            // Numeric: Grid margin
            if (_numMargin != null && _numMargin.Value < 1.0m)
                _numMargin.Value = 3.0m;

            // Numeric: Iso level
            if (_numIsoLevel != null
                && (_numIsoLevel.Value < 0.30m || _numIsoLevel.Value > 0.70m))
                _numIsoLevel.Value = 0.50m;

            // Numeric: Sigma multiplier
            if (_numSigmaMult != null
                && (_numSigmaMult.Value < 0.8m || _numSigmaMult.Value > 2.0m))
                _numSigmaMult.Value = 1.00m;
        }

        #endregion

        #region Public API

        public void SetMolecule(Molecule mol, int initialMolId = 0)
        {
            _molecule = mol;
            _targetMolId = initialMolId;
            _sortDirty = true;

            _lastMoleculeShift = new Vector3(float.NaN, float.NaN, float.NaN);

            RefreshMoleculeList();

            if (mol != null)
            {
                try
                {
                    var state = mol.CheckHydrogenState(out var fixes);

                    switch (state)
                    {
                        case Molecule.HydrogenState.NeedsNormalization:
                            {
                                int n = 0;
                                for (int i = 0; i < fixes.Count; i++)
                                    if (!fixes[i].Skipped) n++;

                                LogWarn($"[Hirshfeld] ⚠ {n} hydrogen(s) need normalization. " +
                                        "Will auto-normalize on Generate.");
                            }
                            break;

                        case Molecule.HydrogenState.AlreadyNormalized:
                            LogSuccess("[Hirshfeld] ✓ Hydrogens already normalized.");
                            break;

                        case Molecule.HydrogenState.DisabledByUser:
                            LogWarn("[Hirshfeld] ⚠ H normalization disabled by user. " +
                                    "Hirshfeld surface will use X-ray H positions.");
                            break;

                        case Molecule.HydrogenState.NoHydrogens:
                            break;
                    }
                }
                catch (Exception ex)
                {
                    LogWarn($"[Hirshfeld] H state check failed: {ex.Message}");
                }
            }
        }

        public HirshfeldSurface GetSurface() => _surface;
        public GraphicsDevice GetDevice() => _device;
        public Camera GetCamera() => _camera;

        public HirshfeldAtomDistanceDiagnostics GetDiagnostics() => _lastDiagnostics;

        #endregion

        #region Molecule list

        private void RefreshMoleculeList()
        {
            _cmbMolecule.Items.Clear();
            if (_molecule == null) return;

            var list = HirshfeldTargetSelector.EnumerateMolecules(_molecule);
            foreach (var info in list)
                _cmbMolecule.Items.Add(info.Label);

            if (_cmbMolecule.Items.Count > 0)
            {
                int idx = list.FindIndex(x => x.MoleculeId == _targetMolId);
                _cmbMolecule.SelectedIndex = idx >= 0 ? idx : 0;
            }
        }

        private void UseCurrentSelection()
        {
            if (_molecule == null) return;

            var selectedMols = new HashSet<int>();
            for (int i = 0; i < _molecule.NumberOfAtoms; i++)
            {
                if (_molecule.atom[i].selected && _molecule.atom[i].IndividualMoleculeInCell >= 0)
                    selectedMols.Add(_molecule.atom[i].IndividualMoleculeInCell);
            }

            if (selectedMols.Count == 0)
            {
                MessageBox.Show("No atoms selected.", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (selectedMols.Count > 1)
            {
                MessageBox.Show(
                    $"Multiple molecules selected ({selectedMols.Count}). " +
                    "Select atoms from one molecule only.",
                    "Hirshfeld", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            int molId = selectedMols.First();
            var list = HirshfeldTargetSelector.EnumerateMolecules(_molecule);
            int idx = list.FindIndex(x => x.MoleculeId == molId);
            if (idx >= 0) _cmbMolecule.SelectedIndex = idx;
        }

        #endregion

        #region Advanced panel — Rebuild LUT

        /// <summary>
        /// ⭐ Saves the values from the Advanced panel to StoDensityLut,
        /// clears the LUT cache, rebuilds the LUT and regenerates the surface.
        /// </summary>
        private async Task RebuildLutAndRegenerateAsync()
        {
            if (_isGenerating) return;

            try
            {
                // ── Load values ──
                float newStep = (float)_numAdvStep.Value;
                float newExpCutoff = (float)_numAdvExpCutoff.Value;
                float newMaxRMax = (float)_numAdvMaxRMax.Value;

                // ── Sanity ──
                if (newStep < 0.005f) newStep = 0.005f;
                if (newStep > 0.10f) newStep = 0.10f;
                if (newExpCutoff < 5f) newExpCutoff = 5f;
                if (newExpCutoff > 40f) newExpCutoff = 40f;
                if (newMaxRMax < 5f) newMaxRMax = 5f;
                if (newMaxRMax > 50f) newMaxRMax = 50f;

                // ── Save do StoDensityLut ──
                StoDensityLut.DefaultStep = newStep;
                StoDensityLut.ExpCutoff = newExpCutoff;
                StoDensityLut.MaxRMax = newMaxRMax;

                LogInfo($"[Hirshfeld.Advanced] New STO parameters: " +
                        $"step={newStep:F3}, expCutoff={newExpCutoff:F1}, " +
                        $"maxRMax={newMaxRMax:F1}");

                // ── Clear cache LUT ──
                StoDatabase.ClearLutCache();

                // ── Rebuild LUT for common symbols ──
                var commonSymbols = new[]
                {
                    "H", "C", "N", "O", "F", "P", "S", "CL", "BR", "I"
                };

                LogInfo("[Hirshfeld.Advanced] Rebuilding LUT cache...");
                var sw = System.Diagnostics.Stopwatch.StartNew();
                int builtCount = StoDatabase.PrebuildLuts(commonSymbols, step: newStep);
                sw.Stop();

                LogSuccess($"[Hirshfeld.Advanced] ✓ Prebuilt {builtCount} LUT tables " +
                           $"in {sw.ElapsedMilliseconds} ms");

                // ── Regenerate surface ──
                await GenerateAsync();
            }
            catch (Exception ex)
            {
                LogError($"[Hirshfeld.Advanced] Rebuild failed: {ex.Message}");
                MessageBox.Show($"Advanced rebuild failed:\n{ex.Message}",
                    "Hirshfeld Advanced", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion

        #region Diagnostics

        private void OpenDiagnosticsInDebugWindow()
        {
            if (_lastDiagnostics == null)
            {
                MessageBox.Show(
                    "Generate a surface first.",
                    "Diagnostics",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            var mainForm = Application.OpenForms.OfType<MainForm>().FirstOrDefault();
            if (mainForm == null) return;

            var debugWin = mainForm.GetDebugWindow();

            if (debugWin.IsHidden)
            {
                try
                {
                    debugWin.Show();
                }
                catch
                {
                    try
                    {
                        debugWin.Show(mainForm.GetDockPanel(), DockState.DockBottomAutoHide);
                    }
                    catch
                    {
                        debugWin.Show(mainForm.GetDockPanel(), DockState.Float);
                    }
                }
            }

            debugWin.Show();
            debugWin.BringToFront();
            debugWin.Activate();

            debugWin.RefreshDebugInfo();

            string report = BuildDiagnosticsReport(_lastDiagnostics);
            debugWin.Log(report, GdiColor.Cyan);

            LogInfo("[Hirshfeld] Diagnostics sent to DebugWindow");
        }

        private string BuildDiagnosticsReport(HirshfeldAtomDistanceDiagnostics diag)
        {
            var sb = new System.Text.StringBuilder();

            sb.AppendLine();
            sb.AppendLine("════════════════════════════════════════════");
            sb.AppendLine("🔬 HIRSHFELD ATOM DISTANCE DISTRIBUTION");
            sb.AppendLine("════════════════════════════════════════════");
            sb.AppendLine();

            sb.AppendLine("📦 Grid Info:");
            sb.AppendLine($"  TargetCenter = ({diag.TargetCenter.X:F2}, " +
                          $"{diag.TargetCenter.Y:F2}, {diag.TargetCenter.Z:F2}) Å");
            sb.AppendLine($"  R_target = {diag.RTarget:F3} Å");
            sb.AppendLine($"  R_grid   = {diag.RGrid:F3} Å  (margin = {diag.Margin:F2} Å)");
            sb.AppendLine($"  Voxel size = {diag.VoxelSize:F4} Å");
            sb.AppendLine($"  Grid = {diag.GridResX} × {diag.GridResY} × {diag.GridResZ}");
            sb.AppendLine($"  Total atoms = {diag.TotalAtoms}  " +
                          $"(target: {diag.TargetCount}, outer: {diag.OuterCount})");
            sb.AppendLine();

            sb.AppendLine("🎯 Target Atoms:");
            if (diag.TargetCount > 0)
            {
                sb.AppendLine($"  min={diag.TargetMin:F3}  max={diag.TargetMax:F3}  " +
                              $"median={diag.TargetMedian:F3}");
                sb.AppendLine($"  p95={diag.TargetP95:F3}  p99={diag.TargetP99:F3}");
            }
            else
            {
                sb.AppendLine("  (no target atoms)");
            }
            sb.AppendLine();

            sb.AppendLine("🌐 Outer Atoms:");
            if (diag.OuterCount > 0)
            {
                sb.AppendLine($"  min={diag.OuterMin:F3}  max={diag.OuterMax:F3}  " +
                              $"median={diag.OuterMedian:F3}");
                sb.AppendLine($"  p95={diag.OuterP95:F3}  p99={diag.OuterP99:F3}");
            }
            else
            {
                sb.AppendLine("  (no outer atoms)");
            }
            sb.AppendLine();

            if (diag.Histogram != null && diag.Histogram.Length > 0)
            {
                sb.AppendLine($"📊 Histogram (bin = {diag.HistogramBinSize:F1} Å):");

                const int MAX_BAR = 60;
                for (int b = 0; b < diag.Histogram.Length; b++)
                {
                    int count = diag.Histogram[b];
                    if (count == 0) continue;

                    float lo = b * diag.HistogramBinSize;
                    float hi = lo + diag.HistogramBinSize;

                    int barLen = diag.HistogramMaxCount > 0
                        ? (int)(MAX_BAR * count / (float)diag.HistogramMaxCount)
                        : 0;
                    barLen = Math.Max(1, barLen);
                    string bar = new string('█', barLen);

                    sb.AppendLine($"    {lo,5:F1}–{hi,5:F1} Å : {count,5}  {bar}");
                }
                sb.AppendLine();
            }

            if (diag.CutoffAnalysis != null && diag.CutoffAnalysis.Count > 0)
            {
                sb.AppendLine("✂️ Cutoff Analysis (atomy z d > cutoff = odrzucone):");

                foreach (var (dCutoff, inside, outside) in diag.CutoffAnalysis)
                {
                    int total = inside + outside;
                    float pctOut = total > 0 ? 100f * outside / total : 0f;
                    float delta = dCutoff - diag.RTarget;

                    sb.AppendLine($"    R_target + {delta:F0} Å = {dCutoff:F2} Å  →  " +
                                  $"inside {inside,5}  outside {outside,5}  " +
                                  $"({pctOut:F1}% odrzucone)");
                }
                sb.AppendLine();
            }

            sb.AppendLine("💡 Interpretation:");
            sb.AppendLine("  • Atoms beyond R_grid + 5σ_max are candidates for rejection.");
            sb.AppendLine("  • Safe rejection: d > R_target + 5 Å.");
            sb.AppendLine("  • Aggressive rejection: d > R_target + 4 Å (risk of artefacts).");
            sb.AppendLine();
            sb.AppendLine("════════════════════════════════════════════");

            return sb.ToString();
        }

        #endregion

        #region Fingerprint window

        private void ShowFingerprintWindow()
        {
            if (_surface == null || !_surface.IsValid)
            {
                MessageBox.Show("Generate a surface first.", "Fingerprint",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var mainForm = Application.OpenForms.OfType<MainForm>().FirstOrDefault();

            if (mainForm == null)
            {
                MessageBox.Show("Main window not available.",
                    "Fingerprint", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            string title = $"Fingerprint: {_molecule?.Name ?? "?"} / mol #{_targetMolId}";
            var fpWindow = mainForm.GetHirshfeldFingerprintWindow(title);

            fpWindow.OnVertexBinsUpdated = (newVertexBins) =>
            {
                _vertexBins = newVertexBins;
                _dirtyVertexColors = true;
                RebuildSurfaceBuffer();

                LogInfo($"[Hirshfeld] VertexBins synced from fingerprint " +
                        $"({newVertexBins?.Length ?? 0} vertices)");
            };

            fpWindow.OnRegionClicked = (binDe, binDi) =>
            {
                _highlightedBin = (binDe, binDi);
                _dirtyVertexColors = true;
                RebuildSurfaceBuffer();

                LogInfo($"[Hirshfeld] Region clicked: bin=({binDe},{binDi})");
            };

            fpWindow.OnContactFilterChanged = (filter) =>
            {
                _activeContactFilter = filter;
                _dirtyVertexColors = true;
                RebuildSurfaceBuffer();

                if (filter == null)
                    LogInfo("[Hirshfeld] Contact filter: ALL");
                else if (filter.Count == 0)
                    LogInfo("[Hirshfeld] Contact filter: NONE");
                else
                    LogInfo("[Hirshfeld] Contact filter: " + string.Join(", ", filter));
            };

            fpWindow.SetRawData(
                _surface.DE,
                _surface.DI,
                _surface.NearestInnerAtomName,
                _surface.NearestOuterAtomName);

            if (fpWindow.IsHidden)
            {
                fpWindow.Show(mainForm.GetDockPanel(), DockState.Document);
            }
            else
            {
                fpWindow.Activate();
                if (fpWindow.WindowState == FormWindowState.Minimized)
                    fpWindow.WindowState = FormWindowState.Normal;
            }

            var analysis = BuildFingerprintAnalysis();
            _vertexBins = analysis.VertexBins;
            _contactTypes = analysis.ContactTypes;
            _activeContactFilter = null;
            _highlightedBin = (-1, -1);

            fpWindow.SetAnalysis(analysis);

            ProgressReporter.Log(
                $"🔬 Fingerprint: mol #{_targetMolId}, " +
                $"contacts = {analysis.ContactTypePercentages?.Count ?? 0} types, " +
                $"verts = {_surface.VertexCount}",
                GdiColor.Cyan);

            LogInfo($"[Hirshfeld] Fingerprint window opened (mol #{_targetMolId}), " +
                    $"contacts = {analysis.ContactTypePercentages?.Count ?? 0} types");
        }

        private HirshfeldAnalysisResults BuildFingerprintAnalysis()
        {
            const float RANGE_MIN = 0.0f;
            const float RANGE_MAX = 3.1f;
            const float BIN_SIZE = 0.01f;   // 0.01 Å as CrystalExplorer (was 0.005 Å until 3.7.8)

            var result = new HirshfeldAnalysisResults
            {
                Surface = _surface,
                FingerprintBinSize = BIN_SIZE,
                FingerprintRangeMin = RANGE_MIN,
                FingerprintRangeMax = RANGE_MAX,
                FingerprintHistogram = new Dictionary<(int binDe, int binDi), int>(),
                VertexBins = new (int binDe, int binDi)[_surface.VertexCount]
            };

            int n = _surface.VertexCount;
            float binSize = result.FingerprintBinSize;

            for (int i = 0; i < n; i++)
                result.VertexBins[i] = (-1, -1);

            for (int i = 0; i < n; i++)
            {
                float de = _surface.DE != null && i < _surface.DE.Length ? _surface.DE[i] : 0f;
                float di = _surface.DI != null && i < _surface.DI.Length ? _surface.DI[i] : 0f;

                if (de < RANGE_MIN || de > RANGE_MAX) continue;
                if (di < RANGE_MIN || di > RANGE_MAX) continue;

                int binDe = (int)MathF.Floor((de - RANGE_MIN) / binSize);
                int binDi = (int)MathF.Floor((di - RANGE_MIN) / binSize);

                result.VertexBins[i] = (binDe, binDi);

                var key = (binDe, binDi);
                if (result.FingerprintHistogram.TryGetValue(key, out int count))
                    result.FingerprintHistogram[key] = count + 1;
                else
                    result.FingerprintHistogram[key] = 1;
            }

            HirshfeldContactDecompose.Compute(result, _surface);

            return result;
        }

        #endregion

        #region Generate

        private void NormalizeHydrogensForHirshfeldSilently()
        {
            if (_molecule == null) return;

            Molecule.HydrogenState state;
            List<Tal.Calculate.HydrogenNormalizer.HydrogenFix> fixes;

            try
            {
                state = _molecule.CheckHydrogenState(
                    out fixes,
                    cutoffHeavy: 1.3f,
                    skipBridging: true);
            }
            catch (Exception ex)
            {
                LogWarn($"[Hirshfeld] H state check failed: {ex.Message}");
                return;
            }

            switch (state)
            {
                case Molecule.HydrogenState.NoStructure:
                case Molecule.HydrogenState.NoHydrogens:
                    return;

                case Molecule.HydrogenState.AlreadyNormalized:
                    LogSuccess("[Hirshfeld] ✓ Hydrogens already normalized (neutron lengths).");
                    return;

                case Molecule.HydrogenState.DisabledByUser:
                    LogInfo("[Hirshfeld] H normalization was disabled for 3D view — " +
                            "but Hirshfeld REQUIRES normalized H. Overriding.");
                    break;

                case Molecule.HydrogenState.NeedsNormalization:
                    break;

                default:
                    return;
            }

            int toFix = 0;
            if (fixes != null)
            {
                for (int i = 0; i < fixes.Count; i++)
                    if (!fixes[i].Skipped) toFix++;
            }

            if (toFix == 0) return;

            LogInfo($"[Hirshfeld] Normalizing {toFix} hydrogens to neutron lengths " +
                    "(standard for Hirshfeld analysis)...");

            List<Tal.Calculate.HydrogenNormalizer.HydrogenFix> applied;
            try
            {
                applied = _molecule.ApplyHydrogenNormalization(
                    cutoffHeavy: 1.3f,
                    skipBridging: true);
            }
            catch (Exception ex)
            {
                LogError($"[Hirshfeld] Hydrogen normalization FAILED: {ex.Message}");
                return;
            }

            int appliedCount = 0;
            int skippedCount = 0;
            if (applied != null)
            {
                for (int i = 0; i < applied.Count; i++)
                {
                    if (applied[i].Skipped) skippedCount++;
                    else appliedCount++;
                }
            }

            LogSuccess($"[Hirshfeld] ✓ Normalized {appliedCount} hydrogens " +
                       $"({skippedCount} skipped). Scene rebuilt: " +
                       $"{_molecule.NumberOfAtoms} atoms.");

            if (_fingerprintWindow != null && !_fingerprintWindow.IsDisposed)
            {
                try { _fingerprintWindow.Close(); } catch { }
                _fingerprintWindow = null;
            }

            if (_surface != null)
            {
                ClearSurface();
            }
        }

        /// <summary>
        /// Order of the "Property" list (the list index is not the enum value). Since 3.7.8 the partial charges
        /// are shown by one entry, the ESP; the local charge average (HirshfeldPropertyMode.Charge) is still
        /// computed with the surface but no longer listed. The colours come from the "Colour map" list.
        /// </summary>
        private static readonly HirshfeldPropertyMode[] PropertyListOrder =
        {
            HirshfeldPropertyMode.BaseColor,
            HirshfeldPropertyMode.DNorm,
            HirshfeldPropertyMode.DE,
            HirshfeldPropertyMode.DI,
            HirshfeldPropertyMode.Esp,
            HirshfeldPropertyMode.Hydrophobicity
        };

        /// <summary>
        /// Names the charge model in the ESP entry of the property list (since 3.7.8), e.g. "ESP from SQE
        /// partial charges". Called when the window opens and before every surface, whose charges are those of
        /// the model selected at that moment.
        /// </summary>
        private void UpdatePropertyModeLabels()
        {
            if (_cmbPropertyMode == null || _cmbPropertyMode.Items.Count < PropertyListOrder.Length) return;
            _chargeModelName = Molecule.SelectedChargeMethod == Molecule.ChargeMethod.SQE ? "SQE" : "Gasteiger";
            int selected = _cmbPropertyMode.SelectedIndex;
            _cmbPropertyMode.BeginUpdate();
            _cmbPropertyMode.Items[Array.IndexOf(PropertyListOrder, HirshfeldPropertyMode.Esp)] =
                $"ESP computed from {_chargeModelName} charges";   // fits the 260 px list
            _cmbPropertyMode.EndUpdate();
            if (_cmbPropertyMode.SelectedIndex != selected) _cmbPropertyMode.SelectedIndex = selected;
        }

        private async Task GenerateAsync()
        {
            UpdatePropertyModeLabels();

            if (_molecule == null)
            {
                MessageBox.Show("No molecule loaded.", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_isGenerating) return;

            _isGenerating = true;
            _btnGenerate.Enabled = false;
            _btnClear.Enabled = false;
            var statusProgress = Tal.Utils.StatusProgress.Begin("Hirshfeld surface");   // status bar (since 3.7.8)

            try
            {
                // ⭐ Hirshfeld always normalises H
                NormalizeHydrogensForHirshfeldSilently();

                // ⭐ STO database
                MainForm.EnsureStoDatabaseLoaded();

                _cts = new CancellationTokenSource();

                float voxelSize = (float)_numVoxelSize.Value;
                float sigmaMult = (float)_numSigmaMult.Value;
                float isoLevel = (float)_numIsoLevel.Value;
                bool useAnisotropic = _cmbDensityModel.SelectedIndex == 1;
                bool useSto = _cmbDensityMode != null && _cmbDensityMode.SelectedIndex == 0;

                // ⭐ Pre-blur REMOVED — always 0
                float blurSigma = 0f;
                int blurIterations = 0;

                // ⭐ White band REMOVED — always 0
                Flags.Instance.HirshfeldDNormWhiteBand = 0f;

                var list = HirshfeldTargetSelector.EnumerateMolecules(_molecule);
                if (_cmbMolecule.SelectedIndex < 0 || _cmbMolecule.SelectedIndex >= list.Count)
                {
                    MessageBox.Show("Select a target molecule first.", "Hirshfeld",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                int molId = list[_cmbMolecule.SelectedIndex].MoleculeId;
                _targetMolId = molId;

                var detector = new HirshfeldDetector(_molecule);

                int lastPct = -1;
                var progressAdapter = new Action<string, float>((msg, p) =>
                {
                    statusProgress.Report(p, msg);
                    if (IsDisposed) return;

                    int pct = Math.Clamp((int)(p * 100), 0, 100);
                    if (pct == lastPct) return;
                    lastPct = pct;

                    if (InvokeRequired)
                    {
                        try
                        {
                            BeginInvoke(new Action(() =>
                            {
                                _lblStatus.Text = msg;
                                _progressBar.Value = pct;
                            }));
                        }
                        catch { }
                    }
                    else
                    {
                        _lblStatus.Text = msg;
                        _progressBar.Value = pct;
                    }
                });
                float margin = (float)_numMargin.Value;
                var token = _cts.Token;

                // The whole pipeline runs on the thread pool. Inside GenerateAsync only the density
                // fill and blur were wrapped in Task.Run; scene build, w(r), Marching Cubes and the
                // d_e/d_i/d_norm mapping used to continue on the UI thread and froze the window.
                // progressAdapter already marshals to the UI with BeginInvoke.
                bool ok = await Task.Run(() => detector.GenerateAsync(
                    targetMolId: molId,
                    voxelSize: voxelSize,
                    sigmaMultiplier: sigmaMult,
                    useAnisotropic: useAnisotropic,
                    isoLevel: isoLevel,
                    margin: margin,
                    blurSigma: blurSigma,
                    blurIterations: blurIterations,
                    neighborCutoff: HirshfeldParameters.CUT_OFF,
                    useSto: useSto,
                    progress: progressAdapter,
                    ct: token), token);

                if (!ok)
                {
                    _lblStatus.Text = "Generation failed or cancelled.";
                    return;
                }

                // same target molecule as the surface on screen: keep the user's orientation
                bool keepView = _surface != null && _viewMolId == molId;

                _surface = detector.Surface;
                _surfaceTargetAtoms = detector.Scene != null ? new List<SceneAtom>(detector.Scene.TargetAtoms) : null;

                _lastDiagnostics = HirshfeldAtomDistanceDiagnostics.Compute(
                    detector.Scene,
                    detector.Grid,
                    _surface);

                _vertexBins = null;
                _highlightedBin = (-1, -1);

                _lastMoleculeShift = _molecule?.MoleculeShift ?? Vector3.Zero;

                _dirtyVertexColors = true;

                RebuildSurfaceBuffer();
                RebuildWireframeBuffer();
                RebuildAxesBuffer();
                RebuildCellBuffer();

                if (keepView)
                    _sortDirty = true;
                else
                    ResetView();
                _viewMolId = molId;

                Text = $"Hirshfeld: {_molecule.Name} / molecule #{molId}";

                Flags.Instance.VisualRevision++;

                _progressBar.Value = 100;
                _lblStatus.Text = $"Done. {_surface.VertexCount} verts, " +
                                  $"{_surface.TriangleCount} tris.";

                _progressBar.Refresh();

                LogSuccess($"[Hirshfeld] {_surface.GetInfo()}");

                if (_lastDiagnostics != null)
                {
                    LogInfo($"[Hirshfeld] Diagnostics: " +
                            $"R_target={_lastDiagnostics.RTarget:F2}, " +
                            $"R_grid={_lastDiagnostics.RGrid:F2}, " +
                            $"target={_lastDiagnostics.TargetCount}, " +
                            $"outer={_lastDiagnostics.OuterCount}");
                }

                if (_fingerprintWindow != null && !_fingerprintWindow.IsDisposed)
                {
                    var analysis = BuildFingerprintAnalysis();
                    _vertexBins = analysis.VertexBins;
                    _fingerprintWindow.SetAnalysis(analysis);
                }
            }
            catch (OperationCanceledException)
            {
                _lblStatus.Text = "Cancelled.";
            }
            catch (Exception ex)
            {
                LogError($"[Hirshfeld] {ex.Message}");
                _lblStatus.Text = $"Error: {ex.Message}";
                MessageBox.Show($"Hirshfeld error:\n{ex.Message}",
                    "Hirshfeld", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            finally
            {
                statusProgress.End();
                _isGenerating = false;
                _frameGate.Invalidate();
                _btnGenerate.Enabled = true;
                _btnClear.Enabled = true;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private void ClearSurface()
        {
            if (_surface != null)
                HirshfeldSmoothing.ClearCache(_surface);

            _surface = null;
            _surfaceTargetAtoms = null;
            _viewMolId = -1;

            _vertexBins = null;
            _highlightedBin = (-1, -1);

            _lastDiagnostics = null;

            _surfaceVB?.Dispose(); _surfaceVB = null;
            _surfaceVertCount = 0;

            _surfaceIBOpaque?.Dispose(); _surfaceIBOpaque = null;
            _surfaceIBTransparent?.Dispose(); _surfaceIBTransparent = null;
            _surfaceIndexCount = 0;

            _wireframeVB?.Dispose(); _wireframeVB = null;
            _wireframeVertCount = 0;

            _cellVB?.Dispose(); _cellVB = null;
            _cellVertCount = 0;

            _surfaceVertexDataCache = null;

            _sortedIndices = null;
            _indicesSorted = false;

            _lastMoleculeShift = new Vector3(float.NaN, float.NaN, float.NaN);

            Text = "Hirshfeld Surface";
            _lblStatus.Text = "Cleared.";
            _progressBar.Value = 0;

            _activeContactFilter = null;
            _contactTypes = null;
            _highlightedBin = (-1, -1);
            _vertexBins = null;

            RenderFrame();
        }

        #endregion

        #region Save PLY

        private void SavePly()
        {
            if (_surface == null || !_surface.IsValid)
            {
                MessageBox.Show("No surface to save.", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new SaveFileDialog
            {
                Title = "Save Hirshfeld Surface as PLY",
                Filter = "PLY files (*.ply)|*.ply|All files (*.*)|*.*",
                FileName = $"hirshfeld_{_surface.TargetMoleculeId}.ply",
                DefaultExt = "ply"
            };

            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                using var sw = new StreamWriter(dlg.FileName);

                int vc = _surface.VertexCount;
                int tc = _surface.TriangleCount;

                sw.WriteLine("ply");
                sw.WriteLine("format ascii 1.0");
                sw.WriteLine($"comment Hirshfeld surface, molecule #{_surface.TargetMoleculeId}");
                sw.WriteLine($"element vertex {vc}");
                sw.WriteLine("property float x");
                sw.WriteLine("property float y");
                sw.WriteLine("property float z");
                sw.WriteLine("property float nx");
                sw.WriteLine("property float ny");
                sw.WriteLine("property float nz");
                sw.WriteLine("property uchar red");
                sw.WriteLine("property uchar green");
                sw.WriteLine("property uchar blue");
                sw.WriteLine($"element face {tc}");
                sw.WriteLine("property list uchar int vertex_indices");
                sw.WriteLine("end_header");

                for (int i = 0; i < vc; i++)
                {
                    var v = _surface.Vertices[i];
                    var n = _surface.Normals != null && i < _surface.Normals.Count
                        ? _surface.Normals[i]
                        : Vector3.Zero;

                    var c = ResolveVertexColor(i);

                    // PLY needs '.' as decimal separator regardless of the Windows locale
                    sw.WriteLine(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                        $"{v.X:F6} {v.Y:F6} {v.Z:F6} {n.X:F6} {n.Y:F6} {n.Z:F6} {c.R} {c.G} {c.B}"));
                }

                for (int i = 0; i < _surface.Indices.Count; i += 3)
                {
                    int a = _surface.Indices[i];
                    int b = _surface.Indices[i + 1];
                    int c = _surface.Indices[i + 2];
                    sw.WriteLine($"3 {a} {b} {c}");
                }

                _lblStatus.Text = $"Saved: {Path.GetFileName(dlg.FileName)}";
                LogSuccess($"[Hirshfeld] Saved PLY: {dlg.FileName}");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Save failed:\n{ex.Message}", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        #endregion

        #region Save PNG

        private void SavePng()
        {
            if (_device == null || _device.IsDisposed || !_deviceReady)
            {
                MessageBox.Show("Graphics device not ready.", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (_surface == null || !_surface.IsValid)
            {
                MessageBox.Show("Generate a surface first.", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new SaveFileDialog
            {
                Title = "Export view as PNG",
                Filter = "PNG files (*.png)|*.png|All files (*.*)|*.*",
                FileName = $"hirshfeld_{_surface.TargetMoleculeId}.png",
                DefaultExt = "png"
            };

            if (dlg.ShowDialog() != DialogResult.OK) return;

            RenderTarget2D rt = null;

            try
            {
                int w = Math.Max(_panel.Width, 1);
                int h = Math.Max(_panel.Height, 1);

                const int SSAA = 2;
                int rw = w * SSAA;
                int rh = h * SSAA;

                rt = new RenderTarget2D(
                    _device,
                    rw, rh,
                    mipMap: false,
                    preferredFormat: SurfaceFormat.Color,
                    preferredDepthFormat: DepthFormat.Depth24Stencil8);

                _device.SetRenderTarget(rt);
                _device.Clear(Flags.Instance.color1);

                float aspect = rw / (float)rh;
                if (aspect < 0.001f) aspect = 1f;

                Matrix world = _camera.Rotate * _camera.Translate;
                Matrix view = Matrix.CreateLookAt(
                    new Vector3(0, 0, 100), Vector3.Zero, Vector3.Up);

                Matrix proj = Flags.Instance.PerspectiveMode
                    ? Matrix.CreatePerspectiveFieldOfView(
                        MathHelper.PiOver4, aspect, 0.1f, 10000f)
                    : Matrix.CreateOrthographic(80 * aspect, 80, 0.1f, 10000f);

                if (_surfaceEffect != null)
                {
                    _surfaceEffect.World = world;
                    _surfaceEffect.View = view;
                    _surfaceEffect.Projection = proj;
                }

                if (_showMolecule)
                {
                    DrawMoleculeTALStyle(world, view, proj);
                }

                if (_showMesh
                    && _surfaceVB != null && _surfaceVertCount > 0
                    && _surfaceIndexCount >= 3
                    && _surfaceIBOpaque != null
                    && _surfaceIBTransparent != null)
                {
                    _device.Indices = _surfaceIBTransparent;
                    _device.SetVertexBuffer(_surfaceVB);

                    if (_hirshfeldSurfaceEffect != null)
                    {
                        DrawSurfaceWithShader(world, view, proj);
                    }
                    else if (_surfaceEffect != null)
                    {
                        bool opaque = _alphaValue >= 240;

                        _device.BlendState = opaque
                            ? BlendState.Opaque
                            : BlendState.AlphaBlend;
                        _device.DepthStencilState = opaque
                            ? _depthDefaultWrite
                            : _depthReadNoWrite;
                        _device.RasterizerState = RasterizerState.CullNone;

                        foreach (var pass in _surfaceEffect.CurrentTechnique.Passes)
                        {
                            pass.Apply();
                            _device.DrawIndexedPrimitives(
                                PrimitiveType.TriangleList,
                                0, 0,
                                _surfaceVertCount,
                                0,
                                _surfaceIndexCount / 3);
                        }
                    }

                    _device.Indices = null;
                }

                if (_showWireframe && _wireframeVB != null && _wireframeVertCount > 0)
                {
                    _device.DepthStencilState = DepthStencilState.DepthRead;
                    _device.BlendState = BlendState.AlphaBlend;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = proj;

                    _device.SetVertexBuffer(_wireframeVB);
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0,
                            _wireframeVertCount / 2);
                    }
                    _device.DepthStencilState = _depthDefaultWrite;
                }

                if (_showAxes && _axesVB != null && _axesVertCount > 0)
                {
                    _device.DepthStencilState = DepthStencilState.None;
                    _device.BlendState = BlendState.Opaque;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = proj;

                    _device.SetVertexBuffer(_axesVB);
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0, _axesVertCount / 2);
                    }
                    _device.DepthStencilState = _depthDefaultWrite;
                }

                if (_showCell && _cellVB != null && _cellVertCount > 0)
                {
                    _device.DepthStencilState = DepthStencilState.None;
                    _device.BlendState = BlendState.Opaque;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = proj;

                    _device.SetVertexBuffer(_cellVB);
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0, _cellVertCount / 2);
                    }
                    _device.DepthStencilState = _depthDefaultWrite;
                }

                _device.SetRenderTarget(null);

                using var fs = new FileStream(dlg.FileName, FileMode.Create);
                rt.SaveAsPng(fs, rw, rh);

                _lblStatus.Text = $"Saved: {Path.GetFileName(dlg.FileName)} ({rw}×{rh})";
                LogSuccess($"[Hirshfeld] Saved PNG: {dlg.FileName} ({rw}×{rh})");
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Save PNG failed:\n{ex.Message}", "Hirshfeld",
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                LogError($"[Hirshfeld] Save PNG error: {ex.Message}");
            }
            finally
            {
                try { rt?.Dispose(); } catch { }
                try { _device?.SetRenderTarget(null); } catch { }
            }
        }

        #endregion

        #region Graphics Init

        private void InitializeGraphics()
        {
            if (_deviceReady) return;

            try
            {
                int w = Math.Max(_panel.Width, 1);
                int h = Math.Max(_panel.Height, 1);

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

                _device = new GraphicsDevice(
                    GraphicsAdapter.DefaultAdapter,
                    GraphicsProfile.Reach,
                    pp);

                _depthReadNoWrite = new DepthStencilState
                {
                    DepthBufferEnable = true,
                    DepthBufferWriteEnable = false,
                    DepthBufferFunction = CompareFunction.LessEqual,
                    StencilEnable = false,
                };

                _depthDefaultWrite = new DepthStencilState
                {
                    DepthBufferEnable = true,
                    DepthBufferWriteEnable = true,
                    DepthBufferFunction = CompareFunction.LessEqual,
                    StencilEnable = false,
                };

                _effect = new BasicEffect(_device)
                {
                    VertexColorEnabled = true,
                    LightingEnabled = false,
                    TextureEnabled = false
                };

                _spriteBatch = new SpriteBatch(_device);

                _pixelTexture = new Texture2D(_device, 1, 1);
                _pixelTexture.SetData(new[] { Color.White });

                LoadAtomModels();
                InitAtomEffect();
                InitSurfaceEffect();
                LoadHirshfeldSurfaceEffect();

                LoadLocalSpriteFont();

                _camera = new Camera();
                _camera.GraphicsDevice = _device;
                _camera.Initialize();
                _camera.g_cameraPos = new Vector3(0, 0, 100);
                _camera.g_targetPos = Vector3.Zero;
                _camera.zoom = 0.5f;
                _camera.OneOverZoom = 2.0f;
                _camera.MarkChanged();
                _camera.ApplyEffects();

                _deviceReady = true;

                LogSuccess($"[Hirshfeld] Graphics initialized ({w}x{h})");

                if (_surface != null)
                {
                    RebuildSurfaceBuffer();
                    RebuildWireframeBuffer();
                    RebuildAxesBuffer();
                    RebuildCellBuffer();
                }
                else
                {
                    RebuildAxesBuffer();
                }
            }
            catch (Exception ex)
            {
                LogError($"[Hirshfeld] Init error: {ex.Message}");
                MessageBox.Show($"Graphics init error: {ex.Message}",
                    "Hirshfeld", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void LoadAtomModels()
        {
            if (_device == null || _device.IsDisposed) return;

            try
            {
                _smallBall = RuntimeIcosphere.Create(_device, subdivisionLevel: 3,
                                                      radius: RuntimeIcosphere.BASE_RADIUS);
                _bigBall = RuntimeIcosphere.Create(_device, subdivisionLevel: 5,
                                                    radius: RuntimeIcosphere.BASE_RADIUS);

                // Same runtime cylinder as the main view (GameWindow: RuntimeCylinder, 24 segments,
                // radius RuntimeIcosphere.BASE_RADIUS). Until 3.7.6 the Content "rod" model was loaded
                // here — it is thicker, so the bonds looked heavier than in the main window.
                _smallRod = RuntimeCylinder.Create(_device, segments: 24, capped: true);

                if (_smallBall != null)
                {
                    _smallBallTransforms = new Matrix[_smallBall.Bones.Count];
                    _smallBall.CopyAbsoluteBoneTransformsTo(_smallBallTransforms);
                    _smallBallMeshes = _smallBall.Meshes.ToArray();
                }

                if (_bigBall != null)
                {
                    _bigBallTransforms = new Matrix[_bigBall.Bones.Count];
                    _bigBall.CopyAbsoluteBoneTransformsTo(_bigBallTransforms);
                    _bigBallMeshes = _bigBall.Meshes.ToArray();
                }

                if (_smallRod != null)
                {
                    _smallRodTransforms = new Matrix[_smallRod.Bones.Count];
                    _smallRod.CopyAbsoluteBoneTransformsTo(_smallRodTransforms);
                    _smallRodMeshes = _smallRod.Meshes.ToArray();
                }

                LogSuccess($"[Hirshfeld] Models loaded: ball={_smallBallMeshes?.Length ?? 0}, " +
                           $"bigBall={_bigBallMeshes?.Length ?? 0}, rod={_smallRodMeshes?.Length ?? 0}");
            }
            catch (Exception ex)
            {
                LogError($"[Hirshfeld] LoadAtomModels error: {ex.Message}");
            }
        }

        private Model LoadModelFromContent(string assetName)
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? baseDir;

                string[] candidates = new[]
                {
                    Path.Combine(exeDir, assetName + ".xnb"),
                    Path.Combine(baseDir, assetName + ".xnb"),
                    Path.Combine(exeDir, "Content", assetName + ".xnb"),
                    Path.Combine(baseDir, "Content", assetName + ".xnb"),
                    Path.Combine(exeDir, "..", "..", "..", "Content", assetName + ".xnb"),
                    Path.Combine(baseDir, "..", "..", "..", "Content", assetName + ".xnb"),
                };

                foreach (var candidate in candidates)
                {
                    try
                    {
                        if (!File.Exists(candidate)) continue;

                        string fullPath = Path.GetFullPath(candidate);
                        string contentDir = Path.GetDirectoryName(fullPath);

                        var services = new ServiceContainer();
                        services.AddService<IGraphicsDeviceService>(
                            new SimpleGraphicsDeviceService(_device));

                        var cm = new ContentManager(services, contentDir);
                        return cm.Load<Model>(assetName);
                    }
                    catch { }
                }

                LogWarn($"[Hirshfeld] Model '{assetName}.xnb' not found");
                return null;
            }
            catch (Exception ex)
            {
                LogWarn($"[Hirshfeld] LoadModelFromContent('{assetName}') failed: {ex.Message}");
                return null;
            }
        }

        private void InitAtomEffect()
        {
            _atomEffect = new BasicEffect(_device)
            {
                VertexColorEnabled = false,
                LightingEnabled = true,
                PreferPerPixelLighting = true,
                TextureEnabled = false,
                View = Matrix.Identity,
                Projection = Matrix.Identity,
                World = Matrix.Identity,
                AmbientLightColor = Vector3.One * Flags.Instance.AmbientIntensity,
                DiffuseColor = Vector3.One,
                SpecularColor = Flags.Instance.SpecularColor,
                SpecularPower = Flags.Instance.SpecularPower,
                Alpha = 1.0f,
            };

            _atomEffect.DirectionalLight0.Enabled = true;
            _atomEffect.DirectionalLight0.Direction = Vector3.Normalize(Flags.Instance.LightDirection);
            _atomEffect.DirectionalLight0.DiffuseColor = Vector3.One * Flags.Instance.DiffuseIntensity;
            _atomEffect.DirectionalLight0.SpecularColor = Flags.Instance.SpecularColor;

            _atomEffect.DirectionalLight1.Enabled = Flags.Instance.Light2Enabled;
            _atomEffect.DirectionalLight1.Direction = Vector3.Normalize(Flags.Instance.Light2Direction);
            _atomEffect.DirectionalLight1.DiffuseColor = Flags.Instance.Light2DiffuseColor;
            _atomEffect.DirectionalLight1.SpecularColor = Flags.Instance.Light2SpecularColor;
        }

        private void InitSurfaceEffect()
        {
            var lights = SurfaceLighting();
            _surfaceEffect = new BasicEffect(_device)
            {
                VertexColorEnabled = true,
                LightingEnabled = true,
                PreferPerPixelLighting = true,
                TextureEnabled = false,
                AmbientLightColor = lights.Ambient,
                DiffuseColor = Vector3.One,
                SpecularColor = Flags.Instance.SpecularColor * 0.25f,
                SpecularPower = lights.SpecularPower,
                Alpha = 1.0f,
            };

            _surfaceEffect.DirectionalLight0.Enabled = true;
            _surfaceEffect.DirectionalLight0.Direction = Vector3.Normalize(Flags.Instance.LightDirection);
            _surfaceEffect.DirectionalLight0.DiffuseColor = lights.Diffuse1;
            _surfaceEffect.DirectionalLight0.SpecularColor = Flags.Instance.SpecularColor * 0.25f;

            _surfaceEffect.DirectionalLight1.Enabled = Flags.Instance.Light2Enabled;
            _surfaceEffect.DirectionalLight1.Direction = Vector3.Normalize(Flags.Instance.Light2Direction);
            _surfaceEffect.DirectionalLight1.DiffuseColor = lights.Diffuse2;
            _surfaceEffect.DirectionalLight1.SpecularColor = Flags.Instance.Light2SpecularColor * 0.3f;

            _surfaceEffect.DirectionalLight2.Enabled = true;
            Vector3 side = Vector3.Cross(Flags.Instance.LightDirection, Vector3.Up);
            if (side.LengthSquared() > 1e-6f)
                side.Normalize();
            else
                side = Vector3.Right;
            _surfaceEffect.DirectionalLight2.Direction = side;
            _surfaceEffect.DirectionalLight2.DiffuseColor = Vector3.One * Flags.Instance.DiffuseIntensity * 0.25f;
            _surfaceEffect.DirectionalLight2.SpecularColor = Vector3.Zero;
        }

        /// <summary>
        /// Lighting of the Hirshfeld surface (since 3.7.8): ambient at least 0.25, so that the side away from
        /// the light keeps its colour; the sum ambient + light 1 + light 2 limited to 1.3, so that parts lit
        /// by both lights are not over-exposed towards white; narrower and weaker highlights (power ≥ 24,
        /// specular × 0.25). Before, the global lights (two lights up to 1.5 + broad highlights of power 10)
        /// washed the pastel parts of the colour scales out to almost white.
        /// </summary>
        private static (Vector3 Ambient, Vector3 Diffuse1, Vector3 Diffuse2, float SpecularPower) SurfaceLighting()
        {
            var f = Flags.Instance;
            float amb = Math.Max(0.25f, f.AmbientIntensity);
            float d1 = f.DiffuseIntensity;
            Vector3 d2 = f.Light2Enabled ? f.Light2DiffuseColor : Vector3.Zero;
            float d2max = Math.Max(d2.X, Math.Max(d2.Y, d2.Z));
            float total = amb + d1 + d2max;
            float k = total > 1.3f ? 1.3f / total : 1f;
            return (Vector3.One * amb * k, Vector3.One * d1 * k, d2 * k, Math.Max(24f, f.SpecularPower));
        }

        private void LoadHirshfeldSurfaceEffect()
        {
            if (_device == null || _device.IsDisposed) return;

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? baseDir;

                string[] candidates = new[]
                {
                    Path.Combine(exeDir, "Effects", "HirshfeldSurface.xnb"),
                    Path.Combine(baseDir, "Effects", "HirshfeldSurface.xnb"),
                    Path.Combine(exeDir, "Content", "Effects", "HirshfeldSurface.xnb"),
                    Path.Combine(baseDir, "Content", "Effects", "HirshfeldSurface.xnb"),
                    Path.Combine(exeDir, "..", "..", "..", "Content", "Effects", "HirshfeldSurface.xnb"),
                    Path.Combine(baseDir, "..", "..", "..", "Content", "Effects", "HirshfeldSurface.xnb"),
                };

                string fxFile = null;
                foreach (var c in candidates)
                {
                    try
                    {
                        if (File.Exists(c))
                        {
                            fxFile = Path.GetFullPath(c);
                            break;
                        }
                    }
                    catch { }
                }

                if (fxFile == null)
                {
                    LogWarn("[Hirshfeld] HirshfeldSurface.xnb not found — using BasicEffect fallback");
                    return;
                }

                string contentDir = Path.GetDirectoryName(Path.GetDirectoryName(fxFile));
                string assetName = "Effects/HirshfeldSurface";

                var services = new ServiceContainer();
                services.AddService<IGraphicsDeviceService>(
                    new SimpleGraphicsDeviceService(_device));

                var cm = new ContentManager(services, contentDir);
                _hirshfeldSurfaceEffect = cm.Load<Effect>(assetName);

                LogSuccess($"[Hirshfeld] Shader loaded: {fxFile}");
            }
            catch (Exception ex)
            {
                LogWarn($"[Hirshfeld] Shader load failed: {ex.Message} — using BasicEffect fallback");
                _hirshfeldSurfaceEffect = null;
            }
        }

        private void LoadLocalSpriteFont()
        {
            if (_device == null) return;

            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string exeDir = Path.GetDirectoryName(Application.ExecutablePath) ?? baseDir;

                string[] fontNames = { "SpriteFont1", "SpriteFont" };

                string fontFile = null;
                string assetName = null;

                foreach (var name in fontNames)
                {
                    string[] candidates = new[]
                    {
                        Path.Combine(exeDir, name + ".xnb"),
                        Path.Combine(baseDir, name + ".xnb"),
                        Path.Combine(exeDir, "Content", name + ".xnb"),
                        Path.Combine(baseDir, "Content", name + ".xnb"),
                        Path.Combine(exeDir, "..", "..", "..", "Content", name + ".xnb"),
                        Path.Combine(baseDir, "..", "..", "..", "Content", name + ".xnb"),
                    };

                    foreach (var candidate in candidates)
                    {
                        try
                        {
                            if (File.Exists(candidate))
                            {
                                fontFile = Path.GetFullPath(candidate);
                                assetName = name;
                                break;
                            }
                        }
                        catch { }
                    }

                    if (fontFile != null) break;
                }

                if (fontFile == null)
                {
                    LogWarn("[Hirshfeld] SpriteFont1.xnb / SpriteFont.xnb not found");
                    return;
                }

                string contentDir = Path.GetDirectoryName(fontFile);

                var services = new ServiceContainer();
                services.AddService<IGraphicsDeviceService>(
                    new SimpleGraphicsDeviceService(_device));

                _content = new ContentManager(services, contentDir);
                _spriteFont = _content.Load<SpriteFont>(assetName);

                LogSuccess($"[Hirshfeld] SpriteFont loaded: {fontFile}");
            }
            catch (Exception ex)
            {
                LogWarn($"[Hirshfeld] SpriteFont load failed: {ex.Message}");
                _spriteFont = null;
            }
        }

        #endregion

        #region Vertex buffers — surface

        private void RebuildSurfaceBuffer()
        {
            if (_surface == null || _device == null || _device.IsDisposed) return;

            int n = _surface.VertexCount;
            if (n == 0 || _surface.Indices == null || _surface.Indices.Count < 3)
            {
                _surfaceVB?.Dispose(); _surfaceVB = null;
                _surfaceIBOpaque?.Dispose(); _surfaceIBOpaque = null;
                _surfaceIBTransparent?.Dispose(); _surfaceIBTransparent = null;
                _surfaceVertCount = 0;
                _surfaceIndexCount = 0;
                _surfaceVertexDataCache = null;
                return;
            }

            float r = _surface.BoundingRadius;
            _sceneScale = r > 0.01f ? (30f / r) : 1.0f;
            float s = _sceneScale * _zoomFactor;

            Vector3 shift = _molecule?.MoleculeShift ?? Vector3.Zero;

            Vector3[] normals = EnsureSurfaceNormals();

            var verts = new VertexPositionNormalColor4[n];
            _surfaceVertexDataCache = verts;

            for (int i = 0; i < n; i++)
            {
                Vector3 correctedPos = _surface.Vertices[i] - shift;
                Vector3 pos = correctedPos * s;

                Color c = ResolveVertexColor(i);
                Vector4 colVec = new Vector4(
                    c.R / 255f, c.G / 255f, c.B / 255f, c.A / 255f);

                verts[i] = new VertexPositionNormalColor4(
                    pos, normals[i], colVec);
            }

            _highlightCenters.Clear();
            if (_highlightedBin.binDe >= 0)
            {
                if (_vertexBins == null)
                {
                    LogWarn("[Hirshfeld.DEBUG] _highlightedBin set but _vertexBins = NULL");
                }
                else
                {
                    int matchCount = 0;
                    // greedy clustering of the matching vertices (1.5 Å) -> one ring per patch (max 24)
                    var clSum = new List<Vector3>();
                    var clCnt = new List<int>();
                    for (int i = 0; i < n && i < _vertexBins.Length; i++)
                    {
                        if (_vertexBins[i].binDe == _highlightedBin.binDe
                            && _vertexBins[i].binDi == _highlightedBin.binDi)
                        {
                            matchCount++;
                            Vector3 v = _surface.Vertices[i];
                            int found = -1;
                            for (int c = 0; c < clSum.Count; c++)
                            {
                                if (Vector3.DistanceSquared(clSum[c] / clCnt[c], v) < 2.25f) { found = c; break; }
                            }
                            if (found >= 0) { clSum[found] += v; clCnt[found]++; }
                            else if (clSum.Count < 24) { clSum.Add(v); clCnt.Add(1); }
                        }
                    }
                    for (int c = 0; c < clSum.Count; c++)
                        _highlightCenters.Add(clSum[c] / clCnt[c]);

                    LogInfo($"[Hirshfeld.DEBUG] Highlight ({_highlightedBin.binDe},{_highlightedBin.binDi}) " +
                            $"→ {matchCount}/{n} vertices match");
                }
            }

            _surfaceVB?.Dispose();
            _surfaceVB = new VertexBuffer(_device,
                VertexPositionNormalColor4.VertexDeclaration,
                n, BufferUsage.WriteOnly);
            _surfaceVB.SetData(verts);
            _surfaceVertCount = n;

            var indices = _surface.Indices.ToArray();
            _surfaceIndexCount = indices.Length;

            _surfaceIBOpaque?.Dispose();
            _surfaceIBOpaque = new IndexBuffer(_device, IndexElementSize.ThirtyTwoBits,
                indices.Length, BufferUsage.WriteOnly);
            _surfaceIBOpaque.SetData(indices);

            _surfaceIBTransparent?.Dispose();
            _surfaceIBTransparent = new IndexBuffer(_device, IndexElementSize.ThirtyTwoBits,
                indices.Length, BufferUsage.WriteOnly);
            _surfaceIBTransparent.SetData(indices);

            if (_sortedIndices == null || _sortedIndices.Length != indices.Length)
                _sortedIndices = new int[indices.Length];

            _indicesSorted = false;
        }

        private Vector3[] EnsureSurfaceNormals()
        {
            int n = _surface.VertexCount;

            if (_surface.Normals != null && _surface.Normals.Count == n)
            {
                bool anyNonZero = false;
                for (int i = 0; i < n; i++)
                {
                    if (_surface.Normals[i].LengthSquared() > 1e-6f)
                    {
                        anyNonZero = true;
                        break;
                    }
                }
                if (anyNonZero)
                    return _surface.Normals.ToArray();
            }

            var normals = new Vector3[n];
            var verts = _surface.Vertices;
            var inds = _surface.Indices;

            for (int i = 0; i < inds.Count; i += 3)
            {
                int ia = inds[i], ib = inds[i + 1], ic = inds[i + 2];
                if (ia >= n || ib >= n || ic >= n) continue;

                Vector3 a = verts[ia], b = verts[ib], c = verts[ic];
                Vector3 nrm = Vector3.Cross(b - a, c - a);
                float lenSq = nrm.LengthSquared();
                if (lenSq < 1e-9f) continue;

                normals[ia] += nrm;
                normals[ib] += nrm;
                normals[ic] += nrm;
            }

            for (int i = 0; i < n; i++)
            {
                float len = normals[i].Length();
                normals[i] = len > 1e-9f ? normals[i] / len : Vector3.UnitY;
                normals[i] = -normals[i];
            }

            _surface.Normals = new List<Vector3>(normals);
            return normals;
        }

        private Color ResolveVertexColor(int vertexIndex)
        {
            byte a = _alphaValue;
            byte r, g, b;

            // ═══ 1) Bin highlight ═══
            if (_highlightedBin.binDe >= 0 && _vertexBins != null
                && vertexIndex < _vertexBins.Length
                && _vertexBins[vertexIndex].binDe == _highlightedBin.binDe
                && _vertexBins[vertexIndex].binDi == _highlightedBin.binDi)
            {
                return new Color((byte)255, (byte)255, (byte)0, a);
            }

            // ═══ 2) Gray-out outside filtrem ═══
            if (_activeContactFilter != null
                && _contactTypes != null
                && vertexIndex < _contactTypes.Length)
            {
                string typ = _contactTypes[vertexIndex];
                bool pass = _activeContactFilter.Count > 0
                            && !string.IsNullOrEmpty(typ)
                            && _activeContactFilter.Contains(typ);

                if (!pass)
                {
                    byte grayA = (byte)Math.Min((int)a, 120);
                    return new Color((byte)180, (byte)180, (byte)180, grayA);
                }
            }

            // ═══ 3) Property mapping ═══
            // Since 3.7.8 one colour map (window list) for every property: the value is normalised to
            // u = 0 … 1 between the low and high end of the property scale (GetPropertyScale, the same
            // numbers as in the legend) and coloured by MapColor. Before, each property had a fixed scale
            // of its own (d_norm red-white-blue, charge green-yellow-red, hydrophobicity blue-white-brown …).
            if (_propertyMode == HirshfeldPropertyMode.BaseColor
                || !GetPropertyScale(out float lo, out float hi, out _, out _, out _))
            {
                r = 100; g = 170; b = 240;
            }
            else
            {
                float v = PropertyValue(vertexIndex);
                if (float.IsNaN(v))
                {
                    r = g = b = 200;
                }
                else
                {
                    float u = hi - lo > 1e-9f ? (v - lo) / (hi - lo) : 0.5f;
                    MapColor(OrientU(u), out r, out g, out b);
                }
            }

            // Coloured parts are drawn more opaque than white/grey ones (since 3.7.8): on a transparent
            // surface the colours no longer mix with the background and the back side, while the white
            // parts stay see-through. Saturation 1 → half-way from the slider alpha to opaque.
            if (a < 255 && _propertyMode != HirshfeldPropertyMode.BaseColor)
            {
                int mx = Math.Max(r, Math.Max(g, b)), mn = Math.Min(r, Math.Min(g, b));
                float sat = mx > 0 ? (mx - mn) / (float)mx : 0f;
                a = (byte)Math.Min(255, (int)(a + (255 - a) * 0.5f * sat + 0.5f));
            }

            return new Color(r, g, b, a);
        }

        /// <summary>Hue from red (t = 0) over yellow, green, cyan to blue (t = 1), full saturation.</summary>
        private static void RainbowRedToBlue(float t, out byte r, out byte g, out byte b)
        {
            float h = Math.Clamp(t, 0f, 1f) * 4f;      // 0 red, 1 yellow, 2 green, 3 cyan, 4 blue
            float u = h - MathF.Floor(h);
            int seg = Math.Min(3, (int)h);
            float rr, gg, bb;
            switch (seg)
            {
                case 0: rr = 1f; gg = u; bb = 0f; break;          // red → yellow
                case 1: rr = 1f - u; gg = 1f; bb = 0f; break;     // yellow → green
                case 2: rr = 0f; gg = 1f; bb = u; break;          // green → cyan
                default: rr = 0f; gg = 1f - u; bb = 1f; break;    // cyan → blue
            }
            if (h >= 4f) { rr = 0f; gg = 0f; bb = 1f; }
            r = (byte)(255 * rr);
            g = (byte)(255 * gg);
            b = (byte)(255 * bb);
        }

        /// <summary>1st and 99th percentile of d_e and d_i on the current surface (recomputed when the arrays change).</summary>
        private void EnsureDistanceRanges()
        {
            if (_surface == null) return;
            static (float Lo, float Hi) Range(float[] v)
            {
                if (v == null || v.Length == 0) return (0.8f, 2.6f);
                var sorted = v.Where(x => x > 0f && float.IsFinite(x)).ToArray();
                if (sorted.Length == 0) return (0.8f, 2.6f);
                Array.Sort(sorted);
                float lo = sorted[(int)(0.01 * (sorted.Length - 1))];
                float hi = sorted[(int)(0.99 * (sorted.Length - 1))];
                return hi - lo > 1e-3f ? (lo, hi) : (lo - 0.1f, hi + 0.1f);
            }
            if (!ReferenceEquals(_rangeDe, _surface.DE))
            {
                (_deLo, _deHi) = Range(_surface.DE);
                _rangeDe = _surface.DE;
            }
            if (!ReferenceEquals(_rangeDi, _surface.DI))
            {
                (_diLo, _diHi) = Range(_surface.DI);
                _rangeDi = _surface.DI;
            }
        }

        private (float yaw, float pitch) GetCameraAngles()
        {
            if (_camera == null) return (0f, 0f);

            Matrix r = _camera.Rotate;

            float pitch = MathF.Asin(Math.Clamp(-r.M32, -1f, 1f));
            float yaw = MathF.Atan2(r.M31, r.M33);

            return (yaw, pitch);
        }

        private bool HasCameraRotatedEnough()
        {
            var (yaw, pitch) = GetCameraAngles();

            float dyaw = MathF.Abs(yaw - _lastSortYaw);
            float dpitch = MathF.Abs(pitch - _lastSortPitch);

            if (dyaw > MathF.PI)
                dyaw = 2 * MathF.PI - dyaw;

            float thresholdRad = SORT_ANGLE_THRESHOLD_DEG * MathF.PI / 180f;

            return dyaw > thresholdRad || dpitch > thresholdRad;
        }

        private void SaveSortAngles()
        {
            var (yaw, pitch) = GetCameraAngles();
            _lastSortYaw = yaw;
            _lastSortPitch = pitch;
        }

        private void SortSurfaceTrianglesBackToFront(Matrix world, Matrix view)
        {
            if (_surface == null || !_surface.IsValid) return;
            if (_surfaceIBTransparent == null) return;
            if (_surfaceVertexDataCache == null) return;

            int triCount = _surfaceIndexCount / 3;
            if (triCount == 0) return;

            if (_sortedIndices == null || _sortedIndices.Length != _surfaceIndexCount)
                _sortedIndices = new int[_surfaceIndexCount];

            Matrix wv = world * view;

            var triZ = new (int idx, float z)[triCount];
            var inds = _surface.Indices;

            for (int t = 0; t < triCount; t++)
            {
                int i0 = inds[t * 3];
                int i1 = inds[t * 3 + 1];
                int i2 = inds[t * 3 + 2];

                Vector3 c0 = _surfaceVertexDataCache[i0].Position;
                Vector3 c1 = _surfaceVertexDataCache[i1].Position;
                Vector3 c2 = _surfaceVertexDataCache[i2].Position;

                Vector3 center = (c0 + c1 + c2) / 3f;
                Vector3 viewPos = Vector3.Transform(center, wv);

                triZ[t] = (t, viewPos.Z);
            }

            Array.Sort(triZ, (a, b) => a.z.CompareTo(b.z));

            for (int t = 0; t < triCount; t++)
            {
                int src = triZ[t].idx * 3;
                int dst = t * 3;

                _sortedIndices[dst] = inds[src];
                _sortedIndices[dst + 1] = inds[src + 1];
                _sortedIndices[dst + 2] = inds[src + 2];
            }

            _surfaceIBTransparent.SetData(_sortedIndices);

            _indicesSorted = true;
        }

        private void RebuildWireframeBuffer()
        {
            if (_surface == null || _device == null || _device.IsDisposed)
            {
                _wireframeVB?.Dispose();
                _wireframeVB = null;
                _wireframeVertCount = 0;
                return;
            }

            if (_surface.TriangleCount > 200000)
            {
                LogWarn("[Hirshfeld] Wireframe skipped — too many triangles");
                _wireframeVB?.Dispose();
                _wireframeVB = null;
                _wireframeVertCount = 0;
                return;
            }

            var edges = new HashSet<(int, int)>();
            var indices = _surface.Indices;

            for (int i = 0; i < indices.Count; i += 3)
            {
                int a = indices[i];
                int b = indices[i + 1];
                int c = indices[i + 2];

                void AddEdge(int v1, int v2)
                {
                    int lo = Math.Min(v1, v2);
                    int hi = Math.Max(v1, v2);
                    edges.Add((lo, hi));
                }

                AddEdge(a, b);
                AddEdge(b, c);
                AddEdge(c, a);
            }

            var lineVerts = new List<VertexPositionColor>(edges.Count * 2);
            Color lc = new Color((byte)40, (byte)40, (byte)40, (byte)200);

            float s = _sceneScale * _zoomFactor;
            Vector3 shift = _molecule?.MoleculeShift ?? Vector3.Zero;

            foreach (var (v1, v2) in edges)
            {
                var p1 = (_surface.Vertices[v1] - shift) * s;
                var p2 = (_surface.Vertices[v2] - shift) * s;
                lineVerts.Add(new VertexPositionColor(p1, lc));
                lineVerts.Add(new VertexPositionColor(p2, lc));
            }

            _wireframeVB?.Dispose();
            _wireframeVB = new VertexBuffer(_device, VertexPositionColor.VertexDeclaration,
                lineVerts.Count, BufferUsage.WriteOnly);
            _wireframeVB.SetData(lineVerts.ToArray());
            _wireframeVertCount = lineVerts.Count;
        }

        #endregion

        #region Molecule rendering — TAL style

        private void DrawMoleculeTALStyle(Matrix world, Matrix view, Matrix proj)
        {
            if (_molecule == null || _device == null || _device.IsDisposed) return;
            if (_atomEffect == null) return;

            if (_smallBallMeshes == null || _smallRodMeshes == null || _bigBallMeshes == null)
            {
                LoadAtomModels();
                if (_smallBallMeshes == null || _smallRodMeshes == null) return;
            }

            float s = _sceneScale * _zoomFactor;
            Matrix scaleRotate = Matrix.CreateScale(s, s, s) * world;

            int atomCount = _molecule.NumberOfAtoms;
            Matrix sortMatrix = world * view * proj;

            if (_sortDirty || sortMatrix != _lastSortMatrix ||
                _zDepthCache == null || _zDepthCache.Length != atomCount)
            {
                OrderAtoms3D(sortMatrix, atomCount);
                _lastSortMatrix = sortMatrix;
                _sortDirty = false;
            }

            _atomEffect.View = view;
            _atomEffect.Projection = proj;

            _atomEffect.AmbientLightColor = Vector3.One * Flags.Instance.AmbientIntensity;
            _atomEffect.SpecularColor = Flags.Instance.SpecularColor;
            _atomEffect.SpecularPower = Flags.Instance.SpecularPower;
            _atomEffect.Alpha = 1.0f;

            _atomEffect.DirectionalLight0.Enabled = Flags.Instance.Enabled;
            _atomEffect.DirectionalLight0.Direction = Vector3.Normalize(Flags.Instance.LightDirection);
            _atomEffect.DirectionalLight0.DiffuseColor = Vector3.One * Flags.Instance.DiffuseIntensity;
            _atomEffect.DirectionalLight0.SpecularColor = Flags.Instance.SpecularColor;

            if (Flags.Instance.Light2Enabled)
            {
                _atomEffect.DirectionalLight1.Enabled = true;
                _atomEffect.DirectionalLight1.Direction = Vector3.Normalize(Flags.Instance.Light2Direction);
                _atomEffect.DirectionalLight1.DiffuseColor = Flags.Instance.Light2DiffuseColor;
                _atomEffect.DirectionalLight1.SpecularColor = Flags.Instance.Light2SpecularColor;
            }
            else
            {
                _atomEffect.DirectionalLight1.Enabled = false;
            }

            _device.DepthStencilState = _depthDefaultWrite;
            _device.BlendState = BlendState.Opaque;
            _device.RasterizerState = RasterizerState.CullCounterClockwise;

            // As in the main view (Draw.DrawSingleAtom / OrderAtoms3D): the style of each atom
            // (atom.style — it can differ per atom) and no hydrogens while "Show Hydrogens" is off.
            // Until 3.7.6 the global Flags.Presentation was used for all atoms and style 4 drew no sticks.
            bool showH = Flags.Instance.ShowHydrogens;

            for (int i = 0; i < atomCount; i++)
            {
                int atomIdx = _zDepthCache[i].index;
                if (atomIdx < 0) continue;

                var atom = _molecule.atom[atomIdx];
                if (!atom.show) continue;
                if (!showH && atom.AtomicNumber == 1) continue;

                Vector3 pos = atom.Coordinate;
                Vector3 color = GetAtomColorVec(atom);

                _atomEffect.DiffuseColor = color;
                _atomEffect.AmbientLightColor = color * Flags.Instance.AmbientIntensity;
                _atomEffect.DirectionalLight0.DiffuseColor = color * Flags.Instance.DiffuseIntensity;
                if (_atomEffect.DirectionalLight1.Enabled)
                    _atomEffect.DirectionalLight1.DiffuseColor = color * Flags.Instance.Light2DiffuseColor;

                switch (atom.style)
                {
                    case 0:
                        DrawAtomCPK(atom, pos, scaleRotate);
                        break;

                    case 1:
                        DrawAtomSticks(atomIdx, scaleRotate);
                        break;

                    case 2:
                    case 4:
                        DrawAtomSticks(atomIdx, scaleRotate);
                        DrawAtomBalls(atom, pos, scaleRotate);
                        break;

                    case 3:
                        DrawAtomSticks(atomIdx, scaleRotate);
                        DrawAtomEllipsoid(atom, pos, scaleRotate);
                        break;

                    default:
                        DrawAtomBalls(atom, pos, scaleRotate);
                        break;
                }
            }
        }

        private void OrderAtoms3D(Matrix rotateViewProjMatrix, int atomCount)
        {
            if (_zDepthCache == null || _zDepthCache.Length != atomCount)
                _zDepthCache = new (int index, float z)[atomCount];

            for (int i = 0; i < atomCount; i++)
            {
                if (!_molecule.atom[i].show)
                {
                    _zDepthCache[i] = (-1, float.MinValue);
                    continue;
                }

                var v = Vector3.Transform(_molecule.atom[i].Coordinate, rotateViewProjMatrix);
                _zDepthCache[i] = (i, v.Z);
            }

            Array.Sort(_zDepthCache, (a, b) => b.z.CompareTo(a.z));
        }

        private void DrawAtomCPK(Molecule.Atom atom, Vector3 pos, Matrix scaleRotate)
        {
            float size = _molecule.GetVdwRadius(atom.AtomicNumber) / RuntimeIcosphere.BASE_RADIUS;

            Matrix atomMatrix = Matrix.CreateScale(size, size, size)
 * Matrix.CreateTranslation(pos)
 * scaleRotate;

            DrawModelWithEffect(_bigBallMeshes, _bigBallTransforms, atomMatrix);
        }

        private void DrawAtomBalls(Molecule.Atom atom, Vector3 pos, Matrix scaleRotate)
        {
            float baseRadius = IsMetal(atom.AtomicNumber)
                ? Flags.Instance.BallRadiusMetal
                : Flags.Instance.BallRadiusNonMetal;

            if (atom.AtomicNumber == 1)
                baseRadius *= Flags.Instance.HydrogenBallScale;

            Matrix atomMatrix = Matrix.CreateScale(baseRadius, baseRadius, baseRadius)
 * Matrix.CreateTranslation(pos)
 * scaleRotate;

            DrawModelWithEffect(_bigBallMeshes, _bigBallTransforms, atomMatrix);
        }

        private void DrawAtomEllipsoid(Molecule.Atom atom, Vector3 pos, Matrix scaleRotate)
        {
            float probability = Flags.Instance.ATP_Probability;
            Matrix ellipsoidMatrix;

            if (atom.isAnisotropic && atom.Un != Matrix.Identity)
            {
                Matrix scaleMatrix = Matrix.CreateScale(probability, probability, probability);
                Matrix scaledUn = atom.Un * scaleMatrix;

                ellipsoidMatrix = atom.Transformation
 * scaledUn
 * Matrix.CreateTranslation(pos)
 * scaleRotate;
            }
            else
            {
                float r = IsMetal(atom.AtomicNumber)
                    ? Flags.Instance.BallRadiusMetal
                    : Flags.Instance.BallRadiusNonMetal;

                if (atom.AtomicNumber == 1)
                    r *= Flags.Instance.HydrogenBallScale;

                ellipsoidMatrix = Matrix.CreateScale(r, r, r)
 * Matrix.CreateTranslation(pos)
 * scaleRotate;
            }

            DrawModelWithEffect(_bigBallMeshes, _bigBallTransforms, ellipsoidMatrix);
        }

        private void DrawAtomSticks(int atomIdx, Matrix scaleRotate)
        {
            var atom = _molecule.atom[atomIdx];
            int bondCount = atom.NrBondedAtoms;
            if (bondCount <= 0) return;

            float stickRadius = Flags.Instance.StickRadius;
            float stickFactor = Flags.Instance.StickRadiusFactor;
            bool showH = Flags.Instance.ShowHydrogens;

            for (int j = 0; j < bondCount; j++)
            {
                // as in the main view: no half-bond towards a hidden atom or a hidden hydrogen
                if (atom.BondedAtom != null && j < atom.BondedAtom.Length)
                {
                    int partner = atom.BondedAtom[j];
                    if (partner >= 0 && partner < _molecule.NumberOfAtoms)
                    {
                        if (!_molecule.atom[partner].show) continue;
                        if (!showH && _molecule.atom[partner].AtomicNumber == 1) continue;
                    }
                }

                float distance = atom.Distance[j];
                if (distance <= 0) continue;

                float angleZ = atom.AngleZ[j];
                float angleXY = atom.AngleXY[j];

                Matrix bondMatrix = Matrix.CreateScale(
                                        stickFactor * distance,
                                        stickRadius,
                                        stickRadius)
 * Matrix.CreateRotationY(angleZ)
 * Matrix.CreateRotationZ(angleXY);

                Matrix atomMatrix = bondMatrix
 * Matrix.CreateTranslation(atom.Coordinate)
 * scaleRotate;

                DrawModelWithEffect(_smallRodMeshes, _smallRodTransforms, atomMatrix);
            }
        }

        private void DrawModelWithEffect(ModelMesh[] meshes, Matrix[] transforms, Matrix atomMatrix)
        {
            if (meshes == null || transforms == null) return;

            foreach (var mesh in meshes)
            {
                Matrix world = transforms[mesh.ParentBone.Index] * atomMatrix;

                foreach (BasicEffect effect in mesh.Effects)
                {
                    effect.World = world;
                    effect.View = _atomEffect.View;
                    effect.Projection = _atomEffect.Projection;
                    effect.LightingEnabled = _atomEffect.LightingEnabled;
                    effect.PreferPerPixelLighting = _atomEffect.PreferPerPixelLighting;
                    effect.VertexColorEnabled = false;
                    effect.TextureEnabled = false;

                    effect.AmbientLightColor = _atomEffect.AmbientLightColor;
                    effect.DiffuseColor = _atomEffect.DiffuseColor;
                    effect.SpecularColor = _atomEffect.SpecularColor;
                    effect.SpecularPower = _atomEffect.SpecularPower;
                    effect.Alpha = _atomEffect.Alpha;

                    effect.DirectionalLight0.Enabled = _atomEffect.DirectionalLight0.Enabled;
                    effect.DirectionalLight0.Direction = _atomEffect.DirectionalLight0.Direction;
                    effect.DirectionalLight0.DiffuseColor = _atomEffect.DirectionalLight0.DiffuseColor;
                    effect.DirectionalLight0.SpecularColor = _atomEffect.DirectionalLight0.SpecularColor;

                    effect.DirectionalLight1.Enabled = _atomEffect.DirectionalLight1.Enabled;
                    effect.DirectionalLight1.Direction = _atomEffect.DirectionalLight1.Direction;
                    effect.DirectionalLight1.DiffuseColor = _atomEffect.DirectionalLight1.DiffuseColor;
                    effect.DirectionalLight1.SpecularColor = _atomEffect.DirectionalLight1.SpecularColor;
                }

                mesh.Draw();
            }
        }

        private Vector3 GetAtomColorVec(Molecule.Atom atom)
        {
            int mode = Flags.Instance.ColorMode;

            if (mode == 4)
            {
                if (atom.CustomColor.X >= 0f && atom.CustomColor.Y >= 0f && atom.CustomColor.Z >= 0f)
                    return atom.CustomColor;
            }

            int z = atom.AtomicNumber;
            if (z > 0 && z < VdwParameters.color.Length)
                return VdwParameters.color[z];

            return new Vector3(0.6f, 0.6f, 0.6f);
        }

        private static bool IsMetal(int atomicNumber)
        {
            return atomicNumber >= 3 && atomicNumber <= 4 ||
                   atomicNumber >= 11 && atomicNumber <= 12 ||
                   atomicNumber >= 19 && atomicNumber <= 31 ||
                   atomicNumber >= 37 && atomicNumber <= 50 ||
                   atomicNumber >= 55 && atomicNumber <= 83 ||
                   atomicNumber >= 87 && atomicNumber <= 112;
        }

        #endregion

        #region Vertex buffers — axes, cell

        private void RebuildAxesBuffer()
        {
            if (_device == null || _device.IsDisposed) return;

            float L = 20f;

            var verts = new VertexPositionColor[]
            {
                new VertexPositionColor(new Vector3(0, 0, 0), new Color(255, 0, 0)),
                new VertexPositionColor(new Vector3(L, 0, 0), new Color(255, 0, 0)),

                new VertexPositionColor(new Vector3(0, 0, 0), new Color(0, 255, 0)),
                new VertexPositionColor(new Vector3(0, L, 0), new Color(0, 255, 0)),

                new VertexPositionColor(new Vector3(0, 0, 0), new Color(0, 128, 255)),
                new VertexPositionColor(new Vector3(0, 0, L), new Color(0, 128, 255)),
            };

            _axesVB?.Dispose();
            _axesVB = new VertexBuffer(_device, VertexPositionColor.VertexDeclaration,
                verts.Length, BufferUsage.WriteOnly);
            _axesVB.SetData(verts);
            _axesVertCount = verts.Length;
        }

        private void RebuildCellBuffer()
        {
            if (_device == null || _device.IsDisposed || _molecule == null)
            {
                _cellVB?.Dispose();
                _cellVB = null;
                _cellVertCount = 0;
                return;
            }

            Matrix fracToCart = Matrix.Transpose(_molecule.FractionaltoCarttesianMatrix(0, 0, 0));

            float s = _sceneScale * _zoomFactor;
            Vector3 shift = _molecule.MoleculeShift;

            Vector3[] corners = new Vector3[8];
            for (int ix = 0; ix < 2; ix++)
                for (int iy = 0; iy < 2; iy++)
                    for (int iz = 0; iz < 2; iz++)
                    {
                        int idx = (ix << 2) | (iy << 1) | iz;
                        Vector3 frac = new Vector3(ix, iy, iz);
                        Vector3 cart = Vector3.Transform(frac, fracToCart);
                        cart -= shift;
                        corners[idx] = cart * s;
                    }

            var edges = new List<(int, int)>();
            for (int a = 0; a < 8; a++)
            {
                for (int bit = 0; bit < 3; bit++)
                {
                    int b = a | (1 << bit);
                    if (b != a && b < 8)
                    {
                        int lo = Math.Min(a, b);
                        int hi = Math.Max(a, b);
                        if (!edges.Contains((lo, hi)))
                            edges.Add((lo, hi));
                    }
                }
            }

            var lineVerts = new List<VertexPositionColor>(edges.Count * 2);
            Color cellColor = new Color((byte)255, (byte)200, (byte)80, (byte)220);

            foreach (var (c1, c2) in edges)
            {
                lineVerts.Add(new VertexPositionColor(corners[c1], cellColor));
                lineVerts.Add(new VertexPositionColor(corners[c2], cellColor));
            }

            _cellVB?.Dispose();
            _cellVB = new VertexBuffer(_device, VertexPositionColor.VertexDeclaration,
                lineVerts.Count, BufferUsage.WriteOnly);
            _cellVB.SetData(lineVerts.ToArray());
            _cellVertCount = lineVerts.Count;
        }

        #endregion

        #region Rendering

        private void RenderFrame()
        {
            if (_disposed || !_deviceReady || _device == null || _device.IsDisposed) return;
            if (_panel == null || !_panel.IsHandleCreated || !_panel.Visible) return;
            // Since 3.7.6 the view is also drawn while a surface is being generated: the calculation runs on
            // the thread pool and builds a new HirshfeldSurface, while _surface (the previous one, or none)
            // is replaced only on the UI thread when it is finished — so the molecule and the old surface
            // can be rotated and zoomed meanwhile. (Until 3.7.6: "if (_isGenerating) return;".)
            try
            {
                if (_panel.Width > 0 && _panel.Height > 0)
                {
                    var pp = _device.PresentationParameters;
                    if (pp.BackBufferWidth != _panel.Width || pp.BackBufferHeight != _panel.Height)
                    {
                        int newW = Math.Max(_panel.Width, 1);
                        int newH = Math.Max(_panel.Height, 1);

                        if (Math.Abs(pp.BackBufferWidth - newW) > 4 ||
                            Math.Abs(pp.BackBufferHeight - newH) > 4)
                        {
                            pp.BackBufferWidth = newW;
                            pp.BackBufferHeight = newH;

                            try { _device.Reset(pp); }
                            catch { return; }

                            if (_camera != null)
                            {
                                _camera.GraphicsDevice = _device;
                                _camera.MarkChanged();
                                _camera.ApplyEffects();
                            }

                            _sortDirty = true;
                            _indicesSorted = false;
                        }
                    }
                }

                Vector3 currentShift = _molecule?.MoleculeShift ?? Vector3.Zero;
                if (currentShift != _lastMoleculeShift)
                {
                    LogInfo($"[Hirshfeld] MoleculeShift changed: " +
                            $"({_lastMoleculeShift.X:F3},{_lastMoleculeShift.Y:F3},{_lastMoleculeShift.Z:F3}) → " +
                            $"({currentShift.X:F3},{currentShift.Y:F3},{currentShift.Z:F3})");

                    _lastMoleculeShift = currentShift;

                    if (_surface != null && _surface.IsValid)
                    {
                        RebuildSurfaceBuffer();
                        RebuildWireframeBuffer();
                        _indicesSorted = false;
                        _sortDirty = true;
                    }

                    RebuildCellBuffer();
                }

                if (_dirtyVertexColors && _surface != null)
                {
                    RebuildSurfaceBuffer();
                    _dirtyVertexColors = false;
                }
                _camera.MarkChanged();
                _camera?.ApplyEffects();

                _device.Clear(Flags.Instance.color1);

                float aspect = _device.Viewport.AspectRatio;
                if (aspect < 0.001f) aspect = 1f;

                Matrix world = _camera.Rotate * _camera.Translate;
                Matrix view = Matrix.CreateLookAt(
                    new Vector3(0, 0, 100), Vector3.Zero, Vector3.Up);

                Matrix proj = Flags.Instance.PerspectiveMode
                    ? Matrix.CreatePerspectiveFieldOfView(
                        MathHelper.PiOver4, aspect, 0.1f, 10000f)
                    : Matrix.CreateOrthographic(80 * aspect, 80, 0.1f, 10000f);

                if (_surfaceEffect != null)
                {
                    _surfaceEffect.World = world;
                    _surfaceEffect.View = view;
                    _surfaceEffect.Projection = proj;
                }

                if (_showMolecule)
                {
                    DrawMoleculeTALStyle(world, view, proj);
                }

                if (_showMesh
                    && _surfaceVB != null && _surfaceVertCount > 0
                    && _surfaceIndexCount >= 3
                    && _surfaceIBOpaque != null
                    && _surfaceIBTransparent != null)
                {
                    {
                        bool cameraStopped = _camera != null && !_camera.IsActivelyMoving;
                        bool cameraRotatedEnough = HasCameraRotatedEnough();
                        bool activelyMoving = _camera != null && _camera.IsActivelyMoving;

                        if (!_indicesSorted
                            || (cameraStopped && cameraRotatedEnough)
                            || activelyMoving)
                        {
                            SortSurfaceTrianglesBackToFront(world, view);
                            SaveSortAngles();
                        }

                        _device.Indices = _surfaceIBTransparent;
                    }

                    _device.SetVertexBuffer(_surfaceVB);

                    if (_hirshfeldSurfaceEffect != null)
                    {
                        DrawSurfaceWithShader(world, view, proj);
                    }
                    else if (_surfaceEffect != null)
                    {
                        bool opaque = _alphaValue >= 240;

                        _device.BlendState = opaque
                            ? BlendState.Opaque
                            : BlendState.AlphaBlend;
                        _device.DepthStencilState = opaque
                            ? _depthDefaultWrite
                            : _depthReadNoWrite;
                        _device.RasterizerState = RasterizerState.CullNone;

                        foreach (var pass in _surfaceEffect.CurrentTechnique.Passes)
                        {
                            pass.Apply();
                            _device.DrawIndexedPrimitives(
                                PrimitiveType.TriangleList,
                                0, 0,
                                _surfaceVertCount,
                                0,
                                _surfaceIndexCount / 3);
                        }
                    }

                    _device.Indices = null;
                }

                if (_showWireframe && _wireframeVB != null && _wireframeVertCount > 0)
                {
                    _device.DepthStencilState = DepthStencilState.DepthRead;
                    _device.BlendState = BlendState.AlphaBlend;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = proj;

                    _device.SetVertexBuffer(_wireframeVB);
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0,
                            _wireframeVertCount / 2);
                    }
                    _device.DepthStencilState = _depthDefaultWrite;
                }

                if (_showAxes && _axesVB != null && _axesVertCount > 0)
                {
                    _device.DepthStencilState = DepthStencilState.None;
                    _device.BlendState = BlendState.Opaque;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = proj;

                    _device.SetVertexBuffer(_axesVB);
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0, _axesVertCount / 2);
                    }
                    _device.DepthStencilState = _depthDefaultWrite;
                }

                if (_showCell && _cellVB != null && _cellVertCount > 0)
                {
                    _device.DepthStencilState = DepthStencilState.None;
                    _device.BlendState = BlendState.Opaque;
                    _device.RasterizerState = RasterizerState.CullNone;

                    _effect.World = world;
                    _effect.View = view;
                    _effect.Projection = proj;

                    _device.SetVertexBuffer(_cellVB);
                    foreach (var pass in _effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        _device.DrawPrimitives(PrimitiveType.LineList, 0, _cellVertCount / 2);
                    }
                    _device.DepthStencilState = _depthDefaultWrite;
                }

                DrawHighlightRings(world, view, proj);
                DrawColorLegend();

                _device.Present();
            }
            catch (Exception ex)
            {
                LogError($"[Hirshfeld] Render error: {ex.Message}");
            }
        }

        /// <summary>
        /// Draws a screen-space ring (dark outline + white ring) around the point(s) selected in the fingerprint,
        /// so the yellow spot is easy to find on the surface. Always visible (no depth test).
        /// </summary>
        private void DrawHighlightRings(Matrix world, Matrix view, Matrix proj)
        {
            if (_highlightedBin.binDe < 0 || _highlightCenters.Count == 0) return;
            if (_spriteBatch == null || _pixelTexture == null || _surface == null) return;

            float s = _sceneScale * _zoomFactor;
            Vector3 shift = _molecule?.MoleculeShift ?? Vector3.Zero;
            var vp = _device.Viewport;
            float radius = Math.Max(12f, vp.Height / 28f);

            _spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.PointClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            try
            {
                foreach (var c in _highlightCenters)
                {
                    Vector3 p = vp.Project((c - shift) * s, proj, view, world);
                    if (p.Z < 0f || p.Z > 1f) continue;
                    var center = new Vector2(p.X, p.Y);
                    DrawScreenCircle(center, radius, 5f, new Color(0, 0, 0, 230));     // dark outline (contrast on light surfaces)
                    DrawScreenCircle(center, radius, 2.5f, new Color(255, 255, 255, 255)); // white ring
                }
            }
            finally
            {
                _spriteBatch.End();
                _device.DepthStencilState = _depthDefaultWrite;
                _device.BlendState = BlendState.Opaque;
            }
        }

        private void DrawScreenCircle(Vector2 center, float radius, float thickness, Color color)
        {
            const int segments = 48;
            Vector2 prev = center + new Vector2(radius, 0f);
            for (int i = 1; i <= segments; i++)
            {
                float a = MathHelper.TwoPi * i / segments;
                Vector2 cur = center + new Vector2((float)Math.Cos(a), (float)Math.Sin(a)) * radius;
                Vector2 d = cur - prev;
                float len = d.Length();
                if (len > 0.01f)
                {
                    float angle = (float)Math.Atan2(d.Y, d.X);
                    // slight overlap so that segments join without gaps
                    _spriteBatch.Draw(_pixelTexture, prev, null, color, angle,
                        new Vector2(0f, 0.5f), new Vector2(len + 0.75f, thickness), SpriteEffects.None, 0f);
                }
                prev = cur;
            }
        }

        private void DrawSurfaceWithShader(Matrix world, Matrix view, Matrix proj)
        {
            if (_hirshfeldSurfaceEffect == null) return;

            var fx = _hirshfeldSurfaceEffect;

            fx.Parameters["World"]?.SetValue(world);
            fx.Parameters["View"]?.SetValue(view);
            fx.Parameters["Projection"]?.SetValue(proj);
            fx.Parameters["CameraPosition"]?.SetValue(_camera.g_cameraPos);

            var lights = SurfaceLighting();

            fx.Parameters["Light1Enabled"]?.SetValue(Flags.Instance.Enabled ? 1f : 0f);
            fx.Parameters["LightDirection"]?.SetValue(
                Vector3.Normalize(Flags.Instance.LightDirection));
            fx.Parameters["LightDiffuseColor"]?.SetValue(lights.Diffuse1);
            fx.Parameters["LightSpecularColor"]?.SetValue(
                Flags.Instance.SpecularColor);

            fx.Parameters["Light2Enabled"]?.SetValue(Flags.Instance.Light2Enabled ? 1f : 0f);
            fx.Parameters["Light2Direction"]?.SetValue(
                Vector3.Normalize(Flags.Instance.Light2Direction));
            fx.Parameters["Light2DiffuseColor"]?.SetValue(lights.Diffuse2);
            fx.Parameters["Light2SpecularColor"]?.SetValue(
                Flags.Instance.Light2SpecularColor);

            fx.Parameters["AmbientColor"]?.SetValue(lights.Ambient);
            fx.Parameters["SpecularColor"]?.SetValue(
                Flags.Instance.SpecularColor * 0.25f);
            fx.Parameters["SpecularPower"]?.SetValue(lights.SpecularPower);

            float alphaNormalized = _alphaValue / 255f;
            fx.Parameters["Alpha"]?.SetValue(alphaNormalized);

            float fresnelStrength = Math.Clamp(1.0f - alphaNormalized, 0f, 1f) * 0.85f;
            fx.Parameters["FrontFadeStrength"]?.SetValue(fresnelStrength);

            bool opaque = _alphaValue >= 240;

            _device.DepthStencilState = opaque
                ? _depthDefaultWrite
                : _depthReadNoWrite;

            _device.BlendState = opaque
                ? BlendState.Opaque
                : BlendState.AlphaBlend;

            _device.RasterizerState = RasterizerState.CullNone;

            foreach (var pass in fx.CurrentTechnique.Passes)
            {
                pass.Apply();
                _device.DrawIndexedPrimitives(
                    PrimitiveType.TriangleList,
                    0, 0,
                    _surfaceVertCount,
                    0,
                    _surfaceIndexCount / 3);
            }
        }

        #endregion

        #region Mouse

        private void Panel_MouseDown(object sender, MouseEventArgs e)
        {
            _camera?.MouseDown(e);
            _panel.Focus();
        }

        private void Panel_MouseMove(object sender, MouseEventArgs e)
        {
            if (_camera != null && e.Button == MouseButtons.Left)
            {
                _camera.MouseMove(e, _panel);
                _sortDirty = true;
            }
        }

        private void Panel_MouseUp(object sender, MouseEventArgs e)
        {
            _camera?.MouseUp(e);
            _sortDirty = true;
        }

        private void Panel_MouseWheel(object sender, MouseEventArgs e)
        {
            float delta = e.Delta / 120f;

            if (delta > 0) _zoomFactor *= 1.05f;
            else _zoomFactor *= 0.95f;

            _zoomFactor = Math.Clamp(_zoomFactor, 0.2f, 8.0f);

            if (_lblZoomInfo != null)
                _lblZoomInfo.Text = $"Zoom: {_zoomFactor:F2}× (mouse wheel)";

            RebuildSurfaceBuffer();
            RebuildWireframeBuffer();
            RebuildCellBuffer();

            _sortDirty = true;
        }

        #endregion

        #region Reset View

        private void ResetView()
        {
            if (_camera == null) return;

            _camera.Rotate = Matrix.Identity;
            _camera.g_system_translate = Vector3.Zero;
            _camera.g_cameraPos = new Vector3(0, 0, 100);
            _camera.g_targetPos = Vector3.Zero;
            _camera.zoom = 0.5f;
            _camera.OneOverZoom = 2.0f;
            _camera.ApplyEffects();

            _zoomFactor = 1.0f;

            if (_lblZoomInfo != null)
                _lblZoomInfo.Text = "Zoom: 3.00× (mouse wheel)";

            RebuildSurfaceBuffer();
            RebuildWireframeBuffer();
            RebuildCellBuffer();

            _sortDirty = true;
        }

        #endregion

        #region Cleanup

        private void CleanupAll()
        {
            _disposed = true;

            _cts?.Cancel();
            _cts?.Dispose();
            _cts = null;

            _timer?.Stop();
            _timer?.Dispose();
            _timer = null;

            if (_surface != null)
                HirshfeldSmoothing.ClearCache(_surface);

            try { _surfaceVB?.Dispose(); } catch { }
            _surfaceVB = null;

            try { _surfaceIBOpaque?.Dispose(); } catch { }
            _surfaceIBOpaque = null;

            try { _surfaceIBTransparent?.Dispose(); } catch { }
            _surfaceIBTransparent = null;

            try { _wireframeVB?.Dispose(); } catch { }
            _wireframeVB = null;

            try { _axesVB?.Dispose(); } catch { }
            _axesVB = null;

            try { _cellVB?.Dispose(); } catch { }
            _cellVB = null;

            try { _spriteBatch?.Dispose(); } catch { }
            _spriteBatch = null;

            try { _pixelTexture?.Dispose(); } catch { }
            _pixelTexture = null;

            try { _content?.Dispose(); } catch { }
            _content = null;

            _spriteFont = null;

            try { _effect?.Dispose(); } catch { }
            _effect = null;

            try { _atomEffect?.Dispose(); } catch { }
            _atomEffect = null;

            try { _surfaceEffect?.Dispose(); } catch { }
            _surfaceEffect = null;

            try { _hirshfeldSurfaceEffect?.Dispose(); } catch { }
            _hirshfeldSurfaceEffect = null;

            try { _depthReadNoWrite?.Dispose(); } catch { }
            _depthReadNoWrite = null;

            try { _depthDefaultWrite?.Dispose(); } catch { }
            _depthDefaultWrite = null;

            _sortedIndices = null;

            try
            {
                if (_fingerprintWindow != null && !_fingerprintWindow.IsDisposed)
                    _fingerprintWindow.Close();
            }
            catch { }
            _fingerprintWindow = null;

            _smallBall = null;
            _bigBall = null;
            _smallRod = null;

            _smallBallTransforms = null;
            _bigBallTransforms = null;
            _smallRodTransforms = null;

            _smallBallMeshes = null;
            _bigBallMeshes = null;
            _smallRodMeshes = null;

            _zDepthCache = null;

            _lastDiagnostics = null;

            if (_device != null && !_device.IsDisposed)
            {
                try { _device.Dispose(); } catch { }
                _device = null;
            }

            _deviceReady = false;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            _timer?.Stop();
            base.OnFormClosing(e);
        }

        #endregion
    }
}