// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Structure comparison module: Hirshfeld fingerprint plots of two structures and their difference.

using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Tal.Hirshfeld;
using Tal.Utils;

namespace Tal.Compare
{
    /// <summary>Per-vertex d_i, d_e and area of one Hirshfeld surface, with its contact decomposition.</summary>
    public sealed class FingerprintRaw
    {
        public string Name = "";
        public float[] Di = Array.Empty<float>();
        public float[] De = Array.Empty<float>();
        public float[] Area = Array.Empty<float>();
        public double TotalArea;
        public Dictionary<string, float> Contacts = new Dictionary<string, float>();

        /// <summary>
        /// Takes d_i, d_e and the vertex areas (⅓ of every adjacent triangle, as the contact decomposition)
        /// from a generated surface.
        /// </summary>
        public static FingerprintRaw FromSurface(HirshfeldSurface surface, string name)
        {
            int n = surface.VertexCount;
            var raw = new FingerprintRaw
            {
                Name = name,
                Di = new float[n],
                De = new float[n],
                Area = new float[n]
            };
            for (int i = 0; i < n; i++)
            {
                raw.Di[i] = surface.DI != null && i < surface.DI.Length ? surface.DI[i] : 0f;
                raw.De[i] = surface.DE != null && i < surface.DE.Length ? surface.DE[i] : 0f;
            }

            var idx = surface.Indices;
            var v = surface.Vertices;
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                int a = idx[t], b = idx[t + 1], c = idx[t + 2];
                if (a < 0 || b < 0 || c < 0 || a >= n || b >= n || c >= n) continue;
                float area = 0.5f * Microsoft.Xna.Framework.Vector3.Cross(v[b] - v[a], v[c] - v[a]).Length();
                raw.Area[a] += area / 3f;
                raw.Area[b] += area / 3f;
                raw.Area[c] += area / 3f;
                raw.TotalArea += area;
            }

