// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Crystal morphology / Wulff module: whole molecules of the crystal lattice placed inside the
// morphology polyhedron (molecular termination of the faces, as in Mercury).

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Color = Microsoft.Xna.Framework.Color;

namespace Tal.Morphology
{
    /// <summary>Vertex with position, normal and colour (lit ball-and-stick models, Reach profile).</summary>
    public struct VertexPositionNormalColorM : IVertexType
    {
        public Vector3 Position;
        public Vector3 Normal;
        public Color Color;

        public static readonly VertexDeclaration VertexDeclaration = new VertexDeclaration(
            new VertexElement(0, VertexElementFormat.Vector3, VertexElementUsage.Position, 0),
            new VertexElement(12, VertexElementFormat.Vector3, VertexElementUsage.Normal, 0),
            new VertexElement(24, VertexElementFormat.Color, VertexElementUsage.Color, 0));

        public VertexPositionNormalColorM(Vector3 p, Vector3 n, Color c) { Position = p; Normal = n; Color = c; }

        VertexDeclaration IVertexType.VertexDeclaration => VertexDeclaration;
    }

    /// <summary>
    /// Whole molecules of one unit cell. Atoms of the asymmetric unit (hydrogens included, disorder
    /// groups 2 and higher skipped) are expanded with the symmetry operations, joined by covalent
    /// bonds across the cell faces into whole molecules, and every molecule is shifted so that its
    /// centroid lies in the cell [0,1)³. Polymeric (network) components are kept as single atoms
    /// with bonds to their neighbours.
    /// </summary>
    public sealed class MorphologyCellMolecules
    {
        public sealed class CellMolecule
        {
            public int[] Atoms = Array.Empty<int>();          // indices into CellZ / CellFrac
            public double[][] Frac = Array.Empty<double[]>(); // unwrapped fractional coordinates
            public double[] Centroid = new double[3];         // fractional, in [0,1)
            public (int A, int B)[] Bonds = Array.Empty<(int, int)>();   // local atom indices
            public bool Polymeric;                            // single atom of a network
        }

        public double[,] M = new double[3, 3];               // fractional → Cartesian, columns a, b, c
        public double[,] MInv = new double[3, 3];
        public double CellVolume;
        public int[] CellZ = Array.Empty<int>();
        public double[][] CellFrac = Array.Empty<double[]>();
        public List<(int J, int[] S)>[] Neighbours = Array.Empty<List<(int, int[])>>();
        public List<CellMolecule> Molecules = new List<CellMolecule>();
        public bool HasPolymer;
        public int SkippedDisorderAtoms;

        private readonly List<(int[] R, double[] T)> _ops = new List<(int[], double[])>();
        private readonly List<(int Z, double[] F)> _asym = new List<(int, double[])>();

        public int AtomsPerCell => CellZ.Length;

        /// <summary>Copies the cell, the operations and the asymmetric unit (call on the UI thread).</summary>
        public static MorphologyCellMolecules FromMolecule(Molecule molecule)
        {
            var c = new MorphologyCellMolecules();
            var a = molecule.FracToCart(new Vector3(1, 0, 0));
            var b = molecule.FracToCart(new Vector3(0, 1, 0));
            var cc = molecule.FracToCart(new Vector3(0, 0, 1));
            double[][] cols = { new double[] { a.X, a.Y, a.Z }, new double[] { b.X, b.Y, b.Z }, new double[] { cc.X, cc.Y, cc.Z } };
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    c.M[i, j] = cols[j][i];
            c.CellVolume = Math.Abs(Det(c.M));
            if (c.CellVolume < 1e-6 || !Invert(c.M, c.MInv))
                throw new InvalidOperationException("The unit cell is not valid.");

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
                    c._ops.Add((r, t));
                }
            }
            if (c._ops.Count == 0)
                c._ops.Add((new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, new double[3]));

