// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Multi-scale report: header, descriptors of Eqs. 10–14 and the per-step table.
// Labels, symbols and equation numbers follow the article (pl5058); no interpretation
// thresholds are printed. Called inside CavityReportContext.Invariant(), and every
// number is formatted with the invariant culture explicitly as well.

using System.Globalization;
using System.Net;
using System.Text;

namespace Tal.Cavity
{
    public static partial class VdWAnalysisReport
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static string Fx(double v, string fmt) =>
            double.IsNaN(v) || double.IsInfinity(v) ? "n/a" : v.ToString(fmt, Inv);

        private static string F(string format, params object[] args) => string.Format(Inv, format, args);

        private static CavityReportContext Ctx(VdWAnalysisResults r) =>
            r.Context ?? new CavityReportContext { TalVersion = CavityReportContext.VersionString() };

        private static List<ScaleSample> Samples(VdWAnalysisResults r) =>
            (r.ScaleSamples ?? new List<ScaleSample>()).OrderBy(s => s.F).ToList();

        private static ScaleSample SampleAt(VdWAnalysisResults r, double f) =>
            Samples(r).OrderBy(s => Math.Abs(s.F - f)).FirstOrDefault();

        private static string ScanDescription(VdWAnalysisResults r)
        {
            var scales = r.VdWScales ?? new List<float>();
            if (scales.Count == 0) return "none";
            string list = string.Join(", ", scales.Select(x => x.ToString("F2", Inv)));
            double min = scales.Min(), max = scales.Max();
            double step = scales.Count > 1 ? (max - min) / (scales.Count - 1) : 0;
            return F("[{0:F2}, {1:F2}], Δf = {2:F2}, {3} steps; tested: {4}", min, max, step, scales.Count, list);
        }

        #region TXT

        private static void AppendHeader(StringBuilder sb, VdWAnalysisResults results)
        {
            var ctx = Ctx(results);
            ctx.AppendTxt(sb, "TAL — MULTI-SCALE CAVITY ANALYSIS (vdW scaling)", ScanDescription(results));

            sb.AppendLine("CELL:");
            sb.AppendLine(F("  V_cell                   {0:F2} Å³", results.CellVolume));
            sb.AppendLine(F("  Atoms in cell            {0}", results.AtomCount));
            sb.AppendLine(F("  Cell mass                {0:F2} u", results.CellMass));
            sb.AppendLine(F("  Analysis time            {0:F1} s", results.TotalProcessingTimeMs / 1000.0));
            sb.AppendLine();

            var s1 = SampleAt(results, 1.0);
            if (s1 != null)
            {
                sb.AppendLine(F("VOIDS AT f = {0:F2}:", s1.F));
                sb.AppendLine(F("  N_void (V ≥ {0:F0} Å³)      {1}", MinVoid(results), s1.NVoid));
                sb.AppendLine(F("  N_void (all components)  {0}", s1.NVoidAll));
                sb.AppendLine(F("  V_total (V ≥ {0:F0} Å³)     {1:F2} Å³", MinVoid(results), s1.Volume));
                sb.AppendLine(F("  V_total (all components) {0:F2} Å³", s1.VolumeAll));
                if (results.CellVolume > 0)
                    sb.AppendLine(F("  V_total / V_cell         {0:F4} (voids ≥ {1:F0} Å³)", s1.Volume / results.CellVolume, MinVoid(results)));
                sb.AppendLine(F("  S_raw                    {0:F2} Å²", s1.Surface));
                sb.AppendLine(F("  S_smoothed               {0}", double.IsNaN(s1.SurfaceSmoothed) ? "not computed" : Fx(s1.SurfaceSmoothed, "F2") + " Å²"));
                sb.AppendLine(F("  Crystal channels         {0} in {1} void(s)", results.GetTotalChannelCount(), results.GetCavitiesWithChannelsCount()));
                sb.AppendLine();
            }
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();
        }

        private static double MinVoid(VdWAnalysisResults r) =>
            r.Descriptors?.MinVoidVolume ?? VdWScaleAnalyzer.MinVoidVolume;

