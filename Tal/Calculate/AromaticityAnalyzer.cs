// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Aromaticity — molecule side: ring perception on the symmetry-expanded
// structure, removal of symmetry copies, fused ring systems, ADP tensors in the
// Cartesian frame of atom[].Coordinate, bond esds, TLS libration correction.
// The numbers themselves come from AromaticityMath.cs.

using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using Tal.Planes;

namespace Tal.Calculate
{
    public sealed class AromaticityOptions
    {
        /// <summary>Largest ring that is enumerated (atoms).</summary>
        public int MaxRingSize = 8;
        /// <summary>Skip rings containing a 4-coordinated C or N (sp³).</summary>
        public bool SkipSp3Rings = true;
        /// <summary>Fit TLS per ring system and report libration-corrected HOMA.</summary>
        public bool LibrationCorrection = true;
        /// <summary>Report perimeter / whole-system HOMA for fused ring systems.</summary>
        public bool FusedSystems = true;
    }

    public enum AromaticEntryKind { Ring, Perimeter, System }

    public sealed class AromaticBondInfo
    {
        public int A, B;
        public string Label = "";
        public string Type = "";
        public double R;
        public double Sigma;
        public double RCorrected = double.NaN;
        public double RigidBondDelta = double.NaN;
    }

    public sealed class AromaticRingResult
    {
        public AromaticEntryKind Kind;
        public string Name = "";
        /// <summary>Atom indices in molecule.atom (ring order for rings/perimeters).</summary>
        public List<int> Atoms = new List<int>();
        public List<AromaticBondInfo> Bonds = new List<AromaticBondInfo>();
        /// <summary>Number of symmetry-equivalent copies found in the displayed structure.</summary>
        public int Copies = 1;
        /// <summary>Index of the ring system (1-based) this entry belongs to.</summary>
        public int SystemId;
        public int MoleculeInCell = -1;
        public HomaResult Raw = new HomaResult();
        public HomaResult Corrected;
        public TlsResult Tls;
        public double MaxPlaneDeviation = double.NaN;
        public double MaxRigidBondDelta = double.NaN;
        public string Note = "";
    }

    public static class AromaticityAnalyzer
    {
        /// <summary>Hirshfeld rigid-bond limit used for the warning flag, Å².</summary>
        public const double RigidBondLimit = 0.001;