            foreach (var atom in molecule.AsymmetricPart)
            {
                if (atom.AtomicNumber <= 0) continue;
                if (Math.Abs(atom.disorder_group) >= 2) { c.SkippedDisorderAtoms++; continue; }
                c._asym.Add((atom.AtomicNumber, new double[] { atom.x, atom.y, atom.z }));
            }
            if (c._asym.Count == 0)
                throw new InvalidOperationException("The structure has no atoms in the asymmetric unit.");
            return c;
        }

        /// <summary>Builds the unit cell, the bonds and the whole molecules (background thread).</summary>
        public void Build(CancellationToken token, Action<float>? progress = null)
        {
            // ── unit cell, images on special positions merged ──
            var z = new List<int>();
            var frac = new List<double[]>();
            for (int k = 0; k < _asym.Count; k++)
            {
                var images = new List<double[]>();
                foreach (var (r, t) in _ops)
                {
                    double[] g = Fold(Apply(r, t, _asym[k].F));
                    bool dup = false;
                    foreach (var h in images)
                        if (PeriodicDistance(g, h) < 0.1) { dup = true; break; }
                    if (!dup) images.Add(g);
                }
                foreach (var g in images) { z.Add(_asym[k].Z); frac.Add(g); }
            }
            CellZ = z.ToArray();
            CellFrac = frac.ToArray();
            int n = CellZ.Length;
            progress?.Invoke(0.1f);

            // ── bonds to atoms of this and of the neighbouring cells ──
            var found = new List<(int J, int[] S)>[n];
            int done = 0;
            Parallel.For(0, n, new ParallelOptions { CancellationToken = token }, i =>
            {
                var list = new List<(int, int[])>();
                double ri = CovalentRadius(CellZ[i]);
                for (int j = 0; j < n; j++)
                {
                    if (CellZ[i] == 1 && CellZ[j] == 1) continue;
                    double lim = ri + CovalentRadius(CellZ[j]) + 0.45;
                    double lim2 = lim * lim;
                    double dx = CellFrac[j][0] - CellFrac[i][0];
                    double dy = CellFrac[j][1] - CellFrac[i][1];
                    double dz = CellFrac[j][2] - CellFrac[i][2];
                    for (int sx = -1; sx <= 1; sx++)
                        for (int sy = -1; sy <= 1; sy++)
                            for (int sz = -1; sz <= 1; sz++)
                            {
                                if (i == j && sx == 0 && sy == 0 && sz == 0) continue;
                                double fx = dx + sx, fy = dy + sy, fz = dz + sz;
                                double cx = M[0, 0] * fx + M[0, 1] * fy + M[0, 2] * fz;
                                double cy = M[1, 0] * fx + M[1, 1] * fy + M[1, 2] * fz;
                                double cz = M[2, 0] * fx + M[2, 1] * fy + M[2, 2] * fz;
                                double d2 = cx * cx + cy * cy + cz * cz;
                                if (d2 > 0.01 && d2 < lim2) list.Add((j, new[] { sx, sy, sz }));
                            }
                }
                found[i] = list;
                int c = Interlocked.Increment(ref done);
                if ((c & 63) == 0) progress?.Invoke(0.1f + 0.7f * c / n);
            });
            Neighbours = found;
            token.ThrowIfCancellationRequested();

            // ── molecules: breadth-first walk keeping the cell shift of every atom ──
            var shift = new int[n][];
            var comps = new List<List<int>>();
            var polymer = new List<bool>();
            for (int s = 0; s < n; s++)
            {
                if (shift[s] != null) continue;
                shift[s] = new int[3];
                var comp = new List<int> { s };
                bool poly = false;
                var queue = new Queue<int>();
                queue.Enqueue(s);
                while (queue.Count > 0)
                {
                    int u = queue.Dequeue();
                    foreach (var (v, sv) in Neighbours[u])
                    {
                        int[] want = { shift[u][0] + sv[0], shift[u][1] + sv[1], shift[u][2] + sv[2] };
                        if (shift[v] != null)
                        {
                            if (shift[v][0] != want[0] || shift[v][1] != want[1] || shift[v][2] != want[2]) poly = true;
                            continue;
                        }
                        shift[v] = want;
                        comp.Add(v);
                        queue.Enqueue(v);
                    }
                }
                comps.Add(comp);
                polymer.Add(poly);
            }
            progress?.Invoke(0.9f);

            Molecules.Clear();
            HasPolymer = false;
            for (int ci = 0; ci < comps.Count; ci++)
            {
                var comp = comps[ci];
                if (polymer[ci])
                {
                    HasPolymer = true;
                    foreach (int i in comp)
                    {
                        Molecules.Add(new CellMolecule
                        {
                            Atoms = new[] { i },
                            Frac = new[] { (double[])CellFrac[i].Clone() },
                            Centroid = (double[])CellFrac[i].Clone(),
                            Polymeric = true
                        });
                    }
                    continue;
                }

                var m = new CellMolecule { Atoms = comp.ToArray(), Frac = new double[comp.Count][] };
                var local = new Dictionary<int, int>();
                double[] cen = new double[3];
                for (int k = 0; k < comp.Count; k++)
                {
                    int i = comp[k];
                    local[i] = k;
                    m.Frac[k] = new[] { CellFrac[i][0] + shift[i][0], CellFrac[i][1] + shift[i][1], CellFrac[i][2] + shift[i][2] };
                    for (int d = 0; d < 3; d++) cen[d] += m.Frac[k][d];
                }
                for (int d = 0; d < 3; d++)
                {
                    cen[d] /= comp.Count;
                    double fl = Math.Floor(cen[d]);
                    cen[d] -= fl;
                    for (int k = 0; k < comp.Count; k++) m.Frac[k][d] -= fl;
                }
                m.Centroid = cen;

                var bonds = new List<(int, int)>();
                foreach (int i in comp)
                    foreach (var (j, sv) in Neighbours[i])
                    {
                        if (j < i || !local.ContainsKey(j)) continue;
                        if (shift[j][0] != shift[i][0] + sv[0] || shift[j][1] != shift[i][1] + sv[1] || shift[j][2] != shift[i][2] + sv[2]) continue;
                        if (j == i) continue;
                        bonds.Add((local[i], local[j]));
                    }
                m.Bonds = bonds.ToArray();
                Molecules.Add(m);
            }
            progress?.Invoke(1f);
        }

        #region Filling the polyhedron

        /// <summary>Atoms and bonds placed in the crystal (Cartesian Å, relative to the crystal centre).</summary>
        public sealed class Fill
        {
            public List<Vector3> Positions = new List<Vector3>();
            public List<int> Z = new List<int>();
            public List<(int A, int B)> Bonds = new List<(int, int)>();
            public int MoleculeCount;
            public bool Truncated;
        }

        /// <summary>
        /// Places every molecule whose centroid lies inside the polyhedron n·y ≤ scale·d (all
        /// planes, y in Å from the crystal centre at fractional (½,½,½)). Molecules are whole:
        /// atoms outside the faces are kept, so the faces show the molecular termination.
        /// </summary>
        public Fill Place(IReadOnlyList<(Vector3 N, float D)> planes, double scale, double boundingRadius,
                          int maxAtoms, CancellationToken token, Action<float>? progress = null)
        {
            var fill = new Fill();
            double[] p0 = Mul(M, new[] { 0.5, 0.5, 0.5 });
            double reach = scale * boundingRadius + 1.0;
            int[] lo = new int[3], hi = new int[3];
            for (int i = 0; i < 3; i++)
            {
                double row = Math.Sqrt(MInv[i, 0] * MInv[i, 0] + MInv[i, 1] * MInv[i, 1] + MInv[i, 2] * MInv[i, 2]);
                double e = reach * row;
                lo[i] = (int)Math.Floor(0.5 - e) - 1;
                hi[i] = (int)Math.Ceiling(0.5 + e) + 1;
            }

            var polyIndex = new Dictionary<(int Atom, int X, int Y, int Z), int>();
            int total = Math.Max(1, hi[0] - lo[0] + 1);
            for (int tx = lo[0]; tx <= hi[0]; tx++)
            {
                token.ThrowIfCancellationRequested();
                progress?.Invoke((float)(tx - lo[0]) / total);
                for (int ty = lo[1]; ty <= hi[1]; ty++)
                    for (int tz = lo[2]; tz <= hi[2]; tz++)
                        foreach (var m in Molecules)
                        {
                            double[] c = Mul(M, new[] { m.Centroid[0] + tx, m.Centroid[1] + ty, m.Centroid[2] + tz });
                            var y = new Vector3((float)(c[0] - p0[0]), (float)(c[1] - p0[1]), (float)(c[2] - p0[2]));
                            bool inside = true;
                            foreach (var (nrm, d) in planes)
                                if (Vector3.Dot(nrm, y) > scale * d) { inside = false; break; }
                            if (!inside) continue;

                            if (fill.Positions.Count + m.Atoms.Length > maxAtoms) { fill.Truncated = true; return fill; }

                            int start = fill.Positions.Count;
                            for (int k = 0; k < m.Atoms.Length; k++)
                            {
                                double[] x = Mul(M, new[] { m.Frac[k][0] + tx, m.Frac[k][1] + ty, m.Frac[k][2] + tz });
                                fill.Positions.Add(new Vector3((float)(x[0] - p0[0]), (float)(x[1] - p0[1]), (float)(x[2] - p0[2])));
                                fill.Z.Add(CellZ[m.Atoms[k]]);
                            }
                            foreach (var (a, b) in m.Bonds) fill.Bonds.Add((start + a, start + b));
                            if (m.Polymeric) polyIndex[(m.Atoms[0], tx, ty, tz)] = start;
                            else fill.MoleculeCount++;
                        }
            }

            // bonds of network atoms whose neighbour is also placed
            foreach (var kv in polyIndex)
                foreach (var (j, sv) in Neighbours[kv.Key.Atom])
                {
                    if (j < kv.Key.Atom) continue;
                    if (polyIndex.TryGetValue((j, kv.Key.X + sv[0], kv.Key.Y + sv[1], kv.Key.Z + sv[2]), out int other) && other != kv.Value)
                        fill.Bonds.Add((kv.Value, other));
                }
            progress?.Invoke(1f);
            return fill;
        }

        #endregion

        #region Ball-and-stick mesh

        /// <summary>Chunk of the ball-and-stick mesh (at most 65535 vertices, 16-bit indices).</summary>
        public sealed class MeshChunk
        {
            public List<VertexPositionNormalColorM> Vertices = new List<VertexPositionNormalColorM>();
            public List<ushort> Indices = new List<ushort>();
        }

        private static (Vector3[] V, int[] T) _ico0, _ico1;

        /// <summary>
        /// Spheres (0.22 × van der Waals radius) and two-coloured bond cylinders, in element colours.
        /// Coarser spheres for large fills.
        /// </summary>
        public static List<MeshChunk> BuildMesh(Fill fill, CancellationToken token, Action<float>? progress = null)
        {
            var chunks = new List<MeshChunk>();
            var cur = new MeshChunk();
            chunks.Add(cur);

            var sphere = fill.Positions.Count > 20000 ? Icosphere(0) : Icosphere(1);
            const int Seg = 6;
            const float BondRadius = 0.11f;

            void Ensure(int verts)
            {
                if (cur.Vertices.Count + verts > 65535)
                {
                    cur = new MeshChunk();
                    chunks.Add(cur);
                }
            }

            int nAtoms = fill.Positions.Count;
            int work = Math.Max(1, nAtoms + fill.Bonds.Count);
            for (int i = 0; i < nAtoms; i++)
            {
                if ((i & 1023) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke((float)i / work);
                }
                int zi = fill.Z[i];
                float r = AtomRadius(zi);
                Color col = ElementColor(zi);
                Ensure(sphere.V.Length);
                int b = cur.Vertices.Count;
                foreach (var v in sphere.V)
                    cur.Vertices.Add(new VertexPositionNormalColorM(fill.Positions[i] + v * r, v, col));
                foreach (int t in sphere.T) cur.Indices.Add((ushort)(b + t));
            }

            for (int k = 0; k < fill.Bonds.Count; k++)
            {
                if ((k & 1023) == 0)
                {
                    token.ThrowIfCancellationRequested();
                    progress?.Invoke((float)(nAtoms + k) / work);
                }
                var (ia, ib) = fill.Bonds[k];
                Vector3 pa = fill.Positions[ia], pb = fill.Positions[ib];
                Vector3 axis = pb - pa;
                float len = axis.Length();
                if (len < 1e-4f) continue;
                axis /= len;
                Vector3 helper = Math.Abs(axis.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY;
                Vector3 u = Vector3.Normalize(Vector3.Cross(axis, helper));
                Vector3 w = Vector3.Cross(axis, u);
                Vector3 mid = (pa + pb) * 0.5f;

                Ensure(4 * Seg);
                foreach (var (from, to, col) in new[] { (pa, mid, ElementColor(fill.Z[ia])), (mid, pb, ElementColor(fill.Z[ib])) })
                {
                    int b = cur.Vertices.Count;
                    for (int s = 0; s < Seg; s++)
                    {
                        double ang = 2 * Math.PI * s / Seg;
                        Vector3 nrm = u * (float)Math.Cos(ang) + w * (float)Math.Sin(ang);
                        cur.Vertices.Add(new VertexPositionNormalColorM(from + nrm * BondRadius, nrm, col));
                        cur.Vertices.Add(new VertexPositionNormalColorM(to + nrm * BondRadius, nrm, col));
                    }
                    for (int s = 0; s < Seg; s++)
                    {
                        int s1 = (s + 1) % Seg;
                        int a0 = b + 2 * s, a1 = b + 2 * s + 1, c0 = b + 2 * s1, c1 = b + 2 * s1 + 1;
                        cur.Indices.Add((ushort)a0); cur.Indices.Add((ushort)c0); cur.Indices.Add((ushort)a1);
                        cur.Indices.Add((ushort)a1); cur.Indices.Add((ushort)c0); cur.Indices.Add((ushort)c1);
                    }
                }
            }
            progress?.Invoke(1f);
            chunks.RemoveAll(c => c.Vertices.Count == 0);
            return chunks;
        }

        /// <summary>Ball radius (Å): 0.22 × van der Waals radius.</summary>
        public static float AtomRadius(int z) => 0.22f * VdwParameters.GetRadius(z);

        public static Color ElementColor(int z)
        {
            var c = z >= 0 && z < VdwParameters.color.Length ? VdwParameters.color[z] : VdwParameters.color[0];
            return new Color(c.X, c.Y, c.Z, 1f);
        }

        /// <summary>Unit icosahedron (level 0, 12 vertices) or once subdivided (level 1, 42 vertices).</summary>
        private static (Vector3[] V, int[] T) Icosphere(int level)
        {
            if (level == 0 && _ico0.V != null) return _ico0;
            if (level == 1 && _ico1.V != null) return _ico1;

            float t = (1f + MathF.Sqrt(5f)) / 2f;
            var v = new List<Vector3>
            {
                new(-1, t, 0), new(1, t, 0), new(-1, -t, 0), new(1, -t, 0),
                new(0, -1, t), new(0, 1, t), new(0, -1, -t), new(0, 1, -t),
                new(t, 0, -1), new(t, 0, 1), new(-t, 0, -1), new(-t, 0, 1)
            };
            for (int i = 0; i < v.Count; i++) v[i] = Vector3.Normalize(v[i]);
            var tri = new List<int>
            {
                0,11,5, 0,5,1, 0,1,7, 0,7,10, 0,10,11, 1,5,9, 5,11,4, 11,10,2, 10,7,6, 7,1,8,
                3,9,4, 3,4,2, 3,2,6, 3,6,8, 3,8,9, 4,9,5, 2,4,11, 6,2,10, 8,6,7, 9,8,1
            };
            for (int l = 0; l < level; l++)
            {
                var cache = new Dictionary<long, int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (cache.TryGetValue(key, out int idx)) return idx;
                    v.Add(Vector3.Normalize((v[a] + v[b]) * 0.5f));
                    cache[key] = v.Count - 1;
                    return v.Count - 1;
                }
                var next = new List<int>();
                for (int i = 0; i < tri.Count; i += 3)
                {
                    int a = tri[i], b = tri[i + 1], c = tri[i + 2];
                    int ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                tri = next;
            }
            var res = (v.ToArray(), tri.ToArray());
            if (level == 0) _ico0 = res; else _ico1 = res;
            return res;
        }

        #endregion

        #region Helpers

        private static double CovalentRadius(int z) => Tal.Compare.Geometry.CovalentRadius(z);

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
            double[] c = Mul(M, d);
            return Math.Sqrt(c[0] * c[0] + c[1] * c[1] + c[2] * c[2]);
        }

        private static double[] Mul(double[,] m, double[] v) => new[]
        {
            m[0, 0] * v[0] + m[0, 1] * v[1] + m[0, 2] * v[2],
            m[1, 0] * v[0] + m[1, 1] * v[1] + m[1, 2] * v[2],
            m[2, 0] * v[0] + m[2, 1] * v[1] + m[2, 2] * v[2]
        };

        private static double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1])
          - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
          + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

        private static bool Invert(double[,] m, double[,] inv)
        {
            double det = Det(m);
            if (Math.Abs(det) < 1e-12) return false;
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

        #endregion
    }
}
