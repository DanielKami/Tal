// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Molecular surface module: Gaussian "blob" surface over the van der Waals spheres and the
// mapping of atomic properties onto it (Calculate → Molecular Surface...).

using System.Globalization;
using Tal.Cavity;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;
using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace Tal.SurfaceMap
{
    /// <summary>One atom of the surface: position in the frame of the structure view, radius and properties.</summary>
    public sealed class BlobAtom
    {
        public XnaVector3 Position;
        public float Radius;          // effective radius = scale · r_vdW + probe (Å)
        public float VdwRadius;
        public int Z;
        public float Charge;
        public float Hydrophobicity;
        public float Occupancy = 1f;
        public int Molecule;
        public XnaVector3 ElementColor;
    }

    public sealed class BlobOptions
    {
        /// <summary>Scale of the van der Waals radii.</summary>
        public float RadiusScale = 1.0f;

        /// <summary>Probe radius added to every radius (0 = van der Waals surface, 1.4 Å ≈ solvent-accessible).</summary>
        public float Probe = 0.0f;

        /// <summary>
        /// Sharpness κ of the Gaussians: ρ(r) = Σ exp(−κ (|r − R_i|² / r_i² − 1)), surface ρ = 1. Large κ → close
        /// to the union of spheres; small κ → smooth blob.
        /// </summary>
        public float Kappa = 4.0f;

        /// <summary>Grid spacing (Å); made coarser automatically above <see cref="MaxGridPoints"/>.</summary>
        public float Voxel = 0.30f;

        public int MaxGridPoints = 12_000_000;
    }

    /// <summary>Triangle mesh of the surface (welded vertices).</summary>
    public sealed class BlobMesh
    {
        public List<XnaVector3> Vertices = new List<XnaVector3>();
        public List<int> Indices = new List<int>();
        public float Area, Volume, VoxelUsed;
        public int GridPoints;

        public int TriangleCount => Indices.Count / 3;
    }

    /// <summary>What is mapped onto the surface.</summary>
    public enum SurfaceProperty
    {
        Element = 0,
        Molecule = 1,
        Charge = 2,
        Hydrophobicity = 3,
        Esp = 4,
        Occupancy = 5,
        VdwRadius = 6,
        AtomicNumber = 7,
        SingleColor = 8
    }

    /// <summary>Legend of a continuous colour scale shown in the structure view.</summary>
    public sealed class SurfaceColoring
    {
        public XnaVector4[] Colors = Array.Empty<XnaVector4>();
        public SurfaceLegendInfo? Legend;
        public string Summary = "";
    }

    public static class MolecularBlob
    {
        private static readonly int[] CornerX = { 0, 1, 1, 0, 0, 1, 1, 0 };
        private static readonly int[] CornerY = { 0, 0, 1, 1, 0, 0, 1, 1 };
        private static readonly int[] CornerZ = { 0, 0, 0, 0, 1, 1, 1, 1 };

        /// <summary>Distance beyond which an atom's Gaussian is below e⁻⁷ ≈ 0.001 of its value at the surface.</summary>
        public static float Cutoff(float radius, float kappa) => radius * MathF.Sqrt(1f + 7f / Math.Max(0.1f, kappa));

        /// <summary>
        /// Gaussian density on a grid around the atoms and its ρ = 1 isosurface (marching cubes with the tables
        /// of the cavity module, vertices shared between neighbouring cubes).
        /// </summary>
        public static BlobMesh Build(IReadOnlyList<BlobAtom> atoms, BlobOptions opt, CancellationToken token,
                                     Action<float>? progress = null)
        {
            var mesh = new BlobMesh();
            if (atoms.Count == 0) return mesh;

            float kappa = Math.Max(0.1f, opt.Kappa);
            var cut = atoms.Select(a => Cutoff(a.Radius, kappa)).ToArray();

            var lo = new XnaVector3(float.MaxValue);
            var hi = new XnaVector3(float.MinValue);
            for (int i = 0; i < atoms.Count; i++)
            {
                lo = XnaVector3.Min(lo, atoms[i].Position - new XnaVector3(cut[i]));
                hi = XnaVector3.Max(hi, atoms[i].Position + new XnaVector3(cut[i]));
            }

            float h = Math.Max(0.05f, opt.Voxel);
            int nx, ny, nz;
            while (true)
            {
                lo -= new XnaVector3(h);
                hi += new XnaVector3(h);
                nx = (int)MathF.Ceiling((hi.X - lo.X) / h) + 1;
                ny = (int)MathF.Ceiling((hi.Y - lo.Y) / h) + 1;
                nz = (int)MathF.Ceiling((hi.Z - lo.Z) / h) + 1;
                if ((long)nx * ny * nz <= opt.MaxGridPoints) break;
                lo += new XnaVector3(h);
                hi -= new XnaVector3(h);
                h *= 1.15f;
            }
            mesh.VoxelUsed = h;
            mesh.GridPoints = nx * ny * nz;

            // ── density: one x-plane per task, each plane written by one thread only ──
            var field = new float[nx * ny * nz];
            var planeAtoms = new List<int>[nx];
            for (int i = 0; i < nx; i++) planeAtoms[i] = new List<int>();
            for (int a = 0; a < atoms.Count; a++)
            {
                int i0 = Math.Max(0, (int)MathF.Floor((atoms[a].Position.X - cut[a] - lo.X) / h));
                int i1 = Math.Min(nx - 1, (int)MathF.Ceiling((atoms[a].Position.X + cut[a] - lo.X) / h));
                for (int i = i0; i <= i1; i++) planeAtoms[i].Add(a);
            }

            var po = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
            int planesDone = 0;
            Parallel.For(0, nx, po, ix =>
            {
                int doneNow = Interlocked.Increment(ref planesDone);
                if ((doneNow & 7) == 0) progress?.Invoke(0.6f * doneNow / nx);
                float x = lo.X + ix * h;
                foreach (int a in planeAtoms[ix])
                {
                    var p = atoms[a].Position;
                    float dx = x - p.X;
                    float c2 = cut[a] * cut[a];
                    float ry2 = c2 - dx * dx;
                    if (ry2 <= 0f) continue;
                    float invR2 = 1f / (atoms[a].Radius * atoms[a].Radius);
                    float ryMax = MathF.Sqrt(ry2);
                    int j0 = Math.Max(0, (int)MathF.Floor((p.Y - ryMax - lo.Y) / h));
                    int j1 = Math.Min(ny - 1, (int)MathF.Ceiling((p.Y + ryMax - lo.Y) / h));
                    for (int iy = j0; iy <= j1; iy++)
                    {
                        float dy = lo.Y + iy * h - p.Y;
                        float rz2 = ry2 - dy * dy;
                        if (rz2 <= 0f) continue;
                        float rzMax = MathF.Sqrt(rz2);
                        int k0 = Math.Max(0, (int)MathF.Floor((p.Z - rzMax - lo.Z) / h));
                        int k1 = Math.Min(nz - 1, (int)MathF.Ceiling((p.Z + rzMax - lo.Z) / h));
                        int row = (ix * ny + iy) * nz;
                        float dxy2 = dx * dx + dy * dy;
                        for (int iz = k0; iz <= k1; iz++)
                        {
                            float dz = lo.Z + iz * h - p.Z;
                            float d2 = dxy2 + dz * dz;
                            if (d2 > c2) continue;
                            field[row + iz] += MathF.Exp(-kappa * (d2 * invR2 - 1f));
                        }
                    }
                }
            });

            // ── marching cubes, iso = 1 ──
            const float iso = 1f;
            var edgeVertex = new Dictionary<long, int>();
            var v = new float[8];
            var edgeIds = new int[12];

            int VertexOnEdge(int ix, int iy, int iz, int e)
            {
                int ca = MarchingCubesTables.EdgeConnections[e, 0], cb = MarchingCubesTables.EdgeConnections[e, 1];
                int ax = ix + CornerX[ca], ay = iy + CornerY[ca], az = iz + CornerZ[ca];
                int bx = ix + CornerX[cb], by = iy + CornerY[cb], bz = iz + CornerZ[cb];
                int axis = ax != bx ? 0 : ay != by ? 1 : 2;
                int mx = Math.Min(ax, bx), my = Math.Min(ay, by), mz = Math.Min(az, bz);
                long key = ((long)(mx * ny + my) * nz + mz) * 3 + axis;
                if (edgeVertex.TryGetValue(key, out int id)) return id;

                float va = v[ca], vb = v[cb];
                float t = MathF.Abs(vb - va) > 1e-12f ? Math.Clamp((iso - va) / (vb - va), 0f, 1f) : 0.5f;
                var pa = new XnaVector3(lo.X + ax * h, lo.Y + ay * h, lo.Z + az * h);
                var pb = new XnaVector3(lo.X + bx * h, lo.Y + by * h, lo.Z + bz * h);
                mesh.Vertices.Add(pa + t * (pb - pa));
                id = mesh.Vertices.Count - 1;
                edgeVertex[key] = id;
                return id;
            }

            for (int ix = 0; ix < nx - 1; ix++)
            {
                token.ThrowIfCancellationRequested();
                if ((ix & 7) == 0) progress?.Invoke(0.6f + 0.4f * ix / nx);
                for (int iy = 0; iy < ny - 1; iy++)
                    for (int iz = 0; iz < nz - 1; iz++)
                    {
                        int cube = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            v[c] = field[((ix + CornerX[c]) * ny + iy + CornerY[c]) * nz + iz + CornerZ[c]];
                            if (v[c] > iso) cube |= 1 << c;
                        }
                        if (cube == 0 || cube == 255) continue;
                        int edges = MarchingCubesTables.EdgeTable[cube];
                        for (int e = 0; e < 12; e++)
                            edgeIds[e] = (edges & (1 << e)) != 0 ? VertexOnEdge(ix, iy, iz, e) : -1;
                        // with "inside = above iso" the table order gives inward normals; e0, e2, e1 turns
                        // them outward (the molecular surface is lit with face normals, without a flip)
                        for (int q = 0; q < 15; q += 3)
                        {
                            int e0 = MarchingCubesTables.TriTable[cube, q];
                            if (e0 < 0) break;
                            mesh.Indices.Add(edgeIds[e0]);
                            mesh.Indices.Add(edgeIds[MarchingCubesTables.TriTable[cube, q + 2]]);
                            mesh.Indices.Add(edgeIds[MarchingCubesTables.TriTable[cube, q + 1]]);
                        }
                    }
            }

            // area and enclosed volume (divergence theorem; |…| because the winding is not oriented)
            double area = 0, vol = 0;
            for (int t = 0; t + 2 < mesh.Indices.Count; t += 3)
            {
                var a = mesh.Vertices[mesh.Indices[t]];
                var b = mesh.Vertices[mesh.Indices[t + 1]];
                var c = mesh.Vertices[mesh.Indices[t + 2]];
                area += 0.5 * XnaVector3.Cross(b - a, c - a).Length();
                vol += XnaVector3.Dot(a, XnaVector3.Cross(b, c)) / 6.0;
            }
            mesh.Area = (float)area;
            mesh.Volume = (float)Math.Abs(vol);
            return mesh;
        }

        #region Colouring

        private static readonly XnaVector3[] MoleculePalette =
        {
            new XnaVector3(1f, 0.4f, 0.4f), new XnaVector3(0.4f, 1f, 0.4f), new XnaVector3(0.4f, 0.4f, 1f),
            new XnaVector3(1f, 1f, 0.4f), new XnaVector3(1f, 0.4f, 1f), new XnaVector3(0.4f, 1f, 1f),
            new XnaVector3(1f, 0.6f, 0.2f), new XnaVector3(0.6f, 0.2f, 1f), new XnaVector3(0.2f, 0.8f, 0.4f),
            new XnaVector3(0.8f, 0.2f, 0.4f)
        };

        /// <summary>
        /// Colours of the vertices. Local properties are averaged with the weights of the atoms' own
        /// Gaussians at the vertex, w_i = exp(−κ (d_i²/r_i² − 1))^γ (γ = 1 smooth, γ = 6 sharp, almost one atom
        /// per patch); the ESP is the potential of all atoms, Σ q_i occ_i / d_i (au).
        /// </summary>
        public static SurfaceColoring Colorize(BlobMesh mesh, IReadOnlyList<BlobAtom> atoms, SurfaceProperty property,
                                               float kappa, bool sharp, XnaVector4 single, string chargeModel,
                                               CancellationToken token, Action<float>? progress = null)
        {
            var res = new SurfaceColoring { Colors = new XnaVector4[mesh.Vertices.Count] };
            int n = mesh.Vertices.Count;
            if (n == 0 || atoms.Count == 0) return res;

            if (property == SurfaceProperty.SingleColor)
            {
                for (int i = 0; i < n; i++) res.Colors[i] = single;
                res.Summary = "single colour";
                return res;
            }

            if (property == SurfaceProperty.Esp)
                return ColorizeEsp(mesh, atoms, chargeModel, token, progress);

            kappa = Math.Max(0.1f, kappa);
            float gamma = sharp ? 6f : 1f;
            var grid = new AtomGrid(atoms, atoms.Max(a => Cutoff(a.Radius, kappa)));

            var values = new float[n];
            var colors = new XnaVector3[n];
            var po = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
            Parallel.For(0, n, po, i =>
            {
                var p = mesh.Vertices[i];
                double sw = 0, sv = 0;
                XnaVector3 sc = XnaVector3.Zero;
                foreach (int a in grid.Near(p))
                {
                    var at = atoms[a];
                    float d2 = (p - at.Position).LengthSquared();
                    float c = Cutoff(at.Radius, kappa);
                    if (d2 > c * c) continue;
                    double w = Math.Exp(-kappa * gamma * (d2 / (at.Radius * at.Radius) - 1f));
                    sw += w;
                    switch (property)
                    {
                        case SurfaceProperty.Element: sc += (float)w * at.ElementColor; break;
                        case SurfaceProperty.Molecule: sc += (float)w * MoleculePalette[((at.Molecule % MoleculePalette.Length) + MoleculePalette.Length) % MoleculePalette.Length]; break;
                        case SurfaceProperty.Charge: sv += w * at.Charge; break;
                        case SurfaceProperty.Hydrophobicity: sv += w * at.Hydrophobicity; break;
                        case SurfaceProperty.Occupancy: sv += w * at.Occupancy; break;
                        case SurfaceProperty.VdwRadius: sv += w * at.VdwRadius; break;
                        case SurfaceProperty.AtomicNumber: sv += w * at.Z; break;
                    }
                }
                if (sw <= 1e-300) { values[i] = float.NaN; colors[i] = new XnaVector3(0.6f); return; }
                values[i] = (float)(sv / sw);
                colors[i] = sc / (float)sw;
            });

            if (property == SurfaceProperty.Element || property == SurfaceProperty.Molecule)
            {
                for (int i = 0; i < n; i++) res.Colors[i] = new XnaVector4(colors[i], 1f);
                res.Summary = property == SurfaceProperty.Element ? "element colours" : "molecule colours";
                return res;
            }

            var type = property switch
            {
                SurfaceProperty.Charge => ColorManager.PropertyType.Charge,
                SurfaceProperty.Hydrophobicity => ColorManager.PropertyType.Hydrophobicity,
                SurfaceProperty.Occupancy => ColorManager.PropertyType.Occupancy,
                SurfaceProperty.VdwRadius => ColorManager.PropertyType.VdWRadius,
                _ => ColorManager.PropertyType.AtomicNumber
            };
            for (int i = 0; i < n; i++)
            {
                float val = values[i];
                res.Colors[i] = float.IsNaN(val) ? new XnaVector4(0.6f, 0.6f, 0.6f, 1f) : ColorManager.ValueToVector4(val, type, 1f, 1f);
            }

            var finite = values.Where(x => !float.IsNaN(x)).ToArray();
            float vmin = finite.Length > 0 ? finite.Min() : 0f, vmax = finite.Length > 0 ? finite.Max() : 0f;
            var range = ColorManager.GetPropertyRange(type);
            string name = property switch
            {
                SurfaceProperty.Charge => $"Surface charge (e), {chargeModel}",
                SurfaceProperty.Hydrophobicity => "Surface hydrophobicity",
                SurfaceProperty.Occupancy => "Surface occupancy",
                SurfaceProperty.VdwRadius => "Surface vdW radius (A)",
                _ => "Surface atomic number"
            };
            res.Legend = new SurfaceLegendInfo
            {
                Title = name,
                MinText = ColorManager.GetMinLabel(type),
                MidText = ColorManager.GetMidLabel(type),
                MaxText = ColorManager.GetMaxLabel(type),
                ColorAt = u => ColorManager.ValueToVector4(range.min + u * (range.max - range.min), type, 1f, 1f)
            };
            res.Summary = string.Format(CultureInfo.InvariantCulture, "{0}: {1:0.###} … {2:0.###} on the surface", name, vmin, vmax);
            return res;
        }

        /// <summary>
        /// Electrostatic potential of all atoms of the surface at every vertex, V = 0.529177 Σ q_i occ_i / d_i (au,
        /// d in Å), red (negative) – white – blue (positive), symmetric about zero.
        /// </summary>
        private static SurfaceColoring ColorizeEsp(BlobMesh mesh, IReadOnlyList<BlobAtom> atoms, string chargeModel, CancellationToken token,
                                                   Action<float>? progress = null)
        {
            int n = mesh.Vertices.Count, m = atoms.Count;
            var res = new SurfaceColoring { Colors = new XnaVector4[n] };
            var esp = new float[n];
            var px = new float[m];
            var py = new float[m];
            var pz = new float[m];
            var q = new float[m];
            for (int j = 0; j < m; j++)
            {
                px[j] = atoms[j].Position.X; py[j] = atoms[j].Position.Y; pz[j] = atoms[j].Position.Z;
                float occ = atoms[j].Occupancy > 0f && atoms[j].Occupancy <= 1f ? atoms[j].Occupancy : 1f;
                q[j] = atoms[j].Charge * occ;
            }

            var po = new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
            int espDone = 0;
            Parallel.For(0, n, po, i =>
            {
                int doneNow = Interlocked.Increment(ref espDone);
                if ((doneNow & 0xFFF) == 0) progress?.Invoke((float)doneNow / n);
                var p = mesh.Vertices[i];
                double s = 0;
                for (int j = 0; j < m; j++)
                {
                    float dx = p.X - px[j], dy = p.Y - py[j], dz = p.Z - pz[j];
                    float d = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
                    s += q[j] / Math.Max(d, 0.1f);
                }
                esp[i] = (float)(s * 0.529177210903);
            });

            float range = 0f;
            foreach (float e in esp) range = Math.Max(range, Math.Abs(e));
            if (range < 1e-6f) range = 0.05f;
            for (int i = 0; i < n; i++) res.Colors[i] = RedWhiteBlue(0.5f + 0.5f * esp[i] / range);

            float r = range;
            res.Legend = new SurfaceLegendInfo
            {
                Title = $"ESP (au), {chargeModel} charges",
                MinText = (-r).ToString("0.000", CultureInfo.InvariantCulture),
                MidText = "0",
                MaxText = "+" + r.ToString("0.000", CultureInfo.InvariantCulture),
                ColorAt = RedWhiteBlue
            };
            res.Summary = string.Format(CultureInfo.InvariantCulture, "ESP {0:0.0000} … {1:0.0000} au ({2:0.#} … {3:0.#} kJ/mol/e)",
                esp.Min(), esp.Max(), esp.Min() * 2625.5, esp.Max() * 2625.5);
            return res;
        }

        /// <summary>u = 0 red, 0.5 white, 1 blue.</summary>
        public static XnaVector4 RedWhiteBlue(float u)
        {
            u = Math.Clamp(u, 0f, 1f);
            if (u < 0.5f)
            {
                float t = (0.5f - u) * 2f;
                return new XnaVector4(1f, 1f - t, 1f - t, 1f);
            }
            float s = (u - 0.5f) * 2f;
            return new XnaVector4(1f - s, 1f - s, 1f, 1f);
        }

        #endregion

        /// <summary>Uniform grid of atoms for neighbour look-ups (cell = largest cut-off).</summary>
        private sealed class AtomGrid
        {
            private readonly Dictionary<(int, int, int), List<int>> _cells = new();
            private readonly float _cell;

            public AtomGrid(IReadOnlyList<BlobAtom> atoms, float cell)
            {
                _cell = Math.Max(0.5f, cell);
                for (int i = 0; i < atoms.Count; i++)
                {
                    var key = Key(atoms[i].Position);
                    if (!_cells.TryGetValue(key, out var l)) _cells[key] = l = new List<int>();
                    l.Add(i);
                }
            }

            private (int, int, int) Key(XnaVector3 p) =>
                ((int)MathF.Floor(p.X / _cell), (int)MathF.Floor(p.Y / _cell), (int)MathF.Floor(p.Z / _cell));

            public IEnumerable<int> Near(XnaVector3 p)
            {
                var (x, y, z) = Key(p);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                            if (_cells.TryGetValue((x + dx, y + dy, z + dz), out var l))
                                foreach (int i in l) yield return i;
            }
        }
    }
}
