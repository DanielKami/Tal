// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity Settings window: crystal channels along a, b and c (since 3.7.8).

using System;
using System.Drawing;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Tal.Cavity;
using Tal.GUI;
using Tal.Utils;

namespace Tal.Forms
{
    public partial class CavitySettingsWindow
    {
        private GroupBox _grpChannels = null!;
        private CheckBox _chkChA = null!, _chkChB = null!, _chkChC = null!;
        private CheckBox _chkChVolume = null!, _chkChRibbon = null!, _chkChSurface = null!, _chkChByWidth = null!;
        private TrackBar _trkChOpacity = null!, _trkChYellow = null!;
        private TrackBar _trkChSmooth = null!;
        private Label _lblChOpacity = null!, _lblChSummary = null!, _lblChYellow = null!;
        private Label _lblChSmooth = null!;
        private NumericUpDown _numChEnvelope = null!, _numChDiameter = null!, _numChCentring = null!;
        private Button _btnChRecalc = null!;
        private readonly ToolTip _channelToolTip = new ToolTip { AutoPopDelay = 20000 };
        private readonly System.Windows.Forms.Timer _channelTimer = new System.Windows.Forms.Timer { Interval = 500 };
        private bool _channelTimerFullSearch;
        private int _channelSmoothing = 4;      // smoothing passes of the channels now shown
        private bool _loadingChannels;

        private CancellationTokenSource? _channelCts;
        private ChannelField? _channelField;
        private List<CrystalChannel> _channels = new List<CrystalChannel>();   // channels and branches
        private MonoGameDocument? _channelDoc;

        /// <summary>Builds the "Channels" group below the display modes and moves the groups below it down.</summary>
        private void BuildChannelGroup()
        {
            _loadingChannels = true;
            var flags = Flags.Instance;

            _grpChannels = new GroupBox
            {
                Text = "Channels (Channel Paths mode)",
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(6, 4, 6, 6),
                Left = this.grpDisplayMode.Left,
                Width = this.grpDisplayMode.Width,
                MinimumSize = new Size(this.grpDisplayMode.Width, 0),
                MaximumSize = new Size(this.grpDisplayMode.Width, 0)
            };

            var table = new TableLayoutPanel
            {
                ColumnCount = 2,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Location = new Point(6, (int)(this.Font.Height * 1.6f))
            };
            table.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));

