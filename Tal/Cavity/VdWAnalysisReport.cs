// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: VdWAnalysisReport.

using System.Text;
using System.Text.RegularExpressions;

namespace Tal.Cavity
{
    /// <summary>
    /// Generates reports from VdW analysis results.
    /// Supports TXT and HTML formats.
    /// </summary>
    public static partial class VdWAnalysisReport
    {
        #region Public Methods

        public static string GenerateTxtReport(VdWAnalysisResults results)
        {
            if (results == null || results.CavityResults.Count == 0)
                return "No results to report.";

            // Invariant culture for every number: the report is byte-identical on any Windows locale.
            return CavityReportContext.Invariant(() =>
            {
                var sb = new StringBuilder();
                AppendHeader(sb, results);
                AppendDescriptors(sb, results);
                AppendScaleTable(sb, results);
                AppendSpherePacking(sb, results);
                AppendGasCompatibility(sb, results);
                AppendSolventCompatibility(sb, results);
                AppendCriticalEvents(sb, results);
                AppendCavityTracking(sb, results);
                AppendPercolation(sb, results);
                AppendChannelAnalysis(sb, results);
                AppendFooter(sb, results);
                return sb.ToString();
            });
        }

        public static string GenerateHtmlReport(VdWAnalysisResults results)
        {
            if (results == null || results.CavityResults.Count == 0)
                return GetEmptyHtmlReport();

            return CavityReportContext.Invariant(() =>
            {
                var sb = new StringBuilder();
                string generated = (results.Context?.Generated ?? DateTime.Now).ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);

                sb.AppendLine("<!DOCTYPE html>");
                sb.AppendLine("<html>");
                sb.AppendLine("<head>");
                sb.AppendLine("<meta charset='UTF-8'>");
                sb.AppendLine($"<title>TAL multi-scale cavity report - {generated}</title>");
                sb.AppendLine("<style>");
                sb.AppendLine(GetHtmlStyles());
                sb.AppendLine("</style>");
                sb.AppendLine("</head>");
                sb.AppendLine("<body>");
                sb.AppendLine("<h1>TAL — MULTI-SCALE CAVITY ANALYSIS</h1>");
                sb.AppendLine($"<p class='timestamp'>Generated: {generated}</p>");
                sb.AppendLine("<hr>");

                AppendHtmlHeader(sb, results);
                AppendHtmlDescriptors(sb, results);
                AppendHtmlScaleTable(sb, results);
                AppendHtmlSpherePacking(sb, results);
                AppendHtmlGasCompatibility(sb, results);
                AppendHtmlSolventCompatibility(sb, results);
                AppendHtmlCriticalEvents(sb, results);
                AppendHtmlCavityTracking(sb, results);
                AppendHtmlPercolation(sb, results);
                AppendHtmlChannels(sb, results);

                sb.AppendLine("<hr>");
                sb.AppendLine($"<p class='timestamp'>TAL {CavityReportContext.VersionString()} — generated {generated}</p>");
                sb.AppendLine("</body>");
                sb.AppendLine("</html>");
                return sb.ToString();
            });
        }

        public static bool SaveReport(VdWAnalysisResults results, string filePath)
        {
            try
            {
                string extension = Path.GetExtension(filePath).ToLower();
                string content = extension == ".html" ? GenerateHtmlReport(results) : GenerateTxtReport(results);
                File.WriteAllText(filePath, content, Encoding.UTF8);
                return true;
            }
            catch { return false; }
        }

        #endregion

        #region TXT Sections

        private static void AppendSpherePacking(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("SPHERE PACKING ANALYSIS");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            if (results.SpherePacking.Count == 0)
            {
                sb.AppendLine("No sphere packing data available.");
                sb.AppendLine();
                return;
            }

            sb.AppendLine("R_max: radius of the largest inscribed sphere (= maximum SDF value in the void, Å); D_max = 2·R_max.");
            sb.AppendLine("φ_sphere = (4/3)π R_max³ / V_cavity (in [0, 1]).");
            sb.AppendLine("Usable volume: void voxels inside the union of the fitted spheres (≤ V_cavity); fraction = usable / V_cavity.");
            sb.AppendLine();
            sb.AppendLine($"{"Cav",4} {"Spheres",8} {"R_max(Å)",10} {"D_max(Å)",10} {"V_cav(Å³)",11} {"φ_sphere",9} {"Usable(Å³)",11} {"Usable/V",9} {"Channels",10}");
            sb.AppendLine(new string('-', 90));

            foreach (var kvp in results.SpherePacking.OrderBy(k => k.Key))
            {
                var packing = kvp.Value;
                sb.AppendLine($"{kvp.Key,4} {packing.SphereCount,8} {packing.MaxSphereRadius,10:F3} " +
                    $"{packing.EffectiveDiameter,10:F3} {packing.CavityVolume,11:F2} {packing.PackingEfficiency,9:F3} " +
                    $"{packing.UsableVolume,11:F2} {packing.UsableVolumeFraction,9:F3} {packing.ChannelInfo,10}");
            }
            sb.AppendLine();

            var largestPacking = results.SpherePacking.Values.OrderByDescending(p => p.MaxSphereRadius).FirstOrDefault();
            if (largestPacking != null && largestPacking.Spheres.Count > 0)
            {
                sb.AppendLine($"Detailed sphere positions for cavity #{largestPacking.CavityId}:");
                sb.AppendLine($"  Total spheres: {largestPacking.SphereCount}");
                sb.AppendLine($"  Largest inscribed sphere: radius R_max = {largestPacking.MaxSphereRadius:F3} Å, diameter D_max = {largestPacking.EffectiveDiameter:F3} Å");
                sb.AppendLine($"  Void volume V_cavity: {largestPacking.CavityVolume:F2} Å³");
                sb.AppendLine($"  φ_sphere = (4/3)π R_max³ / V_cavity: {largestPacking.PackingEfficiency:F3}");
                sb.AppendLine($"  Usable volume (union of spheres): {largestPacking.UsableVolume:F2} Å³ ({largestPacking.UsableVolumeFraction:F3} of V_cavity)");
                sb.AppendLine();

                sb.AppendLine($"  {"Idx",4} {"Radius(Å)",12} {"Frac X",10} {"Frac Y",10} {"Frac Z",10} {"On Wall",10} {"Dist to center",16}");
                sb.AppendLine(new string('-', 80));

                foreach (var sphere in largestPacking.Spheres.OrderBy(s => s.Index))
                {
                    string onWall = sphere.IsOnWall ? "YES" : "NO";
                    sb.AppendLine($"  {sphere.Index,4} {sphere.Radius,12:F3} {sphere.FracX,10:F3} " +
                        $"{sphere.FracY,10:F3} {sphere.FracZ,10:F3} {onWall,10} {sphere.DistanceToCenter,16:F3}");
                }
                sb.AppendLine();
            }
        }