        public static List<AromaticRingResult> Analyze(Molecule m, AromaticityOptions opt, out string summary)
        {
            var results = new List<AromaticRingResult>();
            summary = "";
            if (m?.atom == null || m.NumberOfAtoms == 0)
            {
                summary = "No structure loaded.";
                return results;
            }
            opt ??= new AromaticityOptions();
            int maxRing = Math.Clamp(opt.MaxRingSize, 3, 24);
            int n = m.NumberOfAtoms;

            // ── 1. ring-capable graph (C, N, O, P, S), disorder-compatible edges ──
            var adj = new List<int>[n];
            var edges = new HashSet<long>();
            for (int i = 0; i < n; i++) adj[i] = new List<int>();
            for (int i = 0; i < n; i++)
            {
                if (!HomaParameters.IsSupportedElement(m.atom[i].AtomicNumber)) continue;
                var bonded = m.atom[i].BondedAtom;
                if (bonded == null) continue;
                for (int k = 0; k < m.atom[i].NrBondedAtoms && k < bonded.Length; k++)
                {
                    int j = bonded[k];
                    if (j < 0 || j >= n || j == i) continue;
                    if (!HomaParameters.IsSupportedElement(m.atom[j].AtomicNumber)) continue;
                    if (!DisorderCompatible(m.atom[i].disorder_group, m.atom[j].disorder_group)) continue;
                    if (edges.Add(EdgeKey(i, j)))
                    {
                        adj[i].Add(j);
                        adj[j].Add(i);
                    }
                }
            }

            // prune atoms that cannot be in a cycle
            var alive = new bool[n];
            var degree = new int[n];
            var stack = new Stack<int>();
            for (int i = 0; i < n; i++)
            {
                alive[i] = adj[i].Count > 0;
                degree[i] = adj[i].Count;
                if (alive[i] && degree[i] < 2) stack.Push(i);
            }
            while (stack.Count > 0)
            {
                int i = stack.Pop();
                if (!alive[i]) continue;
                alive[i] = false;
                foreach (int j in adj[i])
                    if (alive[j] && --degree[j] < 2) stack.Push(j);
            }

            // ── 2. chordless cycles ──
            var instances = new List<List<int>>();
            var onPath = new bool[n];
            var path = new List<int>();
            for (int s = 0; s < n; s++)
            {
                if (!alive[s]) continue;
                path.Clear();
                path.Add(s);
                onPath[s] = true;
                Dfs(s, s, adj, alive, onPath, path, maxRing, edges, instances);
                onPath[s] = false;
            }

            int skippedSp3 = 0, skippedDisorder = 0;
            var accepted = new List<List<int>>();
            foreach (var ring in instances)
            {
                if (!SingleDisorderGroup(m, ring)) { skippedDisorder++; continue; }
                if (opt.SkipSp3Rings && HasSp3(m, ring)) { skippedSp3++; continue; }
                accepted.Add(ring);
            }

            if (accepted.Count == 0)
            {
                summary = $"No rings found (C/N/O/P/S, ≤{maxRing} atoms)" +
                          (skippedSp3 > 0 ? $"; {skippedSp3} ring copies skipped as sp³" : "") + ".";
                return results;
            }

            // ── 3. fused ring systems on ALL copies (rings sharing a bond) ──
            int R = accepted.Count;
            var parent = Enumerable.Range(0, R).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            var edgeOwner = new Dictionary<long, int>();
            for (int r = 0; r < R; r++)
            {
                var ring = accepted[r];
                for (int a = 0; a < ring.Count; a++)
                {
                    long e = EdgeKey(ring[a], ring[(a + 1) % ring.Count]);
                    if (edgeOwner.TryGetValue(e, out int other))
                        parent[Find(r)] = Find(other);
                    else
                        edgeOwner[e] = r;
                }
            }
            var clusters = new Dictionary<int, List<int>>();
            for (int r = 0; r < R; r++)
            {
                int root = Find(r);
                if (!clusters.TryGetValue(root, out var list)) clusters[root] = list = new List<int>();
                list.Add(r);
            }

            // ── 4. one representative per symmetry-independent ring system ──
            var repByKey = new Dictionary<string, (List<int> Rings, int Shift, int Count)>();
            foreach (var cl in clusters.Values)
            {
                var atoms = cl.SelectMany(r => accepted[r]).Distinct().ToList();
                string key = SymmetryKey(m, atoms);
                int shift = atoms.Sum(i => Math.Abs(m.atom[i].CellShiftX) +
                                           Math.Abs(m.atom[i].CellShiftY) +
                                           Math.Abs(m.atom[i].CellShiftZ));
                if (repByKey.TryGetValue(key, out var cur))
                {
                    if (shift < cur.Shift) repByKey[key] = (cl, shift, cur.Count + 1);
                    else repByKey[key] = (cur.Rings, cur.Shift, cur.Count + 1);
                }
                else repByKey[key] = (cl, shift, 1);
            }

            var ringCopies = new Dictionary<string, int>();
            foreach (var ring in accepted)
            {
                string k = SymmetryKey(m, ring);
                ringCopies[k] = ringCopies.TryGetValue(k, out int c) ? c + 1 : 1;
            }

            var measure = new Measure(m);
            var uCache = new Dictionary<int, double[,]>();
            var ctx = new UContext(m);

            int systemId = 0;
            foreach (var rep in repByKey.Values
                         .OrderBy(v => v.Rings.SelectMany(r => accepted[r]).Min()))
            {
                systemId++;
                var ringsInSystem = rep.Rings.Select(r => accepted[r]).ToList();
                var systemAtoms = ringsInSystem.SelectMany(r => r).Distinct().ToList();
                int molId = m.atom[systemAtoms[0]].IndividualMoleculeInCell;

                // TLS group: ring system + first-shell non-H substituents
                TlsResult tls = null;
                if (opt.LibrationCorrection)
                    tls = FitGroup(m, systemAtoms, ctx, uCache);

                // individual rings (symmetry-equivalent rings inside one system shown once)
                var shownKeys = new HashSet<string>();
                foreach (var ring in ringsInSystem.OrderBy(r => r.Min()))
                {
                    string key = SymmetryKey(m, ring);
                    if (!shownKeys.Add(key)) continue;
                    var res = BuildEntry(m, AromaticEntryKind.Ring, OrderedBonds(ring), ring,
                                         measure, tls, ctx, uCache);
                    res.SystemId = systemId;
                    res.MoleculeInCell = molId;
                    res.Copies = ringCopies.TryGetValue(key, out int c) ? c : 1;
                    res.MaxPlaneDeviation = PlaneDeviation(m, ring);
                    results.Add(res);
                }

                if (!opt.FusedSystems || ringsInSystem.Count < 2) continue;

                // perimeter: bonds that belong to exactly one ring of the system
                var count = new Dictionary<long, int>();
                foreach (var ring in ringsInSystem)
                    foreach (var (a, b) in OrderedBonds(ring))
                    {
                        long e = EdgeKey(a, b);
                        count[e] = count.TryGetValue(e, out int c) ? c + 1 : 1;
                    }

                var perimeterEdges = count.Where(kv => kv.Value == 1).Select(kv => kv.Key).ToList();
                var cycle = OrderCycle(perimeterEdges);
                if (cycle != null)
                {
                    var p = BuildEntry(m, AromaticEntryKind.Perimeter, OrderedBonds(cycle), cycle,
                                       measure, tls, ctx, uCache);
                    p.SystemId = systemId;
                    p.MoleculeInCell = molId;
                    p.Copies = rep.Count;
                    p.MaxPlaneDeviation = PlaneDeviation(m, cycle);
                    results.Add(p);
                }

                var allBonds = count.Keys.Select(Unkey).ToList();
                var sys = BuildEntry(m, AromaticEntryKind.System, allBonds, systemAtoms,
                                     measure, tls, ctx, uCache);
                sys.SystemId = systemId;
                sys.MoleculeInCell = molId;
                sys.Copies = rep.Count;
                sys.Name = $"system {systemId}: {ringsInSystem.Count} rings, {allBonds.Count} bonds";
                sys.MaxPlaneDeviation = PlaneDeviation(m, systemAtoms);
                results.Add(sys);
            }

            int nRings = results.Count(r => r.Kind == AromaticEntryKind.Ring);
            summary = $"{nRings} symmetry-independent ring(s) in {systemId} ring system(s)";
            if (skippedSp3 > 0) summary += $"; {skippedSp3} sp³ ring copies skipped";
            if (skippedDisorder > 0) summary += $"; {skippedDisorder} mixed-disorder copies skipped";
            summary += ".";
            return results;
        }

