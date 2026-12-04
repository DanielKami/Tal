// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Lattice module: search for missed symmetry (ADDSYM-like) and comparison of two cells.

using System.Globalization;
using System.Text;

namespace Tal.Lattice
{
    public sealed class MissedSymmetryOptions
    {
        /// <summary>An atom is matched when an atom of the same element lies within this distance (Å).</summary>
        public double DistanceTolerance = 0.30;

        /// <summary>Fraction of the atoms that must be matched for an operation to count.</summary>
        public double MinFraction = 0.90;

        /// <summary>Tolerance of the lattice (metric) symmetry, degrees.</summary>
        public double MetricToleranceDeg = 1.0;

        public bool IncludeHydrogens;
    }

    public sealed class FoundOperation
    {
        public int[] W = Mat.IdentityInt();
        public double[] T = new double[3];
        public double Fraction, MaxDev, RmsDev;
        public bool InCurrentGroup;
        public string Kind => PointGroups.Kind(W);
        public string Text => Mat.FormatOperation(W, T);
    }

    public sealed class MissedSymmetryResult
    {
        public CellInfo Cell = new CellInfo();
        public ReducedCellResult? Reduced;
        public int AtomCount;
        public string ReferenceElement = "";
        public List<FoundOperation> Found = new List<FoundOperation>();
        public List<(int[] R, double[] T)> CurrentNotFound = new List<(int[] R, double[] T)>();
        public int CurrentOrder;
        public string CurrentPointGroup = "", FoundPointGroup = "";
        public List<double[]> NewTranslations = new List<double[]>();
        public string? Identified;
        public double[]? OriginShift;
        public string? Error;
    }

    public static class MissedSymmetry
    {
        /// <summary>Copies the cell and the atoms of the unit cell (UI thread).</summary>
        public static (CellInfo Cell, List<(int Z, double[] F)> Atoms, int SkippedDisorder) Snapshot(Molecule molecule, string name, bool includeH)
        {
            var cell = CellInfo.FromMolecule(molecule, name);
            var asym = new List<(int Z, double[] F)>();
            int skipped = 0;
            foreach (var a in molecule.AsymmetricPart)
            {
                if (a.AtomicNumber <= 0) continue;
                if (a.AtomicNumber == 1 && !includeH) continue;
                if (Math.Abs(a.disorder_group) >= 2) { skipped++; continue; }
                asym.Add((a.AtomicNumber, new double[] { a.x, a.y, a.z }));
            }

            var atoms = new List<(int Z, double[] F)>();
            foreach (var (z, f) in asym)
            {
                var images = new List<double[]>();
                foreach (var (r, t) in cell.Ops)
                {
                    var g = Fold(Add(Mat.Mul(r, f), t));
                    if (images.Any(h => CartDistance(cell.M, g, h) < 0.1)) continue;
                    images.Add(g);
                }
                foreach (var g in images) atoms.Add((z, g));
            }
            return (cell, atoms, skipped);
        }