        private static void AppendGasCompatibility(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("GAS COMPATIBILITY");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            if (results.SpherePacking.Count == 0)
            {
                sb.AppendLine("No gas compatibility data available.");
                sb.AppendLine();
                return;
            }

            var packing = results.SpherePacking.Values.OrderByDescending(p => p.MaxSphereRadius).FirstOrDefault();
            if (packing == null || packing.GasCompatibility.Count == 0)
            {
                sb.AppendLine("No gas compatibility data available.");
                sb.AppendLine();
                return;
            }

            var goodGases = packing.GasCompatibility.Where(g => g.CanFit && g.Score >= 0.5f).ToList();
            var bestGases = packing.GasCompatibility.Where(g => g.CanFit).OrderByDescending(g => g.Score).Take(5).ToList();

            sb.AppendLine($"Cavity #{packing.CavityId} - Gas compatibility summary:");
            sb.AppendLine($"  Compatible gases: {goodGases.Count}/{packing.GasCompatibility.Count}");
            sb.AppendLine();

            sb.AppendLine($"  {"Gas",14} {"Formula",8} {"Diameter(Å)",12} {"Score",10} {"Status",10} {"Count",10}");
            sb.AppendLine(new string('-', 70));

            foreach (var gas in bestGases)
            {
                sb.AppendLine($"  {gas.Name,14} {gas.Formula,8} {gas.KineticDiameter,12:F3} " +
                    $"{gas.Score,10:F3} {gas.Status,10} {gas.RecommendedCount,10:F0}");
            }
            sb.AppendLine();

            var bestGas = packing.GasCompatibility.Where(g => g.CanFit).OrderByDescending(g => g.Score).FirstOrDefault();
            if (bestGas != null)
            {
                sb.AppendLine($"Best gas: {bestGas.Name} ({bestGas.Formula})");
                sb.AppendLine($"  Kinetic diameter: {bestGas.KineticDiameter:F3} Å");
                sb.AppendLine($"  Score: {bestGas.Score:F3}");
                sb.AppendLine($"  Status: {bestGas.Status}");
                if (bestGas.BestSphereLocation != "none")
                    sb.AppendLine($"  Location: {bestGas.BestSphereLocation}");
                sb.AppendLine($"  Max molecules: {bestGas.RecommendedCount:F0}");
                sb.AppendLine($"  Diffusion limited: {(bestGas.IsDiffusionLimited ? "YES" : "NO")}");
                sb.AppendLine();
            }

            var hydrogen = packing.GasCompatibility.FirstOrDefault(g => g.Name == "Hydrogen");
            var helium = packing.GasCompatibility.FirstOrDefault(g => g.Name == "Helium");

            if (hydrogen != null && helium != null)
            {
                sb.AppendLine("Hydrogen/Helium storage potential:");
                sb.AppendLine($"  H₂: Can fit: {hydrogen.CanFit}, Max count: {hydrogen.RecommendedCount:F0}, Score: {hydrogen.Score:F3}");
                sb.AppendLine($"  He: Can fit: {helium.CanFit}, Max count: {helium.RecommendedCount:F0}, Score: {helium.Score:F3}");
                sb.AppendLine();
            }
        }

        private static void AppendSolventCompatibility(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("SOLVENT COMPATIBILITY (with voxel cluster analysis)");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            if (results.SpherePacking.Count == 0)
            {
                sb.AppendLine("No solvent compatibility data available.");
                sb.AppendLine();
                return;
            }

            var packing = results.SpherePacking.Values.OrderByDescending(p => p.MaxSphereRadius).FirstOrDefault();
            if (packing == null || packing.SolventCompatibility.Count == 0)
            {
                sb.AppendLine("No solvent compatibility data available.");
                sb.AppendLine();
                return;
            }

            var bestSolvents = packing.SolventCompatibility.Where(s => s.CanFit).OrderByDescending(s => s.Score).Take(8).ToList();
            var goodSolvents = packing.SolventCompatibility.Where(s => s.CanFit && s.Score >= 0.6f).ToList();

            sb.AppendLine($"Cavity #{packing.CavityId} - Solvent compatibility summary:");
            sb.AppendLine($"  Compatible solvents: {goodSolvents.Count}/{packing.SolventCompatibility.Count}");
            sb.AppendLine();

            sb.AppendLine($"  {"Solvent",14} {"Formula",10} {"Volume(Å³)",12} {"Score",10} {"Status",10} {"Voxel Match",14}");
            sb.AppendLine(new string('-', 80));

            foreach (var solvent in bestSolvents)
            {
                sb.AppendLine($"  {solvent.Name,14} {solvent.Formula,10} {solvent.Volume,12:F0} " +
                    $"{solvent.Score,10:F3} {solvent.Status,10} {solvent.VoxelClusterMatch,14:F3}");
            }
            sb.AppendLine();

            var bestSolvent = packing.SolventCompatibility.Where(s => s.CanFit).OrderByDescending(s => s.Score).FirstOrDefault();
            if (bestSolvent != null)
            {
                sb.AppendLine($"Best solvent: {bestSolvent.Name} ({bestSolvent.Formula})");
                sb.AppendLine($"  Volume: {bestSolvent.Volume:F0} Å³");
                sb.AppendLine($"  Diameter: {bestSolvent.Diameter:F2} Å");
                sb.AppendLine($"  Score: {bestSolvent.Score:F3}");
                sb.AppendLine($"  Status: {bestSolvent.Status}");
                sb.AppendLine($"  Polarizability match: {bestSolvent.PolarizabilityMatch:F3}");
                sb.AppendLine($"  Charge compatibility: {bestSolvent.ChargeCompatibility:F3}");
                sb.AppendLine($"  Hydrophobicity match: {bestSolvent.HydrophobicityMatch:F3}");
                sb.AppendLine($"  Voxel cluster match: {bestSolvent.VoxelClusterMatch:F3}");
                sb.AppendLine($"  Max molecules: {bestSolvent.RecommendedCount:F0}");
                if (bestSolvent.BestSphereLocation != "none")
                    sb.AppendLine($"  Location: {bestSolvent.BestSphereLocation}");
                sb.AppendLine();
            }
        }

