// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Reciprocal lattice module: data (model |F|², SHELX .hkl), systematic absences, merging, statistics.

using System.Globalization;
using Tal.Core.PowderDiffraction;

namespace Tal.Reciprocal
{
    /// <summary>One measured reflection from a SHELX HKLF 4 file (F² and σ(F²)).</summary>
    public readonly struct HklObservation
    {
        public readonly int H, K, L;
        public readonly double I, Sigma;

        public HklObservation(int h, int k, int l, double i, double sigma)
        {
            H = h; K = k; L = l; I = i; Sigma = sigma;
        }
    }

    /// <summary>
    /// Reader of SHELX reflection files in HKLF 4 format: h k l F² σ(F²) [batch], fixed columns
    /// 3I4, 2F8.2, I4 (free format accepted as well). Reading stops at the 0 0 0 terminator.
    /// </summary>
    public static class HklFileReader
    {
        public static List<HklObservation> Read(string path, out int skippedLines)
        {
            var list = new List<HklObservation>();
            skippedLines = 0;

            foreach (string raw in File.ReadLines(path))
            {
                string line = raw.TrimEnd();
                if (line.Trim().Length == 0) continue;

                if (!TryParseFixed(line, out var obs) && !TryParseFree(line, out obs))
                {
                    skippedLines++;
                    continue;
                }

                if (obs.H == 0 && obs.K == 0 && obs.L == 0)
                    break;   // HKLF terminator

                list.Add(obs);
            }

            return list;
        }

        private static bool TryParseFixed(string line, out HklObservation obs)
        {
            obs = default;
            if (line.Length < 28) return false;

            if (!TryInt(line.Substring(0, 4), out int h) ||
                !TryInt(line.Substring(4, 4), out int k) ||
                !TryInt(line.Substring(8, 4), out int l) ||
                !TryDouble(line.Substring(12, 8), out double i) ||
                !TryDouble(line.Substring(20, 8), out double s))
                return false;

            obs = new HklObservation(h, k, l, i, s);
            return true;
        }

        private static bool TryParseFree(string line, out HklObservation obs)
        {
            obs = default;
            string[] p = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (p.Length < 5) return false;

            if (!TryInt(p[0], out int h) || !TryInt(p[1], out int k) || !TryInt(p[2], out int l) ||
                !TryDouble(p[3], out double i) || !TryDouble(p[4], out double s))
                return false;

            obs = new HklObservation(h, k, l, i, s);
            return true;
        }

        private static bool TryInt(string s, out int v) =>
            int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v);

