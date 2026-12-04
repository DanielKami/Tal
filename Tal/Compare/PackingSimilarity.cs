// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Structure comparison module: crystal packing similarity (COMPACK-like cluster comparison).

using System.Globalization;
using System.Text;

namespace Tal.Compare
{
    #region Crystal model

    /// <summary>One kind of molecule in a crystal (non-hydrogen atoms), with its reference geometry.</summary>
    public sealed class PackingMoleculeType
    {
        public int Index;
        public int[] Z = Array.Empty<int>();
        public string[] Names = Array.Empty<string>();

        /// <summary>Contiguous (unwrapped) fractional coordinates of the reference copy.</summary>
        public double[][] Frac = Array.Empty<double[]>();

        public int[][] Adjacency = Array.Empty<int[]>();
        public int CountInCell;
        public string Formula = "";

        public int AtomCount => Z.Length;
        public string Label => $"#{Index + 1}: {Formula} ({CountInCell} in the cell)";
    }

    /// <summary>One molecule of the crystal: a symmetry copy of a molecule type (atom order as the type).</summary>
    public sealed class PackingMolecule
    {
        public int Type;
        public double[][] X = Array.Empty<double[]>();   // Cartesian (Å)
        public double[] Centroid = new double[3];
        public int Operation;
        public int[] Translation = new int[3];
        public double Distance;                          // centroid distance from the central molecule
        public string Symmetry = "";
    }

    /// <summary>
    /// Snapshot of a structure for packing comparison: cell, symmetry operations and the ordered
    /// non-hydrogen atoms of the asymmetric unit. <see cref="Build"/> finds the molecules.
    /// </summary>
    public sealed class PackingCrystal
    {
        public string Name = "";
        public double[,] M = new double[3, 3];            // fractional → Cartesian, columns a, b, c
        public double[,] MInv = new double[3, 3];
        public List<(int[] R, double[] T)> Ops = new List<(int[] R, double[] T)>();
        public List<PackingMoleculeType> Types = new List<PackingMoleculeType>();
        public int SkippedDisorderAtoms;

        private readonly List<(int Z, string Name, double[] F)> _asym = new List<(int, string, double[])>();
        private readonly List<List<double[]>> _baseCopies = new List<List<double[]>>();   // per type: centroids in the cell
        private readonly List<List<(int Op, double[][] F)>> _baseFrac = new List<List<(int, double[][])>>();