        public static MissedSymmetryResult Search(CellInfo cell, List<(int Z, double[] F)> atoms, MissedSymmetryOptions opt,
                                                  CancellationToken token, Action<float>? progress = null)
        {
            var res = new MissedSymmetryResult { Cell = cell, AtomCount = atoms.Count, CurrentOrder = cell.Ops.Count };
            if (atoms.Count == 0) { res.Error = "No atoms to test."; return res; }

            res.Reduced = LatticeTools.Reduce(cell, opt.MetricToleranceDeg);
            var lattice = res.Reduced.LatticeOps.Select(x => x.W).ToList();
            if (!lattice.Any(Mat.IsIdentity)) lattice.Insert(0, Mat.IdentityInt());
            // identity first, then by kind, for a readable list
            lattice = lattice.OrderBy(w => Mat.IsIdentity(w) ? 0 : 1).ThenBy(w => PointGroups.Kind(w), StringComparer.Ordinal).ToList();

            var grid = new CellGrid(cell.M, atoms);

            // reference atom: rarest element (heaviest on a tie)
            int zRef = atoms.GroupBy(a => a.Z).OrderBy(g => g.Count()).ThenByDescending(g => g.Key).First().Key;
            res.ReferenceElement = ElementTable.GetSymbol(zRef, "Z" + zRef);
            var refAtom = atoms.First(a => a.Z == zRef).F;
            var sameElement = atoms.Where(a => a.Z == zRef).Select(a => a.F).ToList();

            int wDone = 0;
            foreach (var w in lattice)
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke((float)wDone++ / lattice.Count);
                var tried = new List<double[]>();
                foreach (var y in sameElement)
                {
                    var t = Fold(Sub(y, Mat.Mul(w, refAtom)));
                    if (tried.Any(e => Mat.SameModLattice(e, t, 0.01))) continue;
                    tried.Add(t);

                    var test = grid.Test(w, t, opt.DistanceTolerance, opt.MinFraction);
                    if (test == null) continue;

                    // refine the translation (mean displacement of the matched atoms) and test again
                    var tr = Fold(Add(t, test.Value.MeanShift));
                    var final = grid.Test(w, tr, opt.DistanceTolerance, opt.MinFraction) ?? test.Value;
                    if (res.Found.Any(f => f.W.SequenceEqual(w) && Mat.SameModLattice(f.T, tr, 0.02))) continue;
                    res.Found.Add(new FoundOperation
                    {
                        W = w,
                        T = Snap(tr),
                        Fraction = final.Fraction,
                        MaxDev = final.MaxDev,
                        RmsDev = final.RmsDev
                    });
                }
            }

            // compare with the current space group
            foreach (var f in res.Found)
                f.InCurrentGroup = cell.Ops.Any(o => o.R.SequenceEqual(f.W) && Mat.SameModLattice(o.T, f.T, 0.03));
            foreach (var o in cell.Ops)
                if (!res.Found.Any(f => o.R.SequenceEqual(f.W) && Mat.SameModLattice(o.T, f.T, 0.03)))
                    res.CurrentNotFound.Add(o);

            res.CurrentPointGroup = PointGroups.Name(cell.Ops.Select(o => o.R));
            res.FoundPointGroup = PointGroups.Name(res.Found.Select(f => f.W));
            foreach (var f in res.Found)
                if (Mat.IsIdentity(f.W) && !f.InCurrentGroup && !Mat.SameModLattice(f.T, new double[3], 0.02))
                    res.NewTranslations.Add(f.T);

            token.ThrowIfCancellationRequested();
            Identify(res);
            return res;
        }

        /// <summary>
        /// Finds a space group in TAL's table whose operations, in the current cell and after an origin shift
        /// p (grid of 1/24), equal the found operations: w_found ≡ w_table − (1 − W)·p (mod 1).
        /// </summary>
        private static void Identify(MissedSymmetryResult res)
        {
            var found = res.Found;
            if (found.Count == 0) return;
            var rotKeys = found.Select(f => string.Join(",", f.W)).OrderBy(x => x, StringComparer.Ordinal).ToList();

            foreach (var entry in SymmetryElements.SymmetryOperations)
            {
                if (entry.Length < 5 || !int.TryParse(entry[0], out int number) || number < 1) continue;
                var opStrings = entry.Skip(4).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
                if (opStrings.Count != found.Count) continue;

                List<(int[] R, double[] T)> table;
                try
                {
                    table = opStrings.Select(s => Mat.FromReadSymm(SymmetryElements.RetriveTransformation(s))).ToList();
                }
                catch
                {
                    continue;
                }
                var tabKeys = table.Select(o => string.Join(",", o.R)).OrderBy(x => x, StringComparer.Ordinal).ToList();
                if (!tabKeys.SequenceEqual(rotKeys)) continue;

                const int grid = 24;
                for (int i = 0; i < grid; i++)
                    for (int j = 0; j < grid; j++)
                        for (int k = 0; k < grid; k++)
                        {
                            double[] p = { i / (double)grid, j / (double)grid, k / (double)grid };
                            if (Matches(table, found, p))
                            {
                                res.Identified = $"{entry[2]} (No. {number}" + (entry[3] != "0" ? $", setting {entry[3]}" : "") + ")";
                                res.OriginShift = p;
                                return;
                            }
                        }
            }
        }