        private static void AppendDescriptors(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("MULTI-SCALE DESCRIPTORS (Eqs. 10–14)");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            var d = results.Descriptors;
            if (d == null)
            {
                sb.AppendLine("Not computed (no scale samples).");
                sb.AppendLine();
                return;
            }

            sb.AppendLine(F("f_collapse = {0} (V(f)/V(1) ≤ τ_V, τ_V = {1:F2}){2}",
                Fx(d.FCollapse, "F2"), d.TauV, d.FCollapseReached ? "" : " — threshold not reached"));
            sb.AppendLine(F("  Smallest scale factor f at which V(f)/V(1.0) ≤ τ_V; V(1.0) = {0} Å³ (voids ≥ {1:F0} Å³).",
                Fx(d.V1, "F2"), d.MinVoidVolume));
            sb.AppendLine();

            sb.AppendLine(F("I_frag = {0} (Eq. 12, V_ref = {1:F0} Å³, voids ≥ {2:F0} Å³)", Fx(d.IFrag, "F3"), d.VRef, d.MinVoidVolume));
            sb.AppendLine(F("  (max_f N_void(f) − N_void(1.0)) / (V(1.0)/V_ref) = ({0} − {1}) / ({2}/{3:F0}); maximum at f = {4}",
                d.NMax, d.N1, Fx(d.V1, "F2"), d.VRef, Fx(d.FAtNMax, "F2")));
            sb.AppendLine(F("I_frag (all components) = {0} = ({1} − {2}) / ({3}/{4:F0})",
                Fx(d.IFragAll, "F3"), d.NMaxAll, d.N1All, Fx(d.V1All, "F2"), d.VRef));
            sb.AppendLine();

            sb.AppendLine(F("Ω_Q = {0} e (Eq. 13, M = {1})", Fx(d.OmegaQ, "F5"), d.MOmega));
            sb.AppendLine("  Mean over the M scale steps with V(f) > 0 of σ_Q(f), the standard deviation of the");
            sb.AppendLine("  mapped charge over the surface points.");
            sb.AppendLine();

            sb.AppendLine(F("Ψ_H = {0} (Eq. 11, M = {1})", Fx(d.PsiH, "F5"), d.MPsi));
            sb.AppendLine("  Mean over the M scale steps with V(f) > 0 of σ_H(f), the standard deviation of the");
            sb.AppendLine("  mapped hydrophobicity over the surface points.");
            sb.AppendLine();

            sb.AppendLine(F("α_polar = {0} e·Å (Eq. 14{1})", Fx(d.AlphaPolar, "F4"),
                double.IsNaN(d.AlphaPolarFrom) ? "" : F(", between f = {0:F2} and {1:F2}", d.AlphaPolarFrom, d.AlphaPolarTo)));
            sb.AppendLine("  Largest |Δ‖μ‖/Δf| between consecutive scale steps (both with V(f) > 0);");
            sb.AppendLine("  μ̄(f) = (1/N_pts) Σ_m q_m (p_m − r_centroid): mean over the surface points (first moment of");
            sb.AppendLine("  the mapped surface charge, not a molecular dipole; α_polar is not a polarizability).");
            sb.AppendLine();

            sb.AppendLine(F("Z̄_eff = {0} (Eq. 10, f = {1}, {2} surface points)", Fx(d.ZEffMean, "F3"), Fx(d.FReference, "F2"), d.ZEffPoints));
            sb.AppendLine("  Mean over the surface points of Z_eff(p) = Σ w_i Z_i / Σ w_i, w_i = 1/(‖p − r_i‖² + ε)");
            sb.AppendLine("  (Eq. 9a, same neighbours as the property map); dimensionless.");
            sb.AppendLine();

            if (d.Notes.Count > 0)
            {
                sb.AppendLine("Notes:");
                foreach (var n in d.Notes) sb.AppendLine("  " + n);
                sb.AppendLine();
            }
        }