        private static void AppendCriticalEvents(StringBuilder sb, VdWAnalysisResults results)
        {
            if (results.CriticalEvents.Count == 0) return;
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("CRITICAL EVENTS");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();
            foreach (var evt in results.CriticalEvents.OrderBy(e => e.Scale))
                sb.AppendLine($"Scale {evt.Scale:F2}: {evt.Description}");
            sb.AppendLine();
        }

        private static void AppendCavityTracking(StringBuilder sb, VdWAnalysisResults results)
        {
            if (results.CavityTracks.Count == 0) return;
            var scales = TrackingScales(results);
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("VOIDS PER STEP (Volume Å³ / Surface Å²)");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine(TrackingNote);
            sb.AppendLine();

            var head = new StringBuilder($"{"ID",4}");
            foreach (var f in scales)
                head.Append($" {"V@" + f.ToString("F2", inv),10} {"S@" + f.ToString("F2", inv),10}");
            head.Append($" {"Present at f",14}");
            sb.AppendLine(head.ToString());
            sb.AppendLine(new string('-', head.Length));

            foreach (var track in results.CavityTracks.Values.OrderBy(t => t.Id))
            {
                var line = new StringBuilder($"{track.Id,4}");
                foreach (var f in scales)
                {
                    var r = GetResultAtScale(results, track.Id, f);
                    line.Append(string.Format(inv, " {0,10:F3} {1,10:F3}", r?.Volume ?? 0f, r?.SurfaceArea ?? 0f));
                }
                line.Append($" {PresenceRange(results, track.Id, scales),14}");
                sb.AppendLine(line.ToString());
            }
            sb.AppendLine();
        }

        private const string TrackingNote =
            "The detector numbers the voids anew at every f: the same ID at two values of f is not necessarily " +
            "the same void (no identity tracking). Columns = scanned values of f.";

        private static List<float> TrackingScales(VdWAnalysisResults results) =>
            (results.VdWScales ?? new List<float>()).Distinct().OrderBy(f => f).ToList();

        private static VdWAnalysisResult GetResultAtScale(VdWAnalysisResults results, int cavityId, float scale) =>
            results.CavityResults.TryGetValue(cavityId, out var list)
                ? list.FirstOrDefault(x => Math.Abs(x.VdWScale - scale) < 0.001f)
                : null;

        private static string PresenceRange(VdWAnalysisResults results, int cavityId, List<float> scales)
        {
            var present = scales.Where(f => (GetResultAtScale(results, cavityId, f)?.Volume ?? 0f) > 0f).ToList();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            if (present.Count == 0) return "—";
            return present.Count == 1
                ? present[0].ToString("F2", inv)
                : present.Min().ToString("F2", inv) + "–" + present.Max().ToString("F2", inv);
        }

        private const string PercolationNote =
            "Limiting diameter d_lim: diameter of the largest sphere (probe radius included) that travels through the crystal " +
            "along the axis; max-min path over all periodic paths of the void (SDF ≥ 0), exact on the grid. 0 = no percolation.";

        private static void AppendPercolation(StringBuilder sb, VdWAnalysisResults results)
        {
            var p = results.Percolation;
            if (p == null || !p.Valid) return;
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("VOID PERCOLATION (f = 1.00)");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();
            string[] ax = { "a", "b", "c" };
            for (int k = 0; k < 3; k++)
                sb.AppendLine($"  along {ax[k]}: {(p.Percolates[k] ? "percolates" : "does not percolate"),-18}  d_lim = {p.LimitingDiameter[k]:F3} Å");
            sb.AppendLine();
            sb.AppendLine(PercolationNote);
            sb.AppendLine("The channels below come from the path search (one path per direction, used for display); they are not the widest paths.");
            sb.AppendLine();
        }

        private static void AppendHtmlPercolation(StringBuilder sb, VdWAnalysisResults results)
        {
            var p = results.Percolation;
            if (p == null || !p.Valid) return;
            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>VOID PERCOLATION (f = 1.00)</h2>");
            sb.AppendLine("<table><tr><th>Axis</th><th>Percolates</th><th>d_lim (Å)</th></tr>");
            string[] ax = { "a", "b", "c" };
            for (int k = 0; k < 3; k++)
                sb.AppendLine($"<tr><td>{ax[k]}</td><td>{(p.Percolates[k] ? "yes" : "no")}</td><td>{p.LimitingDiameter[k]:F3}</td></tr>");
            sb.AppendLine("</table>");
            sb.AppendLine($"<p>{System.Net.WebUtility.HtmlEncode(PercolationNote)} The channels in the next section come from the path search (display); they are not the widest paths.</p>");
            sb.AppendLine("</div>");
        }