        #region Entry construction

        private static AromaticRingResult BuildEntry(
            Molecule m, AromaticEntryKind kind, List<(int A, int B)> bondPairs, List<int> atoms,
            Measure measure, TlsResult tls, UContext ctx, Dictionary<int, double[,]> uCache)
        {
            var res = new AromaticRingResult { Kind = kind, Atoms = new List<int>(atoms), Tls = tls };
            var raw = new List<HomaBond>();
            var corr = new List<HomaBond>();
            double maxDelta = double.NaN;

            foreach (var (a, b) in bondPairs)
            {
                var pa = ToD(m.atom[a].Coordinate);
                var pb = ToD(m.atom[b].Coordinate);
                double r = Dist(pa, pb);
                double sigma = 0;
                try { sigma = measure.DistanceError(m.atom[a], m.atom[b]); }
                catch { sigma = 0; }

                var info = new AromaticBondInfo
                {
                    A = a,
                    B = b,
                    Label = $"{m.atom[a].name}–{m.atom[b].name}",
                    Type = HomaParameters.BondType(m.atom[a].AtomicNumber, m.atom[b].AtomicNumber),
                    R = r,
                    Sigma = sigma
                };

                var ua = GetU(m, a, ctx, uCache);
                var ub = GetU(m, b, ctx, uCache);
                if (ua != null && ub != null)
                {
                    info.RigidBondDelta = TlsFit.RigidBondDelta(pa, ua, pb, ub);
                    double ad = Math.Abs(info.RigidBondDelta);
                    if (double.IsNaN(maxDelta) || ad > maxDelta) maxDelta = ad;
                }

                raw.Add(new HomaBond(m.atom[a].AtomicNumber, m.atom[b].AtomicNumber, r, sigma));
                if (tls != null && tls.Ok)
                {
                    info.RCorrected = TlsFit.CorrectedLength(pa, pb, tls.L);
                    corr.Add(new HomaBond(m.atom[a].AtomicNumber, m.atom[b].AtomicNumber, info.RCorrected, sigma));
                }
                res.Bonds.Add(info);
            }

            res.Raw = Homa.Compute(raw);
            if (corr.Count == raw.Count && corr.Count > 0)
                res.Corrected = Homa.Compute(corr);
            res.MaxRigidBondDelta = maxDelta;

            if (kind != AromaticEntryKind.System)
                res.Name = string.Join("–", atoms.Select(i => m.atom[i].name));

            var notes = new List<string>();
            if (!res.Raw.Valid) notes.Add(res.Raw.Message);
            if (tls != null && !tls.Ok) notes.Add(tls.Message);
            if (!double.IsNaN(maxDelta) && maxDelta > RigidBondLimit)
                notes.Add($"rigid-bond test failed (|Δ| = {maxDelta:F4} Å²)");
            res.Note = string.Join("; ", notes);
            return res;
        }