        private static void AppendScaleTable(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("PER-STEP DATA");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine(F("N_void, V, S: voids with V ≥ {0:F0} Å³ ('all' = every detected component). S = S_raw.", MinVoid(results)));
            sb.AppendLine("σ_Q, σ_H, Z̄_eff, ‖μ‖: surface points (raw Marching-Cubes vertices) of the voids with V ≥ MinVoidVolume.");
            sb.AppendLine();
            sb.AppendLine(F("{0,5} {1,6} {2,6} {3,11} {4,11} {5,11} {6,11} {7,9} {8,9} {9,7} {10,10} {11,8}",
                "f", "N_void", "N_all", "V(Å³)", "V_all(Å³)", "S_raw(Å²)", "S_smo(Å²)", "σ_Q(e)", "σ_H", "Z̄_eff", "‖μ‖(e·Å)", "points"));
            sb.AppendLine(new string('-', 118));
            foreach (var s in Samples(results))
            {
                sb.AppendLine(F("{0,5:F2} {1,6} {2,6} {3,11} {4,11} {5,11} {6,11} {7,9} {8,9} {9,7} {10,10} {11,8}",
                    s.F, s.NVoid, s.NVoidAll, Fx(s.Volume, "F2"), Fx(s.VolumeAll, "F2"), Fx(s.Surface, "F2"),
                    Fx(s.SurfaceSmoothed, "F2"),
                    s.HasSurfaceData ? Fx(Math.Sqrt(s.SigmaQ2), "F5") : "-",
                    s.HasSurfaceData ? Fx(Math.Sqrt(s.SigmaH2), "F5") : "-",
                    s.HasSurfaceData ? Fx(s.MeanZEff, "F3") : "-",
                    s.HasSurfaceData ? Fx(s.MuNorm, "F4") : "-",
                    s.SurfacePoints));
            }
            sb.AppendLine();
        }

        private static void AppendFooter(StringBuilder sb, VdWAnalysisResults results)
        {
            var ctx = Ctx(results);
            sb.AppendLine(new string('=', 80));
            sb.AppendLine(F("End of report — TAL {0}, {1}", ctx.TalVersion, ctx.Generated.ToString("yyyy-MM-dd HH:mm:ss", Inv)));
            sb.AppendLine(new string('=', 80));
        }

        #endregion

        #region HTML

        private static void AppendHtmlHeader(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("<div class='section'>");
            Ctx(results).AppendHtml(sb, ScanDescription(results));
            var s1 = SampleAt(results, 1.0);
            sb.AppendLine("<h2>Cell and voids at f = 1.00</h2><table>");
            sb.AppendLine(F("<tr><td>V_cell</td><td>{0:F2} Å³</td></tr>", results.CellVolume));
            sb.AppendLine(F("<tr><td>Atoms in cell</td><td>{0}</td></tr>", results.AtomCount));
            if (s1 != null)
            {
                sb.AppendLine(F("<tr><td>N_void (V ≥ {0:F0} Å³)</td><td>{1}</td></tr>", MinVoid(results), s1.NVoid));
                sb.AppendLine(F("<tr><td>N_void (all components)</td><td>{0}</td></tr>", s1.NVoidAll));
                sb.AppendLine(F("<tr><td>V_total (V ≥ {0:F0} Å³)</td><td>{1:F2} Å³</td></tr>", MinVoid(results), s1.Volume));
                sb.AppendLine(F("<tr><td>V_total (all components)</td><td>{0:F2} Å³</td></tr>", s1.VolumeAll));
                sb.AppendLine(F("<tr><td>S_raw</td><td>{0:F2} Å²</td></tr>", s1.Surface));
                sb.AppendLine(F("<tr><td>S_smoothed</td><td>{0}</td></tr>", double.IsNaN(s1.SurfaceSmoothed) ? "not computed" : Fx(s1.SurfaceSmoothed, "F2") + " Å²"));
            }
            sb.AppendLine(F("<tr><td>Crystal channels</td><td>{0} in {1} void(s)</td></tr>", results.GetTotalChannelCount(), results.GetCavitiesWithChannelsCount()));
            sb.AppendLine("</table>");
            sb.AppendLine("</div>");
        }

