// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity module: report header shared by the multi-scale (VdW scan) report and the
// single-run report — program version, structure identifier, space group, parameters
// of the parameters of the article, grid and surface information. Every number is written with
// CultureInfo.InvariantCulture so the report is identical on any Windows locale.

using System.Globalization;
using System.Reflection;
using System.Text;

namespace Tal.Cavity
{
    public sealed class CavityReportContext
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public string TalVersion = "";
        public DateTime Generated = DateTime.Now;

        public string StructureName = "";
        public string CcdcCode = "";
        public string SpaceGroupHM = "";
        public string SpaceGroupHall = "";
        public int SpaceGroupNumber;
        public int SymmetryOperations;

        // Table 1 parameters
        public float FVdw = 1.0f;
        public float HTarget;
        public float ProbeRadius;
        public float DMax;
        public float EpsWall;
        public double TauV = MultiScaleDescriptors.DefaultTauV;
        public double VRef = MultiScaleDescriptors.DefaultVRef;
        public double MinVoidVolume = MultiScaleDescriptors.DefaultMinVoidVolume;
        public float DetectorMinComponentVolume;
        public bool UseAdp;
        public bool UseIsotropicAdp;
        public string DefaultAdpNote = "";

        // grid
        public int NA, NB, NC;
        public float StepA, StepB, StepC;
        public float VoxelVolume;

        // property mapping
        public string WeightDescription = "";
        public float SearchRadius = 3.0f;
        public string ChargeModel = "";

        // surface
        public string SmoothingDescription = "";
        public bool HasSmoothing;

        // disorder (DisorderModel / DisorderAnalysis)
        public bool HasDisorder;
        public List<string> DisorderLines = new List<string>();
        public string DisorderTreatment = "";
        public List<DisorderCombined> DisorderResults = new List<DisorderCombined>();

        /// <summary>Thermally expanded van der Waals model: static, isotropic (U_eq) or anisotropic (U_ij).</summary>
        public string ModelText()
        {
            if (!UseAdp) return "static: R = f_vdw·r_vdw + r_probe";
            if (UseIsotropicAdp) return "thermally expanded, isotropic: R = f_vdw·r_vdw + √U_eq + r_probe, U_eq = tr(U_cart)/3";
            return "thermally expanded, anisotropic: R_k = f_vdw·r_vdw + σ_k + r_probe, σ_k = 1σ r.m.s. displacement along k (U_iso for isotropic atoms)";
        }