        private static void AppendChannelAnalysis(StringBuilder sb, VdWAnalysisResults results)
        {
            if (results.CrystalChannelData == null || results.CrystalChannelData.Count == 0)
            {
                sb.AppendLine("-".PadRight(80, '-'));
                sb.AppendLine("CRYSTAL CHANNELS (SEMI-PERIODIC)");
                sb.AppendLine("-".PadRight(80, '-'));
                sb.AppendLine();
                sb.AppendLine("No crystal channels detected.");
                sb.AppendLine();
                return;
            }

            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine("CRYSTAL CHANNELS (SEMI-PERIODIC)");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            sb.AppendLine("CHANNEL SUMMARY");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            sb.AppendLine("Diameters are 2 × SDF along the path (same SDF as R_max of the largest sphere, so D ≤ D_max).");
            sb.AppendLine($"Effective diameter = {CavityPathFinder.EFFECTIVE_DIAMETER_FACTOR:F1} × mean diameter. Bend = angle between the entry chord");
            sb.AppendLine("(start → middle point) and the exit chord (middle point → end), 0° = straight, unsigned.");
            sb.AppendLine("Crossings = |n_a| + |n_b| + |n_c| of the lattice translation of one channel period.");
            sb.AppendLine();
            sb.AppendLine($"{"Cav",4} {"Dir",4} {"Length(Å)",9} {"MeanD(Å)",9} {"MinD(Å)",8} {"MaxD(Å)",8} {"EffD(Å)",8} {"Bend(°)",8} {"Cross",6}");
            sb.AppendLine(new string('-', 80));

            foreach (var kvp in results.CrystalChannelData.OrderBy(k => k.Key))
            {
                int cavityId = kvp.Key;
                var channels = kvp.Value;

                foreach (var ch in channels.OrderBy(k => k.Key))
                {
                    string channel = ch.Key;
                    var result = ch.Value;
                    if (!result.IsConnected) continue;

                    sb.AppendLine($"{cavityId,4} {channel,4} " +
                        $"{result.TotalLength,9:F2} " +
                        $"{result.AverageWidth,9:F2} " +
                        $"{result.MinWidth,8:F2} " +
                        $"{result.MaxWidth,8:F2} " +
                        $"{result.EffectiveDiameter,8:F2} " +
                        $"{result.Helicity,8:F2} " +
                        $"{result.CellCrossings,6}");
                }
            }
            sb.AppendLine();

            sb.AppendLine("DETAILED CHANNEL INFORMATION");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            var channelStats = new Dictionary<string, int>();
            var helicityStats = new Dictionary<string, List<float>>();
            var widthStats = new Dictionary<string, List<float>>();
            var diameterStats = new Dictionary<string, List<float>>();

            foreach (var kvp in results.CrystalChannelData.OrderBy(k => k.Key))
            {
                int cavityId = kvp.Key;
                var channels = kvp.Value;

                sb.AppendLine($"Cavity #{cavityId}:");

                foreach (var ch in channels.OrderBy(k => k.Key))
                {
                    string channel = ch.Key;
                    var result = ch.Value;

                    if (!result.IsConnected)
                    {
                        sb.AppendLine($"  {channel}: NOT CONNECTED");
                        continue;
                    }

                    if (!channelStats.ContainsKey(channel))
                    {
                        channelStats[channel] = 0;
                        helicityStats[channel] = new List<float>();
                        widthStats[channel] = new List<float>();
                        diameterStats[channel] = new List<float>();
                    }
                    channelStats[channel]++;
                    helicityStats[channel].Add(result.Helicity);
                    widthStats[channel].Add(result.AverageWidth);
                    diameterStats[channel].Add(result.EffectiveDiameter);

                    sb.AppendLine($"  {channel}:");
                    sb.AppendLine($"    Length: {result.TotalLength:F2} Å");
                    sb.AppendLine($"    Diameter (2·SDF): mean = {result.AverageWidth:F2} Å, min = {result.MinWidth:F2} Å, max = {result.MaxWidth:F2} Å");
                    sb.AppendLine($"    Effective diameter: {result.EffectiveDiameter:F2} Å ({CavityPathFinder.EFFECTIVE_DIAMETER_FACTOR:F1} × mean diameter)");
                    sb.AppendLine($"    Bend angle (entry/exit chords): {result.Helicity:F2}°");
                    sb.AppendLine($"    Path points: {result.PathPoints}");
                    sb.AppendLine($"    Cell crossings per period: {result.CellCrossings} (lattice translation [{result.PeriodicShiftX} {result.PeriodicShiftY} {result.PeriodicShiftZ}])");
                }
                sb.AppendLine();
            }

            sb.AppendLine("CHANNEL STATISTICS");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            sb.AppendLine($"{"Direction",6} {"Count",6} {"Avg bend(°)",11} {"Min bend(°)",11} {"Max bend(°)",11} {"Mean D(Å)",10} {"Avg EffD(Å)",11}");
            sb.AppendLine(new string('-', 80));

            foreach (var stat in channelStats.OrderBy(k => k.Key))
            {
                string channel = stat.Key;
                int count = stat.Value;

                string avgHel = "N/A", minHel = "N/A", maxHel = "N/A";
                string avgW = "N/A", avgEffD = "N/A";

                if (helicityStats.TryGetValue(channel, out var helicities) && helicities.Count > 0)
                {
                    avgHel = helicities.Average().ToString("F2");
                    minHel = helicities.Min().ToString("F2");
                    maxHel = helicities.Max().ToString("F2");
                }

                if (widthStats.TryGetValue(channel, out var widths) && widths.Count > 0)
                    avgW = widths.Average().ToString("F2");

                if (diameterStats.TryGetValue(channel, out var diameters) && diameters.Count > 0)
                    avgEffD = diameters.Average().ToString("F2");

                sb.AppendLine($"{channel,6} {count,6} {avgHel,11} {minHel,11} {maxHel,11} {avgW,10} {avgEffD,11}");
            }
            sb.AppendLine();

            sb.AppendLine("CHANNEL NETWORK SUMMARY");
            sb.AppendLine("-".PadRight(80, '-'));
            sb.AppendLine();

            bool hasX = channelStats.ContainsKey("XX");
            bool hasY = channelStats.ContainsKey("YY");
            bool hasZ = channelStats.ContainsKey("ZZ");

            int totalChannels = channelStats.Values.Sum();
            sb.AppendLine($"Total crystal channels (path search): {totalChannels}");
            sb.AppendLine($"  XX: {(hasX ? channelStats["XX"].ToString() : "0")}");
            sb.AppendLine($"  YY: {(hasY ? channelStats["YY"].ToString() : "0")}");
            sb.AppendLine($"  ZZ: {(hasZ ? channelStats["ZZ"].ToString() : "0")}");
            // dimensionality of the network from the exact percolation, when available (the path search may miss directions)
            var perc = results.Percolation;
            if (perc != null && perc.Valid)
            {
                hasX = perc.Percolates[0]; hasY = perc.Percolates[1]; hasZ = perc.Percolates[2];
                sb.AppendLine("Network dimensionality from the void percolation (section VOID PERCOLATION):");
            }
            if (hasX && hasY && hasZ)
                sb.AppendLine("3D CHANNEL NETWORK: Channels in all three directions!");
            else if ((hasX && hasY) || (hasX && hasZ) || (hasY && hasZ))
            {
                string dirs = hasX && hasY ? "X and Y" : (hasX && hasZ ? "X and Z" : "Y and Z");
                sb.AppendLine($"2D CHANNEL NETWORK: Channels in {dirs} directions.");
            }
            else if (hasX || hasY || hasZ)
            {
                string dir = hasX ? "X" : (hasY ? "Y" : "Z");
                sb.AppendLine($"1D CHANNEL NETWORK: Only {dir}-direction channels.");
            }
            else
                sb.AppendLine("No channel network detected.");

            sb.AppendLine();
        }