            var analysis = new HirshfeldAnalysisResults { Surface = surface };
            HirshfeldContactDecompose.Compute(analysis, surface);
            raw.Contacts = new Dictionary<string, float>(analysis.ContactTypePercentages);
            return raw;
        }
    }

    /// <summary>Fingerprint histogram: percentage of the surface area per (d_i, d_e) bin.</summary>
    public sealed class FingerprintMap
    {
        public float Min, Max, Bin;
        public int Size;
        public double[,] P = new double[0, 0];   // [d_e bin, d_i bin], % of the total surface area
        public double Outside;                    // % of the area outside the plotted range

        /// <summary>
        /// Area-weighted histogram (bins of <paramref name="bin"/> Å from <paramref name="min"/> to
        /// <paramref name="max"/>), normalised to 100 % of the whole surface, optionally smoothed with a
        /// Gaussian of σ = <paramref name="smoothBins"/> bins.
        /// </summary>
        public static FingerprintMap Build(FingerprintRaw raw, float min, float max, float bin, double smoothBins)
        {
            int size = (int)Math.Round((max - min) / bin);
            var map = new FingerprintMap { Min = min, Max = max, Bin = bin, Size = size, P = new double[size, size] };
            double total = raw.TotalArea > 1e-9 ? raw.TotalArea : raw.Area.Sum();
            if (total <= 0) return map;

            double outside = 0;
            for (int i = 0; i < raw.Di.Length; i++)
            {
                int x = (int)Math.Floor((raw.Di[i] - min) / bin);
                int y = (int)Math.Floor((raw.De[i] - min) / bin);
                double w = 100.0 * raw.Area[i] / total;
                if (x < 0 || y < 0 || x >= size || y >= size) { outside += w; continue; }
                map.P[y, x] += w;
            }
            map.Outside = outside;
            if (smoothBins > 0) map.P = Smooth(map.P, smoothBins);
            return map;
        }

        private static double[,] Smooth(double[,] p, double sigma)
        {
            int n = p.GetLength(0);
            int r = (int)Math.Ceiling(3 * sigma);
            var k = new double[2 * r + 1];
            double sum = 0;
            for (int i = -r; i <= r; i++) { k[i + r] = Math.Exp(-0.5 * i * i / (sigma * sigma)); sum += k[i + r]; }
            for (int i = 0; i < k.Length; i++) k[i] /= sum;

            var tmp = new double[n, n];
            var res = new double[n, n];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double v = p[y, x];
                    if (v == 0) continue;
                    for (int d = -r; d <= r; d++)
                    {
                        int xx = x + d;
                        if (xx >= 0 && xx < n) tmp[y, xx] += v * k[d + r];
                    }
                }
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    double v = tmp[y, x];
                    if (v == 0) continue;
                    for (int d = -r; d <= r; d++)
                    {
                        int yy = y + d;
                        if (yy >= 0 && yy < n) res[yy, x] += v * k[d + r];
                    }
                }
            return res;
        }
    }

    public static class FingerprintComparison
    {
        /// <summary>
        /// Overlap S = Σ min(P_A, P_B) and difference D = ½ Σ |P_A − P_B| (both in %, the area outside the
        /// plotted range counted as one more bin). S + D = 100 %.
        /// </summary>
        public static (double Overlap, double Difference) Similarity(FingerprintMap a, FingerprintMap b)
        {
            double s = Math.Min(a.Outside, b.Outside), d = Math.Abs(a.Outside - b.Outside);
            for (int y = 0; y < a.Size; y++)
                for (int x = 0; x < a.Size; x++)
                {
                    s += Math.Min(a.P[y, x], b.P[y, x]);
                    d += Math.Abs(a.P[y, x] - b.P[y, x]);
                }
            return (s, 0.5 * d);
        }

        /// <summary>Plain-text summary: similarity, areas and the contact table (A, B, A − B).</summary>
        public static string FormatReport(FingerprintRaw a, FingerprintRaw b, FingerprintMap ma, FingerprintMap mb, string smoothing)
        {
            var inv = CultureInfo.InvariantCulture;
            var (s, d) = Similarity(ma, mb);
            var sb = new StringBuilder();
            sb.AppendLine("Hirshfeld fingerprint comparison (TAL)");
            sb.AppendLine($"A: {a.Name}");
            sb.AppendLine($"B: {b.Name}");
            sb.AppendLine(string.Format(inv, "Range {0:0.0}–{1:0.0} Å, bins {2:0.00} Å, smoothing: {3}; maps: x = d_i, y = d_e",
                ma.Min, ma.Max, ma.Bin, smoothing));
            sb.AppendLine(string.Format(inv, "Surface area: A {0:0.0} Å², B {1:0.0} Å²; outside the range: A {2:0.0} %, B {3:0.0} %",
                a.TotalArea, b.TotalArea, ma.Outside, mb.Outside));
            sb.AppendLine();
            sb.AppendLine(string.Format(inv, "Overlap    S = Σ min(P_A, P_B)   = {0,5:0.0} %  (100 % = identical fingerprints)", s));
            sb.AppendLine(string.Format(inv, "Difference D = ½ Σ |P_A − P_B|  = {0,5:0.0} %  (S + D = 100 %)", d));
            sb.AppendLine();
            sb.AppendLine($"{"Contact",-12} {"A %",8} {"B %",8} {"A − B",8}");
            sb.AppendLine(new string('─', 40));
            var keys = a.Contacts.Keys.Union(b.Contacts.Keys)
                .OrderByDescending(k => Math.Max(Get(a.Contacts, k), Get(b.Contacts, k)));
            foreach (string k in keys)
            {
                double pa = Get(a.Contacts, k), pb = Get(b.Contacts, k);
                sb.AppendLine(string.Format(inv, "{0,-12} {1,8:0.0} {2,8:0.0} {3,8:+0.0;-0.0;0.0}", k, pa, pb, pa - pb));
            }
            return sb.ToString();
        }

        private static double Get(Dictionary<string, float> d, string k) => d.TryGetValue(k, out float v) ? v : 0.0;

        #region Rendering

        private const int Px = 2;            // pixels per bin
        private const int MarginLeft = 46, MarginBottom = 38, MarginTop = 24, MarginRight = 10;

        /// <summary>Colour level of a density map: 99.5th percentile of the non-zero bins of both maps.</summary>
        public static double DensityScale(params FingerprintMap[] maps)
        {
            var v = new List<double>();
            foreach (var m in maps)
                foreach (double x in m.P) if (x > 0) v.Add(x);
            if (v.Count == 0) return 1;
            v.Sort();
            return Math.Max(1e-12, v[(int)Math.Min(v.Count - 1, Math.Floor(0.995 * v.Count))]);
        }

        public static double DifferenceScale(FingerprintMap a, FingerprintMap b)
        {
            var v = new List<double>();
            for (int y = 0; y < a.Size; y++)
                for (int x = 0; x < a.Size; x++)
                {
                    double d = Math.Abs(a.P[y, x] - b.P[y, x]);
                    if (d > 0) v.Add(d);
                }
            if (v.Count == 0) return 1;
            v.Sort();
            return Math.Max(1e-12, v[(int)Math.Min(v.Count - 1, Math.Floor(0.995 * v.Count))]);
        }

        /// <summary>
        /// Fingerprint plot as in CrystalExplorer (x = d_i, y = d_e): empty bins white, occupied bins
        /// blue → green → red with growing area. With <paramref name="other"/> the difference this − other
        /// is drawn instead (red: more in this map, blue: more in the other one).
        /// </summary>
        public static Bitmap Render(FingerprintMap map, FingerprintMap? other, double scale, string title)
        {
            int n = map.Size;
            int w = MarginLeft + n * Px + MarginRight, h = MarginTop + n * Px + MarginBottom;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);

            // pixels of the plot area
            var data = new int[n * Px * n * Px];
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    Color c;
                    if (other == null)
                    {
                        double v = map.P[y, x];
                        c = v <= 0 ? Color.White : Rainbow(Math.Min(1.0, v / scale));
                    }
                    else
                    {
                        double pa = map.P[y, x], pb = other.P[y, x];
                        if (pa <= 0 && pb <= 0) c = Color.White;
                        else
                        {
                            double t = Math.Clamp((pa - pb) / scale, -1, 1);
                            c = Math.Abs(t) < 0.03 ? Color.FromArgb(215, 215, 215) : Diverging(t);
                        }
                    }
                    int argb = c.ToArgb();
                    int py0 = (n - 1 - y) * Px;   // d_e grows upwards
                    for (int dy = 0; dy < Px; dy++)
                        for (int dx = 0; dx < Px; dx++)
                            data[(py0 + dy) * n * Px + x * Px + dx] = argb;
                }

            using (var g = System.Drawing.Graphics.FromImage(bmp))   // Tal.Graphics (namespace) hides the bare name
            {
                g.Clear(Color.White);
                using (var plot = new Bitmap(n * Px, n * Px, PixelFormat.Format32bppArgb))
                {
                    var bd = plot.LockBits(new Rectangle(0, 0, n * Px, n * Px), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
                    try
                    {
                        for (int row = 0; row < n * Px; row++)
                            Marshal.Copy(data, row * n * Px, bd.Scan0 + row * bd.Stride, n * Px);
                    }
                    finally { plot.UnlockBits(bd); }
                    g.InterpolationMode = InterpolationMode.NearestNeighbor;
                    g.PixelOffsetMode = PixelOffsetMode.Half;
                    g.DrawImage(plot, new Rectangle(MarginLeft, MarginTop, n * Px, n * Px));
                    g.PixelOffsetMode = PixelOffsetMode.Default;
                }

                g.SmoothingMode = SmoothingMode.AntiAlias;
                using var axisPen = new Pen(Color.FromArgb(90, 90, 90), 1f);
                using var gridPen = new Pen(Color.FromArgb(225, 225, 225), 1f) { DashStyle = DashStyle.Dot };
                using var diagPen = new Pen(Color.FromArgb(170, 170, 170), 1f) { DashStyle = DashStyle.Dash };
                using var font = new Font("Segoe UI", 8f);
                using var titleFont = new Font("Segoe UI", 9f, FontStyle.Bold);
                var brush = Brushes.Black;
                var inv = CultureInfo.InvariantCulture;

                float X(double d) => MarginLeft + (float)((d - map.Min) / map.Bin * Px);
                float Y(double d) => MarginTop + n * Px - (float)((d - map.Min) / map.Bin * Px);

                // grid every 0.2 Å, labels every 0.4 Å
                for (double d = Math.Ceiling(map.Min / 0.2 - 1e-9) * 0.2; d <= map.Max + 1e-9; d += 0.2)
                {
                    g.DrawLine(gridPen, X(d), MarginTop, X(d), MarginTop + n * Px);
                    g.DrawLine(gridPen, MarginLeft, Y(d), MarginLeft + n * Px, Y(d));
                    if (Math.Abs(Math.Round(d / 0.4) * 0.4 - d) < 1e-6)
                    {
                        string s = d.ToString("0.0", inv);
                        var sz = g.MeasureString(s, font);
                        g.DrawString(s, font, brush, X(d) - sz.Width / 2, MarginTop + n * Px + 2);
                        g.DrawString(s, font, brush, MarginLeft - sz.Width - 2, Y(d) - sz.Height / 2);
                    }
                }
                g.DrawLine(diagPen, X(map.Min), Y(map.Min), X(map.Max), Y(map.Max));
                g.DrawRectangle(axisPen, MarginLeft, MarginTop, n * Px, n * Px);

                var lx = g.MeasureString("d_i (Å)", font);
                g.DrawString("d_i (Å)", font, brush, MarginLeft + n * Px / 2f - lx.Width / 2, h - lx.Height - 2);
                var state = g.Save();
                g.TranslateTransform(2, MarginTop + n * Px / 2f);
                g.RotateTransform(-90);
                var ly = g.MeasureString("d_e (Å)", font);
                g.DrawString("d_e (Å)", font, brush, -ly.Width / 2, 0);
                g.Restore(state);

                g.DrawString(title, titleFont, brush, MarginLeft, 4);
            }
            return bmp;
        }

        private static Color Rainbow(double t)
        {
            // blue → cyan → green → yellow → red (CrystalExplorer-like)
            (double r, double g, double b)[] stops =
            {
                (0.0, 0.0, 1.0), (0.0, 1.0, 1.0), (0.0, 0.85, 0.0), (1.0, 1.0, 0.0), (1.0, 0.0, 0.0)
            };
            t = Math.Clamp(t, 0, 1) * (stops.Length - 1);
            int i = Math.Min((int)t, stops.Length - 2);
            double u = t - i;
            var a = stops[i];
            var b = stops[i + 1];
            return Color.FromArgb(
                (int)(255 * (a.r + (b.r - a.r) * u)),
                (int)(255 * (a.g + (b.g - a.g) * u)),
                (int)(255 * (a.b + (b.b - a.b) * u)));
        }

        private static Color Diverging(double t)   // −1 blue, +1 red
        {
            double u = Math.Abs(t);
            int fade = (int)(255 * (1 - u));
            return t > 0 ? Color.FromArgb(255, fade, fade) : Color.FromArgb(fade, fade, 255);
        }

        #endregion

        #region Surface generation

        /// <summary>
        /// Normalises the X–H distances of the structure to neutron values when needed, exactly as the
        /// Hirshfeld window does before every surface (UI thread). Returns the number of moved H atoms.
        /// </summary>
        public static int NormalizeHydrogens(Molecule molecule)
        {
            Molecule.HydrogenState state;
            try
            {
                state = molecule.CheckHydrogenState(out _, cutoffHeavy: 1.3f, skipBridging: true);
            }
            catch (Exception ex)
            {
                ProgressReporter.Log("[Compare] H state check failed: " + ex.Message, Color.Orange);
                return 0;
            }
            if (state != Molecule.HydrogenState.NeedsNormalization && state != Molecule.HydrogenState.DisabledByUser)
                return 0;

            var applied = molecule.ApplyHydrogenNormalization(cutoffHeavy: 1.3f, skipBridging: true);
            int moved = applied?.Count(f => !f.Skipped) ?? 0;
            if (moved > 0)
            {
                ProgressReporter.Log($"[Compare] {molecule.Name}: {moved} hydrogens normalised to neutron lengths " +
                                     "(as for every Hirshfeld surface).", Color.Teal);
                Flags.Instance.VisualRevision++;
            }
            return moved;
        }

        #endregion
    }
}