        /// <summary>Reads everything from the molecule, the detector and the global settings.</summary>
        public static CavityReportContext Capture(Molecule molecule, CavityDetector detector, float fVdw)
        {
            var flags = Flags.Instance;
            var ctx = new CavityReportContext
            {
                TalVersion = VersionString(),
                Generated = DateTime.Now,
                StructureName = molecule?.Name ?? "",
                CcdcCode = molecule?.CcdcCode ?? "",
                SpaceGroupHM = molecule?.SpaceGroupName ?? "",
                SpaceGroupHall = molecule?.SpaceGroupHall ?? "",
                SpaceGroupNumber = molecule?.SpaceGroupNumber ?? 0,
                SymmetryOperations = molecule?.SymmetryOperations?.Count ?? 0,
                FVdw = fVdw,
                HTarget = flags.Resolution,
                ProbeRadius = detector?.ProbeRadius ?? 0f,
                DMax = detector?.Scanner != null && detector.Scanner.MaxDistFine > 0 ? detector.Scanner.MaxDistFine : 5.0f,
                DetectorMinComponentVolume = CavityDetector.MinCavityVolume,
                UseAdp = flags.UseThermalMotion,
                UseIsotropicAdp = flags.UseThermalMotion && flags.UseIsotropicAdp,
                DefaultAdpNote = molecule?.DefaultAdpSummary ?? "",
                WeightDescription = PropertyWeighting.Describe(PropertyWeighting.CurrentMode),
                ChargeModel = flags.ChargeModel == 1 ? "Gasteiger (PEOE)" : "SQE"
            };

            if (CellParameters.IsInitialized)
            {
                ctx.NA = CellParameters.GetCountA();
                ctx.NB = CellParameters.GetCountB();
                ctx.NC = CellParameters.GetCountC();
                ctx.StepA = CellParameters.GetStepX_Angstroms();
                ctx.StepB = CellParameters.GetStepY_Angstroms();
                ctx.StepC = CellParameters.GetStepZ_Angstroms();
                ctx.VoxelVolume = CellParameters.GetVoxelVolume();
            }

            // wall threshold of the flood fill (CavityDetector): ε_wall = min(0.02, 0.5/N_a, 0.5/N_b, 0.5/N_c)
            float eps = 0.02f;
            if (ctx.NA > 0) eps = Math.Min(eps, 0.5f / ctx.NA);
            if (ctx.NB > 0) eps = Math.Min(eps, 0.5f / ctx.NB);
            if (ctx.NC > 0) eps = Math.Min(eps, 0.5f / ctx.NC);
            ctx.EpsWall = eps;

            if (molecule != null)
            {
                var dm = DisorderModel.Build(molecule);
                ctx.HasDisorder = dm.HasDisorder;
                ctx.DisorderLines = DisorderModel.Describe(dm);
                var act = DisorderModel.Active;
                ctx.DisorderTreatment = act == null
                    ? "every site occupied: the void common to all configurations (lower bound)"
                    : string.Format(Inv, "configuration {0} only (groups {1}, weight {2:F4})", act.Index, act.Label, act.Weight);
                ctx.DisorderResults = DisorderAnalysis.Last.Where(c => c.StructureName == molecule.Name).ToList();
            }
            return ctx;
        }

        /// <summary>Describes the mesh smoothing of the given parameters ("none" for level 0).</summary>
        public void SetSmoothing(MeshParameters p, int level)
        {
            if (p == null || (p.SmoothingIterations <= 0 && p.GaussianBlurIterations <= 0) || (!p.SmoothDensity && p.GaussianBlurIterations <= 0))
            {
                HasSmoothing = false;
                SmoothingDescription = "none";
                return;
            }
            HasSmoothing = true;
            var parts = new List<string>();
            if (p.GaussianBlurIterations > 0)
                parts.Add(string.Format(Inv, "Gaussian blur of the SDF ({0} iteration(s), σ = {1:F2} voxel)", p.GaussianBlurIterations, p.GaussianSigma));
            if (p.SmoothDensity && p.SmoothingIterations > 0)
                parts.Add(string.Format(Inv, "Laplacian smoothing of the SDF ({0} iteration(s), factor {1:F2})", p.SmoothingIterations, p.SmoothingFactor));
            SmoothingDescription = string.Format(Inv, "level {0}: ", level) + string.Join(" + ", parts) + ", before Marching Cubes";
        }

        public static string VersionString()
        {
            var v = typeof(CavityReportContext).Assembly.GetName().Version;
            if (v == null) return "?";
            return v.Build >= 0 ? $"{v.Major}.{v.Minor}.{v.Build}" : $"{v.Major}.{v.Minor}";
        }