            Label Caption(string text) => new Label { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 6, 3, 3) };
            CheckBox Check(string text, bool value) => new CheckBox { Text = text, Checked = value, AutoSize = true, Margin = new Padding(3, 3, 6, 3) };
            int numWidth = TextRenderer.MeasureText("00.00", this.Font).Width + LogicalToDeviceUnits(36);
            NumericUpDown Num(decimal min, decimal max, decimal value, int decimals, decimal inc) => new NumericUpDown
            {
                Minimum = min, Maximum = max, DecimalPlaces = decimals, Increment = inc, Width = numWidth,
                Value = Math.Clamp(value, min, max), Anchor = AnchorStyles.Left
            };
            void Row(Control a, Control? b)
            {
                int r = table.RowCount++;
                table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                if (b == null) { table.Controls.Add(a, 0, r); table.SetColumnSpan(a, 2); }
                else { table.Controls.Add(a, 0, r); table.Controls.Add(b, 1, r); }
            }

            var axes = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = new Padding(0) };
            _chkChA = Check("a", flags.ChannelShowA);
            _chkChB = Check("b", flags.ChannelShowB);
            _chkChC = Check("c", flags.ChannelShowC);
            axes.Controls.AddRange(new Control[] { _chkChA, _chkChB, _chkChC });
            Row(Caption("Show along:"), axes);

            _chkChVolume = Check("Channel volume", flags.ChannelShowVolume);
            _chkChRibbon = Check("Path ribbon", flags.ChannelShowRibbon);
            var shows = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.LeftToRight, WrapContents = true, Margin = new Padding(0) };
            shows.Controls.AddRange(new Control[] { _chkChVolume, _chkChRibbon });
            Row(shows, null);
            _chkChSurface = Check("Cavity surface as well", flags.ChannelShowCavitySurface);
            Row(_chkChSurface, null);

            int opacity = (int)Math.Round(Math.Clamp(flags.ChannelOpacity, 0.1f, 1f) * 100f);
            _lblChOpacity = Caption($"Opacity: {opacity} %");
            _trkChOpacity = new TrackBar
            {
                Minimum = 10, Maximum = 100, TickFrequency = 10, Value = opacity, AutoSize = false,
                Height = LogicalToDeviceUnits(30), Width = LogicalToDeviceUnits(140), Anchor = AnchorStyles.Left
            };
            Row(_lblChOpacity, _trkChOpacity);

            _chkChByWidth = Check("Colour by free diameter (red–yellow–green)", flags.ChannelColorByWidth);
            Row(_chkChByWidth, null);
            int yellow = (int)Math.Round(Math.Clamp(flags.ChannelYellowDiameter, 0.5f, 8f) * 10f);
            _lblChYellow = Caption(YellowText(yellow));
            _trkChYellow = new TrackBar
            {
                Minimum = 5, Maximum = 80, TickFrequency = 5, SmallChange = 1, LargeChange = 5, Value = yellow, AutoSize = false,
                Height = LogicalToDeviceUnits(30), Width = LogicalToDeviceUnits(140), Anchor = AnchorStyles.Left
            };
            Row(_lblChYellow, _trkChYellow);

            int smooth = Math.Clamp(flags.ChannelSmoothingIterations, 0, 20);
            _lblChSmooth = Caption($"Smoothing iterations: {smooth}");
            _trkChSmooth = new TrackBar
            {
                Minimum = 0, Maximum = 20, TickFrequency = 2, Value = smooth, AutoSize = false,
                Height = LogicalToDeviceUnits(30), Width = LogicalToDeviceUnits(140), Anchor = AnchorStyles.Left
            };
            Row(_lblChSmooth, _trkChSmooth);

            _numChEnvelope = Num(1.00M, 4.00M, (decimal)flags.ChannelEnvelopeFactor, 2, 0.25M);
            Row(Caption("Envelope (× free radius):"), _numChEnvelope);
            _numChDiameter = Num(0.00M, 10.00M, (decimal)flags.ChannelMinFreeDiameter, 2, 0.10M);
            Row(Caption("Min. free diameter (Å):"), _numChDiameter);
            _numChCentring = Num(0.00M, 5.00M, (decimal)flags.ChannelCentring, 2, 0.25M);
            Row(Caption("Centring (wall penalty):"), _numChCentring);

            _btnChRecalc = new Button { Text = "Recalculate channels", AutoSize = true, Margin = new Padding(3, 6, 3, 3) };
            Row(_btnChRecalc, null);

            // fixed size, so that a longer summary does not push the group over the controls below
            _lblChSummary = new Label
            {
                AutoSize = false,
                ForeColor = Color.DimGray,
                Size = new Size(Math.Max(120, this.grpDisplayMode.Width - 24), this.Font.Height * 8 + 4),
                Margin = new Padding(3, 4, 3, 3),
                Text = "Select 'Channel Paths' to search the channels."
            };
            Row(_lblChSummary, null);

            _grpChannels.Controls.Add(table);

            _channelToolTip.SetToolTip(_numChEnvelope,
                "The drawn channel is the empty space within this multiple of the local free radius around the path\n" +
                "(at most 3 Å more than the free radius). 1 = only the largest free spheres along the path,\n" +
                "larger values follow the real walls of the void.");
            _channelToolTip.SetToolTip(_trkChSmooth, "Number of Laplacian smoothing passes on the channel centre line (0 = raw path).\n" +
                "Higher values make the ribbon smoother but may deviate from the true void centre.\n" +
                "The channels are not searched again.");
            _channelToolTip.SetToolTip(_numChDiameter,
                "Smallest free diameter (Å) a channel must keep along its whole length. Voxels with a smaller free\n" +
                "diameter count as walls, so narrower passages are not channels. 0 = any free path.");
            _channelToolTip.SetToolTip(_numChCentring,
                "Weight w of the wall penalty: a step at free radius r costs (1 + w/r) times its length.\n" +
                "0 = shortest path through the void (it cuts corners along the walls), 1 = centred path,\n" +
                "larger values keep the path further from the walls.");
            _channelToolTip.SetToolTip(_chkChSurface, "Draw the whole cavity surface together with the channels.");
            const string widthTip =
                "Colours the channel volumes and ribbons by the local free diameter instead of by axis:\n" +
                "red up to 0.4 × the yellow point, yellow at the yellow point, green from 1.6 × the yellow point.\n" +
                "The slider moves the yellow point (Å); a legend is drawn in the view.";
            _channelToolTip.SetToolTip(_chkChByWidth, widthTip);
            _channelToolTip.SetToolTip(_trkChYellow, widthTip);

            // place below the display modes and move the controls below down
            int insertTop = this.grpDisplayMode.Bottom + 6;
            _grpChannels.Top = insertTop;
            int height = _grpChannels.PreferredSize.Height;
            var below = this.Controls.Cast<Control>()
                .Where(c => c != this.grpDisplayMode && c.Top > this.grpDisplayMode.Top + 10)
                .ToList();
            if (below.Count > 0)
            {
                int shift = insertTop + height + 6 - below.Min(c => c.Top);
                if (shift > 0)
                {
                    foreach (var c in below) c.Top += shift;
                    this.AutoScrollMinSize = new Size(this.AutoScrollMinSize.Width, this.AutoScrollMinSize.Height + shift);
                }
            }
            this.Controls.Add(_grpChannels);

            // events
            EventHandler display = (s, e) => { if (!_loadingChannels) { SaveChannelFlags(); RefreshChannelView(); } };
            _chkChA.CheckedChanged += display;
            _chkChB.CheckedChanged += display;
            _chkChC.CheckedChanged += display;
            _chkChVolume.CheckedChanged += display;
            _chkChRibbon.CheckedChanged += display;
            _chkChSurface.CheckedChanged += display;
            _chkChByWidth.CheckedChanged += display;
            _trkChYellow.ValueChanged += (s, e) =>
            {
                _lblChYellow.Text = YellowText(_trkChYellow.Value);
                if (!_loadingChannels) { SaveChannelFlags(); RefreshChannelView(); }
            };
            _trkChOpacity.ValueChanged += (s, e) =>
            {
                _lblChOpacity.Text = $"Opacity: {_trkChOpacity.Value} %";
                if (!_loadingChannels) { SaveChannelFlags(); RefreshChannelView(); }
            };
            _numChEnvelope.ValueChanged += (s, e) => { if (!_loadingChannels) ScheduleChannelUpdate(false); };
            _numChDiameter.ValueChanged += (s, e) => { if (!_loadingChannels) ScheduleChannelUpdate(true); };
            _numChCentring.ValueChanged += (s, e) => { if (!_loadingChannels) ScheduleChannelUpdate(true); };
            _trkChSmooth.ValueChanged += (s, e) => { if (!_loadingChannels) { _lblChSmooth.Text = $"Smoothing iterations: {_trkChSmooth.Value}"; ScheduleChannelUpdate(false); } };
            _btnChRecalc.Click += async (s, e) => { SaveChannelFlags(); await ComputeCrystalChannelsAsync(); };
            _channelTimer.Tick += async (s, e) =>
            {
                _channelTimer.Stop();
                bool full = _channelTimerFullSearch;
                _channelTimerFullSearch = false;
                SaveChannelFlags();
                if (full || _channelField == null || _channels.Count == 0) await ComputeCrystalChannelsAsync();
                else await RebuildChannelVolumesAsync();
            };
            this.Disposed += (s, e) => { _channelTimer.Stop(); _channelTimer.Dispose(); _channelCts?.Cancel(); };

            _loadingChannels = false;
        }

        private static string YellowText(int tenths) =>
            string.Format(CultureInfo.InvariantCulture, "Yellow at Ø {0:0.0} Å:", tenths / 10f);

        private void SaveChannelFlags()
        {
            var flags = Flags.Instance;
            flags.ChannelColorByWidth = _chkChByWidth.Checked;
            flags.ChannelYellowDiameter = _trkChYellow.Value / 10f;
            flags.ChannelSmoothingIterations = _trkChSmooth.Value;
            flags.ChannelShowA = _chkChA.Checked;
            flags.ChannelShowB = _chkChB.Checked;
            flags.ChannelShowC = _chkChC.Checked;
            flags.ChannelShowVolume = _chkChVolume.Checked;
            flags.ChannelShowRibbon = _chkChRibbon.Checked;
            flags.ChannelShowCavitySurface = _chkChSurface.Checked;
            flags.ChannelOpacity = _trkChOpacity.Value / 100f;
            flags.ChannelEnvelopeFactor = (float)_numChEnvelope.Value;
            flags.ChannelMinFreeDiameter = (float)_numChDiameter.Value;
            flags.ChannelCentring = (float)_numChCentring.Value;
        }

        private static ChannelTraceOptions ChannelOptionsFromFlags()
        {
            var flags = Flags.Instance;
            return new ChannelTraceOptions
            {
                MinFreeDiameter = Math.Max(0f, flags.ChannelMinFreeDiameter),
                Centring = Math.Max(0f, flags.ChannelCentring),
                EnvelopeFactor = Math.Clamp(flags.ChannelEnvelopeFactor, 1f, 4f),
                SmoothingIterations = Math.Clamp(flags.ChannelSmoothingIterations, 0, 20)
            };
        }

        /// <summary>Envelope and smoothing reshape the found channels; diameter and centring need a new search.</summary>
        private void ScheduleChannelUpdate(bool fullSearch)
        {
            if (!this.rbChannelPaths.Checked) { SaveChannelFlags(); return; }
            _channelTimerFullSearch |= fullSearch;
            _channelTimer.Stop();
            _channelTimer.Start();
        }

        private void RefreshChannelView()
        {
            Flags.Instance.VisualRevision++;
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            doc?.GetCavityRenderer()?.ForceRefresh();
            doc?.RefreshView();
        }

        /// <summary>Channel Paths selected: searches the channels unless they are already shown for this structure.</summary>
        private async Task EnsureCrystalChannelsAsync()
        {
            var doc = (Application.OpenForms["MainForm"] as MainForm)?.GetActiveDocument();
            var renderer = doc?.GetCavityRenderer();
            if (doc == null || renderer == null) return;
            if (renderer.HasCrystalChannels && ReferenceEquals(doc, _channelDoc)) return;
            await ComputeCrystalChannelsAsync();
        }

        /// <summary>Section of the exported cavity report with the crystal channels.</summary>
        private static string ChannelReportSection(List<CrystalChannel> channels)
        {
            var flags = Flags.Instance;
            var sb = new StringBuilder();
            sb.AppendLine();
            sb.AppendLine("CRYSTAL CHANNELS (Channel Paths, since 3.7.8)");
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  Search: minimum free diameter {0:0.00} Å, centring {1:0.00}; free radius = distance to the exclusion surface (r_vdW·VdW + probe)",
                flags.ChannelMinFreeDiameter, flags.ChannelCentring));
            for (int ax = 0; ax < 3; ax++)
            {
                var mains = channels.Where(c => c.Axis == ax && !c.IsBranch).ToList();
                var branches = channels.Where(c => c.Axis == ax && c.IsBranch).ToList();
                string name = ax == 0 ? "a" : ax == 1 ? "b" : "c";
                sb.AppendLine($"  Along {name}: {mains.Count} channel(s), {branches.Count} branch(es)");
                foreach (var ch in mains.Concat(branches))
                {
                    sb.AppendLine("    " + ch.Describe());
                    sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                        "      narrowest point at ({0:0.000}, {1:0.000}, {2:0.000})",
                        ch.BottleneckFractional.X, ch.BottleneckFractional.Y, ch.BottleneckFractional.Z));
                }
            }
            return sb.ToString();
        }

        /// <summary>Searches the channels of the void of the active structure along a, b and c and draws them.</summary>
        private async Task ComputeCrystalChannelsAsync()
        {
            var mainForm = Application.OpenForms["MainForm"] as MainForm;
            var doc = mainForm?.GetActiveDocument();
            var renderer = doc?.GetCavityRenderer();
            if (doc == null || renderer == null) return;

            var source = renderer.GetCavities()?
                .FirstOrDefault(c => c != null && c.DensityGrid != null && c.Grid != null && c.PeriodicGrid != null);
            if (source == null)
            {
                _lblChSummary.Text = "No cavity grid: run Detect Cavities first.";
                return;
            }

            _channelCts?.Cancel();
            var cts = new CancellationTokenSource();
            _channelCts = cts;
            var opt = ChannelOptionsFromFlags();
            var logLines = new List<string>();
            _btnChRecalc.Enabled = false;
            _lblChSummary.Text = "Searching channels along a, b and c...";
            ProgressReporter.Reset();
            ReportChannelProgress(0, "Channels: preparing the cell grid...");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                var (field, traced) = await Task.Run(() =>
                {
                    var fld = ChannelField.FromCavity(source);
                    if (fld == null) return ((ChannelField?)null, new ChannelTraceResult());
                    var r = ChannelTracer.Trace(fld, opt, new[] { true, true, true }, cts.Token,
                        line => { lock (logLines) logLines.Add(line); }, ReportChannelProgress);
                    return ((ChannelField?)fld, r);
                }, cts.Token);
                var channels = traced.Channels;
                if (cts.IsCancellationRequested || IsDisposed) return;
                if (field == null)
                {
                    _lblChSummary.Text = "The cavity grid cannot be used for the channel search.";
                    return;
                }

                _channelField = field;
                _channels = channels;
                _channelSmoothing = opt.SmoothingIterations;
                _channelDoc = doc;
                renderer.SetCrystalChannels(channels, traced.Volumes, field.CellA, field.CellB, field.CellC);

                _lblChSummary.Text = ChannelSummary(channels, opt) +
                                     string.Format(CultureInfo.InvariantCulture, "\n({0:0.0} s)", sw.Elapsed.TotalSeconds);
                ProgressReporter.Log(string.Format(CultureInfo.InvariantCulture,
                    "[Channels] min. free diameter {0:0.00} Å, centring {1:0.00}, envelope ×{2:0.00}: {3} channels, {4} branches ({5:0.0} s)",
                    opt.MinFreeDiameter, opt.Centring, opt.EnvelopeFactor, channels.Count(c => !c.IsBranch),
                    channels.Count(c => c.IsBranch), sw.Elapsed.TotalSeconds), Color.LightGreen);
                foreach (var ch in channels) ProgressReporter.Log("[Channels] " + ch.Describe(), Color.LightGray);
                if (channels.Count == 0)
                    foreach (var line in logLines) ProgressReporter.Log(line, Color.LightGray);
                MainForm.Instance?.PostStatus(string.Format(CultureInfo.InvariantCulture,
                    "Channels: {0} found, {1} branches ({2:0.0} s)", channels.Count(c => !c.IsBranch),
                    channels.Count(c => c.IsBranch), sw.Elapsed.TotalSeconds), "", "✅");
                RefreshChannelView();
            }
            catch (OperationCanceledException) { }
            catch (AggregateException ae) when (ae.InnerExceptions.All(e => e is OperationCanceledException)) { }
            catch (Exception ex)
            {
                _lblChSummary.Text = "Channel search failed: " + ex.Message;
                ProgressReporter.Log("[Channels] error: " + ex.Message, Color.OrangeRed);
            }
            finally
            {
                if (!IsDisposed) _btnChRecalc.Enabled = true;
                MainForm.Instance?.PostProgress(0);
            }
        }

        /// <summary>New envelope or smoothing: the same channels, new paths (smoothing) and volumes, no search.</summary>
        private async Task RebuildChannelVolumesAsync()
        {
            var field = _channelField;
            var channels = _channels;
            var doc = _channelDoc;
            var renderer = doc?.GetCavityRenderer();
            if (field == null || channels.Count == 0 || doc == null || doc.IsDisposed || renderer == null) return;
            if (!ReferenceEquals(doc, (Application.OpenForms["MainForm"] as MainForm)?.GetActiveDocument()))
            {
                await ComputeCrystalChannelsAsync();
                return;
            }
            _channelCts?.Cancel();
            var cts = new CancellationTokenSource();
            _channelCts = cts;
            var opt = ChannelOptionsFromFlags();
            try
            {
                ProgressReporter.Reset();
                bool smooth = opt.SmoothingIterations != _channelSmoothing;
                var (paths, volumes) = await Task.Run(() =>
                {
                    var ch = smooth ? ChannelTracer.Resmooth(field, channels, opt.SmoothingIterations) : channels;
                    return (ch, ChannelTracer.RebuildVolumes(field, ch, opt, cts.Token, ReportChannelProgress));
                }, cts.Token);
                if (cts.IsCancellationRequested || IsDisposed) return;
                if (smooth)
                {
                    _channels = paths;
                    _channelSmoothing = opt.SmoothingIterations;
                    renderer.SetCrystalChannels(paths, volumes, field.CellA, field.CellB, field.CellC);
                }
                else renderer.SetCrystalChannelVolumes(volumes);
                MainForm.Instance?.PostStatus("Channels: volumes rebuilt", "", "✅");
                RefreshChannelView();
            }
            catch (OperationCanceledException) { }
            catch (AggregateException ae) when (ae.InnerExceptions.All(e => e is OperationCanceledException)) { }
            catch (Exception ex)
            {
                _lblChSummary.Text = "Channel volume failed: " + ex.Message;
            }
            finally
            {
                MainForm.Instance?.PostProgress(0);
            }
        }

        /// <summary>Progress of the channel search in the status bar of the main window (any thread, throttled).</summary>
        private static void ReportChannelProgress(int percent, string message)
            => ProgressReporter.Report(percent, message, logToDebug: false);

        private static string ChannelSummary(List<CrystalChannel> channels, ChannelTraceOptions opt)
        {
            var sb = new StringBuilder();
            for (int ax = 0; ax < 3; ax++)
            {
                var list = channels.Where(c => c.Axis == ax && !c.IsBranch).ToList();
                int nBranches = channels.Count(c => c.Axis == ax && c.IsBranch);
                string name = ax == 0 ? "a" : ax == 1 ? "b" : "c";
                if (sb.Length > 0) sb.Append('\n');
                if (list.Count == 0)
                {
                    sb.Append(name).Append(": none");
                    continue;
                }
                sb.Append(name).Append(": ").Append(list.Count).Append(list.Count == 1 ? " channel" : " channels");
                if (nBranches > 0) sb.Append(" + ").Append(nBranches).Append(nBranches == 1 ? " branch" : " branches");
                sb.Append(", ");
                sb.Append("limiting Ø ");
                sb.Append(string.Join(", ", list.Take(4).Select(c => (2f * c.MinFreeRadius).ToString("0.00", CultureInfo.InvariantCulture))));
                if (list.Count > 4) sb.Append(", …");
                sb.Append(" Å");
            }
            if (opt.MinFreeDiameter > 0f)
                sb.Append(string.Format(CultureInfo.InvariantCulture, "\n(only passages with Ø ≥ {0:0.00} Å)", opt.MinFreeDiameter));
            return sb.ToString();
        }
    }
}
