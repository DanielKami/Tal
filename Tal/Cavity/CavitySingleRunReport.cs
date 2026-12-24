// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: CavitySingleRunReport.

using System.Globalization;
using System.Text;

namespace Tal.Cavity
{
    /// <summary>
    /// Generates a complete single-run cavity detection report.
    /// Includes crystal data, grid info, per-cavity table, channels,
    /// sphere fits, gas/solvent compatibility, single-run QSPR, and refinement metadata.
    /// </summary>
    public static class CavitySingleRunReport
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static string Generate(
            Molecule molecule,
            CavityDetector detector,
            List<Cavity> cavities,
            CavityHelpers helpers)
        {
            if (detector == null) return "No detector available.";

            return CavityReportContext.Invariant(() => GenerateCore(molecule, detector, cavities, helpers));
        }

        private static string GenerateCore(
            Molecule molecule,
            CavityDetector detector,
            List<Cavity> cavities,
            CavityHelpers helpers)
        {
            var sb = new StringBuilder(64 * 1024);

            AppendHeader(sb, molecule, detector, cavities);
            AppendCrystalData(sb, molecule);
            AppendGridData(sb, detector, molecule);
            AppendCavitySummary(sb, cavities, molecule, helpers);
            AppendPerCavityTable(sb, cavities);
            AppendChannelSection(sb, cavities);
            AppendSphereFitSection(sb, cavities);
            AppendSingleRunQSPR(sb, cavities, molecule, detector);
            AppendRefinementMetadata(sb, molecule);
            AppendFooter(sb);

            return sb.ToString();
        }

        // ═══════════════════════════════════════════════════════════════
        // 1. HEADER
        // ═══════════════════════════════════════════════════════════════

        private static void AppendHeader(StringBuilder sb, Molecule molecule, CavityDetector detector, List<Cavity> cavities)
        {
            var flags = Flags.Instance;
            var ctx = CavityReportContext.Capture(molecule, detector, flags.VdWValue);
            int level = flags.smuth;
            ctx.SetSmoothing(CavityDetectorBase.GetMeshParametersForSmoothingLevel(level), level);
            ctx.AppendTxt(sb, "TAL — CAVITY DETECTION REPORT (single run)", null);

            sb.AppendLine("OTHER DETECTION SETTINGS:");
            sb.AppendLine(string.Format(Inv, "  Scan margin              {0:F2} Å", CavityDetector.ScanMargin));
            sb.AppendLine(string.Format(Inv, "  SDF base radius          {0:F2}", CavityDetector.BASE_SDF_RADIUS));
            sb.AppendLine();
        }

        // ═══════════════════════════════════════════════════════════════
        // 2. CRYSTAL DATA
        // ═══════════════════════════════════════════════════════════════

        private static void AppendCrystalData(StringBuilder sb, Molecule molecule)
        {
            if (molecule == null) return;

            sb.AppendLine(new string('-', 80));
            sb.AppendLine("CRYSTAL DATA");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            sb.AppendLine("Unit cell:");
            sb.AppendLine($"  a = {molecule.a,12:F4} Å      α = {RadToDeg(molecule.alpha),10:F4}°");
            sb.AppendLine($"  b = {molecule.b,12:F4} Å      β = {RadToDeg(molecule.beta),10:F4}°");
            sb.AppendLine($"  c = {molecule.c,12:F4} Å      γ = {RadToDeg(molecule.gamma),10:F4}°");
            sb.AppendLine($"  Volume = {molecule.Volume:F4} Å³");
            sb.AppendLine($"  System = {DetermineSystem(molecule)}");
            sb.AppendLine();

            sb.AppendLine("Symmetry and content:");
            sb.AppendLine($"  Space group:             {molecule.SpaceGroupName} (#{molecule.SpaceGroupNumber})");
            sb.AppendLine($"  Symmetry operations:     {molecule.SymmetryOperations?.Count ?? 1}");
            sb.AppendLine($"  Atoms in asymmetric:     {molecule.NumberOfAtoms}");
            sb.AppendLine($"  Atoms in cell:           {molecule.SymetryEquivalents?.Count ?? 0}");
            sb.AppendLine($"  Molecule count in cell:  {CountMolecules(molecule)}");
            sb.AppendLine();

            if (molecule.DensityDiffrn > 0)
            {
                sb.AppendLine("Physical properties:");
                sb.AppendLine($"  Density (calculated):    {molecule.DensityDiffrn:F4} g/cm³");
                sb.AppendLine($"  Formula:                 {molecule.Formula}");
                if (molecule.FormulaWeight > 0)
                    sb.AppendLine($"  Formula weight:          {molecule.FormulaWeight:F3} u");
                if (molecule.F000 > 0)
                    sb.AppendLine($"  F(000):                  {molecule.F000:F1}");
                sb.AppendLine();
            }

            sb.AppendLine("Chemical property ranges (used for property mapping):");
            sb.AppendLine($"  Charge:                  [{molecule.ChargeMin:F4}, {molecule.ChargeMax:F4}]");
            sb.AppendLine($"  Hydrophobicity:          [{molecule.HydrophobicityMin:F4}, {molecule.HydrophobicityMax:F4}]");
            sb.AppendLine();
        }