        /// <summary>Header lines (TXT). <paramref name="scanRange"/> is null for a single run.</summary>
        public void AppendTxt(StringBuilder sb, string title, string scanRange)
        {
            sb.AppendLine(new string('=', 80));
            sb.AppendLine(title);
            sb.AppendLine(new string('=', 80));
            sb.AppendLine(F("Program:                   TAL {0}", TalVersion));
            sb.AppendLine(F("Generated:                 {0}", Generated.ToString("yyyy-MM-dd HH:mm:ss", Inv)));
            sb.AppendLine(F("Structure:                 {0}", string.IsNullOrEmpty(StructureName) ? "(unnamed)" : StructureName));
            sb.AppendLine(F("CCDC deposition number:    {0}", string.IsNullOrEmpty(CcdcCode) ? "not given in the CIF" : CcdcCode));
            string hall = string.IsNullOrEmpty(SpaceGroupHall) ? "" : F(", Hall '{0}'", SpaceGroupHall);
            sb.AppendLine(F("Space group (setting):     {0} (No. {1}{2}), {3} symmetry operations",
                string.IsNullOrEmpty(SpaceGroupHM) ? "?" : SpaceGroupHM, SpaceGroupNumber, hall, SymmetryOperations));
            sb.AppendLine();

            sb.AppendLine("PARAMETERS (symbols as in the article):");
            sb.AppendLine(F("  f_vdw                    {0:F2}", FVdw));
            if (scanRange != null)
                sb.AppendLine(F("  Scale scan f             {0}", scanRange));
            sb.AppendLine(F("  h_target                 {0:F3} Å", HTarget));
            sb.AppendLine(F("  r_probe                  {0:F3} Å", ProbeRadius));
            sb.AppendLine(F("  d_max                    {0:F2} Å", DMax));
            sb.AppendLine(F("  ε_wall                   {0:F4}", EpsWall));
            sb.AppendLine(F("  τ_V                      {0:F2}", TauV));
            sb.AppendLine(F("  V_ref                    {0:F0} Å³", VRef));
            sb.AppendLine(F("  MinVoidVolume            {0:F2} Å³ (components below it are listed only as 'all components')", MinVoidVolume));
            sb.AppendLine(F("  Detector minimum         {0:F2} Å³ (smallest component kept by the flood fill)", DetectorMinComponentVolume));
            sb.AppendLine(F("  Exclusion model          {0}", ModelText()));
            if (UseAdp && DefaultAdpNote.Length > 0)
                sb.AppendLine(F("  Atoms without U          {0}", DefaultAdpNote));
            sb.AppendLine(F("  Property weights         {0}, neighbours within {1:F1} Å", WeightDescription, SearchRadius));
            sb.AppendLine(F("  Charge model             {0}", ChargeModel));
            sb.AppendLine();

            if (HasDisorder)
            {
                sb.AppendLine("DISORDER:");
                foreach (var l in DisorderLines) sb.AppendLine("  " + l);
                sb.AppendLine("  Treatment in this report: " + DisorderTreatment);
                if (DisorderResults.Count > 0)
                {
                    sb.AppendLine("  Occupancy-weighted results (last Article Tables run with the Disorder option):");
                    foreach (var c in DisorderResults) DisorderAnalysis.AppendTxt(sb, c, "    ");
                }
                else
                    sb.AppendLine("  Occupancy-weighted results: Window → Tests → Article tables, option Disorder.");
                sb.AppendLine();
            }

            sb.AppendLine("GRID:");
            if (NA > 0)
            {
                sb.AppendLine(F("  N_a × N_b × N_c          {0} × {1} × {2}", NA, NB, NC));
                sb.AppendLine(F("  h_a, h_b, h_c            {0:F4}, {1:F4}, {2:F4} Å", StepA, StepB, StepC));
                sb.AppendLine(F("  V_voxel                  {0:F6} Å³", VoxelVolume));
            }
            else
            {
                sb.AppendLine("  (grid not initialised)");
            }
            sb.AppendLine();

            sb.AppendLine("SURFACE:");
            sb.AppendLine("  S_raw                    Marching Cubes on the unsmoothed SDF");
            sb.AppendLine(F("  S_smoothed               {0}", HasSmoothing ? SmoothingDescription : "not computed (no smoothing)"));
            sb.AppendLine("  Note: S depends on the orientation of the grid relative to the void; V does not.");
            sb.AppendLine();
        }