        #endregion

        #region HTML Sections

        private static void AppendHtmlSpherePacking(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>⚪ SPHERE PACKING ANALYSIS</h2>");

            if (results.SpherePacking.Count == 0)
            {
                sb.AppendLine("<p>No sphere packing data available.</p>");
                sb.AppendLine("</div>");
                return;
            }

            sb.AppendLine("<p>R_max: radius of the largest inscribed sphere (maximum SDF value, Å); D_max = 2·R_max. φ_sphere = (4/3)π R_max³ / V_cavity. Usable volume: void voxels inside the union of the fitted spheres (≤ V_cavity).</p>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Cav</th><th>Spheres</th><th>R_max (Å)</th><th>D_max (Å)</th><th>V_cav (Å³)</th><th>φ_sphere</th><th>Usable (Å³)</th><th>Usable/V</th><th>Channels</th></tr>");

            foreach (var kvp in results.SpherePacking.OrderBy(k => k.Key))
            {
                var packing = kvp.Value;
                sb.AppendLine($"<tr><td>{kvp.Key}</td>" +
                    $"<td>{packing.SphereCount}</td>" +
                    $"<td>{packing.MaxSphereRadius:F3}</td>" +
                    $"<td>{packing.EffectiveDiameter:F3}</td>" +
                    $"<td>{packing.CavityVolume:F2}</td>" +
                    $"<td>{packing.PackingEfficiency:F3}</td>" +
                    $"<td>{packing.UsableVolume:F2}</td>" +
                    $"<td>{packing.UsableVolumeFraction:F3}</td>" +
                    $"<td>{packing.ChannelInfo}</td></tr>");
            }
            sb.AppendLine("</table>");

            var largestPacking = results.SpherePacking.Values.OrderByDescending(p => p.MaxSphereRadius).FirstOrDefault();
            if (largestPacking != null && largestPacking.Spheres.Count > 0)
            {
                sb.AppendLine($"<h3>Detailed sphere positions for cavity #{largestPacking.CavityId}</h3>");
                sb.AppendLine($"<p>Total spheres: {largestPacking.SphereCount}, Max radius: {largestPacking.MaxSphereRadius:F3} Å</p>");
                sb.AppendLine("<table>");
                sb.AppendLine("<tr><th>Idx</th><th>Radius(Å)</th><th>Frac X</th><th>Frac Y</th><th>Frac Z</th><th>On Wall</th><th>Dist to center</th></tr>");

                foreach (var sphere in largestPacking.Spheres.OrderBy(s => s.Index))
                {
                    string onWall = sphere.IsOnWall ? "✅ YES" : "❌ NO";
                    sb.AppendLine($"<tr><td>{sphere.Index}</td>" +
                        $"<td>{sphere.Radius:F3}</td>" +
                        $"<td>{sphere.FracX:F3}</td>" +
                        $"<td>{sphere.FracY:F3}</td>" +
                        $"<td>{sphere.FracZ:F3}</td>" +
                        $"<td>{onWall}</td>" +
                        $"<td>{sphere.DistanceToCenter:F3}</td></tr>");
                }
                sb.AppendLine("</table>");
            }

            sb.AppendLine("</div>");
        }