        private static bool Matches(List<(int[] R, double[] T)> table, List<FoundOperation> found, double[] p)
        {
            var used = new bool[found.Count];
            foreach (var (r, t) in table)
            {
                // target = t − (1 − R) p
                var rp = Mat.Mul(r, p);
                double[] target = { t[0] - (p[0] - rp[0]), t[1] - (p[1] - rp[1]), t[2] - (p[2] - rp[2]) };
                int hit = -1;
                for (int k = 0; k < found.Count; k++)
                {
                    if (used[k] || !found[k].W.SequenceEqual(r)) continue;
                    if (Mat.SameModLattice(found[k].T, target, 0.03)) { hit = k; break; }
                }
                if (hit < 0) return false;
                used[hit] = true;
            }
            return true;
        }

        /// <summary>Name of a set of centring translations (P, A, B, C, I, F, R) or null.</summary>
        public static string? CentringName(List<double[]> translations)
        {
            bool Has(double x, double y, double z) => translations.Any(t => Mat.SameModLattice(t, new[] { x, y, z }, 0.02));
            int n = translations.Count;
            if (n == 1 && Has(0, 0.5, 0.5)) return "A";
            if (n == 1 && Has(0.5, 0, 0.5)) return "B";
            if (n == 1 && Has(0.5, 0.5, 0)) return "C";
            if (n == 1 && Has(0.5, 0.5, 0.5)) return "I";
            if (n == 3 && Has(0, 0.5, 0.5) && Has(0.5, 0, 0.5) && Has(0.5, 0.5, 0)) return "F";
            if (n == 2 && Has(2.0 / 3, 1.0 / 3, 1.0 / 3) && Has(1.0 / 3, 2.0 / 3, 2.0 / 3)) return "R (obverse)";
            if (n == 2 && Has(1.0 / 3, 2.0 / 3, 1.0 / 3) && Has(2.0 / 3, 1.0 / 3, 2.0 / 3)) return "R (reverse)";
            return null;
        }

        public static string FormatReport(MissedSymmetryResult r, MissedSymmetryOptions opt, int skippedDisorder)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("Missed-symmetry search (ADDSYM-like, TAL)");
            sb.AppendLine($"Structure: {r.Cell.Name}" + (r.Cell.SpaceGroup.Length > 0 ? $"   space group {r.Cell.SpaceGroup}" : "") +
                          $" ({r.CurrentOrder} operations in the cell, point group {r.CurrentPointGroup})");
            if (r.Error != null) { sb.AppendLine(r.Error); return sb.ToString(); }

            sb.AppendLine(string.Format(inv, "Atoms tested: {0} {1}atoms of the unit cell{2}; reference element {3}",
                r.AtomCount, opt.IncludeHydrogens ? "" : "non-H ", skippedDisorder > 0 ? $" ({skippedDisorder} atoms of disorder parts ≥ 2 left out)" : "",
                r.ReferenceElement));
            sb.AppendLine(string.Format(inv, "Tolerances: distance {0:0.00} Å, at least {1:0} % of the atoms, lattice metric {2:0.0#}°",
                opt.DistanceTolerance, 100 * opt.MinFraction, opt.MetricToleranceDeg));
            if (r.Reduced != null)
                sb.AppendLine($"Lattice: holohedry {r.Reduced.Holohedry} ({PointGroups.CrystalSystem(r.Reduced.Holohedry)}), " +
                              $"{r.Reduced.LatticeOps.Count} lattice operations compatible with the cell");
            sb.AppendLine();

            sb.AppendLine($"Operations that map the structure onto itself: {r.Found.Count}");
            sb.AppendLine($"  {"Operation",-28} {"Kind",-5} {"Match",6} {"Max dev",8} {"RMS dev",8}  Current group");
            foreach (var f in r.Found.OrderBy(op => op.InCurrentGroup ? 0 : 1))
                sb.AppendLine(string.Format(inv, "  {0,-28} {1,-5} {2,5:0}% {3,8:0.000} {4,8:0.000}  {5}",
                    f.Text, f.Kind, 100 * f.Fraction, f.MaxDev, f.RmsDev, f.InCurrentGroup ? "yes" : "NEW"));
            sb.AppendLine();

