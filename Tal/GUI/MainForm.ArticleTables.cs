// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// MainForm partial: Window → Tests → Article tables. For the structure of the active document runs the
// cavity analysis for the static, isotropic (U_eq) and anisotropic (U_ij) variants of the thermally
// expanded van der Waals model at several grid steps, and the scale sweep for the multi-scale
// descriptors, and writes all tables of the article (pl5058) as text and CSV.

using System.Globalization;
using System.Text;
using Tal.Cavity;

namespace Tal
{
    public enum ArticleModel { Static, Isotropic, Anisotropic }

    public sealed class ArticleTablesOptions
    {
        public float[] GridSteps = { 0.05f, 0.10f, 0.15f, 0.20f };
        public ArticleModel[] Models = { ArticleModel.Static, ArticleModel.Isotropic, ArticleModel.Anisotropic };
        /// <summary>Grid step of the main comparison table (the step of the list closest to it is used).</summary>
        public float ReferenceStep = 0.10f;
        /// <summary>Scale sweep f = 1.00 to 2.00 for the descriptors, at SweepStep.</summary>
        public bool Sweep = true;
        public float SweepStep = 0.10f;
    }

    public sealed class ArticleRun
    {
        public ArticleModel Model;
        public float H;
        public bool IsSweep;
        public int NA, NB, NC;
        public double V = double.NaN, S = double.NaN, VAll = double.NaN;
        public int NVoid, NVoidAll;
        /// <summary>Per direction a, b, c: largest effective channel diameter and its limiting (minimum) diameter.</summary>
        public Dictionary<string, (double dEff, double dMin)> Channels = new();
        /// <summary>Largest inscribed sphere diameter over all voids (Å).</summary>
        public double DMax = double.NaN;
        public double Seconds;
        public MultiScaleDescriptorSet? Descriptors;
        public string Error = "";
    }

    public sealed class ArticleTablesResult
    {
        public List<ArticleRun> Runs = new();
        public string Text = "";
        public string Csv = "";
    }

    public partial class MainForm
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string ModelName(ArticleModel m) => m switch
        {
            ArticleModel.Static => "static",
            ArticleModel.Isotropic => "isotropic (U_eq)",
            _ => "anisotropic (U_ij)"
        };

        /// <summary>Runs every model × grid step (f = 1.00) and, optionally, the scale sweep per model.</summary>
        public async Task<ArticleTablesResult?> RunArticleTablesAsync(ArticleTablesOptions opt, IProgress<string> progress, CancellationToken token)
        {
            if (_cavityJobRunning)
            {
                progress.Report("A cavity calculation is already running.");
                return null;
            }
            var doc = GetActiveDocument();
            if (doc == null) { progress.Report("No active document."); return null; }
            var detector = GetOrCreateCavityDetector(doc, "No molecule loaded", "ArticleTables");
            var molecule = doc.GetMolecule();
            if (detector == null || molecule == null) { progress.Report("No structure in the active document."); return null; }

            var flags = Flags.Instance;
            float userResolution = flags.Resolution;
            bool userThermal = flags.UseThermalMotion;
            bool userIso = flags.UseIsotropicAdp;
            var result = new ArticleTablesResult();
            _cavityJobRunning = true;

            int total = opt.Models.Length * opt.GridSteps.Length + (opt.Sweep ? opt.Models.Length : 0);
            int done = 0;
            using var status = Tal.Utils.StatusProgress.Begin("Article tables");

            try
            {
                foreach (var model in opt.Models)
                {
                    foreach (float h in opt.GridSteps)
                    {
                        token.ThrowIfCancellationRequested();
                        string what = F("{0}, h = {1:F2} Å, f = 1.00", ModelName(model), h);
                        progress.Report(F("[{0}/{1}] {2}", done + 1, total, what));
                        status.Report((float)done / total, what);
                        result.Runs.Add(await RunOneAsync(molecule, detector, model, h, new[] { 1.0f }, false, token));
                        done++;
                    }
                    if (opt.Sweep)
                    {
                        token.ThrowIfCancellationRequested();
                        string what = F("{0}, h = {1:F2} Å, scale sweep f = 1.00–2.00", ModelName(model), opt.SweepStep);
                        progress.Report(F("[{0}/{1}] {2}", done + 1, total, what));
                        status.Report((float)done / total, what);
                        float[] scales = MultiScaleDescriptors.BuildScan().Select(x => (float)x).ToArray();
                        result.Runs.Add(await RunOneAsync(molecule, detector, model, opt.SweepStep, scales, true, token));
                        done++;
                    }
                }
            }
            finally
            {
                flags.Resolution = userResolution;
                flags.UseThermalMotion = userThermal;
                flags.UseIsotropicAdp = userIso;
                flags.SDFNeedsRebuild = true;
                detector.UpdateRes(userResolution);
                if (detector.Scanner != null) detector.Scanner.VoxelSize = userResolution;
                detector.RadiusMultiplier = flags.VdWValue;
                detector.UpdateVdwMultiplier(flags.VdWValue);
                _cavityJobRunning = false;
            }

            result.Text = BuildArticleTablesText(result.Runs, molecule, opt, detector.ProbeRadius);
            result.Csv = BuildArticleTablesCsv(result.Runs, molecule);
            progress.Report(F("Done: {0} runs.", result.Runs.Count));
            return result;
        }