        private static string RadToDeg(float rad) => (rad * 180f / MathF.PI).ToString("F4", Inv);

        private static string DetermineSystem(Molecule m)
        {
            float a = m.a, b = m.b, c = m.c;
            float alpha = m.alpha, beta = m.beta, gamma = m.gamma;

            bool aEqB = Math.Abs(a - b) < 0.01f;
            bool bEqC = Math.Abs(b - c) < 0.01f;
            bool aEqC = Math.Abs(a - c) < 0.01f;
            bool all90 = Math.Abs(alpha - MathF.PI / 2) < 0.01f
                      && Math.Abs(beta - MathF.PI / 2) < 0.01f
                      && Math.Abs(gamma - MathF.PI / 2) < 0.01f;

            if (aEqB && bEqC && all90) return "cubic";
            if (aEqB && all90 && !bEqC) return "tetragonal";
            if (all90 && !aEqB && !bEqC && !aEqC) return "orthorhombic";
            if (aEqB && Math.Abs(gamma - 2 * MathF.PI / 3) < 0.01f) return "hexagonal";
            if (all90) return "orthorhombic";
            return "triclinic / monoclinic";
        }

        private static int CountMolecules(Molecule m)
        {
            if (m?.SymetryEquivalents == null) return 0;
            var seen = new HashSet<int>();
            foreach (var a in m.SymetryEquivalents)
                if (a.IndividualMoleculeInCell >= 0) seen.Add(a.IndividualMoleculeInCell);
            return seen.Count;
        }

        // ═══════════════════════════════════════════════════════════════
        // 3. GRID / SDF DATA
        // ═══════════════════════════════════════════════════════════════

        private static void AppendGridData(StringBuilder sb, CavityDetector detector, Molecule molecule)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("GRID / SDF DATA");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            // Mesh size
            int resX = detector.GridResX;
            int resY = detector.GridResY;
            int resZ = detector.GridResZ;
            long totalVoxels = detector.GridTotalVoxels;
            int margX = detector.MarginX;
            int margY = detector.MarginY;
            int margZ = detector.MarginZ;

            if (resX > 0 && resY > 0 && resZ > 0)
            {
                sb.AppendLine("Periodic cell grid (used for detection):");
                sb.AppendLine($"  ResX × ResY × ResZ:      {resX} × {resY} × {resZ}");
                sb.AppendLine($"  Total voxels:            {totalVoxels:N0}");
                sb.AppendLine($"  Margins (voxels):        {margX} / {margY} / {margZ}");
                sb.AppendLine();

                int superX = resX + 2 * margX;
                int superY = resY + 2 * margY;
                int superZ = resZ + 2 * margZ;
                long superTotal = (long)superX * superY * superZ;

                sb.AppendLine("Supercell grid (with margin, used for SDF):");
                sb.AppendLine($"  ResX × ResY × ResZ:      {superX} × {superY} × {superZ}");
                sb.AppendLine($"  Total voxels:            {superTotal:N0}");
                sb.AppendLine();

                double memMB = superTotal * 4.0 / (1024 * 1024);
                sb.AppendLine("Estimated memory (density only):");
                sb.AppendLine($"  {memMB:F2} MB  ({superTotal * 4:N0} bytes)");
                sb.AppendLine();
            }
            else
            {
                sb.AppendLine("  Grid not prepared — run detection first.");
                sb.AppendLine();
            }

