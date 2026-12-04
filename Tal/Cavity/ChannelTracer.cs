// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: crystal channels along a, b and c (since 3.7.8).

using System.Globalization;
using XnaVector3 = Microsoft.Xna.Framework.Vector3;

namespace Tal.Cavity
{
    /// <summary>Options of the crystal channel search and of the drawn channel volume.</summary>
    public sealed class ChannelTraceOptions
    {
        /// <summary>Smallest free diameter (Å) a channel must keep everywhere; 0 = any free path.</summary>
        public float MinFreeDiameter = 0f;

        /// <summary>
        /// Weight w (Å) of the wall penalty: a step at free radius r costs (1 + w/r) times its length.
        /// 0 = shortest path through the void, 1 = centred path, larger = further from the walls.
        /// </summary>
        public float Centring = 1f;

        /// <summary>Drawn channel = void within this multiple of the local free radius around the path.</summary>
        public float EnvelopeFactor = 2f;

        /// <summary>The envelope is at most this much (Å) wider than the free radius.</summary>
        public float EnvelopeMaxExtra = 3f;

        /// <summary>Largest number of channels examined per axis.</summary>
        public int MaxChannelsPerAxis = 12;

        /// <summary>Laplacian smoothing passes of the path (periodic).</summary>
        public int SmoothingIterations = 4;
    }

    /// <summary>One channel of the crystal along a cell axis, one lattice period long.</summary>
    public sealed class CrystalChannel
    {
        /// <summary>0 = a, 1 = b, 2 = c.</summary>
        public int Axis;
        /// <summary>Number of the channel along its axis (1, 2, ...).</summary>
        public int Index;

        /// <summary>Smoothed centre line in the cavity frame (Å); the last point is the first one + <see cref="Translation"/>.</summary>
        public List<XnaVector3> Path = new List<XnaVector3>();
        /// <summary>Free radius (distance to the walls, Å) at the points of <see cref="Path"/>.</summary>
        public float[] Radius = Array.Empty<float>();
        /// <summary>Same path in grid index coordinates (unwrapped), used to rebuild the volume.</summary>
        internal float[] IndexPath = Array.Empty<float>();

        /// <summary>Lattice translation of one period (Cartesian, Å).</summary>
        public XnaVector3 Translation;
        /// <summary>The same translation in cells (n_a, n_b, n_c).</summary>
        public int ShiftA, ShiftB, ShiftC;
        /// <summary>Fractional coordinates of the channel entry on the cell face.</summary>
        public XnaVector3 StartFractional;
        /// <summary>Fractional coordinates of the narrowest point.</summary>
        public XnaVector3 BottleneckFractional;

        /// <summary>Length of the centre line per period (Å).</summary>
        public float Length;
        /// <summary>Smallest free radius along the channel (Å) = half of the limiting diameter.</summary>
        public float MinFreeRadius;
        /// <summary>Mean free radius along the channel (Å).</summary>
        public float MeanFreeRadius;

        /// <summary>Channel volume surface (cavity frame), open at the two cell faces.</summary>
        public XnaVector3[] Vertices = Array.Empty<XnaVector3>();
        public XnaVector3[] Normals = Array.Empty<XnaVector3>();
        public int[] Indices = Array.Empty<int>();

        public string AxisName => Axis == 0 ? "a" : Axis == 1 ? "b" : "c";