            if (r.CurrentNotFound.Count > 0)
            {
                sb.AppendLine($"Warning: {r.CurrentNotFound.Count} operation(s) of the current group are not satisfied within the tolerances:");
                foreach (var (rr, t) in r.CurrentNotFound) sb.AppendLine("  " + Mat.FormatOperation(rr, t));
                sb.AppendLine("(disorder left out, wrong atoms or too strict tolerances)");
                sb.AppendLine();
            }

            int extra = r.Found.Count(f => !f.InCurrentGroup);
            if (extra == 0)
            {
                sb.AppendLine("RESULT: no missed symmetry within the tolerances.");
            }
            else
            {
                sb.AppendLine($"RESULT: {extra} additional operation(s) — possible MISSED SYMMETRY.");
                sb.AppendLine($"Point group of the found operations: {r.FoundPointGroup} ({PointGroups.CrystalSystem(r.FoundPointGroup)}); " +
                              $"current: {r.CurrentPointGroup}.");
                if (r.NewTranslations.Count > 0)
                {
                    var all = r.Found.Where(f => Mat.IsIdentity(f.W) && !Mat.SameModLattice(f.T, new double[3], 0.02)).Select(f => f.T).ToList();
                    string? c = CentringName(all);
                    sb.AppendLine("Additional lattice translation(s): " + string.Join("; ", r.NewTranslations.Select(Mat.FormatVector)) +
                                  (c != null ? $" → {c}-centred lattice" : " → the cell is a supercell (or pseudo-translation)"));
                }
                if (r.Identified != null)
                    sb.AppendLine($"The found operations are those of {r.Identified} in this cell, origin shifted by {Mat.FormatVector(r.OriginShift!)}.");
                else
                    sb.AppendLine("The found operations do not form a tabulated space-group setting in this cell (a transformation of the cell, " +
                                  "e.g. to the conventional cell of the new lattice, is needed to name the group).");
                bool pseudo = r.Found.Any(f => !f.InCurrentGroup && (f.Fraction < 0.999 || f.MaxDev > 0.1));
                if (pseudo)
                    sb.AppendLine("Some new operations match only part of the atoms or with deviations above 0.1 Å: pseudo-symmetry rather than exact symmetry.");
                sb.AppendLine();
                sb.AppendLine("Check before changing the space group: refine the structure in the higher group (SHELXL) or confirm with");
                sb.AppendLine("PLATON ADDSYM; Calculate → Transform space group... changes between settings of one group.");
            }
            return sb.ToString();
        }

        #region Helpers

        internal static double[] Fold(double[] f) => f.Select(x => x - Math.Floor(x)).ToArray();
        private static double[] Add(double[] a, double[] b) => new[] { a[0] + b[0], a[1] + b[1], a[2] + b[2] };
        private static double[] Sub(double[] a, double[] b) => new[] { a[0] - b[0], a[1] - b[1], a[2] - b[2] };

        private static double[] Snap(double[] t) => t.Select(x =>
        {
            double v = Math.Round(x * 24) / 24;
            double s = Math.Abs(v - x) < 0.01 ? v : x;
            return s - Math.Floor(s + 1e-9);
        }).ToArray();

        internal static double CartDistance(double[,] m, double[] f, double[] g)
        {
            double[] d = { f[0] - g[0], f[1] - g[1], f[2] - g[2] };
            for (int i = 0; i < 3; i++) d[i] -= Math.Round(d[i]);
            return Mat.Norm(Mat.Mul(m, d));
        }

        #endregion
    }

    /// <summary>Bins of the unit cell for the nearest same-element atom under periodic boundary conditions.</summary>
    internal sealed class CellGrid
    {
        private readonly double[,] _m;
        private readonly int[] _n = new int[3];
        private readonly Dictionary<int, List<int>>[] _bins;
        private readonly List<(int Z, double[] F)> _atoms;
        private readonly int[] _order;

        public CellGrid(double[,] m, List<(int Z, double[] F)> atoms)
        {
            _m = m;
            _atoms = atoms;
            var inv = Mat.Inverse(m);
            for (int i = 0; i < 3; i++)
            {
                double spacing = 1.0 / Math.Sqrt(inv[i, 0] * inv[i, 0] + inv[i, 1] * inv[i, 1] + inv[i, 2] * inv[i, 2]);
                _n[i] = Math.Max(1, (int)(spacing / 1.25));
            }
            _bins = new Dictionary<int, List<int>>[_n[0] * _n[1] * _n[2]];
            for (int a = 0; a < atoms.Count; a++)
            {
                int b = Bin(atoms[a].F);
                _bins[b] ??= new Dictionary<int, List<int>>();
                if (!_bins[b].TryGetValue(atoms[a].Z, out var l)) _bins[b][atoms[a].Z] = l = new List<int>();
                l.Add(a);
            }
            // a fixed pseudo-random order, so that wrong operations are rejected early
            var rng = new Random(12345);
            _order = Enumerable.Range(0, atoms.Count).OrderBy(_ => rng.Next()).ToArray();
        }

        private int Bin(double[] f)
        {
            int x = Index(f[0], 0), y = Index(f[1], 1), z = Index(f[2], 2);
            return (x * _n[1] + y) * _n[2] + z;
        }

        private int Index(double v, int axis)
        {
            double u = v - Math.Floor(v);
            int k = (int)(u * _n[axis]);
            return Math.Min(k, _n[axis] - 1);
        }

        /// <summary>Distance (Å) to the nearest atom of element z, and the fractional displacement to it.</summary>
        private (double D, double[] Shift) Nearest(double[] f, int z)
        {
            int bx = Index(f[0], 0), by = Index(f[1], 1), bz = Index(f[2], 2);
            double best = double.MaxValue;
            double[] shift = new double[3];
            var seen = new HashSet<int>();
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                    for (int dz = -1; dz <= 1; dz++)
                    {
                        int x = ((bx + dx) % _n[0] + _n[0]) % _n[0];
                        int y = ((by + dy) % _n[1] + _n[1]) % _n[1];
                        int zz = ((bz + dz) % _n[2] + _n[2]) % _n[2];
                        int b = (x * _n[1] + y) * _n[2] + zz;
                        if (!seen.Add(b)) continue;
                        var dict = _bins[b];
                        if (dict == null || !dict.TryGetValue(z, out var list)) continue;
                        foreach (int a in list)
                        {
                            var g = _atoms[a].F;
                            double[] d = { g[0] - f[0], g[1] - f[1], g[2] - f[2] };
                            for (int i = 0; i < 3; i++) d[i] -= Math.Round(d[i]);
                            double dist = Mat.Norm(Mat.Mul(_m, d));
                            if (dist < best) { best = dist; shift = d; }
                        }
                    }
            return (best, shift);
        }

        /// <summary>
        /// Applies x' = W x + t to every atom and counts the atoms with a same-element partner within
        /// <paramref name="tol"/>. Null when fewer than <paramref name="minFraction"/> match (early exit).
        /// </summary>
        public (double Fraction, double MaxDev, double RmsDev, double[] MeanShift)? Test(int[] w, double[] t, double tol, double minFraction)
        {
            int n = _atoms.Count;
            int allowedMisses = (int)Math.Floor((1 - minFraction) * n + 1e-9);
            int misses = 0, ok = 0;
            double max = 0, sum2 = 0;
            double[] mean = new double[3];

            foreach (int a in _order)
            {
                var x = Mat.Mul(w, _atoms[a].F);
                double[] f = { x[0] + t[0], x[1] + t[1], x[2] + t[2] };
                var (d, shift) = Nearest(f, _atoms[a].Z);
                if (d <= tol)
                {
                    ok++;
                    max = Math.Max(max, d);
                    sum2 += d * d;
                    for (int i = 0; i < 3; i++) mean[i] += shift[i];
                }
                else if (++misses > allowedMisses)
                {
                    return null;
                }
            }
            if (ok == 0) return null;
            for (int i = 0; i < 3; i++) mean[i] /= ok;
            return ((double)ok / n, max, Math.Sqrt(sum2 / ok), mean);
        }
    }

    /// <summary>Comparison of two lattices through their Niggli cells.</summary>
    public static class CellComparison
    {
        public static string Compare(CellInfo a, CellInfo b, double lengthTolPercent, double angleTolDeg)
        {
            var inv = CultureInfo.InvariantCulture;
            var ra = LatticeTools.Reduce(a, 1.0);
            var rb = LatticeTools.Reduce(b, 1.0);
            var sb = new StringBuilder();
            sb.AppendLine("Cell comparison (TAL)");
            sb.AppendLine($"A: {a.Name}" + (a.SpaceGroup.Length > 0 ? $"   {a.SpaceGroup}" : ""));
            sb.AppendLine($"B: {b.Name}" + (b.SpaceGroup.Length > 0 ? $"   {b.SpaceGroup}" : ""));
            sb.AppendLine();
            sb.AppendLine("Current cell A:  " + LatticeTools.FormatCell(a.Metric) + string.Format(inv, "  V = {0:0.00} Å³", a.Volume));
            sb.AppendLine("Current cell B:  " + LatticeTools.FormatCell(b.Metric) + string.Format(inv, "  V = {0:0.00} Å³", b.Volume));
            sb.AppendLine("Niggli cell A:   " + LatticeTools.FormatCell(ra.G) + $"  ({ra.Holohedry})");
            sb.AppendLine("Niggli cell B:   " + LatticeTools.FormatCell(rb.G) + $"  ({rb.Holohedry})");

            double va = Math.Sqrt(Mat.Det(ra.G)), vb = Math.Sqrt(Mat.Det(rb.G));
            var pa = LatticeTools.CellParameters(ra.G);
            var pbp = LatticeTools.CellParameters(rb.G);
            sb.AppendLine(string.Format(inv, "Primitive volumes: A {0:0.00} Å³, B {1:0.00} Å³ (B/A = {2:0.000})", va, vb, vb / va));
            sb.AppendLine(string.Format(inv, "Niggli differences B − A: Δa {0:+0.000;-0.000} Å, Δb {1:+0.000;-0.000} Å, Δc {2:+0.000;-0.000} Å, " +
                "Δα {3:+0.00;-0.00}°, Δβ {4:+0.00;-0.00}°, Δγ {5:+0.00;-0.00}°",
                pbp[0] - pa[0], pbp[1] - pa[1], pbp[2] - pa[2], pbp[3] - pa[3], pbp[4] - pa[4], pbp[5] - pa[5]));
            sb.AppendLine();

            // the smaller primitive cell is X; the basis of the larger one (Y) is sought among the lattice vectors of X
            bool aSmaller = va <= vb;
            var (x, rx, y, ry) = aSmaller ? (a, ra, b, rb) : (b, rb, a, ra);
            double ratio = Math.Max(va, vb) / Math.Min(va, vb);
            int n = (int)Math.Round(ratio);
            if (n < 1 || n > 8 || Math.Abs(ratio - n) > 0.03 * n + 3 * lengthTolPercent / 100.0 * n)
            {
                sb.AppendLine(string.Format(inv, "RESULT: the volume ratio {0:0.000} is not close to an integer — the lattices are not related " +
                                                 "(different phases, or a strongly different temperature/pressure).", ratio));
                return sb.ToString();
            }

            var mx = Mat.Mul(x.M, rx.P);   // Cartesian Niggli basis of X
            var my = Mat.Mul(y.M, ry.P);
            double[][] yv = Enumerable.Range(0, 3).Select(c => new[] { my[0, c], my[1, c], my[2, c] }).ToArray();
            double[] yl = yv.Select(Mat.Norm).ToArray();

            int kmax = n == 1 ? 2 : 4;
            var cand = new List<(int[] K, double[] V, double L)>[3];
            for (int i = 0; i < 3; i++) cand[i] = new List<(int[], double[], double)>();
            for (int h = -kmax; h <= kmax; h++)
                for (int k = -kmax; k <= kmax; k++)
                    for (int l = -kmax; l <= kmax; l++)
                    {
                        if (h == 0 && k == 0 && l == 0) continue;
                        var v = Mat.Mul(mx, new double[] { h, k, l });
                        double len = Mat.Norm(v);
                        for (int i = 0; i < 3; i++)
                            if (Math.Abs(len - yl[i]) <= lengthTolPercent / 100.0 * yl[i])
                                cand[i].Add((new[] { h, k, l }, v, len));
                    }

            double Angle(double[] p, double[] q) =>
                Math.Acos(Math.Clamp((p[0] * q[0] + p[1] * q[1] + p[2] * q[2]) / (Mat.Norm(p) * Mat.Norm(q)), -1, 1)) * 180 / Math.PI;
            double[] yAng = { Angle(yv[1], yv[2]), Angle(yv[0], yv[2]), Angle(yv[0], yv[1]) };

            (double Score, int[][] K, double LenDev, double AngDev)? best = null;
            foreach (var c0 in cand[0])
                foreach (var c1 in cand[1])
                {
                    double g = Math.Abs(Angle(c0.V, c1.V) - yAng[2]);
                    if (g > angleTolDeg) continue;
                    foreach (var c2 in cand[2])
                    {
                        double al = Math.Abs(Angle(c1.V, c2.V) - yAng[0]);
                        double be = Math.Abs(Angle(c0.V, c2.V) - yAng[1]);
                        if (al > angleTolDeg || be > angleTolDeg) continue;
                        int det = c0.K[0] * (c1.K[1] * c2.K[2] - c1.K[2] * c2.K[1])
                                - c1.K[0] * (c0.K[1] * c2.K[2] - c0.K[2] * c2.K[1])
                                + c2.K[0] * (c0.K[1] * c1.K[2] - c0.K[2] * c1.K[1]);
                        if (det != n) continue;   // same handedness, volume ratio n
                        double lenDev = new[] { (c0.L - yl[0]) / yl[0], (c1.L - yl[1]) / yl[1], (c2.L - yl[2]) / yl[2] }.Max(v => Math.Abs(v)) * 100;
                        double angDev = Math.Max(g, Math.Max(al, be));
                        double score = lenDev / Math.Max(1e-9, lengthTolPercent) + angDev / Math.Max(1e-9, angleTolDeg);
                        if (best == null || score < best.Value.Score)
                            best = (score, new[] { c0.K, c1.K, c2.K }, lenDev, angDev);
                    }
                }

            if (best == null)
            {
                sb.AppendLine(n == 1
                    ? "RESULT: the primitive volumes agree, but no common lattice was found within the tolerances — different lattices (e.g. polymorphs)."
                    : $"RESULT: volume ratio ≈ {n}, but the larger cell is not a supercell of the smaller one within the tolerances.");
                return sb.ToString();
            }

            var kk = best.Value.K;
            // Y Niggli basis in X Niggli coordinates (columns), then Y current basis in X current coordinates:
            // T = P_x · K · P_y⁻¹
            var kmat = new double[3, 3];
            for (int col = 0; col < 3; col++)
                for (int row = 0; row < 3; row++) kmat[row, col] = kk[col][row];
            var t = Mat.Mul(Mat.Mul(rx.P, kmat), Mat.Inverse(ry.P));
            string xs = aSmaller ? "A" : "B", ys = aSmaller ? "B" : "A";

            if (n == 1)
                sb.AppendLine(string.Format(inv, "RESULT: SAME LATTICE within the tolerances (largest deviation {0:0.00} % in length, {1:0.00}° in angle).",
                    best.Value.LenDev, best.Value.AngDev));
            else
                sb.AppendLine(string.Format(inv, "RESULT: the lattice of {0} is a {1}-fold SUPERLATTICE of {2} (largest deviation {3:0.00} %, {4:0.00}°).",
                    ys, n, xs, best.Value.LenDev, best.Value.AngDev));
            sb.AppendLine($"Cell of {ys} in the axes of {xs} (current cells):");
            string[] names = { "a", "b", "c" };
            for (int col = 0; col < 3; col++)
                sb.AppendLine($"  {names[col]}({ys}) = " + Mat.FormatCombination(t[0, col], t[1, col], t[2, col], "a" + xs, "b" + xs, "c" + xs));
            sb.AppendLine("Transformation matrix (rows): " + Mat.FormatMatrixRows(Mat.Transpose(t)));
            sb.AppendLine();
            sb.AppendLine("The same lattice does not mean the same structure: compare the packing (Calculate → Compare Structures).");
            return sb.ToString();
        }
    }
}