        private static TlsResult FitGroup(Molecule m, List<int> systemAtoms, UContext ctx,
                                          Dictionary<int, double[,]> uCache)
        {
            var group = new List<int>(systemAtoms);
            var inGroup = new HashSet<int>(systemAtoms);
            foreach (int i in systemAtoms)
            {
                var bonded = m.atom[i].BondedAtom;
                if (bonded == null) continue;
                for (int k = 0; k < m.atom[i].NrBondedAtoms && k < bonded.Length; k++)
                {
                    int j = bonded[k];
                    if (j < 0 || j >= m.NumberOfAtoms || inGroup.Contains(j)) continue;
                    if (m.atom[j].AtomicNumber <= 1) continue;
                    if (!DisorderCompatible(m.atom[i].disorder_group, m.atom[j].disorder_group)) continue;
                    inGroup.Add(j);
                    group.Add(j);
                }
            }

            var pos = new List<double[]>();
            var us = new List<double[,]>();
            foreach (int i in group)
            {
                var u = GetU(m, i, ctx, uCache);
                if (u == null)
                    return new TlsResult { Message = $"TLS skipped: {m.atom[i].name} is not anisotropic", NAtoms = group.Count };
                pos.Add(ToD(m.atom[i].Coordinate));
                us.Add(u);
            }
            return TlsFit.Fit(pos, us);
        }

        #endregion

        #region Cartesian U

        /// <summary>Cached cell matrices used to rebuild exact Cartesian U.</summary>
        private sealed class UContext
        {
            public readonly double[,] A;
            public readonly double[,] N;
            public UContext(Molecule m)
            {
                A = To3(m.FractionaltoCarttesianMatrix(0, 0, 0));
                N = To3(m.TransformUStatToU());
            }
        }