        public string Describe()
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}{1}: limiting diameter {2:0.00} Å, mean {3:0.00} Å, length {4:0.0} Å per period, translation [{5} {6} {7}], entry ({8:0.000}, {9:0.000}, {10:0.000})",
                AxisName, Index, 2f * MinFreeRadius, 2f * MeanFreeRadius, Length, ShiftA, ShiftB, ShiftC,
                StartFractional.X, StartFractional.Y, StartFractional.Z);
        }
    }

    /// <summary>
    /// Signed distance field of one unit cell (free radius in Å, negative in the walls) on the periodic
    /// cavity grid, with the affine map from grid indices to the cavity frame.
    /// </summary>
    public sealed class ChannelField
    {
        internal readonly float[] S;            // cell SDF, index (i * Ry + j) * Rz + k
        internal readonly int[] Res = new int[3];
        internal readonly XnaVector3 P0;         // position of the cell grid node (0, 0, 0)
        internal readonly XnaVector3[] E = new XnaVector3[3];   // grid step vectors along a, b, c
        internal readonly float[] PlaneSpacing = new float[3];  // distance between grid planes (Å)
        internal readonly bool RightHanded;
        public float MaxRadius { get; }
        public float VoxelSize { get; }

        /// <summary>Cell vectors in the cavity frame (grid steps × number of voxels).</summary>
        public XnaVector3 CellA => E[0] * Res[0];
        public XnaVector3 CellB => E[1] * Res[1];
        public XnaVector3 CellC => E[2] * Res[2];

        private ChannelField(float[] s, int rx, int ry, int rz, XnaVector3 p0, XnaVector3 ea, XnaVector3 eb, XnaVector3 ec)
        {
            S = s; Res[0] = rx; Res[1] = ry; Res[2] = rz; P0 = p0; E[0] = ea; E[1] = eb; E[2] = ec;
            float vol = XnaVector3.Dot(ea, XnaVector3.Cross(eb, ec));
            RightHanded = vol > 0;
            vol = Math.Abs(vol);
            PlaneSpacing[0] = vol / Math.Max(1e-12f, XnaVector3.Cross(eb, ec).Length());
            PlaneSpacing[1] = vol / Math.Max(1e-12f, XnaVector3.Cross(ec, ea).Length());
            PlaneSpacing[2] = vol / Math.Max(1e-12f, XnaVector3.Cross(ea, eb).Length());
            float m = 0f;
            foreach (float v in s) if (v > m) m = v;
            MaxRadius = m;
            VoxelSize = (ea.Length() + eb.Length() + ec.Length()) / 3f;
        }

        /// <summary>Field of the cell from a detected cavity (all cavities share the cell density grid).</summary>
        public static ChannelField? FromCavity(Cavity cavity)
        {
            var d = cavity?.DensityGrid;
            var grid = cavity?.Grid;
            var pg = cavity?.PeriodicGrid;
            if (cavity == null || d == null || grid == null || pg == null) return null;
            int rx = pg.ResX, ry = pg.ResY, rz = pg.ResZ;
            int ox = cavity.OffsetX, oy = cavity.OffsetY, oz = cavity.OffsetZ;
            if (rx < 4 || ry < 4 || rz < 4) return null;
            if (ox + rx > d.GetLength(0) || oy + ry > d.GetLength(1) || oz + rz > d.GetLength(2)) return null;
            if (ox + 1 >= grid.ResX || oy + 1 >= grid.ResY || oz + 1 >= grid.ResZ) return null;

            var s = new float[rx * ry * rz];
            Parallel.For(0, rx, i =>
            {
                for (int j = 0; j < ry; j++)
                {
                    int b = (i * ry + j) * rz;
                    for (int k = 0; k < rz; k++) s[b + k] = d[ox + i, oy + j, oz + k];
                }
            });

            static XnaVector3 X(System.Numerics.Vector3 v) => new XnaVector3(v.X, v.Y, v.Z);
            var p0 = X(grid.GetPosition(ox, oy, oz));
            var ea = X(grid.GetPosition(ox + 1, oy, oz)) - p0;
            var eb = X(grid.GetPosition(ox, oy + 1, oz)) - p0;
            var ec = X(grid.GetPosition(ox, oy, oz + 1)) - p0;
            return new ChannelField(s, rx, ry, rz, p0, ea, eb, ec);
        }

        internal int Lin(int i, int j, int k) => (i * Res[1] + j) * Res[2] + k;

        internal static int Wrap(int v, int n) { v %= n; return v < 0 ? v + n : v; }

        internal float At(int i, int j, int k) => S[Lin(Wrap(i, Res[0]), Wrap(j, Res[1]), Wrap(k, Res[2]))];

        /// <summary>Cartesian offset of an index-space vector (no origin).</summary>
        internal XnaVector3 Vec(float u, float v, float w) => u * E[0] + v * E[1] + w * E[2];

        internal XnaVector3 Pos(float u, float v, float w) => P0 + Vec(u, v, w);

        /// <summary>Trilinear free radius at unwrapped index coordinates.</summary>
        internal float Sample(float u, float v, float w)
        {
            int i0 = (int)Math.Floor(u), j0 = (int)Math.Floor(v), k0 = (int)Math.Floor(w);
            float tu = u - i0, tv = v - j0, tw = w - k0;
            float acc = 0f;
            for (int c = 0; c < 8; c++)
            {
                int di = c & 1, dj = (c >> 1) & 1, dk = (c >> 2) & 1;
                float wgt = (di == 1 ? tu : 1 - tu) * (dj == 1 ? tv : 1 - tv) * (dk == 1 ? tw : 1 - tw);
                if (wgt == 0f) continue;
                acc += wgt * At(i0 + di, j0 + dj, k0 + dk);
            }
            return acc;
        }
    }

    /// <summary>
    /// Channels of the crystal void along the cell axes. For every axis the free voxels of the cell face
    /// are grouped into openings; from the widest voxel of each opening a weighted A* search runs through
    /// the periodic void to the image of that voxel one lattice period further (other coordinates may wrap,
    /// so oblique and helical channels are found too). Voxels with a free radius below half of the minimum
    /// free diameter are walls; a step costs its length × (1 + w / r). Paths that run inside an already
    /// found channel are dropped, so symmetry related channels are all listed once each.
    /// </summary>
    public static class ChannelTracer
    {
        private static readonly int[] Dx, Dy, Dz;

        static ChannelTracer()
        {
            var x = new List<int>(); var y = new List<int>(); var z = new List<int>();
            for (int a = -1; a <= 1; a++)
                for (int b = -1; b <= 1; b++)
                    for (int c = -1; c <= 1; c++)
                    {
                        if (a == 0 && b == 0 && c == 0) continue;
                        x.Add(a); y.Add(b); z.Add(c);
                    }
            Dx = x.ToArray(); Dy = y.ToArray(); Dz = z.ToArray();
        }

        private const long MAX_STATES = 45_000_000;

        /// <summary>Finds the channels along the requested axes and builds their volumes.</summary>
        public static List<CrystalChannel> Trace(ChannelField field, ChannelTraceOptions opt, bool[] axes,
                                                 CancellationToken token, Action<string>? log = null)
        {
            var result = new List<CrystalChannel>();
            int[] res = field.Res;
            int n = res[0] * res[1] * res[2];
            float thr = Math.Max(1e-4f, 0.5f * Math.Max(0f, opt.MinFreeDiameter));

            // compact numbering of the free voxels
            var compact = new int[n];
            int mc = 0;
            for (int q = 0; q < n; q++) compact[q] = field.S[q] >= thr ? mc++ : -1;
            if (mc == 0)
            {
                log?.Invoke(string.Format(CultureInfo.InvariantCulture,
                    "[Channels] no free voxels with free diameter ≥ {0:0.00} Å", 2f * thr));
                return result;
            }
            if (3L * mc > MAX_STATES)
            {
                log?.Invoke($"[Channels] void too large for the channel search at this resolution ({mc:N0} free voxels); use a coarser resolution");
                return result;
            }
            var lin = new int[mc];
            for (int q = 0; q < n; q++) if (compact[q] >= 0) lin[compact[q]] = q;

            var work = new SearchWork(3 * mc);

            for (int ax = 0; ax < 3; ax++)
            {
                if (axes == null || ax >= axes.Length || !axes[ax]) continue;
                token.ThrowIfCancellationRequested();
                var found = TraceAxis(field, opt, ax, thr, compact, lin, work, token, log);
                for (int i = 0; i < found.Count; i++) found[i].Index = i + 1;
                result.AddRange(found);
            }

            foreach (var ch in result)
            {
                token.ThrowIfCancellationRequested();
                BuildVolume(field, ch, opt);
            }
            return result;
        }

        /// <summary>Rebuilds the volumes (another envelope factor) without searching again.</summary>
        public static void RebuildVolumes(ChannelField field, IEnumerable<CrystalChannel> channels, ChannelTraceOptions opt,
                                          CancellationToken token)
        {
            foreach (var ch in channels)
            {
                token.ThrowIfCancellationRequested();
                BuildVolume(field, ch, opt);
            }
        }

        #region Search

        private sealed class SearchWork
        {
            public readonly float[] G;
            public readonly int[] Parent;
            public readonly int[] Stamp;
            public int Id;
            public readonly PriorityQueue<int, float> Queue = new PriorityQueue<int, float>();
            public readonly List<int> Closed = new List<int>();

            public SearchWork(int states)
            {
                G = new float[states];
                Parent = new int[states];
                Stamp = new int[states];
            }
        }

        private static List<CrystalChannel> TraceAxis(ChannelField f, ChannelTraceOptions opt, int ax, float thr,
                                                      int[] compact, int[] lin, SearchWork work,
                                                      CancellationToken token, Action<string>? log)
        {
            int[] res = f.Res;
            int o1 = ax == 0 ? 1 : 0, o2 = ax == 2 ? 1 : 2;
            int r1 = res[o1], r2 = res[o2];

            // openings: 8-connected components of free voxels on the face (periodic in the face)
            var lab = new int[r1 * r2];
            Array.Fill(lab, -1);
            var openings = new List<(float best, int i1, int i2, int id)>();
            var stack = new Stack<(int, int)>();
            for (int a = 0; a < r1; a++)
                for (int b = 0; b < r2; b++)
                {
                    if (lab[a * r2 + b] >= 0 || FaceValue(f, ax, o1, o2, a, b) < thr) continue;
                    int id = openings.Count;
                    float best = -1f; int bi = a, bj = b;
                    lab[a * r2 + b] = id;
                    stack.Push((a, b));
                    while (stack.Count > 0)
                    {
                        var (p, q) = stack.Pop();
                        float v = FaceValue(f, ax, o1, o2, p, q);
                        if (v > best) { best = v; bi = p; bj = q; }
                        for (int dp = -1; dp <= 1; dp++)
                            for (int dq = -1; dq <= 1; dq++)
                            {
                                int pp = ChannelField.Wrap(p + dp, r1), qq = ChannelField.Wrap(q + dq, r2);
                                if (lab[pp * r2 + qq] >= 0 || FaceValue(f, ax, o1, o2, pp, qq) < thr) continue;
                                lab[pp * r2 + qq] = id;
                                stack.Push((pp, qq));
                            }
                    }
                    openings.Add((best, bi, bj, id));
                }
            openings.Sort((x, y) => y.best.CompareTo(x.best));

            var done = new bool[openings.Count];   // indexed by opening id
            var accepted = new List<CrystalChannel>();
            int tried = 0;
            int maxChannels = Math.Max(1, opt.MaxChannelsPerAxis);
            int maxTries = 4 * maxChannels + 16;   // small closed pockets on the face fail quickly
            foreach (var op in openings)
            {
                if (done[op.id]) continue;
                if (accepted.Count >= maxChannels || tried >= maxTries) break;
                token.ThrowIfCancellationRequested();
                tried++;
                done[op.id] = true;

                var start = new int[3];
                start[ax] = 0; start[o1] = op.i1; start[o2] = op.i2;
                int startCompact = compact[f.Lin(start[0], start[1], start[2])];
                if (startCompact < 0) continue;

                var states = Search(f, opt, ax, thr, compact, lin, work, startCompact, token);

                // openings crossed by the path or reached by a failed search are not tried again
                if (states == null)
                {
                    foreach (int s in work.Closed) MarkFace(f, ax, o1, o2, lin, lab, done, s);
                    continue;
                }
                foreach (int s in states) MarkFace(f, ax, o1, o2, lin, lab, done, s);

                var ch = MakeChannel(f, opt, ax, states, lin);
                if (ch == null) continue;
                if (accepted.Any(other => InsideOther(f, ch, other))) continue;
                accepted.Add(ch);
                log?.Invoke("[Channels] " + ch.AxisName + (accepted.Count) + " found");
            }
            return accepted;
        }

        private static float FaceValue(ChannelField f, int ax, int o1, int o2, int a, int b)
        {
            // voxel (0, a, b), (a, 0, b) or (a, b, 0): the two other axes are in increasing order
            return ax == 0 ? f.S[f.Lin(0, a, b)] : ax == 1 ? f.S[f.Lin(a, 0, b)] : f.S[f.Lin(a, b, 0)];
        }

        private static void MarkFace(ChannelField f, int ax, int o1, int o2, int[] lin, int[] lab, bool[] done, int state)
        {
            int cid = state / 3;
            int q = lin[cid];
            int[] res = f.Res;
            int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
            int[] c = { i, j, k };
            if (c[ax] != 0) return;
            int id = lab[c[o1] * res[o2] + c[o2]];
            if (id >= 0 && id < done.Length) done[id] = true;
        }

        /// <summary>
        /// Weighted A* over the states (free voxel, period p ∈ {−1, 0, 1}) from the start voxel (p = 0)
        /// to the same voxel in period 1. Returns the state sequence or null.
        /// </summary>
        private static List<int>? Search(ChannelField f, ChannelTraceOptions opt, int ax, float thr,
                                         int[] compact, int[] lin, SearchWork w, int startCompact, CancellationToken token)
        {
            int[] res = f.Res;
            int rax = res[ax];
            int window = Math.Max(2, rax / 2);
            float wgt = Math.Max(0f, opt.Centring);
            float rmax = Math.Max(0.1f, f.MaxRadius);
            float mmin = 1f + wgt / rmax;
            float sp = f.PlaneSpacing[ax];

            var stepLen = new float[Dx.Length];
            for (int d = 0; d < Dx.Length; d++) stepLen[d] = f.Vec(Dx[d], Dy[d], Dz[d]).Length();

            w.Id++;
            if (w.Id == int.MaxValue) { Array.Clear(w.Stamp); w.Id = 1; }
            int id = w.Id;
            w.Queue.Clear();
            w.Closed.Clear();

            int start = startCompact * 3 + 1;
            int goal = startCompact * 3 + 2;
            w.Stamp[start] = id; w.G[start] = 0f; w.Parent[start] = -1;
            w.Queue.Enqueue(start, mmin * rax * sp);

            Span<int> nc = stackalloc int[3];
            int iter = 0;
            while (w.Queue.TryDequeue(out int s, out _))
            {
                if ((++iter & 0xFFF) == 0) token.ThrowIfCancellationRequested();
                if (w.Stamp[s] != id || w.G[s] < 0f) continue;      // closed already
                float gs = w.G[s];
                w.G[s] = -1f - gs;                                     // closed, keeps g as −1 − g
                w.Closed.Add(s);
                if (s == goal)
                {
                    var path = new List<int>();
                    for (int t = s; t >= 0; t = w.Parent[t]) path.Add(t);
                    path.Reverse();
                    return path;
                }

                int cid = s / 3, p = s % 3 - 1;
                int q = lin[cid];
                int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
                float invR = 1f / Math.Max(f.S[q], 0.1f);

                for (int d = 0; d < Dx.Length; d++)
                {
                    int np = p;
                    nc[0] = i + Dx[d]; nc[1] = j + Dy[d]; nc[2] = k + Dz[d];
                    if (nc[ax] < 0) { nc[ax] += rax; np--; }
                    else if (nc[ax] >= rax) { nc[ax] -= rax; np++; }
                    if (np < -1 || np > 1) continue;
                    int uAx = nc[ax] + np * rax;
                    if (uAx < -window || uAx > rax + window) continue;
                    for (int a = 0; a < 3; a++) if (a != ax) nc[a] = ChannelField.Wrap(nc[a], res[a]);
                    int nq = f.Lin(nc[0], nc[1], nc[2]);
                    int ncid = compact[nq];
                    if (ncid < 0) continue;
                    int ns = ncid * 3 + (np + 1);
                    if (w.Stamp[ns] == id && w.G[ns] < 0f) continue;
                    float cost = stepLen[d] * (1f + wgt * 0.5f * (invR + 1f / Math.Max(f.S[nq], 0.1f)));
                    float ng = gs + cost;
                    if (w.Stamp[ns] != id || ng < w.G[ns])
                    {
                        w.Stamp[ns] = id;
                        w.G[ns] = ng;
                        w.Parent[ns] = s;
                        float h = mmin * Math.Abs(rax - uAx) * sp;
                        w.Queue.Enqueue(ns, ng + h);
                    }
                }
            }
            return null;
        }

        #endregion

        #region Channel from the path

        private static CrystalChannel? MakeChannel(ChannelField f, ChannelTraceOptions opt, int ax, List<int> states, int[] lin)
        {
            if (states.Count < 3) return null;
            int[] res = f.Res;
            int m = states.Count;
            var u = new float[m * 3];
            float minR = float.MaxValue; int minAt = 0;
            int[] prev = new int[3];
            for (int t = 0; t < m; t++)
            {
                int s = states[t];
                int q = lin[s / 3];
                int p = s % 3 - 1;
                int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
                int[] c = { i, j, k };
                if (t == 0)
                {
                    for (int a = 0; a < 3; a++) u[a] = c[a];
                }
                else
                {
                    for (int a = 0; a < 3; a++)
                    {
                        int dlt = c[a] - prev[a];
                        if (dlt > res[a] / 2) dlt -= res[a];
                        else if (dlt < -res[a] / 2) dlt += res[a];
                        u[t * 3 + a] = u[(t - 1) * 3 + a] + dlt;
                    }
                }
                prev = c;
                float r = f.S[q];
                if (r < minR) { minR = r; minAt = t; }
            }

            // period translation in index space (multiples of the resolution)
            var tu = new float[3];
            for (int a = 0; a < 3; a++) tu[a] = u[(m - 1) * 3 + a] - u[a];
            int na = (int)Math.Round(tu[0] / res[0]), nb = (int)Math.Round(tu[1] / res[1]), nc = (int)Math.Round(tu[2] / res[2]);
            for (int a = 0; a < 3; a++) tu[a] = (a == 0 ? na : a == 1 ? nb : nc) * res[a];

            // periodic Laplacian smoothing of the m − 1 distinct points
            int nPts = m - 1;
            var pts = new float[nPts * 3];
            Array.Copy(u, pts, nPts * 3);
            var tmp = new float[nPts * 3];
            for (int it = 0; it < Math.Max(0, opt.SmoothingIterations); it++)
            {
                for (int t = 0; t < nPts; t++)
                    for (int a = 0; a < 3; a++)
                    {
                        float pv = t > 0 ? pts[(t - 1) * 3 + a] : pts[(nPts - 1) * 3 + a] - tu[a];
                        float nx = t < nPts - 1 ? pts[(t + 1) * 3 + a] : pts[a] + tu[a];
                        float cur = pts[t * 3 + a];
                        tmp[t * 3 + a] = cur + 0.5f * (0.5f * (pv + nx) - cur);
                    }
                Array.Copy(tmp, pts, pts.Length);
            }

            var ch = new CrystalChannel
            {
                Axis = ax,
                ShiftA = na, ShiftB = nb, ShiftC = nc,
                Translation = f.Vec(tu[0], tu[1], tu[2]),
                MinFreeRadius = Math.Max(0f, minR),
                StartFractional = new XnaVector3(u[0] / res[0], u[1] / res[1], u[2] / res[2]),
                BottleneckFractional = new XnaVector3(
                    Frac(u[minAt * 3], res[0]), Frac(u[minAt * 3 + 1], res[1]), Frac(u[minAt * 3 + 2], res[2]))
            };

            ch.IndexPath = new float[(nPts + 1) * 3];
            Array.Copy(pts, ch.IndexPath, nPts * 3);
            for (int a = 0; a < 3; a++) ch.IndexPath[nPts * 3 + a] = pts[a] + tu[a];

            ch.Radius = new float[nPts + 1];
            double sumR = 0, len = 0;
            for (int t = 0; t <= nPts; t++)
            {
                float x = ch.IndexPath[t * 3], y = ch.IndexPath[t * 3 + 1], z = ch.IndexPath[t * 3 + 2];
                ch.Path.Add(f.Pos(x, y, z));
                ch.Radius[t] = Math.Max(0f, f.Sample(x, y, z));
                if (t < nPts) sumR += ch.Radius[t];
                if (t > 0) len += (ch.Path[t] - ch.Path[t - 1]).Length();
            }
            ch.Length = (float)len;
            ch.MeanFreeRadius = (float)(sumR / Math.Max(1, nPts));
            return ch;
        }

        private static float Frac(float v, int n)
        {
            float x = v / n;
            return x - (float)Math.Floor(x);
        }

        /// <summary>True when more than half of the points of <paramref name="ch"/> lie in the lumen of <paramref name="other"/>.</summary>
        private static bool InsideOther(ChannelField f, CrystalChannel ch, CrystalChannel other)
        {
            if (other.Axis != ch.Axis) return false;
            int[] res = f.Res;
            int n1 = ch.Radius.Length - 1, n2 = other.Radius.Length - 1;
            if (n1 <= 0 || n2 <= 0) return false;
            float minDist = 2f * f.VoxelSize;
            int inside = 0;
            for (int t = 0; t < n1; t++)
            {
                float best = float.MaxValue, rr = 0f;
                for (int s = 0; s < n2; s++)
                {
                    float du = ch.IndexPath[t * 3] - other.IndexPath[s * 3];
                    float dv = ch.IndexPath[t * 3 + 1] - other.IndexPath[s * 3 + 1];
                    float dw = ch.IndexPath[t * 3 + 2] - other.IndexPath[s * 3 + 2];
                    du -= res[0] * (float)Math.Round(du / res[0]);
                    dv -= res[1] * (float)Math.Round(dv / res[1]);
                    dw -= res[2] * (float)Math.Round(dw / res[2]);
                    float dd = f.Vec(du, dv, dw).LengthSquared();
                    if (dd < best) { best = dd; rr = other.Radius[s]; }
                }
                float lim = Math.Max(rr, minDist);
                if (best < lim * lim) inside++;
            }
            return inside > n1 / 2;
        }

        #endregion

        #region Channel volume

        /// <summary>
        /// Surface of the channel volume: iso-surface F = 0 of F = min(free radius, envelope), where the
        /// envelope is max_i (R_i − |x − p_i|) over the path points (and their images one period before and
        /// after), R_i = min(k·r_i, r_i + extra) and at least r_i + 0.3 Å. F is cut at the two cell faces and the
        /// caps there are removed, so the volumes of neighbouring cells join without a seam.
        /// </summary>
        private static void BuildVolume(ChannelField f, CrystalChannel ch, ChannelTraceOptions opt)
        {
            ch.Vertices = Array.Empty<XnaVector3>();
            ch.Normals = Array.Empty<XnaVector3>();
            ch.Indices = Array.Empty<int>();
            int[] res = f.Res;
            int ax = ch.Axis;
            int nPath = ch.Radius.Length;
            if (nPath < 3) return;
            int nPts = nPath - 1;
            var tu = new float[3];
            for (int a = 0; a < 3; a++) tu[a] = ch.IndexPath[nPts * 3 + a] - ch.IndexPath[a];

            float k = Math.Max(1f, opt.EnvelopeFactor);
            float extra = Math.Max(0.3f, opt.EnvelopeMaxExtra);
            var R = new float[nPts];
            float rMaxEnv = 0f;
            for (int t = 0; t < nPts; t++)
            {
                float r = ch.Radius[t];
                R[t] = Math.Max(Math.Min(k * r, r + extra), r + 0.3f);
                rMaxEnv = Math.Max(rMaxEnv, R[t]);
            }

            // path points with the images one period before and after (index space + Cartesian)
            int np3 = nPts * 3;
            var pu = new float[np3 * 3];
            var pr = new float[np3];
            var px = new XnaVector3[np3];
            for (int img = -1; img <= 1; img++)
                for (int t = 0; t < nPts; t++)
                {
                    int q = (img + 1) * nPts + t;
                    for (int a = 0; a < 3; a++) pu[q * 3 + a] = ch.IndexPath[t * 3 + a] + img * tu[a];
                    pr[q] = R[t];
                    px[q] = f.Vec(pu[q * 3], pu[q * 3 + 1], pu[q * 3 + 2]);
                }
            // sorted by the axial coordinate for range queries
            var order = Enumerable.Range(0, np3).OrderBy(q => pu[q * 3 + ax]).ToArray();
            var axial = order.Select(q => pu[q * 3 + ax]).ToArray();
            float axialReach = rMaxEnv / Math.Max(1e-4f, f.PlaneSpacing[ax]) + 1f;

            // domain
            var lo = new int[3];
            var hi = new int[3];
            for (int a = 0; a < 3; a++)
            {
                if (a == ax) { lo[a] = -1; hi[a] = res[a] + 1; continue; }
                float mn = float.MaxValue, mx = float.MinValue;
                for (int t = 0; t < nPts; t++) { mn = Math.Min(mn, ch.IndexPath[t * 3 + a]); mx = Math.Max(mx, ch.IndexPath[t * 3 + a]); }
                mn = Math.Min(mn, ch.IndexPath[nPts * 3 + a]); mx = Math.Max(mx, ch.IndexPath[nPts * 3 + a]);
                int marg = (int)Math.Ceiling(rMaxEnv / Math.Max(1e-4f, f.PlaneSpacing[a])) + 2;
                lo[a] = (int)Math.Floor(mn) - marg;
                hi[a] = (int)Math.Ceiling(mx) + marg;
            }
            int nx = hi[0] - lo[0] + 1, ny = hi[1] - lo[1] + 1, nz = hi[2] - lo[2] + 1;
            long nodes = (long)nx * ny * nz;
            if (nodes > 40_000_000L || nodes <= 0) return;

            var F = new float[nodes];
            float wallValue = -0.5f * f.VoxelSize;
            Parallel.For(0, nx, ii =>
            {
                int[] uc = new int[3];
                for (int jj = 0; jj < ny; jj++)
                    for (int kk = 0; kk < nz; kk++)
                    {
                        long li = ((long)ii * ny + jj) * nz + kk;
                        uc[0] = lo[0] + ii; uc[1] = lo[1] + jj; uc[2] = lo[2] + kk;
                        if (uc[ax] < 0 || uc[ax] > res[ax]) { F[li] = -1e6f; continue; }
                        float s = f.At(uc[0], uc[1], uc[2]);
                        // walls carry −1 in the cavity grid; −½ voxel puts the wall surface about halfway
                        // between a wall node and the next free node
                        if (s <= 0f) { F[li] = s < 0f ? wallValue : 0f; continue; }
                        var x = f.Vec(uc[0], uc[1], uc[2]);
                        float ua = uc[ax];
                        int from = LowerBound(axial, ua - axialReach);
                        float env = -1e6f;
                        for (int o = from; o < axial.Length && axial[o] <= ua + axialReach; o++)
                        {
                            int q = order[o];
                            float v = pr[q] - (x - px[q]).Length();
                            if (v > env) env = v;
                        }
                        F[li] = Math.Min(s, env);
                    }
            });

            // marching cubes on the index lattice (vertices welded per lattice edge)
            var verts = new List<XnaVector3>();
            var vAx = new List<float>();
            var idx = new List<int>();
            var edgeMap = new Dictionary<long, int>();
            var edgeTable = MarchingCubesTables.EdgeTable;
            var triTable = MarchingCubesTables.TriTable;
            var econ = MarchingCubesTables.EdgeConnections;
            int[] cox = { 0, 1, 1, 0, 0, 1, 1, 0 };
            int[] coy = { 0, 0, 1, 1, 0, 0, 1, 1 };
            int[] coz = { 0, 0, 0, 0, 1, 1, 1, 1 };
            var val = new float[8];
            var ids = new int[12];
            bool flip = !f.RightHanded;

            for (int ii = 0; ii < nx - 1; ii++)
                for (int jj = 0; jj < ny - 1; jj++)
                    for (int kk = 0; kk < nz - 1; kk++)
                    {
                        int cube = 0;
                        for (int c = 0; c < 8; c++)
                        {
                            val[c] = F[((long)(ii + cox[c]) * ny + (jj + coy[c])) * nz + (kk + coz[c])];
                            if (val[c] > 0f) cube |= 1 << c;
                        }
                        if (cube == 0 || cube == 255) continue;
                        int edges = edgeTable[cube];
                        if (edges == 0) continue;
                        for (int e = 0; e < 12; e++)
                        {
                            if ((edges & (1 << e)) == 0) continue;
                            int c0 = econ[e, 0], c1 = econ[e, 1];
                            int ai = ii + cox[c0], aj = jj + coy[c0], ak = kk + coz[c0];
                            int bi = ii + cox[c1], bj = jj + coy[c1], bk = kk + coz[c1];
                            int dir = ai != bi ? 0 : aj != bj ? 1 : 2;
                            int mi = Math.Min(ai, bi), mj = Math.Min(aj, bj), mk = Math.Min(ak, bk);
                            long key = (((long)mi * ny + mj) * nz + mk) * 3 + dir;
                            if (!edgeMap.TryGetValue(key, out int vid))
                            {
                                float va = val[c0], vb = val[c1];
                                float t = Math.Abs(vb - va) > 1e-12f ? (0f - va) / (vb - va) : 0.5f;
                                t = Math.Clamp(t, 0f, 1f);
                                float uu = lo[0] + ai + t * (bi - ai);
                                float vv = lo[1] + aj + t * (bj - aj);
                                float ww = lo[2] + ak + t * (bk - ak);
                                vid = verts.Count;
                                verts.Add(f.Pos(uu, vv, ww));
                                vAx.Add(ax == 0 ? uu : ax == 1 ? vv : ww);
                                edgeMap[key] = vid;
                            }
                            ids[e] = vid;
                        }
                        for (int q = 0; q < 15; q += 3)
                        {
                            int e0 = triTable[cube, q];
                            if (e0 < 0) break;
                            int e1 = triTable[cube, q + 1], e2 = triTable[cube, q + 2];
                            int a0 = ids[e0], a1 = ids[e1], a2 = ids[e2];
                            if (a0 == a1 || a1 == a2 || a0 == a2) continue;
                            // caps on the cell faces are left out (the surface stays open there)
                            if (OnFace(vAx, a0, a1, a2, 0f) || OnFace(vAx, a0, a1, a2, res[ax])) continue;
                            // "inside = above iso" gives inward normals in the table order: e0, e2, e1 turns them out
                            idx.Add(a0);
                            if (flip) { idx.Add(a1); idx.Add(a2); }
                            else { idx.Add(a2); idx.Add(a1); }
                        }
                    }

            var normals = new XnaVector3[verts.Count];
            for (int t = 0; t + 2 < idx.Count; t += 3)
            {
                var nrm = XnaVector3.Cross(verts[idx[t + 1]] - verts[idx[t]], verts[idx[t + 2]] - verts[idx[t]]);
                normals[idx[t]] += nrm; normals[idx[t + 1]] += nrm; normals[idx[t + 2]] += nrm;
            }
            for (int i = 0; i < normals.Length; i++)
            {
                float l = normals[i].Length();
                normals[i] = l > 1e-12f ? normals[i] / l : XnaVector3.UnitZ;
            }
            ch.Vertices = verts.ToArray();
            ch.Normals = normals;
            ch.Indices = idx.ToArray();
        }

        private static bool OnFace(List<float> vAx, int a, int b, int c, float plane)
        {
            const float tol = 1e-3f;
            return Math.Abs(vAx[a] - plane) < tol && Math.Abs(vAx[b] - plane) < tol && Math.Abs(vAx[c] - plane) < tol;
        }

        private static int LowerBound(float[] sorted, float value)
        {
            int lo = 0, hi = sorted.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) >> 1;
                if (sorted[mid] < value) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        #endregion
    }
}