        private static void AppendHtmlGasCompatibility(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>💨 GAS COMPATIBILITY</h2>");

            if (results.SpherePacking.Count == 0)
            {
                sb.AppendLine("<p>No gas compatibility data available.</p>");
                sb.AppendLine("</div>");
                return;
            }

            var packing = results.SpherePacking.Values.OrderByDescending(p => p.MaxSphereRadius).FirstOrDefault();
            if (packing == null || packing.GasCompatibility.Count == 0)
            {
                sb.AppendLine("<p>No gas compatibility data available.</p>");
                sb.AppendLine("</div>");
                return;
            }

            var goodGases = packing.GasCompatibility.Where(g => g.CanFit && g.Score >= 0.5f).ToList();
            var bestGases = packing.GasCompatibility.Where(g => g.CanFit).OrderByDescending(g => g.Score).Take(5).ToList();

            sb.AppendLine($"<p>Cavity #{packing.CavityId} - Compatible gases: {goodGases.Count}/{packing.GasCompatibility.Count}</p>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Gas</th><th>Formula</th><th>Diameter(Å)</th><th>Score</th><th>Status</th><th>Count</th></tr>");

            foreach (var gas in bestGases)
            {
                string statusClass = gas.Status == "GOOD" ? "status-good" : gas.Status == "FAIR" ? "status-fair" : "status-poor";
                sb.AppendLine($"<tr><td>{gas.Name}</td>" +
                    $"<td>{gas.Formula}</td>" +
                    $"<td>{gas.KineticDiameter:F3}</td>" +
                    $"<td>{gas.Score:F3}</td>" +
                    $"<td class='{statusClass}'>{gas.Status}</td>" +
                    $"<td>{gas.RecommendedCount:F0}</td></tr>");
            }
            sb.AppendLine("</table>");

            var bestGas = packing.GasCompatibility.Where(g => g.CanFit).OrderByDescending(g => g.Score).FirstOrDefault();
            if (bestGas != null)
            {
                sb.AppendLine($"<p><strong>Best gas:</strong> {bestGas.Name} ({bestGas.Formula}) - Score: {bestGas.Score:F3}, Status: {bestGas.Status}</p>");
                sb.AppendLine($"<p>Diffusion limited: {(bestGas.IsDiffusionLimited ? "⚠️ YES" : "✅ NO")}</p>");
            }

            var hydrogen = packing.GasCompatibility.FirstOrDefault(g => g.Name == "Hydrogen");
            var helium = packing.GasCompatibility.FirstOrDefault(g => g.Name == "Helium");

            if (hydrogen != null && helium != null)
            {
                sb.AppendLine("<h3>Hydrogen/Helium storage potential:</h3>");
                sb.AppendLine($"<p>H₂: Can fit: {(hydrogen.CanFit ? "✅ YES" : "❌ NO")}, Max count: {hydrogen.RecommendedCount:F0}, Score: {hydrogen.Score:F3}</p>");
                sb.AppendLine($"<p>He: Can fit: {(helium.CanFit ? "✅ YES" : "❌ NO")}, Max count: {helium.RecommendedCount:F0}, Score: {helium.Score:F3}</p>");
            }

            sb.AppendLine("</div>");
        }

        private static void AppendHtmlSolventCompatibility(StringBuilder sb, VdWAnalysisResults results)
        {
            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>🧪 SOLVENT COMPATIBILITY</h2>");

            if (results.SpherePacking.Count == 0)
            {
                sb.AppendLine("<p>No solvent compatibility data available.</p>");
                sb.AppendLine("</div>");
                return;
            }

            var packing = results.SpherePacking.Values.OrderByDescending(p => p.MaxSphereRadius).FirstOrDefault();
            if (packing == null || packing.SolventCompatibility.Count == 0)
            {
                sb.AppendLine("<p>No solvent compatibility data available.</p>");
                sb.AppendLine("</div>");
                return;
            }

            var bestSolvents = packing.SolventCompatibility.Where(s => s.CanFit).OrderByDescending(s => s.Score).Take(8).ToList();
            var goodSolvents = packing.SolventCompatibility.Where(s => s.CanFit && s.Score >= 0.6f).ToList();

            sb.AppendLine($"<p>Cavity #{packing.CavityId} - Compatible solvents: {goodSolvents.Count}/{packing.SolventCompatibility.Count}</p>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Solvent</th><th>Formula</th><th>Volume(Å³)</th><th>Score</th><th>Status</th><th>Voxel Match</th></tr>");

            foreach (var solvent in bestSolvents)
            {
                string statusClass = solvent.Status == "GOOD" ? "status-good" : solvent.Status == "FAIR" ? "status-fair" : "status-poor";
                sb.AppendLine($"<tr><td>{solvent.Name}</td>" +
                    $"<td>{solvent.Formula}</td>" +
                    $"<td>{solvent.Volume:F0}</td>" +
                    $"<td>{solvent.Score:F3}</td>" +
                    $"<td class='{statusClass}'>{solvent.Status}</td>" +
                    $"<td>{solvent.VoxelClusterMatch:F3}</td></tr>");
            }
            sb.AppendLine("</table>");

            var bestSolvent = packing.SolventCompatibility.Where(s => s.CanFit).OrderByDescending(s => s.Score).FirstOrDefault();
            if (bestSolvent != null)
            {
                sb.AppendLine($"<p><strong>Best solvent:</strong> {bestSolvent.Name} ({bestSolvent.Formula}) - Score: {bestSolvent.Score:F3}, Status: {bestSolvent.Status}</p>");
                sb.AppendLine($"<p>Max molecules: {bestSolvent.RecommendedCount:F0}</p>");
            }

            sb.AppendLine("</div>");
        }