        /// <summary>
        /// Cartesian U (Å²) of atom[i] in the frame of atom[].Coordinate, or null when isotropic.
        ///
        /// atom[].Un holds eigen-rows √λ·eᵀ (rotated as Un' = Un·Rᵀ for symmetry images), so
        /// Unᵀ·Un is the tensor. The rows were nudged by the ≥0.001 floor in AsignXYZ, so where
        /// possible the tensor is rebuilt exactly from the refined Uij: U_c = A·N·U·Nᵀ·Aᵀ for the
        /// asymmetric-unit atom, rotated with R recovered from Rᵀ = Un_asym⁻¹·Un_image.
        /// </summary>
        private static double[,] GetU(Molecule m, int i, UContext ctx, Dictionary<int, double[,]> cache)
        {
            if (cache.TryGetValue(i, out var cached)) return cached;
            double[,] result = null;
            var at = m.atom[i];
            if (at.isAnisotropic)
            {
                double[,] un = To3(at.Un);
                result = Mul(Tr(un), un);

                int k = at.AsymmetricIndexPlusOne - 1;
                if (k >= 0 && k < m.AsymmetricPart.Count)
                {
                    var src = m.AsymmetricPart[k];
                    if (src.isAnisotropic && src.U11 > 0 && Inv3(To3(src.Un), out var unInv))
                    {
                        double[,] uij =
                        {
                            { src.U11, src.U12, src.U13 },
                            { src.U12, src.U22, src.U23 },
                            { src.U13, src.U23, src.U33 }
                        };
                        double[,] an = Mul(ctx.A, ctx.N);
                        double[,] uc = Mul(Mul(an, uij), Tr(an));
                        double[,] rt = Mul(unInv, un);
                        double[,] rot = Tr(rt);
                        if (IsOrthogonal(rot))
                            result = Mul(Mul(rot, uc), rt);
                    }
                }
            }
            cache[i] = result;
            return result;
        }

        private static bool IsOrthogonal(double[,] r)
        {
            var p = Mul(r, Tr(r));
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    if (Math.Abs(p[i, j] - (i == j ? 1 : 0)) > 1e-3) return false;
            return true;
        }

        #endregion

        #region Graph helpers

        private static void Dfs(int start, int current, List<int>[] adj, bool[] alive, bool[] onPath,
                                List<int> path, int maxRing, HashSet<long> edges, List<List<int>> output)
        {
            foreach (int next in adj[current])
            {
                if (!alive[next]) continue;
                if (next == start)
                {
                    if (path.Count >= 3 && path[1] < path[path.Count - 1] && IsChordless(path, edges))
                        output.Add(new List<int>(path));
                    continue;
                }
                if (next < start || onPath[next] || path.Count >= maxRing) continue;

                // a chord from 'next' to any earlier path atom (other than current/start) would make
                // every ring through this path non-chordless — prune early
                bool chord = false;
                for (int p = 1; p < path.Count - 1; p++)
                    if (edges.Contains(EdgeKey(next, path[p]))) { chord = true; break; }
                if (chord) continue;

                path.Add(next);
                onPath[next] = true;
                Dfs(start, next, adj, alive, onPath, path, maxRing, edges, output);
                onPath[next] = false;
                path.RemoveAt(path.Count - 1);
            }
        }

        private static bool IsChordless(List<int> ring, HashSet<long> edges)
        {
            int k = ring.Count;
            for (int a = 0; a < k; a++)
                for (int b = a + 2; b < k; b++)
                {
                    if (a == 0 && b == k - 1) continue;
                    if (edges.Contains(EdgeKey(ring[a], ring[b]))) return false;
                }
            return true;
        }

        private static List<(int, int)> OrderedBonds(List<int> ring)
        {
            var list = new List<(int, int)>();
            for (int a = 0; a < ring.Count; a++)
                list.Add((ring[a], ring[(a + 1) % ring.Count]));
            return list;
        }

        /// <summary>Orders a set of edges into one simple cycle; null if they do not form exactly one.</summary>
        private static List<int> OrderCycle(List<long> edgeKeys)
        {
            if (edgeKeys.Count < 3) return null;
            var nb = new Dictionary<int, List<int>>();
            foreach (var e in edgeKeys)
            {
                var (a, b) = Unkey(e);
                if (!nb.TryGetValue(a, out var la)) nb[a] = la = new List<int>();
                if (!nb.TryGetValue(b, out var lb)) nb[b] = lb = new List<int>();
                la.Add(b); lb.Add(a);
            }
            if (nb.Values.Any(l => l.Count != 2)) return null;

            int start = nb.Keys.Min();
            var cycle = new List<int> { start };
            int prev = start, cur = nb[start][0];
            while (cur != start)
            {
                cycle.Add(cur);
                int nxt = nb[cur][0] == prev ? nb[cur][1] : nb[cur][0];
                prev = cur;
                cur = nxt;
                if (cycle.Count > edgeKeys.Count) return null;
            }
            return cycle.Count == edgeKeys.Count ? cycle : null;
        }