        /// <summary>Copies what is needed from the molecule (call on the UI thread).</summary>
        public static PackingCrystal FromMolecule(Molecule molecule, string name)
        {
            var c = new PackingCrystal { Name = name };

            var a = molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(1, 0, 0));
            var b = molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(0, 1, 0));
            var cc = molecule.FracToCart(new Microsoft.Xna.Framework.Vector3(0, 0, 1));
            double[][] cols = { new double[] { a.X, a.Y, a.Z }, new double[] { b.X, b.Y, b.Z }, new double[] { cc.X, cc.Y, cc.Z } };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    c.M[i, j] = cols[j][i];
            if (!Geometry.Invert3(c.M, c.MInv))
                throw new InvalidOperationException("The unit cell of " + name + " is not valid.");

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
                    c.Ops.Add((r, t));
                }
            }
            if (c.Ops.Count == 0)
                c.Ops.Add((new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, new double[3]));

            foreach (var atom in molecule.AsymmetricPart)
            {
                if (atom.AtomicNumber <= 1) continue;                     // H and D ignored
                if (Math.Abs(atom.disorder_group) >= 2) { c.SkippedDisorderAtoms++; continue; }
                c._asym.Add((atom.AtomicNumber, atom.name ?? "", new double[] { atom.x, atom.y, atom.z }));
            }
            if (c._asym.Count == 0)
                throw new InvalidOperationException(name + " has no non-hydrogen atoms in the asymmetric unit.");
            return c;
        }

        /// <summary>
        /// Generates the unit cell, joins bonded atoms (across cell faces) into whole molecules and
        /// groups them into molecule types. Throws for polymeric (network) structures.
        /// </summary>
        public void Build(CancellationToken token)
        {
            // ── unit cell (images of each asymmetric atom, duplicates on special positions merged) ──
            var cell = new List<(int Label, int Z, double[] F)>();
            for (int k = 0; k < _asym.Count; k++)
            {
                var (z, _, f) = _asym[k];
                var images = new List<double[]>();
                foreach (var (r, t) in Ops)
                {
                    double[] g = Fold(Apply(r, t, f));
                    bool dup = false;
                    foreach (var h in images)
                        if (PeriodicDistance(g, h) < 0.1) { dup = true; break; }
                    if (!dup) images.Add(g);
                }
                foreach (var g in images) cell.Add((k, z, g));
            }

            // ── bonds, including bonds to atoms of the neighbouring cells ──
            int n = cell.Count;
            var nb = new List<(int J, int[] S)>[n];
            for (int i = 0; i < n; i++) nb[i] = new List<(int, int[])>();
            for (int i = 0; i < n; i++)
            {
                if ((i & 31) == 0) token.ThrowIfCancellationRequested();
                for (int j = i; j < n; j++)
                {
                    double lim = Geometry.CovalentRadius(cell[i].Z) + Geometry.CovalentRadius(cell[j].Z) + 0.45;
                    for (int sx = -1; sx <= 1; sx++)
                        for (int sy = -1; sy <= 1; sy++)
                            for (int sz = -1; sz <= 1; sz++)
                            {
                                if (i == j && sx == 0 && sy == 0 && sz == 0) continue;
                                double[] d = Cart(new double[] { cell[j].F[0] + sx - cell[i].F[0], cell[j].F[1] + sy - cell[i].F[1], cell[j].F[2] + sz - cell[i].F[2] });
                                double dist = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
                                if (dist > 0.1 && dist < lim)
                                {
                                    nb[i].Add((j, new[] { sx, sy, sz }));
                                    if (i != j) nb[j].Add((i, new[] { -sx, -sy, -sz }));
                                }
                            }
                }
            }

            // ── molecules: breadth-first walk, keeping the cell shift of every atom ──
            var shift = new int[n][];
            var comps = new List<List<int>>();
            for (int s = 0; s < n; s++)
            {
                if (shift[s] != null) continue;
                shift[s] = new int[3];
                var comp = new List<int> { s };
                var queue = new Queue<int>();
                queue.Enqueue(s);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    foreach (var (v, sv) in nb[u])
                    {
                        int[] want = { shift[u][0] + sv[0], shift[u][1] + sv[1], shift[u][2] + sv[2] };
                        if (shift[v] != null)
                        {
                            if (shift[v][0] != want[0] || shift[v][1] != want[1] || shift[v][2] != want[2])
                                throw new InvalidOperationException(Name + " is a polymer or a network (atom " +
                                    _asym[cell[v].Label].Name + " is bonded to its own translated copy); " +
                                    "packing similarity needs discrete molecules.");
                            continue;
                        }
                        shift[v] = want;
                        comp.Add(v);
                        queue.Enqueue(v);
                    }
                }
                comps.Add(comp);
            }

            // ── molecule types: same multiset of asymmetric-unit atoms ──
            var byKey = new Dictionary<string, PackingMoleculeType>();
            foreach (var comp in comps)
            {
                string key = string.Join(",", comp.Select(i => cell[i].Label).OrderBy(x => x));
                if (byKey.TryGetValue(key, out var existing)) { existing.CountInCell++; continue; }

                var type = new PackingMoleculeType { Index = Types.Count, CountInCell = 1 };
                int m = comp.Count;
                type.Z = comp.Select(i => cell[i].Z).ToArray();
                type.Names = comp.Select(i => _asym[cell[i].Label].Name).ToArray();
                type.Frac = comp.Select(i => new[] { cell[i].F[0] + shift[i][0], cell[i].F[1] + shift[i][1], cell[i].F[2] + shift[i][2] }).ToArray();

                var x = type.Frac.Select(Cart).ToArray();
                var adj = new List<int>[m];
                for (int i = 0; i < m; i++) adj[i] = new List<int>();
                for (int i = 0; i < m; i++)
                    for (int j = i + 1; j < m; j++)
                    {
                        double lim = Geometry.CovalentRadius(type.Z[i]) + Geometry.CovalentRadius(type.Z[j]) + 0.45;
                        double d = Geometry.Distance(x[i], x[j]);
                        if (d > 0.1 && d < lim) { adj[i].Add(j); adj[j].Add(i); }
                    }
                type.Adjacency = adj.Select(l => l.ToArray()).ToArray();
                type.Formula = Geometry.Formula(type.Z);
                byKey[key] = type;
                Types.Add(type);
            }

            // ── symmetry copies of every type with the centroid in the cell (atom order as the type) ──
            foreach (var type in Types)
            {
                var cents = new List<double[]>();
                var fracs = new List<(int, double[][])>();
                for (int o = 0; o < Ops.Count; o++)
                {
                    var (r, t) = Ops[o];
                    var f = type.Frac.Select(p => Apply(r, t, p)).ToArray();
                    double[] c = Centroid(f);
                    double[] sh = { Math.Floor(c[0]), Math.Floor(c[1]), Math.Floor(c[2]) };
                    foreach (var p in f) { p[0] -= sh[0]; p[1] -= sh[1]; p[2] -= sh[2]; }
                    c = Centroid(f);
                    bool dup = false;
                    foreach (var e in cents)
                        if (PeriodicDistance(c, e) < 0.2) { dup = true; break; }
                    if (dup) continue;
                    cents.Add(c);
                    fracs.Add((o, f));
                }
                _baseCopies.Add(cents);
                _baseFrac.Add(fracs);
            }
        }

        /// <summary>Cartesian centroid of the first copy of a type (the central molecule of the cluster).</summary>
        public double[] CentralCentroid(int type) => Cart(_baseCopies[type][0]);

        /// <summary>
        /// The molecules (of the given types) nearest to <paramref name="center"/>, sorted by centroid distance;
        /// the radius grows until at least <paramref name="count"/> molecules are found.
        /// </summary>
        public List<PackingMolecule> Surroundings(double[] center, int count, Func<int, bool> typeFilter)
        {
            double[] cf = Mul(MInv, center);
            double[] spacing = new double[3];
            for (int i = 0; i < 3; i++)
                spacing[i] = 1.0 / Math.Sqrt(MInv[i, 0] * MInv[i, 0] + MInv[i, 1] * MInv[i, 1] + MInv[i, 2] * MInv[i, 2]);

            var list = new List<PackingMolecule>();
            for (double radius = 12.0; ; radius *= 1.5)
            {
                list.Clear();
                int[] k = { (int)Math.Ceiling(radius / spacing[0]) + 1, (int)Math.Ceiling(radius / spacing[1]) + 1, (int)Math.Ceiling(radius / spacing[2]) + 1 };
                int[] c0 = { (int)Math.Floor(cf[0]), (int)Math.Floor(cf[1]), (int)Math.Floor(cf[2]) };

                for (int ty = 0; ty < Types.Count; ty++)
                {
                    if (!typeFilter(ty)) continue;
                    foreach (var (op, f) in _baseFrac[ty])
                    {
                        double[] cfr = Centroid(f);
                        for (int nx = c0[0] - k[0]; nx <= c0[0] + k[0]; nx++)
                            for (int ny = c0[1] - k[1]; ny <= c0[1] + k[1]; ny++)
                                for (int nz = c0[2] - k[2]; nz <= c0[2] + k[2]; nz++)
                                {
                                    double[] cc = Cart(new[] { cfr[0] + nx, cfr[1] + ny, cfr[2] + nz });
                                    double d = Geometry.Distance(cc, center);
                                    if (d > radius) continue;
                                    list.Add(new PackingMolecule
                                    {
                                        Type = ty,
                                        X = f.Select(p => Cart(new[] { p[0] + nx, p[1] + ny, p[2] + nz })).ToArray(),
                                        Centroid = cc,
                                        Operation = op,
                                        Translation = new[] { nx, ny, nz },
                                        Distance = d
                                    });
                                }
                    }
                }
                if (list.Count >= count || radius > 80.0) break;
            }

            list.Sort((p, q) => p.Distance.CompareTo(q.Distance));
            if (list.Count > count) list.RemoveRange(count, list.Count - count);
            foreach (var m in list)
                m.Symmetry = SymmetryText(m.Operation, m.Translation, m.Type);
            return list;
        }

        /// <summary>"-x+1, y+1/2, -z+1/2" for the copy: operation applied to the reference, then the whole molecule shifted.</summary>
        private string SymmetryText(int op, int[] translation, int type)
        {
            var (r, t) = Ops[op];
            // the copy = op(reference) − floor(centroid) + translation: total shift in t
            double[] c = Centroid(Types[type].Frac.Select(p => Apply(r, t, p)).ToArray());
            double[] total = new double[3];
            for (int i = 0; i < 3; i++) total[i] = t[i] - Math.Floor(c[i]) + translation[i];
            return Geometry.FormatOperation(r, total);
        }

        internal double[] Cart(double[] f) => Mul(M, f);

        private static double[] Mul(double[,] m, double[] v) => new[]
        {
            m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2],
            m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2],
            m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2]
        };

        private static double[] Apply(int[] r, double[] t, double[] f) => new[]
        {
            r[0] * f[0] + r[1] * f[1] + r[2] * f[2] + t[0],
            r[3] * f[0] + r[4] * f[1] + r[5] * f[2] + t[1],
            r[6] * f[0] + r[7] * f[1] + r[8] * f[2] + t[2]
        };

        private static double[] Fold(double[] f) => new[] { f[0] - Math.Floor(f[0]), f[1] - Math.Floor(f[1]), f[2] - Math.Floor(f[2]) };

        private double PeriodicDistance(double[] f, double[] g)
        {
            double[] d = { f[0] - g[0], f[1] - g[1], f[2] - g[2] };
            for (int i = 0; i < 3; i++) d[i] -= Math.Round(d[i]);
            double[] c = Cart(d);
            return Math.Sqrt(c[0] * c[0] + c[1] * c[1] + c[2] * c[2]);
        }

        private static double[] Centroid(double[][] p)
        {
            double[] c = new double[3];
            foreach (var x in p) { c[0] += x[0]; c[1] += x[1]; c[2] += x[2]; }
            return new[] { c[0] / p.Length, c[1] / p.Length, c[2] / p.Length };
        }
    }

    #endregion

    #region Comparison

    public sealed class PackingSimilarityOptions
    {
        /// <summary>Molecules in the cluster, central one included (COMPACK default 15).</summary>
        public int ClusterSize = 15;

        /// <summary>Largest centroid shift of a neighbour, as a fraction of its distance from the central molecule.</summary>
        public double DistanceTolerance = 0.20;

        /// <summary>Largest rotation (°) that brings a neighbour of B onto the neighbour of A.</summary>
        public double AngleTolerance = 20.0;

        /// <summary>Also try the mirror image of B (improper superposition).</summary>
        public bool AllowInversion = true;

        /// <summary>Cluster only of molecules of the central compound (solvent and counter-ions left out).</summary>
        public bool OnlyCentralCompound;

        /// <summary>Molecule type of A at the centre; −1 = the largest.</summary>
        public int CentralTypeA = -1;

        /// <summary>Upper limit of atom mappings (graph automorphisms) tried per pair of molecule types.</summary>
        public int MaxMappings = 5000;
    }

    public sealed class PackingMatchRow
    {
        public int IndexA;
        public PackingMolecule MoleculeA = null!;
        public PackingMolecule? MoleculeB;
        public bool Matched;
        public double Shift, Angle, Rmsd;
    }

    public sealed class PackingSimilarityResult
    {
        public string? Error;
        public int Matched;
        public int ClusterSize;
        public double Rmsd;
        public double CentralRmsd;
        public int MatchedAtoms;
        public bool Inverted;
        public int CentralTypeA = -1, CentralTypeB = -1;
        public bool MappingsTruncated;
        public PackingSimilarityOptions Options = new PackingSimilarityOptions();
        public PackingCrystal? A, B;

        public List<PackingMatchRow> Rows = new List<PackingMatchRow>();
        public List<PackingMolecule> ClusterA = new List<PackingMolecule>();

        /// <summary>B molecules near the central one, already superposed on A (matched first).</summary>
        public List<PackingMolecule> ClusterB = new List<PackingMolecule>();
        public HashSet<PackingMolecule> MatchedB = new HashSet<PackingMolecule>();
    }

    /// <summary>
    /// Crystal packing similarity of two structures in the spirit of COMPACK (Chisholm &amp; Motherwell, 2005):
    /// a cluster of N molecules around a central molecule of A is compared with the surroundings of
    /// the equivalent molecule of B. The central molecules are superposed (atom correspondence from the
    /// bond graph, all symmetry-equivalent mappings, optionally the mirror image); a neighbour of A is
    /// matched by a neighbour of B when, after the superposition, its centroid is shifted by at most
    /// the distance tolerance (fraction of its distance from the centre) and its orientation differs by
    /// at most the angle tolerance. The superposition is then refitted to all matched molecules and the
    /// matching repeated until it is stable. Result: n of N molecules in common and the RMSD of their
    /// non-hydrogen atoms.
    /// </summary>
    public static class PackingSimilarity
    {
        public static PackingSimilarityResult Compare(PackingCrystal a, PackingCrystal b, PackingSimilarityOptions opt,
                                                      CancellationToken token, Action<float>? progress = null)
        {
            var res = new PackingSimilarityResult { Options = opt, A = a, B = b, ClusterSize = opt.ClusterSize };

            int tA = opt.CentralTypeA >= 0 && opt.CentralTypeA < a.Types.Count
                ? opt.CentralTypeA
                : a.Types.OrderByDescending(t => t.AtomCount).ThenBy(t => t.Index).First().Index;
            res.CentralTypeA = tA;

            var iso = new Dictionary<(int, int), List<int[]>>();
            List<int[]> Iso(int i, int j)
            {
                if (iso.TryGetValue((i, j), out var l)) return l;
                l = GraphMatcher.Isomorphisms(a.Types[i], b.Types[j], opt.MaxMappings, out bool truncated);
                if (truncated) res.MappingsTruncated = true;
                iso[(i, j)] = l;
                return l;
            }

            // same compound as the central molecule within one structure (for the "only central compound" option)
            var sameA = new Dictionary<int, bool>();
            bool SameCompoundA(int ty)
            {
                if (!sameA.TryGetValue(ty, out bool v))
                    sameA[ty] = v = ty == tA || GraphMatcher.Isomorphisms(a.Types[tA], a.Types[ty], 1, out _).Count > 0;
                return v;
            }

            var clusterA = a.Surroundings(a.CentralCentroid(tA), opt.ClusterSize,
                ty => !opt.OnlyCentralCompound || SameCompoundA(ty));
            res.ClusterA = clusterA;
            res.ClusterSize = clusterA.Count;

            (int Matched, double Rmsd, MatchState? State) best = (0, double.MaxValue, null);

            for (int jb = 0; jb < b.Types.Count; jb++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke((float)jb / Math.Max(1, b.Types.Count));
                var maps0 = Iso(tA, jb);
                if (maps0.Count == 0) continue;

                var sameB = new Dictionary<int, bool>();
                bool SameCompoundB(int ty)
                {
                    if (!sameB.TryGetValue(ty, out bool v))
                        sameB[ty] = v = ty == jb || GraphMatcher.Isomorphisms(b.Types[jb], b.Types[ty], 1, out _).Count > 0;
                    return v;
                }
                var instB = b.Surroundings(b.CentralCentroid(jb), 3 * opt.ClusterSize,
                    ty => !opt.OnlyCentralCompound || SameCompoundB(ty));
                if (instB.Count == 0) continue;

                // superpositions of the central molecules: every atom mapping, proper and (optionally) improper
                var cands = new List<(double Rmsd, int Hand, int[] Map, Superposition S)>();
                foreach (int hand in opt.AllowInversion ? new[] { 1, -1 } : new[] { 1 })
                    foreach (var map in maps0)
                    {
                        var q = map.Select(i => instB[0].X[i]).ToArray();
                        var s = Superposition.Fit(clusterA[0].X, q, hand);
                        cands.Add((s.Rmsd, hand, map, s));
                    }
                cands.Sort((x, y) => x.Rmsd.CompareTo(y.Rmsd));
                double limit = cands[0].Rmsd + 0.15;

                var tried = cands.Where(x => x.Rmsd <= limit).Take(48).ToList();
                int ci = 0;
                foreach (var c in tried)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke((jb + (float)ci++ / tried.Count) / Math.Max(1, b.Types.Count));
                    var st = MatchCluster(clusterA, instB, c.S, c.Map, c.Hand, opt, (i, j) => Iso(i, j));
                    st.CentralTypeB = jb;
                    st.Hand = c.Hand;
                    if (best.State == null || st.Pairs.Count > best.Matched ||
                        (st.Pairs.Count == best.Matched && st.Rmsd < best.Rmsd - 1e-9))
                        best = (st.Pairs.Count, st.Rmsd, st);
                }
            }

            if (best.State == null)
            {
                res.Error = $"The central molecule of {a.Name} ({a.Types[tA].Formula}) has no counterpart in {b.Name} " +
                            "(different compound, different connectivity or different disorder part).";
                return res;
            }

            var bs = best.State;
            res.Matched = bs.Pairs.Count;
            res.Rmsd = bs.Rmsd;
            res.MatchedAtoms = bs.Atoms;
            res.Inverted = bs.Hand < 0;
            res.CentralTypeB = bs.CentralTypeB;

            // central RMSD with the final superposition (conformation)
            var c0 = bs.Pairs[0];
            res.CentralRmsd = Superposition.Fit(clusterA[0].X, c0.Map.Select(i => bs.InstB[0].X[i]).ToArray(), bs.Hand).Rmsd;

            // rows and the superposed B cluster
            var pairOfA = bs.Pairs.ToDictionary(p => p.IA);
            for (int ia = 0; ia < clusterA.Count; ia++)
            {
                var row = new PackingMatchRow { IndexA = ia + 1, MoleculeA = clusterA[ia] };
                if (pairOfA.TryGetValue(ia, out var p))
                {
                    row.Matched = true;
                    row.MoleculeB = bs.InstB[p.IB];
                    row.Shift = p.Shift;
                    row.Angle = p.Angle;
                    row.Rmsd = p.Rmsd;
                }
                res.Rows.Add(row);
            }

            var matchedIdx = new HashSet<int>(bs.Pairs.Select(p => p.IB));
            var shownIdx = matchedIdx.Concat(Enumerable.Range(0, Math.Min(clusterA.Count, bs.InstB.Count))).Distinct();
            foreach (int ib in shownIdx)
            {
                var src = bs.InstB[ib];
                var moved = new PackingMolecule
                {
                    Type = src.Type,
                    X = src.X.Select(bs.Final.Apply).ToArray(),
                    Centroid = bs.Final.Apply(src.Centroid),
                    Operation = src.Operation,
                    Translation = src.Translation,
                    Distance = src.Distance,
                    Symmetry = src.Symmetry
                };
                res.ClusterB.Add(moved);
                if (matchedIdx.Contains(ib)) res.MatchedB.Add(moved);
                foreach (var row in res.Rows)
                    if (ReferenceEquals(row.MoleculeB, src)) row.MoleculeB = moved;
            }
            return res;
        }

        private sealed class MatchState
        {
            public List<(int IA, int IB, int[] Map, double Shift, double Angle, double Rmsd)> Pairs = new();
            public Superposition Final = Superposition.Identity;
            public double Rmsd;
            public int Atoms;
            public int CentralTypeB;
            public int Hand = 1;
            public List<PackingMolecule> InstB = new();
        }

        private static MatchState MatchCluster(List<PackingMolecule> clA, List<PackingMolecule> instB, Superposition s0,
            int[] map0, int hand, PackingSimilarityOptions opt, Func<int, int, List<int[]>> iso)
        {
            var s = s0;
            var st = new MatchState { InstB = instB };
            string? previous = null;

            for (int iter = 0; iter < 8; iter++)
            {
                var pairs = new List<(int IA, int IB, int[] Map, double Shift, double Angle, double Rmsd)>
                {
                    (0, 0, map0, 0, 0, 0)
                };
                var cand = new List<(double Rmsd, int IA, int IB, int[] Map, double Shift, double Angle)>();
                var movedB = new double[instB.Count][][];
                var movedC = new double[instB.Count][];
                for (int ib = 0; ib < instB.Count; ib++) movedC[ib] = s.Apply(instB[ib].Centroid);

                for (int ia = 1; ia < clA.Count; ia++)
                {
                    var a = clA[ia];
                    double da = Geometry.Distance(a.Centroid, clA[0].Centroid);
                    for (int ib = 1; ib < instB.Count; ib++)
                    {
                        var b = instB[ib];
                        double shift = Geometry.Distance(movedC[ib], a.Centroid);
                        if (shift > opt.DistanceTolerance * da) continue;
                        var maps = iso(a.Type, b.Type);
                        if (maps.Count == 0) continue;

                        movedB[ib] ??= b.X.Select(s.Apply).ToArray();
                        var xb = movedB[ib];
                        int[]? bestMap = null;
                        double bestR = double.MaxValue;
                        foreach (var m in maps)
                        {
                            double r = Geometry.Rmsd(a.X, xb, m);
                            if (r < bestR) { bestR = r; bestMap = m; }
                        }
                        if (bestMap == null) continue;

                        double angle = a.X.Length >= 3
                            ? Superposition.Fit(a.X, bestMap.Select(i => xb[i]).ToArray(), 1).AngleDeg
                            : 0.0;
                        if (angle > opt.AngleTolerance) continue;
                        cand.Add((bestR, ia, ib, bestMap, shift, angle));
                    }
                }

                cand.Sort((x, y) => x.Rmsd.CompareTo(y.Rmsd));
                var usedA = new HashSet<int>();
                var usedB = new HashSet<int> { 0 };
                foreach (var c in cand)
                {
                    if (usedA.Contains(c.IA) || usedB.Contains(c.IB)) continue;
                    usedA.Add(c.IA);
                    usedB.Add(c.IB);
                    pairs.Add((c.IA, c.IB, c.Map, c.Shift, c.Angle, c.Rmsd));
                }

                // refit to all matched molecules (same handedness)
                var p = new List<double[]>();
                var q = new List<double[]>();
                foreach (var pr in pairs)
                {
                    p.AddRange(clA[pr.IA].X);
                    q.AddRange(pr.Map.Select(i => instB[pr.IB].X[i]));
                }
                s = Superposition.Fit(p.ToArray(), q.ToArray(), hand);

                st.Pairs = pairs;
                st.Final = s;
                st.Rmsd = s.Rmsd;
                st.Atoms = p.Count;

                string key = string.Join(",", pairs.Select(x => x.IA + ":" + x.IB));
                if (key == previous) break;
                previous = key;
            }

            // central pair: report its shift/angle/RMSD with the final superposition too
            var c0 = st.Pairs[0];
            var x0 = c0.Map.Select(i => st.Final.Apply(instB[0].X[i])).ToArray();
            double r0 = Geometry.Rmsd(clA[0].X, x0, Enumerable.Range(0, x0.Length).ToArray());
            double sh0 = Geometry.Distance(st.Final.Apply(instB[0].Centroid), clA[0].Centroid);
            double an0 = x0.Length >= 3 ? Superposition.Fit(clA[0].X, x0, 1).AngleDeg : 0;
            st.Pairs[0] = (0, 0, c0.Map, sh0, an0, r0);
            return st;
        }

        /// <summary>Plain-text report of a comparison.</summary>
        public static string FormatReport(PackingSimilarityResult r)
        {
            var inv = CultureInfo.InvariantCulture;
            var sb = new StringBuilder();
            sb.AppendLine("Crystal packing similarity (TAL, COMPACK-like cluster comparison)");
            sb.AppendLine($"A: {r.A?.Name}");
            sb.AppendLine($"B: {r.B?.Name}");
            if (r.Error != null)
            {
                sb.AppendLine();
                sb.AppendLine(r.Error);
                return sb.ToString();
            }

            var o = r.Options;
            sb.AppendLine(string.Format(inv, "Cluster: {0} molecules, distance tolerance {1:0} %, angle tolerance {2:0}°, inversion {3}, {4}",
                r.ClusterSize, 100 * o.DistanceTolerance, o.AngleTolerance, o.AllowInversion ? "allowed" : "not allowed",
                o.OnlyCentralCompound ? "central compound only" : "all components"));
            if (r.A != null && r.B != null)
                sb.AppendLine($"Central molecule: A {r.A.Types[r.CentralTypeA].Label}, B {r.B.Types[r.CentralTypeB].Label}");
            sb.AppendLine("Hydrogen atoms are ignored" +
                ((r.A?.SkippedDisorderAtoms ?? 0) + (r.B?.SkippedDisorderAtoms ?? 0) > 0 ? "; disorder parts 2 and higher are left out." : "."));
            sb.AppendLine();
            sb.AppendLine(string.Format(inv, "RESULT: {0} of {1} molecules in common, RMSD({0}) = {2:0.000} Å over {3} atoms{4}",
                r.Matched, r.ClusterSize, r.Rmsd, r.MatchedAtoms, r.Inverted ? " (B as mirror image)" : ""));
            sb.AppendLine(string.Format(inv, "Central molecule alone: RMSD(1) = {0:0.000} Å (conformational difference)", r.CentralRmsd));
            if (r.MappingsTruncated)
                sb.AppendLine($"Note: more than {o.MaxMappings} atom mappings for a molecule pair; only the first ones were tried.");
            sb.AppendLine();
            sb.AppendLine("  #  d(A) Å  Symmetry in A                     Match  Shift Å  Angle °  RMSD Å  Symmetry in B");
            foreach (var row in r.Rows)
            {
                sb.Append(string.Format(inv, "{0,3} {1,7:0.00}  {2,-32}  ", row.IndexA, row.MoleculeA.Distance, row.MoleculeA.Symmetry));
                if (row.Matched && row.MoleculeB != null)
                    sb.AppendLine(string.Format(inv, "{0,-5} {1,7:0.000} {2,8:0.0} {3,7:0.000}  {4}",
                        "yes", row.Shift, row.Angle, row.Rmsd, row.MoleculeB.Symmetry));
                else
                    sb.AppendLine("no");
            }
            return sb.ToString();
        }
    }

    #endregion

    #region Geometry helpers

    /// <summary>x' = R x + t, R proper or improper (det −1 for the mirror image).</summary>
    public sealed class Superposition
    {
        public double[,] R = { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };
        public double[] T = new double[3];
        public double Rmsd;
        public double AngleDeg;   // rotation angle of the proper part

        public static Superposition Identity => new Superposition();

        public double[] Apply(double[] x) => new[]
        {
            R[0, 0] * x[0] + R[0, 1] * x[1] + R[0, 2] * x[2] + T[0],
            R[1, 0] * x[0] + R[1, 1] * x[1] + R[1, 2] * x[2] + T[1],
            R[2, 0] * x[0] + R[2, 1] * x[1] + R[2, 2] * x[2] + T[2]
        };

        /// <summary>
        /// Least-squares superposition of q onto p (pairs in order), quaternion method (Horn 1987).
        /// hand = −1: q is first mirrored (x → −x), so the result is an improper transformation.
        /// </summary>
        public static Superposition Fit(double[][] p, double[][] q, int hand)
        {
            int n = p.Length;
            var s = new Superposition();
            if (n == 0) return s;

            double[] pc = new double[3], qc = new double[3];
            for (int i = 0; i < n; i++)
                for (int k = 0; k < 3; k++) { pc[k] += p[i][k]; qc[k] += q[i][k] * (k == 0 ? hand : 1); }
            for (int k = 0; k < 3; k++) { pc[k] /= n; qc[k] /= n; }

            double[,] S = new double[3, 3];
            for (int i = 0; i < n; i++)
            {
                double[] x = { hand * q[i][0] - qc[0], q[i][1] - qc[1], q[i][2] - qc[2] };
                double[] y = { p[i][0] - pc[0], p[i][1] - pc[1], p[i][2] - pc[2] };
                for (int a = 0; a < 3; a++)
                    for (int b = 0; b < 3; b++) S[a, b] += x[a] * y[b];
            }

            double sxx = S[0, 0], sxy = S[0, 1], sxz = S[0, 2], syx = S[1, 0], syy = S[1, 1], syz = S[1, 2],
                   szx = S[2, 0], szy = S[2, 1], szz = S[2, 2];
            double[,] N =
            {
                { sxx + syy + szz, syz - szy, szx - sxz, sxy - syx },
                { syz - szy, sxx - syy - szz, sxy + syx, szx + sxz },
                { szx - sxz, sxy + syx, -sxx + syy - szz, syz + szy },
                { sxy - syx, szx + sxz, syz + szy, -sxx - syy + szz }
            };
            double[] qv = Geometry.LargestEigenvector4(N);
            double q0 = qv[0], q1 = qv[1], q2 = qv[2], q3 = qv[3];
            double[,] rot =
            {
                { q0 * q0 + q1 * q1 - q2 * q2 - q3 * q3, 2 * (q1 * q2 - q0 * q3), 2 * (q1 * q3 + q0 * q2) },
                { 2 * (q1 * q2 + q0 * q3), q0 * q0 - q1 * q1 + q2 * q2 - q3 * q3, 2 * (q2 * q3 - q0 * q1) },
                { 2 * (q1 * q3 - q0 * q2), 2 * (q2 * q3 + q0 * q1), q0 * q0 - q1 * q1 - q2 * q2 + q3 * q3 }
            };

            // R = rot · diag(hand, 1, 1)
            for (int a = 0; a < 3; a++)
                for (int b = 0; b < 3; b++)
                    s.R[a, b] = rot[a, b] * (b == 0 ? hand : 1);
            double[] rq = s.Apply(qc.Select((v, k) => k == 0 ? hand * v : v).ToArray());   // R·qc_original (T still 0)
            for (int k = 0; k < 3; k++) s.T[k] = pc[k] - rq[k];

            double sum = 0;
            for (int i = 0; i < n; i++)
            {
                double[] x = s.Apply(q[i]);
                for (int k = 0; k < 3; k++) sum += (x[k] - p[i][k]) * (x[k] - p[i][k]);
            }
            s.Rmsd = Math.Sqrt(sum / n);
            s.AngleDeg = 2.0 * Math.Acos(Math.Min(1.0, Math.Abs(q0))) * 180.0 / Math.PI;
            return s;
        }
    }

    internal static class Geometry
    {
        public static double Distance(double[] a, double[] b)
        {
            double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        /// <summary>RMSD between p[i] and q[map[i]].</summary>
        public static double Rmsd(double[][] p, double[][] q, int[] map)
        {
            double s = 0;
            for (int i = 0; i < p.Length; i++)
            {
                var b = q[map[i]];
                double dx = p[i][0] - b[0], dy = p[i][1] - b[1], dz = p[i][2] - b[2];
                s += dx * dx + dy * dy + dz * dz;
            }
            return Math.Sqrt(s / Math.Max(1, p.Length));
        }

        public static bool Invert3(double[,] m, double[,] inv)
        {
            double det = m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
                       - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
                       + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);
            if (!(Math.Abs(det) > 1e-9)) return false;
            inv[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / det;
            inv[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / det;
            inv[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / det;
            inv[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / det;
            inv[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / det;
            inv[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / det;
            inv[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / det;
            inv[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / det;
            inv[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / det;
            return true;
        }

        /// <summary>Eigenvector of the largest eigenvalue of a symmetric 4×4 matrix (cyclic Jacobi).</summary>
        public static double[] LargestEigenvector4(double[,] a0)
        {
            const int n = 4;
            var a = (double[,])a0.Clone();
            var v = new double[n, n];
            for (int i = 0; i < n; i++) v[i, i] = 1;

            for (int sweep = 0; sweep < 60; sweep++)
            {
                double off = 0;
                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++) off += a[p, q] * a[p, q];
                if (off < 1e-24) break;

                for (int p = 0; p < n; p++)
                    for (int q = p + 1; q < n; q++)
                    {
                        if (Math.Abs(a[p, q]) < 1e-300) continue;
                        double theta = (a[q, q] - a[p, p]) / (2 * a[p, q]);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq;
                            a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk;
                            a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq;
                            v[k, q] = s * vkp + c * vkq;
                        }
                    }
            }

            int best = 0;
            for (int i = 1; i < n; i++) if (a[i, i] > a[best, best]) best = i;
            double[] e = { v[0, best], v[1, best], v[2, best], v[3, best] };
            double norm = Math.Sqrt(e.Sum(x => x * x));
            return norm > 0 ? e.Select(x => x / norm).ToArray() : new double[] { 1, 0, 0, 0 };
        }

        /// <summary>Covalent radii (Å, Cordero et al. 2008) for bond detection; other elements ≈ 1.5 Å.</summary>
        public static double CovalentRadius(int z) => z switch
        {
            1 => 0.31, 2 => 0.28, 3 => 1.28, 4 => 0.96, 5 => 0.84, 6 => 0.76, 7 => 0.71, 8 => 0.66, 9 => 0.57,
            11 => 1.66, 12 => 1.41, 13 => 1.21, 14 => 1.11, 15 => 1.07, 16 => 1.05, 17 => 1.02,
            19 => 2.03, 20 => 1.76, 22 => 1.60, 23 => 1.53, 24 => 1.39, 25 => 1.39, 26 => 1.32, 27 => 1.26,
            28 => 1.24, 29 => 1.32, 30 => 1.22, 31 => 1.22, 32 => 1.20, 33 => 1.19, 34 => 1.20, 35 => 1.20,
            44 => 1.46, 45 => 1.42, 46 => 1.39, 47 => 1.45, 48 => 1.44, 50 => 1.39, 51 => 1.39, 52 => 1.38, 53 => 1.39,
            77 => 1.41, 78 => 1.36, 79 => 1.36, 80 => 1.32, 82 => 1.46,
            _ => 1.50
        };

        /// <summary>Hill formula of the non-hydrogen atoms, e.g. "C7 Cl O2".</summary>
        public static string Formula(int[] z)
        {
            var groups = z.GroupBy(x => x).Select(g => (Sym: ElementTable.GetSymbol(g.Key, "X" + g.Key), N: g.Count())).ToList();
            var ordered = groups.Where(g => g.Sym == "C").Concat(groups.Where(g => g.Sym != "C").OrderBy(g => g.Sym, StringComparer.Ordinal));
            return string.Join(" ", ordered.Select(g => g.N > 1 ? g.Sym + g.N : g.Sym));
        }

        /// <summary>"-x+1, y+1/2, -z+1/2" for x' = R x + t.</summary>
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
                string frac = Fraction(t[i]);
                if (frac.Length > 0)
                {
                    if (frac[0] != '-' && sb.Length > 0) sb.Append('+');
                    sb.Append(frac);
                }
                parts[i] = sb.Length > 0 ? sb.ToString() : "0";
            }
            return string.Join(", ", parts);
        }

        private static string Fraction(double v)
        {
            if (Math.Abs(v) < 1e-6) return "";
            int den = 12;
            int num = (int)Math.Round(v * den);
            if (Math.Abs(v * den - num) > 1e-3) return v.ToString("0.###", CultureInfo.InvariantCulture);
            int g = Gcd(Math.Abs(num), den);
            num /= g;
            int d = den / g;
            return d == 1 ? num.ToString(CultureInfo.InvariantCulture) : $"{num}/{d}";
        }

        private static int Gcd(int a, int b) { while (b != 0) { (a, b) = (b, a % b); } return Math.Max(a, 1); }
    }

    /// <summary>Atom correspondences between two molecular graphs (element + bonds), backtracking with refined labels.</summary>
    internal static class GraphMatcher
    {
        public static List<int[]> Isomorphisms(PackingMoleculeType a, PackingMoleculeType b, int cap, out bool truncated)
        {
            truncated = false;
            var maps = new List<int[]>();
            int n = a.AtomCount;
            if (n != b.AtomCount) return maps;
            if (!a.Z.OrderBy(x => x).SequenceEqual(b.Z.OrderBy(x => x))) return maps;

            Refine(a, b, out int[] la, out int[] lb);
            if (!la.OrderBy(x => x).SequenceEqual(lb.OrderBy(x => x))) return maps;

            // search order: breadth-first from the atom with the rarest label
            var count = la.GroupBy(x => x).ToDictionary(g => g.Key, g => g.Count());
            var order = new List<int>();
            var seen = new bool[n];
            var starts = Enumerable.Range(0, n).OrderBy(i => count[la[i]]).ThenByDescending(i => a.Adjacency[i].Length).ToList();
            foreach (int s0 in starts)
            {
                if (seen[s0]) continue;
                var queue = new Queue<int>();
                queue.Enqueue(s0);
                seen[s0] = true;
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    order.Add(u);
                    foreach (int v in a.Adjacency[u].OrderBy(v => count[la[v]]))
                        if (!seen[v]) { seen[v] = true; queue.Enqueue(v); }
                }
            }

            var adjB = b.Adjacency.Select(x => new HashSet<int>(x)).ToArray();
            var m = Enumerable.Repeat(-1, n).ToArray();
            var used = new bool[n];
            bool stop = false, hitCap = false;

            void Rec(int k)
            {
                if (stop) return;
                if (k == n)
                {
                    maps.Add((int[])m.Clone());
                    if (maps.Count >= cap) { stop = true; hitCap = true; }
                    return;
                }
                int i = order[k];
                for (int c = 0; c < n && !stop; c++)
                {
                    if (used[c] || lb[c] != la[i]) continue;
                    bool ok = true;
                    foreach (int j in a.Adjacency[i])
                        if (m[j] >= 0 && !adjB[c].Contains(m[j])) { ok = false; break; }
                    if (!ok) continue;
                    m[i] = c;
                    used[c] = true;
                    Rec(k + 1);
                    m[i] = -1;
                    used[c] = false;
                }
            }

            Rec(0);
            truncated = hitCap && cap > 1;   // cap = 1 is only an existence check
            return maps;
        }

        /// <summary>Joint label refinement (element, degree, then the sorted labels of the neighbours).</summary>
        private static void Refine(PackingMoleculeType a, PackingMoleculeType b, out int[] la, out int[] lb)
        {
            string[] sa = a.Z.Select((z, i) => z + "/" + a.Adjacency[i].Length).ToArray();
            string[] sb = b.Z.Select((z, i) => z + "/" + b.Adjacency[i].Length).ToArray();
            la = Compress(sa, sb, out lb);
            for (int round = 0; round < 6; round++)
            {
                int[] ca = la, cb = lb;
                sa = a.Z.Select((_, i) => ca[i] + "|" + string.Join(",", a.Adjacency[i].Select(j => ca[j]).OrderBy(x => x))).ToArray();
                sb = b.Z.Select((_, i) => cb[i] + "|" + string.Join(",", b.Adjacency[i].Select(j => cb[j]).OrderBy(x => x))).ToArray();
                la = Compress(sa, sb, out lb);
            }
        }

        private static int[] Compress(string[] sa, string[] sb, out int[] lb)
        {
            var dict = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string s in sa.Concat(sb).Distinct().OrderBy(x => x, StringComparer.Ordinal))
                dict[s] = dict.Count;
            lb = sb.Select(s => dict[s]).ToArray();
            return sa.Select(s => dict[s]).ToArray();
        }
    }

    #endregion
}