            float voxelVolume = CellParameters.IsInitialized ? CellParameters.GetVoxelVolume() : 0f;
            float voxelSize = detector.Scanner?.VoxelSize ?? 0f;

            sb.AppendLine("Voxel geometry:");
            sb.AppendLine($"  Voxel size (nominal):    {voxelSize:F4} Å");
            if (CellParameters.IsInitialized)
            {
                sb.AppendLine($"  Voxel edge a:            {CellParameters.GetStepX_Angstroms():F4} Å  (N = {CellParameters.GetCountA()})");
                sb.AppendLine($"  Voxel edge b:            {CellParameters.GetStepY_Angstroms():F4} Å  (N = {CellParameters.GetCountB()})");
                sb.AppendLine($"  Voxel edge c:            {CellParameters.GetStepZ_Angstroms():F4} Å  (N = {CellParameters.GetCountC()})");
            }
            sb.AppendLine($"  Micro-tuning:            {(Flags.Instance.MicroTuneVoxelSize ? $"ON (range ±{Flags.Instance.MicroTuneRangePercent:F1}%)" : "OFF (floor)")}");
            sb.AppendLine($"  Voxel volume:            {voxelVolume:F6} Å³");
            sb.AppendLine($"  Property weighting:      {PropertyWeighting.Describe(PropertyWeighting.CurrentMode)}");
            sb.AppendLine($"  Charge model:            {(Flags.Instance.ChargeModel == 1 ? "Gasteiger (PEOE)" : "SQE (split-charge equilibration)")}");
            sb.AppendLine($"  Max SDF distance:        {detector.Scanner?.MaxDistFine ?? 0:F3} Å");
            sb.AppendLine($"  Non-orthogonal cell:     {(CellParameters.IsNonOrthogonal() ? "YES" : "NO")}");
            sb.AppendLine();
        }

        // ═══════════════════════════════════════════════════════════════
        // 4. CAVITY SUMMARY
        // ═══════════════════════════════════════════════════════════════

        private static void AppendCavitySummary(
            StringBuilder sb, List<Cavity> cavities, Molecule molecule, CavityHelpers helpers)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("CAVITY SUMMARY");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            if (cavities == null || cavities.Count == 0)
            {
                sb.AppendLine("  No cavities detected.");
                sb.AppendLine();
                return;
            }

            int primary = cavities.Count(c => !c.IsPeriodicDuplicate);
            int duplicate = cavities.Count(c => c.IsPeriodicDuplicate);
            int periodic = cavities.Count(c => c.WallConnections > 0);
            int closed = cavities.Count(c => c.WallConnections == 0);
            int withChannels = cavities.Count(c => c.HasCrystalChannels);
            int withMesh = cavities.Count(c => c.TrianglesGenerated);
            int withSpheres = cavities.Count(c => c.SphereFitCalculated
                                                && c.SphereFits != null
                                                && c.SphereFits.Count > 0);

            float totalVol = helpers?.GetTotalVoidsVolumeFromCavities(cavities)
                             ?? cavities.Where(c => !c.IsPeriodicDuplicate).Sum(c => c.Volume);
            float totalVolErr = helpers?.GetTotalVoidsVolumeErrorFromCavities(cavities) ?? 0f;
            float totalSurf = helpers?.GetTotalSurfaceAreaFromCavities(cavities)
                              ?? cavities.Where(c => !c.IsPeriodicDuplicate).Sum(c => c.SurfaceArea);
            float totalSurfErr = helpers?.GetTotalSurfaceAreaErrorFromCavities(cavities) ?? 0f;
            float cellVol = molecule?.Volume ?? 0f;
            float vsRatio = totalSurf > 0 ? totalVol / totalSurf : 0f;
            float fillPercent = cellVol > 0 ? 100f * totalVol / cellVol : 0f;

            sb.AppendLine($"  Total cavities:          {cavities.Count}");
            sb.AppendLine($"    primary:               {primary}");
            sb.AppendLine($"    periodic duplicates:   {duplicate}");
            sb.AppendLine($"    touching walls:        {periodic}");
            sb.AppendLine($"    closed (0 walls):      {closed}");
            sb.AppendLine($"    with channels:         {withChannels}");
            sb.AppendLine($"    with mesh:             {withMesh}");
            sb.AppendLine($"    with sphere fits:      {withSpheres}");
            sb.AppendLine();

            sb.AppendLine($"  Total void volume:       {totalVol:F4} Å³  (±{totalVolErr:F4})");
            sb.AppendLine($"  Total void surface:      {totalSurf:F4} Å²  (±{totalSurfErr:F4})");
            sb.AppendLine($"  Volume / surface:        {vsRatio:F4} Å");
            sb.AppendLine($"  Cell volume:             {cellVol:F4} Å³");
            sb.AppendLine($"  Void fill fraction:      {fillPercent:F4} %");
            sb.AppendLine();

            if (primary > 0)
            {
                var prim = cavities.Where(c => !c.IsPeriodicDuplicate).ToList();
                float minVol = prim.Min(c => c.Volume);
                float maxVol = prim.Max(c => c.Volume);
                float avgVol = prim.Average(c => c.Volume);
                float avgSph = prim.Average(c => c.Sphericity);
                float maxSphR = prim.Where(c => c.SphereFitCalculated)
                                    .Select(c => c.MaxSphereRadius)
                                    .DefaultIfEmpty(0f).Max();

                sb.AppendLine("  Statistics (primary cavities only):");
                sb.AppendLine($"    Volume:                min={minVol:F4}  avg={avgVol:F4}  max={maxVol:F4}  Å³");
                sb.AppendLine($"    Avg sphericity:        {avgSph:F4}");
                sb.AppendLine($"    Largest inscribed sphere: radius R_max = {maxSphR:F4} Å, diameter D_max = {2 * maxSphR:F4} Å");
                sb.AppendLine();
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // 5. PER-CAVITY TABLE
        // ═══════════════════════════════════════════════════════════════

        private static void AppendPerCavityTable(StringBuilder sb, List<Cavity> cavities)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("PER-CAVITY DETAILS");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            if (cavities == null || cavities.Count == 0)
            {
                sb.AppendLine("  No cavities.");
                sb.AppendLine();
                return;
            }

            sb.AppendLine("  " +
                $"{"ID",4} {"Vol(Å³)",10} {"Surf(Å²)",10} {"Sph",6} {"V/S",7} " +
                $"{"Walls",5} {"Vox",8} {"MaxR(Å)",8} {"EffD(Å)",8} {"Channels",12}");
            sb.AppendLine("  " + new string('-', 92));

            foreach (var c in cavities.OrderBy(c => c.Id))
            {
                string chan = c.HasCrystalChannels
                    ? string.Join("/", c.CrystalChannelResults.Keys)
                    : "-";
                float vs = c.SurfaceArea > 0 ? c.Volume / c.SurfaceArea : 0f;
                float effD = c.SphereFitCalculated ? 2 * c.MaxSphereRadius : 0f;

                sb.AppendLine("  " +
                    $"{c.Id,4} " +
                    $"{c.Volume,10:F4} " +
                    $"{c.SurfaceArea,10:F4} " +
                    $"{c.Sphericity,6:F3} " +
                    $"{vs,7:F3} " +
                    $"{c.WallConnections,5} " +
                    $"{c.Voxels?.Count ?? 0,8} " +
                    $"{c.MaxSphereRadius,8:F3} " +
                    $"{effD,8:F3} " +
                    $"{chan,12}");
            }
            sb.AppendLine();
        }

        // ═══════════════════════════════════════════════════════════════
        // 6. CHANNELS
        // ═══════════════════════════════════════════════════════════════

        private static void AppendChannelSection(StringBuilder sb, List<Cavity> cavities)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("CRYSTAL CHANNELS (semi-periodic)");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            var withCh = cavities?.Where(c => c.HasCrystalChannels).ToList();
            if (withCh == null || withCh.Count == 0)
            {
                sb.AppendLine("  No channels detected.");
                sb.AppendLine();
                return;
            }

            sb.AppendLine("  Diameters = 2 × SDF along the path (same SDF as R_max, so D ≤ D_max).");
            sb.AppendLine($"  EffD = {CavityPathFinder.EFFECTIVE_DIAMETER_FACTOR:F1} × mean diameter. Bend = unsigned angle between the entry chord");
            sb.AppendLine("  (start → middle point) and the exit chord (middle point → end). Cross = |n_a| + |n_b| + |n_c|");
            sb.AppendLine("  of the lattice translation of one channel period.");
            sb.AppendLine("  " +
                $"{"Cav",4} {"Dir",4} {"Len(Å)",9} {"MeanD(Å)",9} {"MinD(Å)",9} " +
                $"{"MaxD(Å)",9} {"EffD(Å)",9} {"Bend(°)",8} {"Cross",6}");
            sb.AppendLine("  " + new string('-', 80));

            var dirStats = new Dictionary<string, int>();

            foreach (var c in withCh.OrderBy(c => c.Id))
            {
                foreach (var kvp in c.CrystalChannelResults.OrderBy(k => k.Key))
                {
                    var r = kvp.Value;
                    if (r == null || !r.IsConnected) continue;

                    if (!dirStats.ContainsKey(kvp.Key)) dirStats[kvp.Key] = 0;
                    dirStats[kvp.Key]++;

                    sb.AppendLine("  " +
                        $"{c.Id,4} " +
                        $"{kvp.Key,4} " +
                        $"{r.TotalLength,9:F3} " +
                        $"{r.AverageWidth,9:F3} " +
                        $"{r.MinWidth,9:F3} " +
                        $"{r.MaxWidth,9:F3} " +
                        $"{r.EffectiveDiameter,9:F3} " +
                        $"{r.Helicity,8:F2} " +
                        $"{r.CellCrossings,6}");
                }
            }
            sb.AppendLine();

            sb.AppendLine("  Direction summary:");
            foreach (var kvp in dirStats.OrderBy(k => k.Key))
                sb.AppendLine($"    {kvp.Key}:  {kvp.Value} channel(s)");
            sb.AppendLine();

            bool hasX = dirStats.ContainsKey("XX");
            bool hasY = dirStats.ContainsKey("YY");
            bool hasZ = dirStats.ContainsKey("ZZ");
            string net = (hasX && hasY && hasZ) ? "3D channel network"
                       : (hasX || hasY || hasZ) ? "1D/2D channel network"
                       : "isolated cavities only";
            sb.AppendLine($"  Network: {net}");
            sb.AppendLine();
        }

        // ═══════════════════════════════════════════════════════════════
        // 7. SPHERE FITS
        // ═══════════════════════════════════════════════════════════════

        private static void AppendSphereFitSection(StringBuilder sb, List<Cavity> cavities)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("SPHERE FITS");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            var withSph = cavities?.Where(c => c.SphereFitCalculated
                                            && c.SphereFits != null
                                            && c.SphereFits.Count > 0).ToList();
            if (withSph == null || withSph.Count == 0)
            {
                sb.AppendLine("  No sphere fits available.");
                sb.AppendLine();
                return;
            }

            sb.AppendLine("  R_max = largest inscribed sphere radius (maximum SDF, Å); D_max = 2·R_max.");
            sb.AppendLine("  φ_sphere = (4/3)π R_max³ / V_cavity. Usable = void voxels inside the union of the spheres (≤ V_cavity).");
            sb.AppendLine("  " +
                $"{"Cav",4} {"N",4} {"R_max(Å)",9} {"D_max(Å)",9} {"V(Å³)",10} " +
                $"{"φ_sphere",9} {"Usable(Å³)",11} {"Usable/V",9} {"OnWall",7}");
            sb.AppendLine("  " + new string('-', 80));

            float voxelVolume = CellParameters.IsInitialized ? CellParameters.GetVoxelVolume() : 0f;

            foreach (var c in withSph.OrderBy(c => c.Id))
            {
                int onWall = 0;
                foreach (var s in c.SphereFits)
                {
                    bool isOnWall = s.FracX < 0.01f || s.FracX > 0.99f
                                 || s.FracY < 0.01f || s.FracY > 0.99f
                                 || s.FracZ < 0.01f || s.FracZ > 0.99f;
                    if (isOnWall) onWall++;
                }

                float maxR = c.SphereFits.Max(s => s.MaxSphereRadius);
                float effD = 2 * maxR;
                float phi = c.Volume > 0 ? Math.Clamp((4f / 3f) * MathF.PI * maxR * maxR * maxR / c.Volume, 0f, 1f) : 0f;

                // union of the spheres, counted on the void voxels (never larger than V)
                float usableVolume;
                if (c.Voxels != null && c.Voxels.Count > 0 && voxelVolume > 0)
                {
                    int inside = 0;
                    foreach (var v in c.Voxels)
                        foreach (var s in c.SphereFits)
                            if (System.Numerics.Vector3.DistanceSquared(v, s.SphereCenter) <= s.MaxSphereRadius * s.MaxSphereRadius) { inside++; break; }
                    usableVolume = Math.Min(c.Volume, inside * voxelVolume);
                }
                else
                {
                    usableVolume = Math.Min(c.Volume, (4f / 3f) * MathF.PI * maxR * maxR * maxR);
                }
                float usableFraction = c.Volume > 0 ? usableVolume / c.Volume : 0f;

                sb.AppendLine("  " +
                    $"{c.Id,4} " +
                    $"{c.SphereFits.Count,4} " +
                    $"{maxR,9:F3} " +
                    $"{effD,9:F3} " +
                    $"{c.Volume,10:F3} " +
                    $"{phi,9:F3} " +
                    $"{usableVolume,11:F3} " +
                    $"{usableFraction,9:F3} " +
                    $"{onWall,7}");
            }
            sb.AppendLine();
        }

        // ═══════════════════════════════════════════════════════════════
        // 8. SINGLE-RUN QSPR
        // ═══════════════════════════════════════════════════════════════

        private static void AppendSingleRunQSPR(StringBuilder sb, List<Cavity> cavities, Molecule molecule, CavityDetector detector)
        {
            sb.AppendLine(new string('-', 80));
            sb.AppendLine("SINGLE-RUN SURFACE DATA (current f)");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            var primary = cavities?.Where(c => !c.IsPeriodicDuplicate && c.Volume > 0).ToList();
            if (primary == null || primary.Count == 0)
            {
                sb.AppendLine("  No voids.");
                sb.AppendLine();
                return;
            }

            float f = Flags.Instance.VdWValue;
            float minVoid = VdWScaleAnalyzer.MinVoidVolume;
            ScaleSample s = null;
            try { s = VdWScaleAnalyzer.BuildScaleSample(f, primary, molecule, detector); }
            catch (Exception ex) { sb.AppendLine("  Surface sampling failed: " + ex.Message); }

            float cellVolume = molecule?.Volume ?? 0f;
            int atomCount = molecule?.SymetryEquivalents?.Count ?? molecule?.NumberOfAtoms ?? 0;

            if (s != null)
            {
                sb.AppendLine($"  N_void (V ≥ {minVoid:F0} Å³):        {s.NVoid}");
                sb.AppendLine($"  N_void (all components):    {s.NVoidAll}");
                sb.AppendLine($"  V_total (V ≥ {minVoid:F0} Å³):       {s.Volume:F3} Å³");
                sb.AppendLine($"  V_total (all components):   {s.VolumeAll:F3} Å³");
                if (cellVolume > 0)
                    sb.AppendLine($"  V_total / V_cell:           {s.Volume / cellVolume:F5} (voids ≥ {minVoid:F0} Å³)");
                sb.AppendLine($"  S_raw:                      {s.Surface:F3} Å²");
                sb.AppendLine($"  S_smoothed:                 {(double.IsNaN(s.SurfaceSmoothed) ? "not computed" : s.SurfaceSmoothed.ToString("F3", Inv) + " Å²")}");
                sb.AppendLine($"  N_void / N_atoms(cell):     {(atomCount > 0 ? ((double)s.NVoid / atomCount).ToString("F5", Inv) : "n/a")}");
                sb.AppendLine("    (plain ratio; I_frag of Eq. 12 needs the scale scan)");
                sb.AppendLine();
                if (s.HasSurfaceData)
                {
                    sb.AppendLine($"  Surface points:             {s.SurfacePoints} (no neighbour within the search radius: {s.SurfacePointsNoNeighbour})");
                    sb.AppendLine($"  σ_Q(f):                     {Math.Sqrt(s.SigmaQ2):F5} e");
                    sb.AppendLine($"  σ_H(f):                     {Math.Sqrt(s.SigmaH2):F5}");
                    sb.AppendLine($"  Z̄_eff (Eq. 10):             {s.MeanZEff:F3}  (dimensionless)");
                    sb.AppendLine($"  ‖μ(f)‖:                     {s.MuNorm:F4} e·Å");
                }
                else
                {
                    sb.AppendLine("  No surface points (no mesh or no atoms within the search radius).");
                }
                sb.AppendLine();
            }

            sb.AppendLine("  The multi-scale descriptors f_collapse, I_frag, Ω_Q, Ψ_H and α_polar (Eqs. 11–14)");
            sb.AppendLine("  need the scale scan: Calculate → VdW Scaling Analysis...");
            sb.AppendLine();
        }

        private static float ComputeVariance(float[] values)
        {
            if (values == null || values.Length < 2) return 0f;
            float sum = 0f, sumSq = 0f;
            for (int i = 0; i < values.Length; i++)
            {
                sum += values[i];
                sumSq += values[i] * values[i];
            }
            float mean = sum / values.Length;
            return sumSq / values.Length - mean * mean;
        }

        // ═══════════════════════════════════════════════════════════════
        // 9. REFINEMENT METADATA (from Molecule.Metadata.cs)
        // ═══════════════════════════════════════════════════════════════

        private static void AppendRefinementMetadata(StringBuilder sb, Molecule m)
        {
            if (m == null) return;

            bool hasAny = m.R1_Observed > 0 || m.R1_All > 0 || m.wR2_All > 0
                       || m.GooF > 0 || m.F000 > 0 || m.Wavelength > 0
                       || m.Temperature > 0 || m.PublTitle.Length > 0
                       || m.DOI.Length > 0 || m.AuditCreationDate.Length > 0;

            if (!hasAny) return;

            sb.AppendLine(new string('-', 80));
            sb.AppendLine("REFINEMENT / EXPERIMENT / PUBLICATION METADATA");
            sb.AppendLine(new string('-', 80));
            sb.AppendLine();

            if (m.R1_Observed > 0 || m.R1_All > 0 || m.wR2_All > 0 || m.GooF > 0)
            {
                sb.AppendLine("Refinement statistics:");
                if (m.R1_Observed > 0) sb.AppendLine($"  R1 (observed):           {m.R1_Observed:F4}");
                if (m.R1_All > 0) sb.AppendLine($"  R1 (all):                {m.R1_All:F4}");
                if (m.wR2_All > 0) sb.AppendLine($"  wR2 (all):               {m.wR2_All:F4}");
                if (m.wR2_Observed > 0) sb.AppendLine($"  wR2 (observed):          {m.wR2_Observed:F4}");
                if (m.GooF > 0) sb.AppendLine($"  GooF:                    {m.GooF:F4}");
                if (m.RefinementReflections > 0) sb.AppendLine($"  Reflections:             {m.RefinementReflections:N0}");
                if (m.RefinementParameters > 0) sb.AppendLine($"  Parameters:              {m.RefinementParameters:N0}");
                if (m.RefinementRestraints > 0) sb.AppendLine($"  Restraints:              {m.RefinementRestraints:N0}");
                if (m.ShiftMax > 0) sb.AppendLine($"  Shift/su max:            {m.ShiftMax:F4}");
                if (m.ShiftMean > 0) sb.AppendLine($"  Shift/su mean:           {m.ShiftMean:F4}");
                if (m.DiffDensityMax > 0 || m.DiffDensityMin < 0)
                    sb.AppendLine($"  Δρ max / min:            {m.DiffDensityMax:F4} / {m.DiffDensityMin:F4} e/Å³");
                if (m.DiffDensityRMS > 0) sb.AppendLine($"  Δρ RMS:                  {m.DiffDensityRMS:F4} e/Å³");
                if (!string.IsNullOrEmpty(m.WeightingScheme))
                    sb.AppendLine($"  Weighting:               {m.WeightingScheme}");
                sb.AppendLine();
            }

            if (m.ReflnsTotal > 0 || m.ResolutionHigh > 0 || m.ThetaMax > 0)
            {
                sb.AppendLine("Reflection statistics:");
                if (m.ReflnsTotal > 0) sb.AppendLine($"  Total reflections:       {m.ReflnsTotal:N0}");
                if (m.ReflnsObserved > 0) sb.AppendLine($"  Observed:                {m.ReflnsObserved:N0}");
                if (!string.IsNullOrEmpty(m.ReflnsThreshold))
                    sb.AppendLine($"  Threshold:               {m.ReflnsThreshold}");
                if (m.ResolutionHigh > 0) sb.AppendLine($"  d_min:                   {m.ResolutionHigh:F4} Å");
                if (m.ResolutionLow > 0) sb.AppendLine($"  d_max:                   {m.ResolutionLow:F4} Å");
                if (m.ThetaMin > 0) sb.AppendLine($"  θ_min:                   {m.ThetaMin:F3}°");
                if (m.ThetaMax > 0) sb.AppendLine($"  θ_max:                   {m.ThetaMax:F3}°");
                sb.AppendLine();
            }

            if (m.Wavelength > 0 || m.Temperature > 0 || m.F000 > 0
                || !string.IsNullOrEmpty(m.MeasurementDevice))
            {
                sb.AppendLine("Experiment:");
                if (m.Temperature > 0) sb.AppendLine($"  Temperature:             {m.Temperature:F2} K");
                if (m.Wavelength > 0) sb.AppendLine($"  Wavelength:              {m.Wavelength:F4} Å");
                if (!string.IsNullOrEmpty(m.RadiationType))
                    sb.AppendLine($"  Radiation type:          {m.RadiationType}");
                if (!string.IsNullOrEmpty(m.MeasurementDevice))
                    sb.AppendLine($"  Device:                  {m.MeasurementDevice}");
                if (m.F000 > 0) sb.AppendLine($"  F(000):                  {m.F000:F1}");
                if (!string.IsNullOrEmpty(m.CrystalColour))
                    sb.AppendLine($"  Crystal colour:          {m.CrystalColour}");
                if (!string.IsNullOrEmpty(m.CrystalDescription))
                    sb.AppendLine($"  Crystal description:     {m.CrystalDescription}");
                if (m.CrystalSizeMax > 0)
                    sb.AppendLine($"  Crystal size:            {m.CrystalSizeMax:F3} × {m.CrystalSizeMid:F3} × {m.CrystalSizeMin:F3} mm");
                if (m.AbsorptionCoefficient > 0)
                    sb.AppendLine($"  Absorption μ:            {m.AbsorptionCoefficient:F4} mm⁻¹");
                sb.AppendLine();
            }

            if (!string.IsNullOrEmpty(m.PublTitle) || !string.IsNullOrEmpty(m.JournalName)
                || !string.IsNullOrEmpty(m.DOI))
            {
                sb.AppendLine("Publication:");
                if (!string.IsNullOrEmpty(m.PublTitle))
                    sb.AppendLine($"  Title:                   {m.PublTitle}");
                if (!string.IsNullOrEmpty(m.JournalName))
                    sb.AppendLine($"  Journal:                 {m.JournalName}");
                if (!string.IsNullOrEmpty(m.JournalReference))
                    sb.AppendLine($"  Reference:               {m.JournalReference}");
                if (!string.IsNullOrEmpty(m.DOI))
                    sb.AppendLine($"  DOI:                     {m.DOI}");
                if (!string.IsNullOrEmpty(m.AuditCreationDate))
                    sb.AppendLine($"  Audit date:              {m.AuditCreationDate}");
                if (!string.IsNullOrEmpty(m.AuditCreationMethod))
                    sb.AppendLine($"  Audit method:            {m.AuditCreationMethod}");
                sb.AppendLine();
            }
        }

        // ═══════════════════════════════════════════════════════════════
        // 10. FOOTER
        // ═══════════════════════════════════════════════════════════════

        private static void AppendFooter(StringBuilder sb)
        {
            sb.AppendLine(new string('=', 80));
            sb.AppendLine($"End of report — TAL {CavityReportContext.VersionString()}, {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", Inv)}");
            sb.AppendLine(new string('=', 80));
        }
    }
}