        private static long EdgeKey(int a, int b)
            => a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;

        private static (int, int) Unkey(long k) => ((int)(k >> 32), (int)(k & 0xffffffff));

        private static bool DisorderCompatible(int g1, int g2)
            => g1 == 0 || g2 == 0 || g1 == g2;

        private static bool SingleDisorderGroup(Molecule m, List<int> atoms)
        {
            int g = 0;
            foreach (int i in atoms)
            {
                int gi = m.atom[i].disorder_group;
                if (gi == 0) continue;
                if (g == 0) g = gi;
                else if (g != gi) return false;
            }
            return true;
        }

        private static bool HasSp3(Molecule m, List<int> ring)
        {
            foreach (int i in ring)
            {
                int z = m.atom[i].AtomicNumber;
                int nb = m.atom[i].NrBondedAtoms;
                if ((z == 6 || z == 7) && nb >= 4) return true;
            }
            return false;
        }

        /// <summary>Key that is identical for symmetry copies: sorted asymmetric-unit indices (names as fallback).</summary>
        private static string SymmetryKey(Molecule m, IEnumerable<int> atoms)
        {
            var parts = atoms.Select(i => m.atom[i].AsymmetricIndexPlusOne > 0
                                         ? "#" + m.atom[i].AsymmetricIndexPlusOne
                                         : m.atom[i].name ?? "?")
                             .OrderBy(s => s, StringComparer.Ordinal);
            return string.Join(",", parts);
        }

        private static double PlaneDeviation(Molecule m, List<int> atoms)
        {
            if (atoms.Count < 4) return 0;
            var pts = atoms.Select(i => ToD(m.atom[i].Coordinate)).ToArray();
            if (!MeanPlaneCalculator.FitPlane(pts, out double[] c, out double[] nrm)) return double.NaN;
            double max = 0;
            foreach (var p in pts)
            {
                double d = Math.Abs((p[0] - c[0]) * nrm[0] + (p[1] - c[1]) * nrm[1] + (p[2] - c[2]) * nrm[2]);
                if (d > max) max = d;
            }
            return max;
        }

        #endregion

        #region Small linear algebra

        private static double[] ToD(Vector3 v) => new double[] { v.X, v.Y, v.Z };

        private static double Dist(double[] a, double[] b)
        {
            double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        private static double[,] To3(Matrix x)
        {
            var r = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    r[i, j] = x[i, j];
            return r;
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            var c = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double s = 0;
                    for (int k = 0; k < 3; k++) s += a[i, k] * b[k, j];
                    c[i, j] = s;
                }
            return c;
        }

        private static double[,] Tr(double[,] a)
        {
            var t = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    t[i, j] = a[j, i];
            return t;
        }

        private static bool Inv3(double[,] a, out double[,] inv)
        {
            inv = new double[3, 3];
            double det =
                a[0, 0] * (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) -
                a[0, 1] * (a[1, 0] * a[2, 2] - a[1, 2] * a[2, 0]) +
                a[0, 2] * (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]);
            if (Math.Abs(det) < 1e-12) return false;
            inv[0, 0] = (a[1, 1] * a[2, 2] - a[1, 2] * a[2, 1]) / det;
            inv[0, 1] = (a[0, 2] * a[2, 1] - a[0, 1] * a[2, 2]) / det;
            inv[0, 2] = (a[0, 1] * a[1, 2] - a[0, 2] * a[1, 1]) / det;
            inv[1, 0] = (a[1, 2] * a[2, 0] - a[1, 0] * a[2, 2]) / det;
            inv[1, 1] = (a[0, 0] * a[2, 2] - a[0, 2] * a[2, 0]) / det;
            inv[1, 2] = (a[0, 2] * a[1, 0] - a[0, 0] * a[1, 2]) / det;
            inv[2, 0] = (a[1, 0] * a[2, 1] - a[1, 1] * a[2, 0]) / det;
            inv[2, 1] = (a[0, 1] * a[2, 0] - a[0, 0] * a[2, 1]) / det;
            inv[2, 2] = (a[0, 0] * a[1, 1] - a[0, 1] * a[1, 0]) / det;
            return true;
        }

        #endregion
    }
}
