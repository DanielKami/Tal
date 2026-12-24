// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: DisorderAnalysis.
// Occupancy-weighted combination of the cavity results of the ordered configurations of a disordered
// structure (DisorderModel), and the void-probability map P(x) = Σ_k w_k [x void in configuration k].

using System.Globalization;
using System.Text;

namespace Tal.Cavity
{
    /// <summary>Results of one configuration at f = 1.00 (or of the all-sites run, Index = 0).</summary>
    public sealed class DisorderConfigResult
    {
        public int Index;            // 0 = every site occupied (the default treatment)
        public string Label = "";
        public double Weight = 1;
        public double V = double.NaN, S = double.NaN, VAll = double.NaN;
        public int NVoid, NVoidAll;
        /// <summary>Limiting diameter of the best path along a, b, c (NaN = no path).</summary>
        public double[] DLim = { double.NaN, double.NaN, double.NaN };
        public MultiScaleDescriptorSet? Descriptors;
    }

    /// <summary>Combined result for one model and grid step.</summary>
    public sealed class DisorderCombined
    {
        public string StructureName = "";
        public string Model = "";
        public float H;
        public List<DisorderConfigResult> Configs = new List<DisorderConfigResult>();
        public DisorderConfigResult? AllSites;
        public double MeanV = double.NaN, MinV = double.NaN, MaxV = double.NaN;
        public double MeanS = double.NaN, MeanVAll = double.NaN, MeanNVoid = double.NaN;
        /// <summary>Void in every configuration (= all sites occupied) and in at least one configuration; all components.</summary>
        public double VAlways = double.NaN, VEver = double.NaN;
        /// <summary>Probability that the void percolates (limiting diameter > 0) along a, b, c.</summary>
        public double[] POpen = { double.NaN, double.NaN, double.NaN };
        public double MeanFCollapse = double.NaN, MeanIFrag = double.NaN, MeanOmegaQ = double.NaN, MeanPsiH = double.NaN,
                      MeanAlphaPolar = double.NaN, MeanZEff = double.NaN;
        public List<string> Notes = new List<string>();
    }

    public static class DisorderAnalysis
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Last combined results (per model and grid step) of the structure analysed last; shown in the cavity reports.</summary>
        public static List<DisorderCombined> Last { get; } = new List<DisorderCombined>();

        // void-probability accumulator of the current model / grid step
        private static float[]? _p;
        private static int _pn;

        public static void BeginMap() { _p = null; _pn = 0; }

        /// <summary>Adds w · [void] of the last detection to the probability map; returns false when no grid is available.</summary>
        public static bool AddToMap(float[,,]? sdf, double weight)
        {
            if (sdf == null) return false;
            int n = sdf.Length;
            if (_p == null) { _p = new float[n]; _pn = n; }
            if (n != _pn) return false;
            int i = 0;
            foreach (float v in sdf) { if (v >= 0) _p[i] += (float)weight; i++; }
            return true;
        }

        /// <summary>V_always (P = 1) and V_ever (P > 0) from the accumulated map.</summary>
        public static (double always, double ever) MapVolumes(double voxelVolume)
        {
            if (_p == null) return (double.NaN, double.NaN);
            long a = 0, e = 0;
            foreach (float v in _p) { if (v > 1e-6f) e++; if (v > 1 - 1e-4f) a++; }
            return (a * voxelVolume, e * voxelVolume);
        }

        /// <summary>Weighted means, ranges and channel probabilities of the configurations.</summary>
        public static DisorderCombined Combine(string structure, string model, float h, List<DisorderConfigResult> configs,
                                               DisorderConfigResult? allSites, double vAlways, double vEver)
        {
            var c = new DisorderCombined { StructureName = structure, Model = model, H = h, Configs = configs, AllSites = allSites, VAlways = vAlways, VEver = vEver };
            double W(Func<DisorderConfigResult, double> f)
            {
                double sw = 0, s = 0;
                foreach (var r in configs) { double v = f(r); if (double.IsNaN(v)) continue; sw += r.Weight; s += r.Weight * v; }
                return sw > 0 ? s / sw : double.NaN;
            }
            c.MeanV = W(r => r.V); c.MeanS = W(r => r.S); c.MeanVAll = W(r => r.VAll); c.MeanNVoid = W(r => r.NVoid);
            var vs = configs.Where(r => !double.IsNaN(r.V)).Select(r => r.V).ToList();
            if (vs.Count > 0) { c.MinV = vs.Min(); c.MaxV = vs.Max(); }
            double wt = configs.Sum(r => r.Weight);
            for (int k = 0; k < 3; k++)
                c.POpen[k] = wt > 0 && configs.Any(r => !double.IsNaN(r.DLim[k]))   // no percolation data (scale sweep runs): not defined
                    ? configs.Where(r => !double.IsNaN(r.DLim[k]) && r.DLim[k] > 0).Sum(r => r.Weight) / wt : double.NaN;
            if (configs.Any(r => r.Descriptors != null))
            {
                c.MeanFCollapse = W(r => r.Descriptors?.FCollapse ?? double.NaN);
                c.MeanIFrag = W(r => r.Descriptors?.IFrag ?? double.NaN);
                c.MeanOmegaQ = W(r => r.Descriptors?.OmegaQ ?? double.NaN);
                c.MeanPsiH = W(r => r.Descriptors?.PsiH ?? double.NaN);
                c.MeanAlphaPolar = W(r => r.Descriptors?.AlphaPolar ?? double.NaN);
                c.MeanZEff = W(r => r.Descriptors?.ZEffMean ?? double.NaN);
            }
            return c;
        }