        private static void AppendHtmlCriticalEvents(StringBuilder sb, VdWAnalysisResults results)
        {
            if (results.CriticalEvents.Count == 0) return;

            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>⚠️ CRITICAL EVENTS</h2>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Scale</th><th>Event</th></tr>");

            foreach (var evt in results.CriticalEvents.OrderBy(e => e.Scale))
            {
                string color = evt.Type == CriticalEvent.EventType.Disappearance ? "color: #f44747;" :
                               evt.Type == CriticalEvent.EventType.ChannelOpen ? "color: #6a9955;" :
                               evt.Type == CriticalEvent.EventType.ChannelClose ? "color: #dcdcaa;" : "";
                sb.AppendLine($"<tr><td><strong>{evt.Scale:F2}</strong></td><td style='{color}'>{evt.Description}</td></tr>");
            }
            sb.AppendLine("</table>");
            sb.AppendLine("</div>");
        }

        private static void AppendHtmlCavityTracking(StringBuilder sb, VdWAnalysisResults results)
        {
            if (results.CavityTracks.Count == 0) return;
            var scales = TrackingScales(results);
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>📋 VOIDS PER STEP</h2>");
            sb.AppendLine($"<p>{TrackingNote} V in Å³, S = S_raw in Å².</p>");
            sb.AppendLine("<table>");
            var head = new StringBuilder("<tr><th>ID</th>");
            foreach (var f in scales)
                head.Append($"<th>V@{f.ToString("F2", inv)}</th><th>S@{f.ToString("F2", inv)}</th>");
            head.Append("<th>Present at f</th></tr>");
            sb.AppendLine(head.ToString());

            foreach (var track in results.CavityTracks.Values.OrderBy(t => t.Id))
            {
                var row = new StringBuilder($"<tr><td><strong>{track.Id}</strong></td>");
                foreach (var f in scales)
                {
                    var r = GetResultAtScale(results, track.Id, f);
                    row.Append(string.Format(inv, "<td>{0:F3}</td><td>{1:F3}</td>", r?.Volume ?? 0f, r?.SurfaceArea ?? 0f));
                }
                row.Append($"<td>{PresenceRange(results, track.Id, scales)}</td></tr>");
                sb.AppendLine(row.ToString());
            }
            sb.AppendLine("</table>");
            sb.AppendLine("</div>");
        }

        private static void AppendHtmlChannels(StringBuilder sb, VdWAnalysisResults results)
        {
            if (results.CrystalChannelData == null || results.CrystalChannelData.Count == 0)
            {
                sb.AppendLine("<div class='section'>");
                sb.AppendLine("<h2>🔀 CRYSTAL CHANNELS</h2>");
                sb.AppendLine("<p>No crystal channels detected.</p>");
                sb.AppendLine("</div>");
                return;
            }

            sb.AppendLine("<div class='section'>");
            sb.AppendLine("<h2>🔀 CRYSTAL CHANNELS</h2>");

            sb.AppendLine("<h3>Channel Summary</h3>");
            sb.AppendLine($"<p>Diameters are 2 × SDF along the path (same SDF as R_max, so D ≤ D_max). Effective diameter = {CavityPathFinder.EFFECTIVE_DIAMETER_FACTOR:F1} × mean diameter. Bend = unsigned angle between the entry chord (start → middle) and the exit chord (middle → end). Crossings = |n_a| + |n_b| + |n_c| of the lattice translation of one period.</p>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Cav</th><th>Dir</th><th>Length (Å)</th><th>Mean D (Å)</th><th>Min D (Å)</th><th>Max D (Å)</th><th>Eff. D (Å)</th><th>Bend (°)</th><th>Crossings</th></tr>");

            foreach (var kvp in results.CrystalChannelData.OrderBy(k => k.Key))
            {
                int cavityId = kvp.Key;
                var channels = kvp.Value;

                foreach (var ch in channels.OrderBy(k => k.Key))
                {
                    string channel = ch.Key;
                    var result = ch.Value;
                    if (!result.IsConnected) continue;

                    sb.AppendLine($"<tr><td>{cavityId}</td>" +
                        $"<td><strong>{channel}</strong></td>" +
                        $"<td>{result.TotalLength:F2}</td>" +
                        $"<td>{result.AverageWidth:F2}</td>" +
                        $"<td>{result.MinWidth:F2}</td>" +
                        $"<td>{result.MaxWidth:F2}</td>" +
                        $"<td>{result.EffectiveDiameter:F2}</td>" +
                        $"<td>{result.Helicity:F2}</td>" +
                        $"<td>{result.CellCrossings}</td></tr>");
                }
            }
            sb.AppendLine("</table>");

            var channelStats = new Dictionary<string, int>();
            var helicityStats = new Dictionary<string, List<float>>();
            var widthStats = new Dictionary<string, List<float>>();
            var diameterStats = new Dictionary<string, List<float>>();

            foreach (var kvp in results.CrystalChannelData)
            {
                foreach (var ch in kvp.Value)
                {
                    string channel = ch.Key;
                    var result = ch.Value;
                    if (!result.IsConnected) continue;

                    if (!channelStats.ContainsKey(channel))
                    {
                        channelStats[channel] = 0;
                        helicityStats[channel] = new List<float>();
                        widthStats[channel] = new List<float>();
                        diameterStats[channel] = new List<float>();
                    }
                    channelStats[channel]++;
                    helicityStats[channel].Add(result.Helicity);
                    widthStats[channel].Add(result.AverageWidth);
                    diameterStats[channel].Add(result.EffectiveDiameter);
                }
            }

            sb.AppendLine("<h3>Channel Statistics</h3>");
            sb.AppendLine("<table>");
            sb.AppendLine("<tr><th>Direction</th><th>Count</th><th>Avg bend (°)</th><th>Min bend (°)</th><th>Max bend (°)</th><th>Mean D (Å)</th><th>Avg eff. D (Å)</th></tr>");

            foreach (var stat in channelStats.OrderBy(k => k.Key))
            {
                string channel = stat.Key;
                int count = stat.Value;

                string avgHel = "N/A", minHel = "N/A", maxHel = "N/A";
                string avgW = "N/A", avgEffD = "N/A";

                if (helicityStats.TryGetValue(channel, out var helicities) && helicities.Count > 0)
                {
                    avgHel = helicities.Average().ToString("F2");
                    minHel = helicities.Min().ToString("F2");
                    maxHel = helicities.Max().ToString("F2");
                }

                if (widthStats.TryGetValue(channel, out var widths) && widths.Count > 0)
                    avgW = widths.Average().ToString("F2");

                if (diameterStats.TryGetValue(channel, out var diameters) && diameters.Count > 0)
                    avgEffD = diameters.Average().ToString("F2");

                sb.AppendLine($"<tr><td><strong>{channel}</strong></td>" +
                    $"<td>{count}</td>" +
                    $"<td>{avgHel}</td>" +
                    $"<td>{minHel}</td>" +
                    $"<td>{maxHel}</td>" +
                    $"<td>{avgW}</td>" +
                    $"<td>{avgEffD}</td></tr>");
            }
            sb.AppendLine("</table>");

            bool hasX = channelStats.ContainsKey("XX");
            bool hasY = channelStats.ContainsKey("YY");
            bool hasZ = channelStats.ContainsKey("ZZ");

            sb.AppendLine("<h3>Channel Network</h3>");
            sb.AppendLine($"<p>Total channels (path search): {channelStats.Values.Sum()}</p>");
            // dimensionality of the network from the exact percolation, when available (the path search may miss directions)
            var percH = results.Percolation;
            if (percH != null && percH.Valid)
            {
                hasX = percH.Percolates[0]; hasY = percH.Percolates[1]; hasZ = percH.Percolates[2];
                sb.AppendLine("<p>Network dimensionality from the void percolation (section VOID PERCOLATION):</p>");
            }

            if (hasX && hasY && hasZ)
                sb.AppendLine("<p class='status-good'>✅ 3D CHANNEL NETWORK - Channels in all three directions!</p>");
            else if ((hasX && hasY) || (hasX && hasZ) || (hasY && hasZ))
            {
                string dirs = hasX && hasY ? "X and Y" : (hasX && hasZ ? "X and Z" : "Y and Z");
                sb.AppendLine($"<p class='status-fair'>⚠️ 2D CHANNEL NETWORK - Channels in {dirs} directions.</p>");
            }
            else if (hasX || hasY || hasZ)
            {
                string dir = hasX ? "X" : (hasY ? "Y" : "Z");
                sb.AppendLine($"<p class='status-poor'>⚠️ 1D CHANNEL NETWORK - Only {dir}-direction channels.</p>");
            }
            else
                sb.AppendLine("<p>No channel network detected.</p>");

            sb.AppendLine("</div>");
        }