        public void AppendHtml(StringBuilder sb, string scanRange)
        {
            string E(string s) => System.Net.WebUtility.HtmlEncode(s ?? "");
            sb.AppendLine("<h2>Header</h2><table>");
            void Row(string k, string v) => sb.AppendLine($"<tr><td>{E(k)}</td><td>{E(v)}</td></tr>");
            Row("Program", "TAL " + TalVersion);
            Row("Generated", Generated.ToString("yyyy-MM-dd HH:mm:ss", Inv));
            Row("Structure", string.IsNullOrEmpty(StructureName) ? "(unnamed)" : StructureName);
            Row("CCDC deposition number", string.IsNullOrEmpty(CcdcCode) ? "not given in the CIF" : CcdcCode);
            Row("Space group (setting)", F("{0} (No. {1}){2}, {3} symmetry operations",
                string.IsNullOrEmpty(SpaceGroupHM) ? "?" : SpaceGroupHM, SpaceGroupNumber,
                string.IsNullOrEmpty(SpaceGroupHall) ? "" : F(", Hall '{0}'", SpaceGroupHall), SymmetryOperations));
            Row("f_vdw", F("{0:F2}", FVdw));
            if (scanRange != null) Row("Scale scan f", scanRange);
            Row("h_target", F("{0:F3} Å", HTarget));
            Row("r_probe", F("{0:F3} Å", ProbeRadius));
            Row("d_max", F("{0:F2} Å", DMax));
            Row("ε_wall", F("{0:F4}", EpsWall));
            Row("τ_V", F("{0:F2}", TauV));
            Row("V_ref", F("{0:F0} Å³", VRef));
            Row("MinVoidVolume", F("{0:F2} Å³", MinVoidVolume));
            Row("Exclusion model", ModelText());
            if (UseAdp && DefaultAdpNote.Length > 0)
                Row("Atoms without U", DefaultAdpNote);
            Row("Property weights", F("{0}, neighbours within {1:F1} Å", WeightDescription, SearchRadius));
            Row("Charge model", ChargeModel);
            if (HasDisorder)
            {
                Row("Disorder", string.Join(" ", DisorderLines));
                Row("Disorder treatment", DisorderTreatment);
            }
            if (NA > 0)
            {
                Row("Grid N_a × N_b × N_c", F("{0} × {1} × {2}", NA, NB, NC));
                Row("Grid step h_a, h_b, h_c", F("{0:F4}, {1:F4}, {2:F4} Å", StepA, StepB, StepC));
                Row("V_voxel", F("{0:F6} Å³", VoxelVolume));
            }
            Row("S_raw", "Marching Cubes on the unsmoothed SDF");
            Row("S_smoothed", HasSmoothing ? SmoothingDescription : "not computed (no smoothing)");
            sb.AppendLine("</table>");
            sb.AppendLine("<p>S depends on the orientation of the grid relative to the void; V does not.</p>");
            if (HasDisorder && DisorderResults.Count > 0)
            {
                sb.AppendLine("<h2>Disorder: configurations combined by occupancy</h2>");
                foreach (var c in DisorderResults) DisorderAnalysis.AppendHtml(sb, c);
            }
        }

        private static string F(string format, params object[] args) => string.Format(Inv, format, args);

        /// <summary>Area of a triangle mesh (Å²).</summary>
        public static double MeshArea(IReadOnlyList<System.Numerics.Vector3> v, IReadOnlyList<int> idx)
        {
            if (v == null || idx == null) return 0;
            double area = 0;
            for (int i = 0; i + 2 < idx.Count; i += 3)
            {
                int a = idx[i], b = idx[i + 1], c = idx[i + 2];
                if (a < 0 || b < 0 || c < 0 || a >= v.Count || b >= v.Count || c >= v.Count) continue;
                var ab = v[b] - v[a];
                var ac = v[c] - v[a];
                area += 0.5 * System.Numerics.Vector3.Cross(ab, ac).Length();
            }
            return area;
        }

        /// <summary>Runs <paramref name="build"/> with the invariant culture on the current thread.</summary>
        public static string Invariant(Func<string> build)
        {
            var old = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
                return build();
            }
            finally
            {
                CultureInfo.CurrentCulture = old;
            }
        }
    }
}