        private static bool TryDouble(string s, out double v) =>
            double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    }

    /// <summary>A point h k l of the reciprocal lattice inside the resolution sphere.</summary>
    public sealed class ReciprocalReflection
    {
        public int H, K, L;

        /// <summary>Cartesian position g = h a* + k b* + l c* (Å⁻¹, same Cartesian frame as the structure).</summary>
        public double X, Y, Z;

        /// <summary>d* = |g| = 1/d (Å⁻¹).</summary>
        public double DStar;

        /// <summary>Systematically absent: some operation x' = Rx + t has hR = h and h·t not integer.</summary>
        public bool Absent;

        /// <summary>|F_calc| and I_calc = |F_calc|² from the model.</summary>
        public double Fcalc, Icalc;

        /// <summary>Observed F² and σ(F²) (merged or averaged) when an .hkl file is loaded.</summary>
        public bool HasObs;
        public double Iobs, SigmaObs;

        /// <summary>Number of measurements behind Iobs (after merging).</summary>
        public int NObs;

        /// <summary>Number of lattice points in the Laue orbit (multiplicity).</summary>
        public int Multiplicity;

        public double D => DStar > 0 ? 1.0 / DStar : double.PositiveInfinity;
        public double SinThetaOverLambda => 0.5 * DStar;
    }

    /// <summary>Snapshot of everything the calculation needs, taken from the Molecule on the UI thread.</summary>
    public sealed class ReciprocalLatticeInput
    {
        public string Name = "";
        public double[] A = new double[3], B = new double[3], C = new double[3];          // direct basis (Å)
        public double[] AStar = new double[3], BStar = new double[3], CStar = new double[3]; // reciprocal (Å⁻¹)
        public double[,] Q = new double[3, 3];                                              // reciprocal metric
        public List<(int[] R, double[] T)> Operations = new List<(int[] R, double[] T)>();
        public int[][] Laue = Array.Empty<int[]>();
        public List<double[]> CentringTranslations = new List<double[]>();
        public StructureFactorCalculator? StructureFactor;
        public string? StructureFactorError;

        /// <summary>
        /// Reads the cell, the symmetry operations and the atoms (the structure factor calculator is
        /// prepared here, on the calling thread). Returns null when the cell is unusable.
        /// </summary>
        public static ReciprocalLatticeInput? FromMolecule(Molecule molecule)
        {
            if (molecule == null) return null;

            if (!ReflectionGeometry.TryBuildReciprocalMetric(molecule.a, molecule.b, molecule.c,
                    molecule.alpha, molecule.beta, molecule.gamma, out double[,] q))
                return null;

            var input = new ReciprocalLatticeInput { Name = molecule.Name, Q = q };

            // direct basis in the program's Cartesian frame (a along x, b in the xy plane)
            input.A = ToArray(molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(1, 0, 0)));
            input.B = ToArray(molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(0, 1, 0)));
            input.C = ToArray(molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(0, 0, 1)));

            double v = Dot(input.A, Cross(input.B, input.C));
            if (!(Math.Abs(v) > 1e-9)) return null;
            input.AStar = Scale(Cross(input.B, input.C), 1.0 / v);
            input.BStar = Scale(Cross(input.C, input.A), 1.0 / v);
            input.CStar = Scale(Cross(input.A, input.B), 1.0 / v);

            // symmetry operations x' = R x + t (identity when the structure has none)
            var rotations = new List<int[]>();
            if (molecule.SymmetryOperations != null)
            {
                foreach (var op in molecule.SymmetryOperations)
                {
                    int[] r = new int[9];
                    double[] t = new double[3];
                    for (int axis = 0; axis < 3; axis++)
                    {
                        int p1 = op.pos1[axis], s1 = op.sign1[axis];
                        if (s1 != 0 && p1 >= 0 && p1 < 3) r[axis * 3 + p1] += s1;
                        int p2 = op.pos2[axis], s2 = op.sign2[axis];
                        if (s2 != 0 && p2 >= 0 && p2 < 3) r[axis * 3 + p2] += s2;
                        t[axis] = op.shift[axis];
                    }
                    input.Operations.Add((r, t));
                    rotations.Add(r);

                    if (IsIdentity(r) && !IsLatticeTranslation(t))
                        input.CentringTranslations.Add(t);
                }
            }
            if (input.Operations.Count == 0)
                input.Operations.Add((new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, new double[3]));

            input.Laue = ReflectionGeometry.BuildLaueGroup(rotations);

            try
            {
                var sf = new StructureFactorCalculator(molecule);
                sf.PrepareCell();
                input.StructureFactor = sf;
            }
            catch (Exception ex)
            {
                input.StructureFactorError = ex.Message;
            }

            return input;
        }

        private static bool IsIdentity(int[] r) =>
            r[0] == 1 && r[1] == 0 && r[2] == 0 && r[3] == 0 && r[4] == 1 && r[5] == 0 && r[6] == 0 && r[7] == 0 && r[8] == 1;

        private static bool IsLatticeTranslation(double[] t)
        {
            for (int i = 0; i < 3; i++)
                if (Math.Abs(t[i] - Math.Round(t[i])) > 1e-4) return false;
            return true;
        }

        internal static double[] ToArray(Microsoft.Xna.Framework.Vector3 v) => new double[] { v.X, v.Y, v.Z };
        internal static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        internal static double[] Cross(double[] a, double[] b) =>
            new[] { a[1] * b[2] - a[2] * b[1], a[2] * b[0] - a[0] * b[2], a[0] * b[1] - a[1] * b[0] };
        internal static double[] Scale(double[] a, double s) => new[] { a[0] * s, a[1] * s, a[2] * s };
    }

    /// <summary>Settings of one calculation.</summary>
    public sealed class ReciprocalLatticeOptions
    {
        /// <summary>Resolution limit d_min (Å); the sphere d* ≤ 1/d_min is filled.</summary>
        public double DMin = 1.0;

        /// <summary>Overall B (Å²) for atoms without U; atoms with U(iso/eq) use their own (as the powder pattern).</summary>
        public double OverallB = 0.5;

        /// <summary>Average symmetry-equivalent measurements (Laue group incl. Friedel pairs).</summary>
        public bool MergeEquivalents = true;

        /// <summary>After merging, show the merged value at every equivalent position, not only where it was measured.</summary>
        public bool FillEquivalents = true;

        public List<HklObservation>? Observations;
    }

    /// <summary>Result of a calculation (all positions in Å⁻¹).</summary>
    public sealed class ReciprocalLatticeResult
    {
        public List<ReciprocalReflection> Reflections = new List<ReciprocalReflection>();
        public double[] AStar = new double[3], BStar = new double[3], CStar = new double[3];
        public double DStarMax;
        public List<double[][]> BrillouinZoneFaces = new List<double[][]>();

        public bool HasModel, HasObs;
        public string? ModelError;

        public int LatticePoints, AbsentPoints, UniqueReflections;
        public int ObsRead, ObsUsed, ObsBeyondLimit, ObsUniqueMerged;
        public double Completeness;          // observed unique (not absent) / unique (not absent)
        public double MeanIOverSigma;
        public double Scale = 1.0;           // I_obs ≈ Scale · I_calc (weighted least squares)
        public int AbsenceViolations;        // absent reflections observed with I/σ > 3
        public List<string> AbsenceViolationList = new List<string>();

        public double MaxIcalc, MaxIobs;
    }

    public static class ReciprocalLatticeBuilder
    {
        /// <summary>Largest number of lattice points calculated at once (protects memory and the GPU).</summary>
        public const int MaxLatticePoints = 150000;

        /// <summary>Number of lattice points with d* ≤ 1/dMin (estimate from the cell volume, for the warning).</summary>
        public static double EstimateCount(ReciprocalLatticeInput input, double dMin)
        {
            double vStar = Math.Abs(ReciprocalLatticeInput.Dot(input.AStar,
                ReciprocalLatticeInput.Cross(input.BStar, input.CStar)));
            if (vStar <= 0) return 0;
            double r = 1.0 / dMin;
            return 4.0 / 3.0 * Math.PI * r * r * r / vStar;
        }

        public static ReciprocalLatticeResult Build(ReciprocalLatticeInput input, ReciprocalLatticeOptions opt,
                                                    CancellationToken token, Action<float>? progress = null,
                                                    double expectedPoints = 0)
        {
            var res = new ReciprocalLatticeResult
            {
                AStar = input.AStar, BStar = input.BStar, CStar = input.CStar,
                DStarMax = 1.0 / Math.Max(0.2, opt.DMin),
                HasModel = input.StructureFactor != null,
                ModelError = input.StructureFactorError
            };

            // ── lattice points inside the resolution sphere ──
            var index = new Dictionary<(int, int, int), int>();
            var fCache = new Dictionary<(int, int, int), double>();
            int visited = 0;

            foreach (var (h, k, l) in ReflectionGeometry.EnumerateLatticePoints(input.Q, 0.0, res.DStarMax))
            {
                if ((++visited & 0x3FF) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (expectedPoints > 0) progress?.Invoke((float)Math.Min(0.9, 0.9 * visited / expectedPoints));
                }
                if (res.Reflections.Count >= MaxLatticePoints)
                    throw new InvalidOperationException(
                        $"More than {MaxLatticePoints:N0} lattice points inside d_min = {opt.DMin:0.###} Å. " +
                        "Increase d_min (lower resolution).");

                double gx = h * input.AStar[0] + k * input.BStar[0] + l * input.CStar[0];
                double gy = h * input.AStar[1] + k * input.BStar[1] + l * input.CStar[1];
                double gz = h * input.AStar[2] + k * input.BStar[2] + l * input.CStar[2];

                var r = new ReciprocalReflection
                {
                    H = h, K = k, L = l, X = gx, Y = gy, Z = gz,
                    DStar = Math.Sqrt(ReflectionGeometry.DStarSquared(input.Q, h, k, l)),
                    Absent = IsSystematicallyAbsent(input.Operations, h, k, l)
                };

                var rep = Representative(input.Laue, h, k, l, out int mult);
                r.Multiplicity = mult;

                if (input.StructureFactor != null && !r.Absent)
                {
                    if (!fCache.TryGetValue(rep, out double f))
                    {
                        f = input.StructureFactor.CalculateAtS(rep.Item1, rep.Item2, rep.Item3,
                            r.SinThetaOverLambda, opt.OverallB, useAtomicU: true);
                        fCache[rep] = f;
                    }
                    r.Fcalc = f;
                    r.Icalc = f * f;
                }

                index[(h, k, l)] = res.Reflections.Count;
                res.Reflections.Add(r);
            }

            res.LatticePoints = res.Reflections.Count;
            var uniqueAll = new HashSet<(int, int, int)>();
            foreach (var r in res.Reflections)
            {
                if (r.Absent) { res.AbsentPoints++; continue; }
                uniqueAll.Add(Representative(input.Laue, r.H, r.K, r.L, out _));
                if (r.Icalc > res.MaxIcalc) res.MaxIcalc = r.Icalc;
            }
            res.UniqueReflections = uniqueAll.Count;

            // ── observations ──
            progress?.Invoke(0.9f);
            if (opt.Observations != null && opt.Observations.Count > 0)
                AddObservations(res, input, opt, index, token);
            progress?.Invoke(0.97f);

            // ── first Brillouin zone ──
            token.ThrowIfCancellationRequested();
            res.BrillouinZoneFaces = BrillouinZone.Build(input.AStar, input.BStar, input.CStar, input.Q,
                                                         input.CentringTranslations);
            return res;
        }

        private static void AddObservations(ReciprocalLatticeResult res, ReciprocalLatticeInput input,
            ReciprocalLatticeOptions opt, Dictionary<(int, int, int), int> index, CancellationToken token)
        {
            res.HasObs = true;
            res.ObsRead = opt.Observations!.Count;

            // group the measurements: by Laue orbit (merged) or by the exact index
            var groups = new Dictionary<(int, int, int), List<HklObservation>>();
            foreach (var o in opt.Observations)
            {
                double d2 = ReflectionGeometry.DStarSquared(input.Q, o.H, o.K, o.L);
                if (d2 > res.DStarMax * res.DStarMax * (1 + 1e-9)) { res.ObsBeyondLimit++; continue; }
                res.ObsUsed++;

                var key = opt.MergeEquivalents ? Representative(input.Laue, o.H, o.K, o.L, out _) : (o.H, o.K, o.L);
                if (!groups.TryGetValue(key, out var g)) groups[key] = g = new List<HklObservation>();
                g.Add(o);
            }

            token.ThrowIfCancellationRequested();

            var uniqueObserved = new HashSet<(int, int, int)>();
            double sumIoS = 0; int nIoS = 0;

            foreach (var kv in groups)
            {
                Average(kv.Value, out double iMean, out double sMean);

                // positions that get this value
                IEnumerable<(int, int, int)> targets;
                if (opt.MergeEquivalents && opt.FillEquivalents)
                    targets = Orbit(input.Laue, kv.Key.Item1, kv.Key.Item2, kv.Key.Item3);
                else if (opt.MergeEquivalents)
                    targets = kv.Value.Select(o => (o.H, o.K, o.L)).Distinct();
                else
                    targets = new[] { kv.Key };

                bool any = false;
                foreach (var t in targets)
                {
                    if (!index.TryGetValue(t, out int i)) continue;
                    var r = res.Reflections[i];
                    r.HasObs = true;
                    r.Iobs = iMean;
                    r.SigmaObs = sMean;
                    r.NObs = kv.Value.Count;
                    any = true;
                }
                if (!any) continue;

                var rep = Representative(input.Laue, kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, out _);
                bool absent = IsSystematicallyAbsent(input.Operations, kv.Key.Item1, kv.Key.Item2, kv.Key.Item3);
                if (!absent) uniqueObserved.Add(rep);

                if (sMean > 0)
                {
                    double ios = iMean / sMean;
                    sumIoS += ios; nIoS++;
                    if (absent && ios > 3.0)
                    {
                        res.AbsenceViolations++;
                        if (res.AbsenceViolationList.Count < 50)
                            res.AbsenceViolationList.Add(string.Format(CultureInfo.InvariantCulture,
                                "{0} {1} {2}: I = {3:0.##}, σ = {4:0.##}, I/σ = {5:0.#}",
                                kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, iMean, sMean, ios));
                    }
                }

                if (iMean > res.MaxIobs) res.MaxIobs = iMean;
            }

            res.ObsUniqueMerged = groups.Count;
            res.Completeness = res.UniqueReflections > 0 ? (double)uniqueObserved.Count / res.UniqueReflections : 0;
            res.MeanIOverSigma = nIoS > 0 ? sumIoS / nIoS : 0;

            // scale I_obs ≈ k · I_calc, weights 1/σ², over present reflections with a model value
            if (res.HasModel)
            {
                double num = 0, den = 0;
                foreach (var r in res.Reflections)
                {
                    if (!r.HasObs || r.Absent || r.Icalc <= 0) continue;
                    double w = r.SigmaObs > 0 ? 1.0 / (r.SigmaObs * r.SigmaObs) : 1.0;
                    num += w * r.Iobs * r.Icalc;
                    den += w * r.Icalc * r.Icalc;
                }
                if (den > 0) res.Scale = num / den;
            }
        }

        /// <summary>
        /// Weighted mean of F² (weights 1/σ²) and its σ = 1/√Σw; when some σ ≤ 0, the plain mean and
        /// σ = √(mean σ²)/√n.
        /// </summary>
        private static void Average(List<HklObservation> g, out double mean, out double sigma)
        {
            bool allPositive = g.All(o => o.Sigma > 0);
            if (allPositive)
            {
                double sw = 0, swi = 0;
                foreach (var o in g)
                {
                    double w = 1.0 / (o.Sigma * o.Sigma);
                    sw += w; swi += w * o.I;
                }
                mean = swi / sw;
                sigma = 1.0 / Math.Sqrt(sw);
            }
            else
            {
                mean = g.Average(o => o.I);
                double ms = g.Average(o => o.Sigma * o.Sigma);
                sigma = Math.Sqrt(Math.Max(0, ms)) / Math.Sqrt(g.Count);
            }
        }

        /// <summary>
        /// F(h) = 0 for every structure when an operation x' = R x + t maps h onto itself (h·R = h,
        /// h as a row vector) and h·t is not an integer. Centring translations (R = 1) are included.
        /// </summary>
        public static bool IsSystematicallyAbsent(List<(int[] R, double[] T)> ops, int h, int k, int l)
        {
            foreach (var (r, t) in ops)
            {
                int h2 = h * r[0] + k * r[3] + l * r[6];
                int k2 = h * r[1] + k * r[4] + l * r[7];
                int l2 = h * r[2] + k * r[5] + l * r[8];
                if (h2 != h || k2 != k || l2 != l) continue;

                double phase = h * t[0] + k * t[1] + l * t[2];
                if (Math.Abs(phase - Math.Round(phase)) > 1e-4) return true;
            }
            return false;
        }

        /// <summary>Lexicographically largest member of the Laue orbit of h k l, and the orbit size.</summary>
        public static (int, int, int) Representative(int[][] laue, int h, int k, int l, out int multiplicity)
        {
            var best = (h, k, l);
            var orbit = new HashSet<(int, int, int)>();
            foreach (var r in laue)
            {
                var e = (h * r[0] + k * r[3] + l * r[6], h * r[1] + k * r[4] + l * r[7], h * r[2] + k * r[5] + l * r[8]);
                orbit.Add(e);
                if (e.Item1 > best.Item1 || (e.Item1 == best.Item1 &&
                    (e.Item2 > best.Item2 || (e.Item2 == best.Item2 && e.Item3 > best.Item3))))
                    best = e;
            }
            multiplicity = orbit.Count;
            return best;
        }

        public static IEnumerable<(int, int, int)> Orbit(int[][] laue, int h, int k, int l)
        {
            var orbit = new HashSet<(int, int, int)>();
            foreach (var r in laue)
                orbit.Add((h * r[0] + k * r[3] + l * r[6], h * r[1] + k * r[4] + l * r[7], h * r[2] + k * r[5] + l * r[8]));
            return orbit;
        }
    }

    /// <summary>
    /// First Brillouin zone = Wigner–Seitz cell of the reciprocal lattice of the primitive lattice:
    /// all points closer to the origin than to any other reciprocal lattice point, i.e. the intersection
    /// of the half-spaces x·g ≤ |g|²/2. Lattice points that violate a centring condition are not points
    /// of that lattice and are left out (F-centred direct cell → truncated octahedron, I → rhombic
    /// dodecahedron).
    /// </summary>
    public static class BrillouinZone
    {
        public static List<double[][]> Build(double[] aStar, double[] bStar, double[] cStar, double[,] q,
                                             List<double[]> centring)
        {
            var planes = new List<(double[] N, double D)>();
            void AddPlane(int h, int k, int l)
            {
                if (h == 0 && k == 0 && l == 0) return;
                foreach (var t in centring)
                {
                    double ph = h * t[0] + k * t[1] + l * t[2];
                    if (Math.Abs(ph - Math.Round(ph)) > 1e-4) return;
                }
                double[] g =
                {
                    h * aStar[0] + k * bStar[0] + l * cStar[0],
                    h * aStar[1] + k * bStar[1] + l * cStar[1],
                    h * aStar[2] + k * bStar[2] + l * cStar[2]
                };
                planes.Add((g, 0.5 * ReciprocalLatticeInput.Dot(g, g)));
            }

            // first pass: |h|,|k|,|l| ≤ 2
            for (int h = -2; h <= 2; h++)
                for (int k = -2; k <= 2; k++)
                    for (int l = -2; l <= 2; l++)
                        AddPlane(h, k, l);
            if (planes.Count == 0) return new List<double[][]>();

            double box = planes.Max(x => Math.Sqrt(2.0 * x.D));
            var faces = Box(box);
            foreach (var pl in planes.OrderBy(x => x.D)) faces = Clip(faces, pl.N, pl.D);

            // second pass: every lattice vector that can still cut the cell, |g| ≤ 2ρ
            double rho = 0;
            foreach (var f in faces) foreach (var v in f) rho = Math.Max(rho, Math.Sqrt(ReciprocalLatticeInput.Dot(v, v)));

            planes.Clear();
            foreach (var (h, k, l) in ReflectionGeometry.EnumerateLatticePoints(q, 0.0, 2.0 * rho * (1 + 1e-9)))
                AddPlane(h, k, l);
            foreach (var pl in planes.OrderBy(x => x.D)) faces = Clip(faces, pl.N, pl.D);

            return faces.Where(f => f.Length >= 3).ToList();
        }

        private static List<double[][]> Box(double r)
        {
            double[][] v = new double[8][];
            int n = 0;
            foreach (int x in new[] { -1, 1 })
                foreach (int y in new[] { -1, 1 })
                    foreach (int z in new[] { -1, 1 })
                        v[n++] = new[] { x * r, y * r, z * r };
            int[][] idx = { new[] { 0, 1, 3, 2 }, new[] { 4, 6, 7, 5 }, new[] { 0, 4, 5, 1 },
                            new[] { 2, 3, 7, 6 }, new[] { 0, 2, 6, 4 }, new[] { 1, 5, 7, 3 } };
            return idx.Select(f => f.Select(i => v[i]).ToArray()).ToList();
        }

        /// <summary>Keeps the part with x·n ≤ d (Sutherland–Hodgman per face, plus the cap polygon).</summary>
        private static List<double[][]> Clip(List<double[][]> faces, double[] n, double d)
        {
            const double eps = 1e-9;

            bool cuts = false;
            foreach (var f in faces)
                foreach (var p in f)
                    if (ReciprocalLatticeInput.Dot(p, n) - d > eps) { cuts = true; break; }
            if (!cuts) return faces;

            var result = new List<double[][]>();
            var cap = new List<double[]>();

            foreach (var f in faces)
            {
                var outPoly = new List<double[]>();
                int m = f.Length;
                for (int i = 0; i < m; i++)
                {
                    double[] p = f[i], q = f[(i + 1) % m];
                    double sp = ReciprocalLatticeInput.Dot(p, n) - d;
                    double sq = ReciprocalLatticeInput.Dot(q, n) - d;

                    if (sp <= eps) outPoly.Add(p);
                    if ((sp < -eps && sq > eps) || (sp > eps && sq < -eps))
                    {
                        double t = sp / (sp - sq);
                        var x = new[] { p[0] + (q[0] - p[0]) * t, p[1] + (q[1] - p[1]) * t, p[2] + (q[2] - p[2]) * t };
                        outPoly.Add(x);
                        cap.Add(x);
                    }
                    else if (Math.Abs(sp) <= eps)
                    {
                        cap.Add(p);
                    }
                }
                if (outPoly.Count >= 3) result.Add(outPoly.ToArray());
            }

            // cap face: distinct points ordered around their centroid in the plane
            var pts = new List<double[]>();
            foreach (var p in cap)
            {
                bool dup = false;
                foreach (var e in pts)
                {
                    double dx = p[0] - e[0], dy = p[1] - e[1], dz = p[2] - e[2];
                    if (dx * dx + dy * dy + dz * dz < 1e-14) { dup = true; break; }
                }
                if (!dup) pts.Add(p);
            }

            if (pts.Count >= 3)
            {
                double[] c = new double[3];
                foreach (var p in pts) { c[0] += p[0]; c[1] += p[1]; c[2] += p[2]; }
                c = ReciprocalLatticeInput.Scale(c, 1.0 / pts.Count);

                double[] u = { pts[0][0] - c[0], pts[0][1] - c[1], pts[0][2] - c[2] };
                double ul = Math.Sqrt(ReciprocalLatticeInput.Dot(u, u));
                if (ul > 0)
                {
                    u = ReciprocalLatticeInput.Scale(u, 1.0 / ul);
                    double[] w = ReciprocalLatticeInput.Cross(n, u);
                    double wl = Math.Sqrt(ReciprocalLatticeInput.Dot(w, w));
                    w = ReciprocalLatticeInput.Scale(w, 1.0 / wl);

                    pts.Sort((p1, p2) =>
                    {
                        double[] d1 = { p1[0] - c[0], p1[1] - c[1], p1[2] - c[2] };
                        double[] d2 = { p2[0] - c[0], p2[1] - c[1], p2[2] - c[2] };
                        double a1 = Math.Atan2(ReciprocalLatticeInput.Dot(d1, w), ReciprocalLatticeInput.Dot(d1, u));
                        double a2 = Math.Atan2(ReciprocalLatticeInput.Dot(d2, w), ReciprocalLatticeInput.Dot(d2, u));
                        return a1.CompareTo(a2);
                    });
                    result.Add(pts.ToArray());
                }
            }

            return result;
        }
    }
}