        #endregion

        #region Helpers

        private static float GetSurfaceAtScale(VdWAnalysisResults results, int cavityId, float scale)
        {
            if (results.CavityResults.TryGetValue(cavityId, out var snapshots))
            {
                var r = snapshots.FirstOrDefault(x => Math.Abs(x.VdWScale - scale) < 0.001f);
                if (r != null) return r.SurfaceArea;
            }
            return 0f;
        }

        private static string GetStatusBadge(bool value)
        {
            return value ? "<span class='status-good'>✅ YES</span>" : "<span class='status-poor'>❌ NO</span>";
        }

        private static string GetEmptyHtmlReport()
        {
            return @"<!DOCTYPE html>
<html>
<head><meta charset='UTF-8'><title>VDW Analysis Report</title>
<style>body{font-family:'Consolas',monospace;background:#1e1e1e;color:#d4d4d4;padding:20px;}
h1{color:#4ec9b0;}</style>
</head>
<body>
<h1>No results to report</h1>
<p>Please run VdW analysis first.</p>
</body>
</html>";
        }

        #endregion

        #region CSS Styles

        private static string GetHtmlStyles()
        {
            return @"
body {
    font-family: 'Segoe UI', 'Consolas', monospace;
    background: #1e1e1e;
    color: #d4d4d4;
    padding: 20px;
    max-width: 1400px;
    margin: 0 auto;
}
h1 {
    color: #4ec9b0;
    font-size: 28px;
    border-bottom: 2px solid #4ec9b0;
    padding-bottom: 10px;
}
h2 {
    color: #569cd6;
    font-size: 22px;
    margin-top: 30px;
    border-bottom: 1px solid #333;
    padding-bottom: 5px;
}
h3 {
    color: #9cdcfe;
    font-size: 18px;
    margin-top: 20px;
}
.timestamp {
    color: #808080;
    font-size: 12px;
    margin-bottom: 20px;
}
.section {
    background: #252525;
    border-radius: 8px;
    padding: 15px 20px;
    margin-bottom: 20px;
    border: 1px solid #333;
}
.info-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(250px, 1fr));
    gap: 8px;
}
.info-grid .label {
    color: #9cdcfe;
    font-weight: bold;
}
.info-grid .value {
    color: #b5cea8;
}
table {
    width: 100%;
    border-collapse: collapse;
    font-size: 13px;
    margin: 10px 0;
}
th {
    background: #2d2d2d;
    color: #4ec9b0;
    font-weight: bold;
    padding: 8px 10px;
    text-align: center;
    border: 1px solid #3d3d3d;
}
td {
    padding: 6px 10px;
    text-align: center;
    border: 1px solid #333;
}
tr:hover {
    background: #2a2a2a;
}
.status-good {
    color: #6a9955;
    font-weight: bold;
}
.status-fair {
    color: #dcdcaa;
    font-weight: bold;
}
.status-poor {
    color: #f44747;
    font-weight: bold;
}
hr {
    border: none;
    border-top: 1px solid #333;
    margin: 30px 0;
}
p {
    margin: 8px 0;
    line-height: 1.5;
}
";
        }

        #endregion
    }
}