        private async Task<ArticleRun> RunOneAsync(Molecule molecule, CavityDetector detector, ArticleModel model, float h,
                                                   float[] scales, bool sweep, CancellationToken token)
        {
            var run = new ArticleRun { Model = model, H = h, IsSweep = sweep };
            var flags = Flags.Instance;
            flags.Resolution = h;
            flags.UseThermalMotion = model != ArticleModel.Static;
            flags.UseIsotropicAdp = model == ArticleModel.Isotropic;
            flags.SDFNeedsRebuild = true;

            detector.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
            detector.UpdateVdwMultiplier(CavityDetector.BASE_SDF_RADIUS);
            detector.UpdateRes(h);
            if (detector.Scanner != null)
            {
                detector.Scanner.VoxelSize = h;
                detector.Scanner.RadiusMultiplier = CavityDetector.BASE_SDF_RADIUS;
            }

            try
            {
                // Every run starts from its own SDF (grid step and atom model change between runs).
                detector.ClearBaseSDF();
                bool ok = await Task.Run(() => detector.ComputeBaseSDFAsync(CavityDetector.BASE_SDF_RADIUS), token);
                if (!ok) { run.Error = "base SDF failed"; return run; }

                using var reg = token.Register(VdWScaleAnalyzer.CancelAnalysis);
                var r = await Task.Run(() => VdWScaleAnalyzer.RunAnalysisAsync(molecule, detector, scales: scales,
                                                                               cancellationToken: token), token);
                if (r == null) { run.Error = "no result"; return run; }

                run.Seconds = r.TotalProcessingTimeMs / 1000.0;
                run.NA = CellParameters.GetCountA();
                run.NB = CellParameters.GetCountB();
                run.NC = CellParameters.GetCountC();

                var s1 = r.ScaleSamples.FirstOrDefault(x => Math.Abs(x.F - 1.0) < 1e-3);
                if (s1 != null)
                {
                    run.V = s1.Volume; run.VAll = s1.VolumeAll;
                    run.NVoid = s1.NVoid; run.NVoidAll = s1.NVoidAll;
                    run.S = s1.Surface;
                }
                if (r.CrystalChannelData != null)
                {
                    foreach (var cav in r.CrystalChannelData.Values)
                        foreach (var kv in cav)
                        {
                            var c = kv.Value;
                            if (c == null || !c.IsConnected) continue;
                            if (!run.Channels.TryGetValue(kv.Key, out var best) || c.EffectiveDiameter > best.dEff)
                                run.Channels[kv.Key] = (c.EffectiveDiameter, c.MinDiameter);
                        }
                }
                if (r.SpherePacking != null && r.SpherePacking.Count > 0)
                    run.DMax = r.SpherePacking.Values.Max(p => (double)p.EffectiveDiameter);
                if (sweep) run.Descriptors = r.Descriptors;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { run.Error = ex.GetType().Name + ": " + ex.Message; }
            return run;
        }

        // ───────────────────────────────────────────────────────────── tables

        private static string F(string f, params object[] a) => string.Format(Inv, f, a);
        private static string N(double v, string fmt) => double.IsNaN(v) ? "–" : v.ToString(fmt, Inv);
        private static string Pct(double v, double reference) =>
            double.IsNaN(v) || double.IsNaN(reference) || reference == 0 ? "–" : (100.0 * (v - reference) / reference).ToString("+0.0;-0.0;0.0", Inv);

        /// <summary>Channel keys of the path finder: "XX", "YY", "ZZ" = along a, b, c.</summary>
        private static string Key(string axis) => axis switch { "a" => "XX", "b" => "YY", _ => "ZZ" };

        private static string Channel(ArticleRun r, string axis) =>
            r.Channels.TryGetValue(Key(axis), out var c) ? F("{0:F2} ({1:F2})", c.dEff, c.dMin) : "–";

        public static string BuildArticleTablesText(List<ArticleRun> runs, Molecule m, ArticleTablesOptions opt, float probeRadius)
        {
            var sb = new StringBuilder();
            sb.AppendLine("TAL " + Flags.VERSION + " — tables for the article (cavity analysis, thermally expanded vdW model)");
            string ccdc = (m.CcdcCode ?? "").Trim();
            if (ccdc.Length > 0 && !ccdc.StartsWith("CCDC", StringComparison.OrdinalIgnoreCase)) ccdc = "CCDC " + ccdc;
            sb.AppendLine(F("Structure   {0}{1}", m.Name, ccdc.Length > 0 ? "  " + ccdc : ""));
            sb.AppendLine(F("Space group {0}   V_cell = {1:F2} Å³   T = {2}", m.SpaceGroupName, m.Volume,
                m.Temperature > 0 ? m.Temperature.ToString("F0", Inv) + " K" : "not given"));
            int nAni = m.AsymmetricPart.Count(a => a.isAnisotropic);
            int nDef = m.AsymmetricPart.Count(a => a.UDefault != DefaultAdp.FromFile);
            sb.AppendLine(F("Atoms (asymmetric unit) {0}: {1} with Uij, {2} with Uiso, {3} without U in the file",
                m.AsymmetricPart.Count, nAni, m.AsymmetricPart.Count - nAni - nDef, nDef));
            if (!string.IsNullOrEmpty(m.DefaultAdpSummary)) sb.AppendLine("Atoms without U: " + m.DefaultAdpSummary);
            sb.AppendLine(F("f = 1.00, r_probe = {0:F2} Å, voids counted with V ≥ {1:F1} Å³; Uiso model: U_eq = tr(U_cart)/3",
                probeRadius, VdWScaleAnalyzer.MinVoidVolume));
            sb.AppendLine(F("Generated {0:yyyy-MM-dd HH:mm}", DateTime.Now));
            sb.AppendLine();

            var grid = runs.Where(r => !r.IsSweep).ToList();
            if (grid.Count > 0)
            {
                float href = grid.Select(r => r.H).OrderBy(h => Math.Abs(h - opt.ReferenceStep)).First();
                var main = grid.Where(r => Math.Abs(r.H - href) < 1e-4).ToList();
                var st = main.FirstOrDefault(r => r.Model == ArticleModel.Static);
                sb.AppendLine(F("Table A. Static, isotropic and anisotropic models (h = {0:F2} Å, f = 1.00)", href));
                sb.AppendLine("Model                V (Å³)   ΔV (%)   S (Å²)   ΔS (%)   V/S (Å)  N_void  N_all  D_max (Å)  channel d_eff (d_min) a / b / c (Å)");
                foreach (var r in main)
                {
                    sb.AppendLine(F("{0,-19} {1,8} {2,8} {3,8} {4,8} {5,8} {6,7} {7,6} {8,10}  {9} / {10} / {11}{12}",
                        ModelName(r.Model), N(r.V, "F2"), Pct(r.V, st?.V ?? double.NaN), N(r.S, "F2"), Pct(r.S, st?.S ?? double.NaN),
                        N(r.S > 0 ? r.V / r.S : double.NaN, "F3"), r.NVoid, r.NVoidAll, N(r.DMax, "F2"),
                        Channel(r, "a"), Channel(r, "b"), Channel(r, "c"), r.Error.Length > 0 ? "  ERROR " + r.Error : ""));
                }
                sb.AppendLine("ΔV, ΔS relative to the static model. N_all: all components (also below the volume limit).");
                sb.AppendLine();

                sb.AppendLine("Table B. Grid resolution (f = 1.00); δV relative to the finest grid of the same model");
                sb.AppendLine("Model                h (Å)   N_a × N_b × N_c      V (Å³)   δV (%)   S (Å²)   δS (%)  N_void  D_max (Å)   t (s)");
                foreach (var g in grid.GroupBy(r => r.Model))
                {
                    var fine = g.OrderBy(r => r.H).First();
                    foreach (var r in g.OrderBy(r => r.H))
                        sb.AppendLine(F("{0,-19} {1,6:F2}   {2,-18} {3,8} {4,8} {5,8} {6,8} {7,7} {8,10} {9,7:F1}{10}",
                            ModelName(r.Model), r.H, F("{0} × {1} × {2}", r.NA, r.NB, r.NC), N(r.V, "F2"), Pct(r.V, fine.V),
                            N(r.S, "F2"), Pct(r.S, fine.S), r.NVoid, N(r.DMax, "F2"), r.Seconds, r.Error.Length > 0 ? "  ERROR " + r.Error : ""));
                }
                sb.AppendLine("Surface area: raw Marching Cubes triangulation (depends on grid orientation, see the setting-invariance test).");
                sb.AppendLine();
            }

            var sw = runs.Where(r => r.IsSweep).ToList();
            if (sw.Count > 0)
            {
                sb.AppendLine(F("Table C. Multi-scale descriptors (f = 1.00–2.00, step 0.05, h = {0:F2} Å)", sw[0].H));
                sb.AppendLine("Model                V(1.0) (Å³)  f_collapse   I_frag     Ω_Q (e)    Ψ_H       α_polar    Z̄_eff");
                foreach (var r in sw)
                {
                    var d = r.Descriptors;
                    if (d == null) { sb.AppendLine(F("{0,-19} {1}", ModelName(r.Model), r.Error.Length > 0 ? "ERROR " + r.Error : "no descriptors")); continue; }
                    sb.AppendLine(F("{0,-19} {1,11} {2,11} {3,9} {4,10} {5,9} {6,10} {7,8}",
                        ModelName(r.Model), N(d.V1, "F2"), N(d.FCollapse, "F2") + (d.FCollapseReached ? "" : ">"), N(d.IFrag, "F3"),
                        N(d.OmegaQ, "F4"), N(d.PsiH, "F4"), N(d.AlphaPolar, "F3"), N(d.ZEffMean, "F2")));
                }
                sb.AppendLine("f_collapse with '>': V(f)/V(1.0) did not fall below τ_V within the scanned range.");
            }
            return sb.ToString();
        }

        public static string BuildArticleTablesCsv(List<ArticleRun> runs, Molecule m)
        {
            var sb = new StringBuilder();
            sb.AppendLine("structure,ccdc,model,h,sweep,Na,Nb,Nc,V,S,V_all,N_void,N_all,D_max,d_eff_a,d_min_a,d_eff_b,d_min_b,d_eff_c,d_min_c,f_collapse,I_frag,Omega_Q,Psi_H,alpha_polar,Zeff,t_s,error");
            foreach (var r in runs)
            {
                string Ch(string axis, bool eff) =>
                    r.Channels.TryGetValue(Key(axis), out var c) ? (eff ? c.dEff : c.dMin).ToString("F3", Inv) : "";
                var d = r.Descriptors;
                string D(double v) => d == null || double.IsNaN(v) ? "" : v.ToString("G6", Inv);
                string V(double v) => double.IsNaN(v) ? "" : v.ToString("G8", Inv);
                sb.AppendLine(string.Join(",", new[]
                {
                    Q(m.Name), Q(m.CcdcCode), Q(ModelName(r.Model)), r.H.ToString("F3", Inv), r.IsSweep ? "1" : "0",
                    r.NA.ToString(Inv), r.NB.ToString(Inv), r.NC.ToString(Inv), V(r.V), V(r.S), V(r.VAll),
                    r.NVoid.ToString(Inv), r.NVoidAll.ToString(Inv), V(r.DMax),
                    Ch("a", true), Ch("a", false), Ch("b", true), Ch("b", false), Ch("c", true), Ch("c", false),
                    d == null ? "" : D(d.FCollapse), d == null ? "" : D(d.IFrag), d == null ? "" : D(d.OmegaQ),
                    d == null ? "" : D(d.PsiH), d == null ? "" : D(d.AlphaPolar), d == null ? "" : D(d.ZEffMean),
                    r.Seconds.ToString("F1", Inv), Q(r.Error)
                }));
            }
            return sb.ToString();

            static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        }
    }
}