        private static void AppendHtmlDescriptors(StringBuilder sb, VdWAnalysisResults results)
        {
            var d = results.Descriptors;
            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>Multi-scale descriptors (Eqs. 10–14)</h2>");
            if (d == null)
            {
                sb.AppendLine("<p>Not computed (no scale samples).</p></div>");
                return;
            }
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Symbol</th><th>Value</th><th>Unit</th><th>Eq.</th><th>Definition</th></tr>");
            void Row(string sym, string val, string unit, string eq, string def) =>
                sb.AppendLine($"<tr><td><strong>{WebUtility.HtmlEncode(sym)}</strong></td><td>{WebUtility.HtmlEncode(val)}</td><td>{WebUtility.HtmlEncode(unit)}</td><td>{eq}</td><td style='font-size:11px;'>{WebUtility.HtmlEncode(def)}</td></tr>");

            Row("f_collapse", Fx(d.FCollapse, "F2") + (d.FCollapseReached ? "" : " (threshold not reached)"), "—", "18",
                F("Smallest f with V(f)/V(1.0) ≤ τ_V = {0:F2}; V(1.0) = {1} Å³.", d.TauV, Fx(d.V1, "F2")));
            Row(F("I_frag (V ≥ {0:F0} Å³)", d.MinVoidVolume), Fx(d.IFrag, "F3"), "—", "19",
                F("(max_f N_void(f) − N_void(1.0)) / (V(1.0)/V_ref) = ({0} − {1}) / ({2}/{3:F0}).", d.NMax, d.N1, Fx(d.V1, "F2"), d.VRef));
            Row("I_frag (all components)", Fx(d.IFragAll, "F3"), "—", "19",
                F("Same, every detected component: ({0} − {1}) / ({2}/{3:F0}).", d.NMaxAll, d.N1All, Fx(d.V1All, "F2"), d.VRef));
            Row("Ω_Q", Fx(d.OmegaQ, "F5"), "e", "20",
                F("Mean of σ_Q(f) over the M = {0} steps with V(f) > 0.", d.MOmega));
            Row("Ψ_H", Fx(d.PsiH, "F5"), "—", "21",
                F("Mean of σ_H(f) over the M = {0} steps with V(f) > 0.", d.MPsi));
            Row("α_polar", Fx(d.AlphaPolar, "F4"), "e·Å", "22",
                "Largest |Δ‖μ̄‖/Δf| between consecutive steps; μ̄(f) = (1/N_pts) Σ_m q_m (p_m − r_centroid), mean over the surface points (not a polarizability)." +
                (double.IsNaN(d.AlphaPolarFrom) ? "" : F(" Between f = {0:F2} and {1:F2}.", d.AlphaPolarFrom, d.AlphaPolarTo)));
            Row("Z̄_eff", Fx(d.ZEffMean, "F3"), "—", "17",
                F("Mean over {0} surface points of Z_eff(p) = Σ w_i Z_i / Σ w_i, w_i = 1/(‖p − r_i‖² + ε).", d.ZEffPoints));
            sb.AppendLine("</table>");
            if (d.Notes.Count > 0)
                sb.AppendLine("<p>Notes: " + WebUtility.HtmlEncode(string.Join("; ", d.Notes)) + "</p>");
            sb.AppendLine("</div>");
        }

        private static void AppendHtmlScaleTable(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>Per-step data</h2>");
            sb.AppendLine(F("<p>N_void, V, S: voids with V ≥ {0:F0} Å³ ('all' = every detected component); S = S_raw. σ_Q, σ_H, Z̄_eff, ‖μ‖: surface points of these voids.</p>", MinVoid(results)));
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>f</th><th>N_void</th><th>N_all</th><th>V (Å³)</th><th>V_all (Å³)</th><th>S_raw (Å²)</th><th>S_smoothed (Å²)</th><th>σ_Q (e)</th><th>σ_H</th><th>Z̄_eff</th><th>‖μ‖ (e·Å)</th><th>points</th></tr>");
            foreach (var s in Samples(results))
            {
                sb.AppendLine(F("<tr><td>{0:F2}</td><td>{1}</td><td>{2}</td><td>{3}</td><td>{4}</td><td>{5}</td><td>{6}</td><td>{7}</td><td>{8}</td><td>{9}</td><td>{10}</td><td>{11}</td></tr>",
                    s.F, s.NVoid, s.NVoidAll, Fx(s.Volume, "F2"), Fx(s.VolumeAll, "F2"), Fx(s.Surface, "F2"), Fx(s.SurfaceSmoothed, "F2"),
                    s.HasSurfaceData ? Fx(Math.Sqrt(s.SigmaQ2), "F5") : "-",
                    s.HasSurfaceData ? Fx(Math.Sqrt(s.SigmaH2), "F5") : "-",
                    s.HasSurfaceData ? Fx(s.MeanZEff, "F3") : "-",
                    s.HasSurfaceData ? Fx(s.MuNorm, "F4") : "-",
                    s.SurfacePoints));
            }
            sb.AppendLine("</table>");
            sb.AppendLine("</div>");
        }

        #endregion
    }
}
