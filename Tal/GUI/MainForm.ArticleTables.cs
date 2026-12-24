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
        /// <summary>Disordered structure: also run every ordered configuration and combine them by occupancy (DisorderModel).</summary>
        public bool Disorder = true;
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
        /// <summary>Largest inscribed sphere diameter over all voids (Å).</summary>
        public double DMax = double.NaN;
        public double Seconds;
        public MultiScaleDescriptorSet? Descriptors;
        public string Error = "";
        /// <summary>Disorder configuration (0 = every site occupied), its groups and weight.</summary>
        /// <summary>Limiting diameter (Å) of the periodic void along a, b, c (ChannelPercolation; 0 = no channel, NaN = not computed).</summary>
        public double[] DLim = { double.NaN, double.NaN, double.NaN };
        public int Config;
        public string ConfigLabel = "";
        public double Weight = 1;
    }

    public sealed class ArticleTablesResult
    {
        public List<ArticleRun> Runs = new();
        public List<DisorderCombined> Disorder = new();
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

            var dis = DisorderModel.Build(molecule);
            bool doDis = opt.Disorder && dis.HasDisorder;
            int nRuns = 1 + (doDis ? dis.Configurations.Count : 0);
            int total = (opt.Models.Length * opt.GridSteps.Length + (opt.Sweep ? opt.Models.Length : 0)) * nRuns;
            int done = 0;
            using var status = Tal.Utils.StatusProgress.Begin("Article tables");

            try
            {
                // configuration 0 = every site occupied (default treatment); 1..n = ordered configurations
                var configs = new List<DisorderConfiguration?> { null };
                if (doDis) configs.AddRange(dis.Configurations);
                foreach (var model in opt.Models)
                {
                    foreach (float h in opt.GridSteps)
                    {
                        DisorderAnalysis.BeginMap();
                        bool mapOk = true;
                        foreach (var cf in configs)
                        {
                            token.ThrowIfCancellationRequested();
                            string what = F("{0}, h = {1:F2} Å, f = 1.00{2}", ModelName(model), h, cf == null ? "" : F(", configuration {0} of {1}", cf.Index, configs.Count - 1));
                            progress.Report(F("[{0}/{1}] {2}", done + 1, total, what));
                            status.Report((float)done / total, what);
                            SetDisorderConfiguration(molecule, cf, dis, doDis);
                            var run = await RunOneAsync(molecule, detector, model, h, new[] { 1.0f }, false, token);
                            SetConfig(run, cf);
                            if (cf != null) mapOk &= DisorderAnalysis.AddToMap(detector.GetPeriodicSdf(), cf.Weight);
                            result.Runs.Add(run);
                            done++;
                        }
                        if (doDis) result.Disorder.Add(CombineDisorder(result.Runs, molecule, model, h, false, mapOk));
                    }
                    if (opt.Sweep)
                    {
                        foreach (var cf in configs)
                        {
                            token.ThrowIfCancellationRequested();
                            string what = F("{0}, h = {1:F2} Å, scale sweep f = 1.00–2.00{2}", ModelName(model), opt.SweepStep, cf == null ? "" : F(", configuration {0} of {1}", cf.Index, configs.Count - 1));
                            progress.Report(F("[{0}/{1}] {2}", done + 1, total, what));
                            status.Report((float)done / total, what);
                            float[] scales = MultiScaleDescriptors.BuildScan().Select(x => (float)x).ToArray();
                            SetDisorderConfiguration(molecule, cf, dis, doDis);
                            var run = await RunOneAsync(molecule, detector, model, opt.SweepStep, scales, true, token);
                            SetConfig(run, cf);
                            result.Runs.Add(run);
                            done++;
                        }
                        if (doDis) result.Disorder.Add(CombineDisorder(result.Runs, molecule, model, opt.SweepStep, true, true));
                    }
                }
            }
            finally
            {
                SetDisorderConfiguration(molecule, null, dis, doDis);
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

            if (doDis)
            {
                DisorderAnalysis.Last.Clear();
                DisorderAnalysis.Last.AddRange(result.Disorder);
            }
            result.Text = BuildArticleTablesText(result.Runs, molecule, opt, detector.ProbeRadius, dis, result.Disorder);
            result.Csv = BuildArticleTablesCsv(result.Runs, molecule);
            progress.Report(F("Done: {0} runs.", result.Runs.Count));
            return result;
        }

        /// <summary>
        /// Selects the atoms of one disorder configuration (null = every site) and recomputes the charges for them:
        /// the atoms of the other groups take no part in the bonds of SQE / PEOE, so a configuration gets the same
        /// charges as the corresponding ordered structure.
        /// </summary>
        private static void SetDisorderConfiguration(Molecule molecule, DisorderConfiguration? cf, DisorderModel.Model dis, bool doDis)
        {
            if (!doDis) return;
            if (ReferenceEquals(DisorderModel.Active, cf)) return;
            DisorderModel.SetActive(cf, dis.AssembliesMerged);
            molecule.RecalculateCharges();
            molecule.CalculateAndAssignHydrophobicity();
        }

        private static void SetConfig(ArticleRun run, DisorderConfiguration? cf)
        {
            run.Config = cf?.Index ?? 0;
            run.ConfigLabel = cf?.Label ?? "";
            run.Weight = cf?.Weight ?? 1;
        }

        private static DisorderConfigResult ToConfigResult(ArticleRun r)
        {
            var c = new DisorderConfigResult
            {
                Index = r.Config, Label = r.ConfigLabel, Weight = r.Weight, V = r.V, S = r.S, VAll = r.VAll,
                NVoid = r.NVoid, NVoidAll = r.NVoidAll, Descriptors = r.Descriptors
            };
            for (int k = 0; k < 3; k++) c.DLim[k] = r.DLim[k];   // exact periodic limiting diameter (ChannelPercolation)
            return c;
        }

        private static DisorderCombined CombineDisorder(List<ArticleRun> runs, Molecule m, ArticleModel model, float h, bool sweep, bool mapOk)
        {
            var sel = runs.Where(r => r.Model == model && Math.Abs(r.H - h) < 1e-4 && r.IsSweep == sweep).ToList();
            var configs = sel.Where(r => r.Config > 0).Select(ToConfigResult).ToList();
            var all = sel.FirstOrDefault(r => r.Config == 0);
            double va = double.NaN, ve = double.NaN;
            if (!sweep && mapOk && CellParameters.IsInitialized)
                (va, ve) = DisorderAnalysis.MapVolumes(CellParameters.GetVoxelVolume());
            var c = DisorderAnalysis.Combine(m.Name, ModelName(model) + (sweep ? " (scale sweep)" : ""), h, configs,
                                             all == null ? null : ToConfigResult(all), va, ve);
            if (!sweep && !mapOk) c.Notes.Add("void-probability map not available (grid of a configuration missing or of a different size)");
            return c;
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
                if (r.SpherePacking != null && r.SpherePacking.Count > 0)
                    run.DMax = r.SpherePacking.Values.Max(p => (double)p.EffectiveDiameter);
                if (sweep) run.Descriptors = r.Descriptors;
                else
                {
                    // exact periodic percolation of the void at f = 1.00 (last detection of this run)
                    var pc = ChannelPercolation.Analyze(detector.GetPeriodicSdf());
                    if (pc.Valid)
                        for (int k = 0; k < 3; k++) run.DLim[k] = pc.LimitingDiameter[k];
                }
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
        public static string BuildArticleTablesText(List<ArticleRun> runs, Molecule m, ArticleTablesOptions opt, float probeRadius,
                                                    DisorderModel.Model? dis = null, List<DisorderCombined>? disorder = null)
        {
            runs = runs.Where(r => r.Config == 0).ToList();   // Tables A to C: every site occupied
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
                sb.AppendLine("Model                V (Å³)   ΔV (%)   S (Å²)   ΔS (%)   V/S (Å)  N_void  N_all  D_max (Å)  d_lim a / b / c (Å)");
                foreach (var r in main)
                {
                    sb.AppendLine(F("{0,-19} {1,8} {2,8} {3,8} {4,8} {5,8} {6,7} {7,6} {8,10}  {9} / {10} / {11}{12}",
                        ModelName(r.Model), N(r.V, "F2"), Pct(r.V, st?.V ?? double.NaN), N(r.S, "F2"), Pct(r.S, st?.S ?? double.NaN),
                        N(r.S > 0 ? r.V / r.S : double.NaN, "F3"), r.NVoid, r.NVoidAll, N(r.DMax, "F2"),
                        N(r.DLim[0], "F3"), N(r.DLim[1], "F3"), N(r.DLim[2], "F3"), r.Error.Length > 0 ? "  ERROR " + r.Error : ""));
                }
                sb.AppendLine("ΔV, ΔS relative to the static model. N_all: all components (also below the volume limit).");
                sb.AppendLine("d_lim: limiting diameter of the periodic void along a / b / c, i.e. the largest sphere (probe radius included in the SDF)");
                sb.AppendLine("that travels through the crystal along the axis (max-min path over all periodic paths, ChannelPercolation); 0 = no percolation.");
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

            if (dis != null && dis.HasDisorder)
            {
                sb.AppendLine();
                sb.AppendLine("Table D. Disorder: ordered configurations combined by occupancy");
                foreach (var line in DisorderModel.Describe(dis)) sb.AppendLine("  " + line);
                if (disorder == null || disorder.Count == 0)
                    sb.AppendLine("  Tables A to C treat every site as occupied (lower bound of the void); configurations not computed.");
                else
                {
                    sb.AppendLine("  Tables A to C treat every site as occupied: the void common to all configurations (lower bound).");
                    foreach (var c in disorder) { sb.AppendLine(); DisorderAnalysis.AppendTxt(sb, c); }
                    sb.AppendLine();
                    sb.AppendLine("  <X> = Σ w_k X_k over the configurations; V_always / V_ever: grid nodes void in every / in at least one configuration.");
                    sb.AppendLine("  Charges and hydrophobicity are recomputed for every configuration (atoms of the other groups are not bonded neighbours).");
                }
            }
            return sb.ToString();
        }

        public static string BuildArticleTablesCsv(List<ArticleRun> runs, Molecule m)
        {
            var sb = new StringBuilder();
            sb.AppendLine("structure,ccdc,model,h,sweep,Na,Nb,Nc,V,S,V_all,N_void,N_all,D_max,d_lim_a,d_lim_b,d_lim_c,f_collapse,I_frag,Omega_Q,Psi_H,alpha_polar,Zeff,t_s,error,configuration,weight");
            foreach (var r in runs)
            {
                var d = r.Descriptors;
                string D(double v) => d == null || double.IsNaN(v) ? "" : v.ToString("G6", Inv);
                string V(double v) => double.IsNaN(v) ? "" : v.ToString("G8", Inv);
                string Nv(double v) => double.IsNaN(v) ? "" : v.ToString("F3", Inv);
                sb.AppendLine(string.Join(",", new[]
                {
                    Q(r.Config == 0 ? m.Name : m.Name + "_conf" + r.Config.ToString(Inv)), Q(m.CcdcCode), Q(ModelName(r.Model)), r.H.ToString("F3", Inv), r.IsSweep ? "1" : "0",
                    r.NA.ToString(Inv), r.NB.ToString(Inv), r.NC.ToString(Inv), V(r.V), V(r.S), V(r.VAll),
                    r.NVoid.ToString(Inv), r.NVoidAll.ToString(Inv), V(r.DMax),
                    Nv(r.DLim[0]), Nv(r.DLim[1]), Nv(r.DLim[2]),
                    d == null ? "" : D(d.FCollapse), d == null ? "" : D(d.IFrag), d == null ? "" : D(d.OmegaQ),
                    d == null ? "" : D(d.PsiH), d == null ? "" : D(d.AlphaPolar), d == null ? "" : D(d.ZEffMean),
                    r.Seconds.ToString("F1", Inv), Q(r.Error),
                    r.Config == 0 ? "all" : Q(r.ConfigLabel), r.Weight.ToString("F4", Inv)
                }));
            }
            return sb.ToString();

            static string Q(string s) => "\"" + (s ?? "").Replace("\"", "\"\"") + "\"";
        }
    }
}
