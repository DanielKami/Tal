// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Lattice module: Niggli reduction, primitive cell, metric (lattice) symmetry, point groups.

using System.Globalization;
using System.Text;

namespace Tal.Lattice
{
    /// <summary>Cell of a structure: fractional → Cartesian matrix, symmetry operations, centring translations.</summary>
    public sealed class CellInfo
    {
        public string Name = "";
        public double[,] M = new double[3, 3];                 // columns a, b, c (Å)
        public List<(int[] R, double[] T)> Ops = new List<(int[] R, double[] T)>();
        public List<double[]> Centring = new List<double[]>(); // pure translations (R = 1, t ∉ Z³)
        public string SpaceGroup = "";

        public static CellInfo FromMolecule(Molecule molecule, string name)
        {
            var c = new CellInfo { Name = name };
            var a = molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(1, 0, 0));
            var b = molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(0, 1, 0));
            var cc = molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(0, 0, 1));
            double[][] cols = { new double[] { a.X, a.Y, a.Z }, new double[] { b.X, b.Y, b.Z }, new double[] { cc.X, cc.Y, cc.Z } };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    c.M[i, j] = cols[j][i];
            if (!(Math.Abs(Mat.Det(c.M)) > 1e-6))
                throw new InvalidOperationException("The unit cell of " + name + " is not valid.");

            if (molecule.SymmetryOperations != null)
                foreach (var op in molecule.SymmetryOperations)
                    c.Ops.Add(Mat.FromReadSymm(op));
            if (c.Ops.Count == 0) c.Ops.Add((Mat.IdentityInt(), new double[3]));

            foreach (var (r, t) in c.Ops)
            {
                if (!Mat.IsIdentity(r)) continue;
                double[] f = t.Select(x => x - Math.Floor(x + 1e-6)).ToArray();
                if (f.All(x => Math.Abs(x) < 1e-4 || Math.Abs(x - 1) < 1e-4)) continue;
                if (c.Centring.Any(e => Mat.SameModLattice(e, f, 1e-4))) continue;
                c.Centring.Add(f);
            }

            c.SpaceGroup = molecule.SpaceGroupName ?? "";
            return c;
        }

        public double[,] Metric => Mat.Mul(Mat.Transpose(M), M);
        public double Volume => Math.Abs(Mat.Det(M));
    }

    /// <summary>Niggli reduction (Křivý &amp; Gruber 1976, with the ε tests of Grosse-Kunstleve, Sauter &amp; Adams 2004).</summary>
    public static class NiggliReduction
    {
        /// <summary>
        /// Reduces the metric G of a primitive basis. P (integer, det +1) holds the reduced basis vectors as
        /// columns in the input basis: G_reduced = Pᵀ G P. False when the iteration does not converge.
        /// </summary>
        public static bool Reduce(double[,] g, out double[,] reduced, out int[,] p, double relativeEpsilon = 1e-5)
        {
            double A = g[0, 0], B = g[1, 1], C = g[2, 2];
            double xi = 2 * g[1, 2], eta = 2 * g[0, 2], zeta = 2 * g[0, 1];
            double v = Math.Sqrt(Math.Abs(Mat.Det(g)));
            double eps = relativeEpsilon * Math.Pow(v, 2.0 / 3.0);
            var P = new int[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
            int Sgn(double x) => x > eps ? 1 : x < -eps ? -1 : 0;
            void Apply(int[,] m) => P = Mat.Mul(P, m);

            bool converged = false;
            for (int it = 0; it < 10000; it++)
            {
                // N1
                if (A > B + eps || (Math.Abs(A - B) <= eps && Math.Abs(xi) > Math.Abs(eta) + eps))
                {
                    (A, B) = (B, A); (xi, eta) = (eta, xi);
                    Apply(new[,] { { 0, -1, 0 }, { -1, 0, 0 }, { 0, 0, -1 } });
                }
                // N2
                if (B > C + eps || (Math.Abs(B - C) <= eps && Math.Abs(eta) > Math.Abs(zeta) + eps))
                {
                    (B, C) = (C, B); (eta, zeta) = (zeta, eta);
                    Apply(new[,] { { -1, 0, 0 }, { 0, 0, -1 }, { 0, -1, 0 } });
                    continue;
                }
                // N3 / N4
                int l = Sgn(xi), m = Sgn(eta), n = Sgn(zeta);
                if (l * m * n == 1)
                {
                    Apply(new[,] { { l == -1 ? -1 : 1, 0, 0 }, { 0, m == -1 ? -1 : 1, 0 }, { 0, 0, n == -1 ? -1 : 1 } });
                    xi = Math.Abs(xi); eta = Math.Abs(eta); zeta = Math.Abs(zeta);
                }
                else
                {
                    int i = 1, j = 1, k = 1, zero = -1;
                    if (l == 1) i = -1; else if (l == 0) zero = 0;
                    if (m == 1) j = -1; else if (m == 0) zero = 1;
                    if (n == 1) k = -1; else if (n == 0) zero = 2;
                    if (i * j * k < 0)
                    {
                        if (zero == 0) i = -1;
                        else if (zero == 1) j = -1;
                        else if (zero == 2) k = -1;
                    }
                    Apply(new[,] { { i, 0, 0 }, { 0, j, 0 }, { 0, 0, k } });
                    xi = -Math.Abs(xi); eta = -Math.Abs(eta); zeta = -Math.Abs(zeta);
                }
                // N5
                if (Math.Abs(xi) > B + eps || (Math.Abs(xi - B) <= eps && 2 * eta < zeta - eps) || (Math.Abs(xi + B) <= eps && zeta < -eps))
                {
                    int s = xi > 0 ? 1 : -1;
                    C = B + C - s * xi; eta -= s * zeta; xi -= 2 * s * B;
                    Apply(new[,] { { 1, 0, 0 }, { 0, 1, -s }, { 0, 0, 1 } });
                    continue;
                }
                // N6
                if (Math.Abs(eta) > A + eps || (Math.Abs(eta - A) <= eps && 2 * xi < zeta - eps) || (Math.Abs(eta + A) <= eps && zeta < -eps))
                {
                    int s = eta > 0 ? 1 : -1;
                    C = A + C - s * eta; xi -= s * zeta; eta -= 2 * s * A;
                    Apply(new[,] { { 1, 0, -s }, { 0, 1, 0 }, { 0, 0, 1 } });
                    continue;
                }
                // N7
                if (Math.Abs(zeta) > A + eps || (Math.Abs(zeta - A) <= eps && 2 * xi < eta - eps) || (Math.Abs(zeta + A) <= eps && eta < -eps))
                {
                    int s = zeta > 0 ? 1 : -1;
                    B = A + B - s * zeta; xi -= s * eta; zeta -= 2 * s * A;
                    Apply(new[,] { { 1, -s, 0 }, { 0, 1, 0 }, { 0, 0, 1 } });
                    continue;
                }
                // N8
                double sum = xi + eta + zeta + A + B;
                if (sum < -eps || (Math.Abs(sum) <= eps && 2 * (A + eta) + zeta > eps))
                {
                    C = A + B + C + xi + eta + zeta; xi = 2 * B + xi + zeta; eta = 2 * A + eta + zeta;
                    Apply(new[,] { { 1, 0, 1 }, { 0, 1, 1 }, { 0, 0, 1 } });
                    continue;
                }
                converged = true;
                break;
            }

            reduced = new double[,] { { A, zeta / 2, eta / 2 }, { zeta / 2, B, xi / 2 }, { eta / 2, xi / 2, C } };
            p = P;
            return converged;
        }
    }

    /// <summary>Reduced cell of a structure and the lattice (metric) symmetry.</summary>
    public sealed class ReducedCellResult
    {
        public double[,] PrimitiveP = new double[3, 3];   // primitive basis in the current cell (columns)
        public double[,] P = new double[3, 3];            // Niggli basis in the current cell (columns)
        public double[,] G = new double[3, 3];            // Niggli metric
        public int LatticePointsPerCell = 1;
        public List<(int[] W, double DeviationDeg)> LatticeOps = new();   // in the current basis
        public string Holohedry = "";
        public bool Converged = true;
    }

    public static class LatticeTools
    {
        /// <summary>
        /// Primitive basis of the lattice (cell vectors and centring translations): the shortest independent
        /// lattice vectors with det = 1 / (lattice points per cell). Columns in fractional coordinates of the cell.
        /// </summary>
        public static double[,] PrimitiveBasis(CellInfo cell)
        {
            int points = 1 + cell.Centring.Count;
            if (points == 1) return Mat.Identity();
            double target = 1.0 / points;

            var cand = new List<double[]>();
            var shifts = new List<double[]> { new double[3] };
            shifts.AddRange(cell.Centring);
            foreach (var t in shifts)
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                        for (int k = -1; k <= 1; k++)
                        {
                            double[] v = { t[0] + i, t[1] + j, t[2] + k };
                            if (v.All(x => Math.Abs(x) < 1e-9)) continue;
                            cand.Add(v);
                        }
            cand = cand.OrderBy(v => Mat.Norm(Mat.Mul(cell.M, v))).ToList();

            for (int a = 0; a < cand.Count; a++)
                for (int b = a + 1; b < cand.Count; b++)
                    for (int c = b + 1; c < cand.Count; c++)
                    {
                        var p = Mat.FromColumns(cand[a], cand[b], cand[c]);
                        double d = Mat.Det(p);
                        if (Math.Abs(Math.Abs(d) - target) > 1e-6) continue;
                        if (d < 0) for (int r = 0; r < 3; r++) p[r, 2] = -p[r, 2];
                        return p;
                    }
            return Mat.Identity();
        }

        /// <summary>Niggli-reduced cell of the lattice and its metric symmetry (tolerance in degrees).</summary>
        public static ReducedCellResult Reduce(CellInfo cell, double toleranceDeg)
        {
            var res = new ReducedCellResult { LatticePointsPerCell = 1 + cell.Centring.Count };
            res.PrimitiveP = PrimitiveBasis(cell);
            var mp = Mat.Mul(cell.M, res.PrimitiveP);
            res.Converged = NiggliReduction.Reduce(Mat.Mul(Mat.Transpose(mp), mp), out var g, out int[,] pn);
            res.G = g;
            res.P = Mat.Mul(res.PrimitiveP, Mat.ToDouble(pn));
            res.LatticeOps = LatticeSymmetry(cell.M, res.P, toleranceDeg);
            res.Holohedry = PointGroups.Name(res.LatticeOps.Select(x => x.W));
            return res;
        }

        /// <summary>
        /// Lattice point-group operations within the tolerance: integer matrices with elements −1, 0, 1 in the
        /// Niggli basis that keep the metric (|RᵀR − 1| ≤ 2 sin δ for the Cartesian R), returned in the current
        /// basis (only those that are integer there).
        /// </summary>
        public static List<(int[] W, double DeviationDeg)> LatticeSymmetry(double[,] m, double[,] p, double toleranceDeg)
        {
            var mr = Mat.Mul(m, p);
            var mrInv = Mat.Inverse(mr);
            var pInv = Mat.Inverse(p);
            double limit = 2 * Math.Sin(toleranceDeg * Math.PI / 180.0);
            var list = new List<(int[], double)>();
            var w = new double[3, 3];
            int[] e = new int[9];

            for (int code = 0; code < 19683; code++)
            {
                int x = code;
                for (int i = 0; i < 9; i++) { e[i] = x % 3 - 1; x /= 3; }
                for (int i = 0; i < 9; i++) w[i / 3, i % 3] = e[i];
                double det = Mat.Det(w);
                if (Math.Abs(Math.Abs(det) - 1) > 1e-9) continue;

                var rc = Mat.Mul(Mat.Mul(mr, w), mrInv);
                var d = Mat.Mul(Mat.Transpose(rc), rc);
                double dev = 0;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        dev = Math.Max(dev, Math.Abs(d[i, j] - (i == j ? 1 : 0)));
                if (dev > limit) continue;

                var wc = Mat.Mul(Mat.Mul(p, w), pInv);
                int[] wi = new int[9];
                bool integer = true;
                for (int i = 0; i < 9 && integer; i++)
                {
                    double v = wc[i / 3, i % 3];
                    wi[i] = (int)Math.Round(v);
                    if (Math.Abs(v - wi[i]) > 1e-6) integer = false;
                }
                if (!integer) continue;
                list.Add((wi, Math.Asin(Math.Min(1.0, dev / 2)) * 180.0 / Math.PI));
            }
            return list;
        }

        /// <summary>Direction [uvw] (current basis) of a proper 2-fold, or of the normal of a mirror.</summary>
        public static int[] AxisDirection(int[] w)
        {
            // proper 2-fold: the columns of W + 1 are parallel to the axis; mirror (det −1): the columns of W − 1
            // are parallel to the normal. Both are W + det·1.
            int det = Mat.DetInt(w);
            int[] best = { 0, 0, 0 };
            for (int col = 0; col < 3; col++)
            {
                int[] v = { w[col] + det * (col == 0 ? 1 : 0), w[3 + col] + det * (col == 1 ? 1 : 0), w[6 + col] + det * (col == 2 ? 1 : 0) };
                if (v.Any(x => x != 0)) { best = v; break; }
            }
            int g = Math.Abs(best[0]);
            g = Gcd(g, Math.Abs(best[1]));
            g = Gcd(g, Math.Abs(best[2]));
            if (g > 1) best = best.Select(x => x / g).ToArray();
            int first = best.FirstOrDefault(x => x != 0);
            if (first < 0) best = best.Select(x => -x).ToArray();
            return best;
        }

        private static int Gcd(int a, int b) { while (b != 0) { (a, b) = (b, a % b); } return a; }

        public static string FormatCell(double[,] g)
        {
            double a = Math.Sqrt(g[0, 0]), b = Math.Sqrt(g[1, 1]), c = Math.Sqrt(g[2, 2]);
            double al = Math.Acos(Math.Clamp(g[1, 2] / (b * c), -1, 1)) * 180 / Math.PI;
            double be = Math.Acos(Math.Clamp(g[0, 2] / (a * c), -1, 1)) * 180 / Math.PI;
            double ga = Math.Acos(Math.Clamp(g[0, 1] / (a * b), -1, 1)) * 180 / Math.PI;
            return string.Format(CultureInfo.InvariantCulture,
                "a = {0:0.0000}  b = {1:0.0000}  c = {2:0.0000} Å   α = {3:0.000}  β = {4:0.000}  γ = {5:0.000}°", a, b, c, al, be, ga);
        }

        public static double[] CellParameters(double[,] g)
        {
            double a = Math.Sqrt(g[0, 0]), b = Math.Sqrt(g[1, 1]), c = Math.Sqrt(g[2, 2]);
            return new[]
            {
                a, b, c,
                Math.Acos(Math.Clamp(g[1, 2] / (b * c), -1, 1)) * 180 / Math.PI,
                Math.Acos(Math.Clamp(g[0, 2] / (a * c), -1, 1)) * 180 / Math.PI,
                Math.Acos(Math.Clamp(g[0, 1] / (a * b), -1, 1)) * 180 / Math.PI
            };
        }

        /// <summary>Reduced-cell report: current, primitive and Niggli cell, transformation, lattice symmetry.</summary>
        public static string FormatReport(CellInfo cell, ReducedCellResult r, double toleranceDeg)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("Reduced cell and lattice symmetry (TAL)");
            sb.AppendLine("Structure: " + cell.Name + (cell.SpaceGroup.Length > 0 ? "   space group " + cell.SpaceGroup : ""));
            sb.AppendLine();
            sb.AppendLine("Current cell:   " + FormatCell(cell.Metric) + string.Format(inv, "   V = {0:0.00} Å³", cell.Volume));
            if (r.LatticePointsPerCell > 1)
            {
                sb.AppendLine(string.Format(inv, "Centred cell: {0} lattice points per cell; centring vectors: {1}", r.LatticePointsPerCell,
                    string.Join("; ", cell.Centring.Select(Mat.FormatVector))));
            }
            var gr = r.G;
            sb.AppendLine("Niggli cell:    " + FormatCell(gr) + string.Format(inv, "   V = {0:0.00} Å³", Math.Sqrt(Math.Abs(Mat.Det(gr)))));
            sb.AppendLine(string.Format(inv, "Niggli form:    A = {0:0.0000}  B = {1:0.0000}  C = {2:0.0000}  ξ = {3:0.0000}  η = {4:0.0000}  ζ = {5:0.0000} Å²",
                gr[0, 0], gr[1, 1], gr[2, 2], 2 * gr[1, 2], 2 * gr[0, 2], 2 * gr[0, 1]));
            if (!r.Converged) sb.AppendLine("Warning: the reduction did not converge (cell at a numerical boundary).");
            sb.AppendLine();
            sb.AppendLine("Niggli basis in the current cell (a′ b′ c′ as combinations of a, b, c):");
            string[] names = { "a′", "b′", "c′" };
            for (int col = 0; col < 3; col++)
                sb.AppendLine("  " + names[col] + " = " + Mat.FormatCombination(r.P[0, col], r.P[1, col], r.P[2, col], "a", "b", "c"));
            sb.AppendLine("Transformation matrix (rows = a′, b′, c′): " + Mat.FormatMatrixRows(Mat.Transpose(r.P)));
            sb.AppendLine();

            sb.AppendLine(string.Format(inv, "Lattice (metric) symmetry, tolerance {0:0.0#}°: {1} operations, holohedry {2} ({3})",
                toleranceDeg, r.LatticeOps.Count, r.Holohedry, PointGroups.CrystalSystem(r.Holohedry)));
            var twofolds = r.LatticeOps.Where(o => Mat.DetInt(o.W) == 1 && Mat.TraceInt(o.W) == -1).ToList();
            if (twofolds.Count > 0)
            {
                sb.AppendLine("Two-fold axes of the lattice (direction in the current cell, metric deviation):");
                foreach (var (w, dev) in twofolds.OrderBy(o => o.DeviationDeg))
                {
                    var u = AxisDirection(w);
                    sb.AppendLine(string.Format(inv, "  [{0} {1} {2}]   {3:0.00}°", u[0], u[1], u[2], dev));
                }
            }
            sb.AppendLine();
            sb.AppendLine("The holohedry is the highest point group the lattice allows; the space group may be lower.");
            sb.AppendLine("A larger holohedry than the crystal system of the space group (or a two-fold axis with a small");
            sb.AppendLine("deviation not used by the space group) is a hint of missed symmetry or of pseudo-symmetry.");
            return sb.ToString();
        }
    }

    /// <summary>Crystallographic point groups from the numbers of operations of each kind.</summary>
    public static class PointGroups
    {
        /// <summary>"1", "2", "3", "4", "6" (proper rotations) or "-1", "m", "-3", "-4", "-6" (improper).</summary>
        public static string Kind(int[] w)
        {
            int det = Mat.DetInt(w), tr = Mat.TraceInt(w);
            if (det == 1)
                return tr switch { 3 => "1", -1 => "2", 0 => "3", 1 => "4", 2 => "6", _ => "?" };
            return tr switch { -3 => "-1", 1 => "m", 0 => "-3", -1 => "-4", -2 => "-6", _ => "?" };
        }

        private static readonly (string Name, string Signature)[] Table =
        {
            ("1", "1:1"), ("-1", "-1:1 1:1"), ("2", "1:1 2:1"), ("m", "1:1 m:1"), ("2/m", "-1:1 1:1 2:1 m:1"),
            ("222", "1:1 2:3"), ("mm2", "1:1 2:1 m:2"), ("mmm", "-1:1 1:1 2:3 m:3"),
            ("4", "1:1 2:1 4:2"), ("-4", "-4:2 1:1 2:1"), ("4/m", "-1:1 -4:2 1:1 2:1 4:2 m:1"),
            ("422", "1:1 2:5 4:2"), ("4mm", "1:1 2:1 4:2 m:4"), ("-42m", "-4:2 1:1 2:3 m:2"),
            ("4/mmm", "-1:1 -4:2 1:1 2:5 4:2 m:5"),
            ("3", "1:1 3:2"), ("-3", "-1:1 -3:2 1:1 3:2"), ("32", "1:1 2:3 3:2"), ("3m", "1:1 3:2 m:3"),
            ("-3m", "-1:1 -3:2 1:1 2:3 3:2 m:3"),
            ("6", "1:1 2:1 3:2 6:2"), ("-6", "-6:2 1:1 3:2 m:1"), ("6/m", "-1:1 -3:2 -6:2 1:1 2:1 3:2 6:2 m:1"),
            ("622", "1:1 2:7 3:2 6:2"), ("6mm", "1:1 2:1 3:2 6:2 m:6"), ("-6m2", "-6:2 1:1 2:3 3:2 m:4"),
            ("6/mmm", "-1:1 -3:2 -6:2 1:1 2:7 3:2 6:2 m:7"),
            ("23", "1:1 2:3 3:8"), ("m-3", "-1:1 -3:8 1:1 2:3 3:8 m:3"), ("432", "1:1 2:9 3:8 4:6"),
            ("-43m", "-4:6 1:1 2:3 3:8 m:6"), ("m-3m", "-1:1 -3:8 -4:6 1:1 2:9 3:8 4:6 m:9")
        };

        /// <summary>Point-group symbol of a set of rotation parts (duplicates counted once); "?" when none fits.</summary>
        public static string Name(IEnumerable<int[]> rotations)
        {
            var unique = new List<int[]>();
            foreach (var w in rotations)
                if (!unique.Any(u => u.SequenceEqual(w))) unique.Add(w);
            string sig = string.Join(" ", unique.GroupBy(Kind).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => g.Key + ":" + g.Count()));
            foreach (var (name, s) in Table)
                if (s == sig) return name;
            return "?";
        }

        public static string CrystalSystem(string pointGroup) => pointGroup switch
        {
            "1" or "-1" => "triclinic",
            "2" or "m" or "2/m" => "monoclinic",
            "222" or "mm2" or "mmm" => "orthorhombic",
            "4" or "-4" or "4/m" or "422" or "4mm" or "-42m" or "4/mmm" => "tetragonal",
            "3" or "-3" or "32" or "3m" or "-3m" => "trigonal",
            "6" or "-6" or "6/m" or "622" or "6mm" or "-6m2" or "6/mmm" => "hexagonal",
            "23" or "m-3" or "432" or "-43m" or "m-3m" => "cubic",
            _ => "unknown"
        };
    }

    /// <summary>Small 3×3 matrix helpers.</summary>
    internal static class Mat
    {
        public static double[,] Identity() => new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        public static int[] IdentityInt() => new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };

        public static bool IsIdentity(int[] r) => r.SequenceEqual(IdentityInt());

        public static (int[] R, double[] T) FromReadSymm(SymmetryElements.ReadSymm op)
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
            return (r, t);
        }

        public static double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
          - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
          + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

        public static int DetInt(int[] w) =>
            w[0] * (w[4] * w[8] - w[5] * w[7]) - w[1] * (w[3] * w[8] - w[5] * w[6]) + w[2] * (w[3] * w[7] - w[4] * w[6]);

        public static int TraceInt(int[] w) => w[0] + w[4] + w[8];

        public static double[,] Mul(double[,] a, double[,] b)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
            return r;
        }

        public static int[,] Mul(int[,] a, int[,] b)
        {
            var r = new int[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[i, j] = a[i, 0] * b[0, j] + a[i, 1] * b[1, j] + a[i, 2] * b[2, j];
            return r;
        }

        public static double[] Mul(double[,] a, double[] v) => new[]
        {
            a[0, 0] * v[0] + a[0, 1] * v[1] + a[0, 2] * v[2],
            a[1, 0] * v[0] + a[1, 1] * v[1] + a[1, 2] * v[2],
            a[2, 0] * v[0] + a[2, 1] * v[1] + a[2, 2] * v[2]
        };

        public static double[] Mul(int[] w, double[] v) => new[]
        {
            w[0] * v[0] + w[1] * v[1] + w[2] * v[2],
            w[3] * v[0] + w[4] * v[1] + w[5] * v[2],
            w[6] * v[0] + w[7] * v[1] + w[8] * v[2]
        };

        public static double[,] Transpose(double[,] a)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) r[i, j] = a[j, i];
            return r;
        }

        public static double[,] Inverse(double[,] m)
        {
            double det = Det(m);
            var inv = new double[3, 3];
            inv[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det;
            inv[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det;
            inv[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det;
            inv[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det;
            inv[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det;
            inv[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det;
            inv[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det;
            inv[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det;
            inv[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det;
            return inv;
        }

        public static double[,] ToDouble(int[,] a)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++) r[i, j] = a[i, j];
            return r;
        }

        public static double[,] FromColumns(double[] a, double[] b, double[] c)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++) { r[i, 0] = a[i]; r[i, 1] = b[i]; r[i, 2] = c[i]; }
            return r;
        }

        public static double Norm(double[] v) => Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);

        public static bool SameModLattice(double[] a, double[] b, double tol)
        {
            for (int i = 0; i < 3; i++)
            {
                double d = a[i] - b[i];
                if (Math.Abs(d - Math.Round(d)) > tol) return false;
            }
            return true;
        }

        public static string Fraction(double v)
        {
            if (Math.Abs(v) < 1e-6) return "0";
            foreach (int den in new[] { 1, 2, 3, 4, 6, 8, 12 })
            {
                double num = v * den;
                if (Math.Abs(num - Math.Round(num)) < 1e-4)
                {
                    int n = (int)Math.Round(num);
                    return den == 1 ? n.ToString(CultureInfo.InvariantCulture) : $"{n}/{den}";
                }
            }
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        public static string FormatVector(double[] v) => "(" + string.Join(", ", v.Select(Fraction)) + ")";

        /// <summary>"a + b − 2c", "1/2a + 1/2b".</summary>
        public static string FormatCombination(double x, double y, double z, string a, string b, string c)
        {
            var sb = new StringBuilder();
            foreach (var (k, name) in new[] { (x, a), (y, b), (z, c) })
            {
                if (Math.Abs(k) < 1e-6) continue;
                string f = Fraction(Math.Abs(k));
                if (sb.Length > 0) sb.Append(k < 0 ? " − " : " + ");
                else if (k < 0) sb.Append('−');
                sb.Append(f == "1" ? name : f + name);
            }
            return sb.Length > 0 ? sb.ToString() : "0";
        }

        public static string FormatMatrixRows(double[,] m) =>
            "(" + string.Join(" / ", Enumerable.Range(0, 3).Select(i => string.Join(" ", Enumerable.Range(0, 3).Select(j => Fraction(m[i, j]))))) + ")";

        /// <summary>"-x+1/2, y, -z" for x' = W x + w.</summary>
        public static string FormatOperation(int[] r, double[] t)
        {
            string[] xyz = { "x", "y", "z" };
            var parts = new string[3];
            for (int i = 0; i < 3; i++)
            {
                var sb = new StringBuilder();
                for (int j = 0; j < 3; j++)
                {
                    int c = r[i * 3 + j];
                    if (c == 0) continue;
                    if (c > 0 && sb.Length > 0) sb.Append('+');
                    if (c < 0) sb.Append('-');
                    if (Math.Abs(c) != 1) sb.Append(Math.Abs(c).ToString(CultureInfo.InvariantCulture));
                    sb.Append(xyz[j]);
                }
                double v = t[i] - Math.Floor(t[i] + 1e-6);
                if (Math.Abs(v) > 1e-4 && Math.Abs(v - 1) > 1e-4)
                {
                    string f = Fraction(v);
                    if (sb.Length > 0) sb.Append('+');
                    sb.Append(f);
                }
                parts[i] = sb.Length > 0 ? sb.ToString() : "0";
            }
            return string.Join(", ", parts);
        }
    }
}