        private static string N(double v, string fmt) => double.IsNaN(v) ? "–" : v.ToString(fmt, Inv);
        private static string F(string f, params object[] a) => string.Format(Inv, f, a);

        /// <summary>Text table of one combined result (used by Article Tables and by the cavity reports).</summary>
        public static void AppendTxt(StringBuilder sb, DisorderCombined c, string indent = "  ")
        {
            sb.AppendLine(F("{0}{1}, h = {2:F2} Å, f = 1.00", indent, c.Model, c.H));
            sb.AppendLine(indent + "Conf  groups        weight    V (Å³)    S (Å²)   V_all (Å³)  N_void  d_lim a / b / c (Å)");
            foreach (var r in c.Configs.Concat(c.AllSites != null ? new[] { c.AllSites } : Array.Empty<DisorderConfigResult>()))
            {
                string name = r.Index == 0 ? "all" : "conf" + r.Index.ToString(Inv);
                sb.AppendLine(F("{0}{1,-5} {2,-12} {3,7} {4,9} {5,9} {6,11} {7,7}  {8} / {9} / {10}", indent, name,
                    r.Index == 0 ? "every site" : r.Label, r.Index == 0 ? "–" : r.Weight.ToString("F4", Inv),
                    N(r.V, "F2"), N(r.S, "F1"), N(r.VAll, "F2"), r.NVoid, N(r.DLim[0], "F2"), N(r.DLim[1], "F2"), N(r.DLim[2], "F2")));
            }
            sb.AppendLine(F("{0}Weighted mean  <V> = {1} Å³ (range {2}–{3}), <S> = {4} Å², <V_all> = {5} Å³, <N_void> = {6}",
                indent, N(c.MeanV, "F2"), N(c.MinV, "F2"), N(c.MaxV, "F2"), N(c.MeanS, "F1"), N(c.MeanVAll, "F2"), N(c.MeanNVoid, "F2")));
            sb.AppendLine(F("{0}Void in every configuration V_always = {1} Å³ (the void with all sites occupied), in at least one V_ever = {2} Å³ (all components)",
                indent, N(c.VAlways, "F2"), N(c.VEver, "F2")));
            sb.AppendLine(F("{0}P(open channel, limiting diameter > 0) along a / b / c = {1} / {2} / {3}", indent, N(c.POpen[0], "F2"), N(c.POpen[1], "F2"), N(c.POpen[2], "F2")));
            if (!double.IsNaN(c.MeanIFrag))
                sb.AppendLine(F("{0}Weighted descriptors  f_collapse {1}, I_frag {2}, Ω_Q {3} e, Ψ_H {4}, α_polar {5}, Z̄_eff {6}", indent,
                    N(c.MeanFCollapse, "F2"), N(c.MeanIFrag, "F3"), N(c.MeanOmegaQ, "F4"), N(c.MeanPsiH, "F4"), N(c.MeanAlphaPolar, "F3"), N(c.MeanZEff, "F2")));
            foreach (var n in c.Notes) sb.AppendLine(indent + "note: " + n);
        }

        public static void AppendHtml(StringBuilder sb, DisorderCombined c)
        {
            string E(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");
            sb.AppendLine(F("<h3>{0}, h = {1:F2} Å, f = 1.00</h3><table><tr><th>Conf</th><th>Groups</th><th>Weight</th><th>V (Å³)</th><th>S (Å²)</th><th>V_all (Å³)</th><th>N_void</th><th>d_lim a / b / c (Å)</th></tr>",
                E(c.Model), c.H));
            foreach (var r in c.Configs.Concat(c.AllSites != null ? new[] { c.AllSites } : Array.Empty<DisorderConfigResult>()))
                sb.AppendLine(F("<tr><td>{0}</td><td>{1}</td><td>{2}</td><td>{3}</td><td>{4}</td><td>{5}</td><td>{6}</td><td>{7} / {8} / {9}</td></tr>",
                    r.Index == 0 ? "all" : "conf" + r.Index.ToString(Inv), E(r.Index == 0 ? "every site" : r.Label),
                    r.Index == 0 ? "–" : r.Weight.ToString("F4", Inv), N(r.V, "F2"), N(r.S, "F1"), N(r.VAll, "F2"), r.NVoid,
                    N(r.DLim[0], "F2"), N(r.DLim[1], "F2"), N(r.DLim[2], "F2")));
            sb.AppendLine("</table>");
            sb.AppendLine(F("<p>Weighted mean ⟨V⟩ = {0} Å³ (range {1}–{2}), ⟨S⟩ = {3} Å²; V_always = {4} Å³ (void in every configuration), V_ever = {5} Å³ (void in at least one); P(open channel) a / b / c = {6} / {7} / {8}.</p>",
                N(c.MeanV, "F2"), N(c.MinV, "F2"), N(c.MaxV, "F2"), N(c.MeanS, "F1"), N(c.VAlways, "F2"), N(c.VEver, "F2"),
                N(c.POpen[0], "F2"), N(c.POpen[1], "F2"), N(c.POpen[2], "F2")));
            if (!double.IsNaN(c.MeanIFrag))
                sb.AppendLine(F("<p>Weighted descriptors: f_collapse {0}, I_frag {1}, Ω_Q {2} e, Ψ_H {3}, α_polar {4} e·Å, Z̄_eff {5}.</p>",
                    N(c.MeanFCollapse, "F2"), N(c.MeanIFrag, "F3"), N(c.MeanOmegaQ, "F4"), N(c.MeanPsiH, "F4"), N(c.MeanAlphaPolar, "F3"), N(c.MeanZEff, "F2")));
            foreach (var n in c.Notes) sb.AppendLine("<p>note: " + E(n) + "</p>");
        }
    }
}
