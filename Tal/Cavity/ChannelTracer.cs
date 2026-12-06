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

        /// <summary>Largest number of channels per axis.</summary>
        public int MaxChannelsPerAxis = 12;

        /// <summary>Largest number of branches per axis.</summary>
        public int MaxBranchesPerAxis = 24;

        /// <summary>Laplacian smoothing passes of the path (periodic).</summary>
        public int SmoothingIterations = 4;
    }

    /// <summary>
    /// One channel of the crystal along a cell axis (one lattice period long), or a branch of the channel
    /// network of that axis (a second route between two junctions, or a strand that joins a channel).
    /// </summary>
    public sealed class CrystalChannel
    {
        /// <summary>0 = a, 1 = b, 2 = c.</summary>
        public int Axis;
        /// <summary>Number of the channel (or of the branch) along its axis (1, 2, ...).</summary>
        public int Index;
        /// <summary>True for a branch; its ends lie on a junction with the channel network or on a cell face.</summary>
        public bool IsBranch;
        /// <summary>Channel the branch belongs to (its <see cref="Index"/>).</summary>
        public int ParentIndex;

        /// <summary>
        /// Smoothed centre line in the cavity frame (Å). For a channel the last point is the first one +
        /// <see cref="Translation"/>; a branch starts and ends on a junction point of the network or on a cell face.
        /// </summary>
        public List<XnaVector3> Path = new List<XnaVector3>();
        /// <summary>Free radius (distance to the walls, Å) at the points of <see cref="Path"/>.</summary>
        public float[] Radius = Array.Empty<float>();
        /// <summary>
        /// Parts of the path and of its lattice translates inside the unit cell, for drawing: a channel on a face or an
        /// edge of the cell has parts on all the equivalent faces or edges.
        /// </summary>
        public List<ChannelPiece> Pieces = new List<ChannelPiece>();
        /// <summary>Same path in grid index coordinates (unwrapped).</summary>
        internal float[] IndexPath = Array.Empty<float>();
        /// <summary>Cell voxel (linear index) of each path point of a channel; used to compare routes.</summary>
        internal int[] Voxels = Array.Empty<int>();
        /// <summary>Lattice period in grid index coordinates.</summary>
        internal readonly float[] TranslationIndex = new float[3];
        /// <summary>Unsmoothed voxel route of one period (index coordinates, without the closing point); a branch keeps the route it was cut from.</summary>
        internal float[] RawRoute = Array.Empty<float>();
        /// <summary>Branch: its points in the route, and whether its ends are joined to the network.</summary>
        internal int[] RouteIndices = Array.Empty<int>();
        internal bool JunctionAtStart, JunctionAtEnd;
        /// <summary>Branch: channels and branches it was joined to.</summary>
        internal List<CrystalChannel> Network = new List<CrystalChannel>();

        internal CrystalChannel ShallowClone() => (CrystalChannel)MemberwiseClone();

        /// <summary>Lattice translation of one period (Cartesian, Å).</summary>
        public XnaVector3 Translation;
        /// <summary>The same translation in cells (n_a, n_b, n_c).</summary>
        public int ShiftA, ShiftB, ShiftC;
        /// <summary>Fractional coordinates of the first point (channel: entry on the cell face).</summary>
        public XnaVector3 StartFractional;
        /// <summary>Fractional coordinates of the last point.</summary>
        public XnaVector3 EndFractional;
        /// <summary>Fractional coordinates of the narrowest point.</summary>
        public XnaVector3 BottleneckFractional;

        /// <summary>Length of the centre line (per period for a channel, Å).</summary>
        public float Length;
        /// <summary>Smallest free radius along the path (Å) = half of the limiting diameter.</summary>
        public float MinFreeRadius;
        /// <summary>Mean free radius along the path (Å).</summary>
        public float MeanFreeRadius;

        public string AxisName => Axis == 0 ? "a" : Axis == 1 ? "b" : "c";

        /// <summary>a1, a2, ... for channels; "a branch 1 (a1)" for branches.</summary>
        public string Label => IsBranch ? $"{AxisName} branch {Index} ({AxisName}{ParentIndex})" : $"{AxisName}{Index}";

        public string Describe()
        {
            if (IsBranch)
                return string.Format(CultureInfo.InvariantCulture,
                    "{0}: limiting diameter {1:0.00} Å, mean {2:0.00} Å, length {3:0.0} Å, from ({4:0.000}, {5:0.000}, {6:0.000}) to ({7:0.000}, {8:0.000}, {9:0.000})",
                    Label, 2f * MinFreeRadius, 2f * MeanFreeRadius, Length,
                    StartFractional.X, StartFractional.Y, StartFractional.Z, EndFractional.X, EndFractional.Y, EndFractional.Z);
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: limiting diameter {1:0.00} Å, mean {2:0.00} Å, length {3:0.0} Å per period, translation [{4} {5} {6}], entry ({7:0.000}, {8:0.000}, {9:0.000})",
                Label, 2f * MinFreeRadius, 2f * MeanFreeRadius, Length, ShiftA, ShiftB, ShiftC,
                StartFractional.X, StartFractional.Y, StartFractional.Z);
        }
    }

    /// <summary>Part of a channel path inside the unit cell (cavity frame), with the free radius at its points.</summary>
    public sealed class ChannelPiece
    {
        public List<XnaVector3> Points = new List<XnaVector3>();
        public float[] Radius = Array.Empty<float>();
    }

    /// <summary>Surface of the channel network of one axis inside the unit cell (cavity frame), open at the cell faces.</summary>
    public sealed class ChannelVolume
    {
        public int Axis;
        public XnaVector3[] Vertices = Array.Empty<XnaVector3>();
        public XnaVector3[] Normals = Array.Empty<XnaVector3>();
        public int[] Indices = Array.Empty<int>();
        /// <summary>Free diameter (Å) of the path point nearest to each vertex (for the colouring by width).</summary>
        public float[] FreeDiameter = Array.Empty<float>();
    }

    /// <summary>Channels, branches and volumes of one search.</summary>
    public sealed class ChannelTraceResult
    {
        public List<CrystalChannel> Channels = new List<CrystalChannel>();
        public List<ChannelVolume> Volumes = new List<ChannelVolume>();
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
    /// free diameter are walls; a step costs its length × (1 + w / r).
    /// A route that runs mostly inside the channels found so far gives branches: its parts outside them that
    /// are separated from the found channels by a wall in the same cross-section, joined to the nearest point of
    /// the network. Further routes are searched from every channel with the found ones made 5× more expensive,
    /// which finds loops and forks that have no opening of their own on the face.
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
        private const int PARALLEL_MAX_FREE_VOXELS = 2_500_000;   // 3 × 36 bytes per free voxel for the 3 searches
        private const float INSIDE_PENALTY = 4f;       // cost × (1 + 4) inside the found channels
        private const int ALTERNATIVE_ROUTES = 3;      // further searches per channel
        private const float SEPARATED_FRACTION = 0.3f;
        // the search always uses this smoothing to tell channels and branches apart; another value set by the user
        // only reshapes the found paths (Resmooth), so the result does not depend on it and no new search is needed
        private const int SEARCH_SMOOTHING = 4;
        private const int COARSE_MIN_FREE_VOXELS = 60_000;         // smaller voids: exact search of the alternative routes
        private const int CORRIDOR_BLOCKS = 3;                     // half-width of the refinement corridor (blocks of 2 voxels)

        /// <summary>Finds the channels and branches along the requested axes and builds their volumes.</summary>
        public static ChannelTraceResult Trace(ChannelField field, ChannelTraceOptions opt, bool[] axes,
                                               CancellationToken token, Action<string>? log = null,
                                               Action<int, string>? progress = null)
        {
            var sink = new ProgressSink(progress, axes);
            var result = new ChannelTraceResult();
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

            // reciprocal free radius (cost of a step) and the directions in which each part of the void percolates
            var invR = new float[n];
            Parallel.For(0, res[0], i =>
            {
                int from = i * res[1] * res[2], to = from + res[1] * res[2];
                for (int q = from; q < to; q++) invR[q] = 1f / Math.Max(field.S[q], 0.1f);
            });
            var perc = new Percolation(field, compact, lin, token);

            // the three axes are independent: searched in parallel when the search arrays fit in memory
            var axisList = Enumerable.Range(0, 3).Where(a => axes != null && a < axes.Length && axes[a]).ToList();
            var states = new AxisState?[3];
            bool parallel = axisList.Count > 1 && mc <= PARALLEL_MAX_FREE_VOXELS;
            if (parallel)
            {
                var po = new ParallelOptions { CancellationToken = token };
                Parallel.ForEach(axisList, po, ax =>
                {
                    var work = new SearchWork(3 * mc);
                    states[ax] = TraceAxis(field, opt, ax, thr, compact, lin, invR, perc, work, token, log, sink);
                });
            }
            else
            {
                var work = new SearchWork(3 * mc);
                foreach (int ax in axisList)
                {
                    token.ThrowIfCancellationRequested();
                    states[ax] = TraceAxis(field, opt, ax, thr, compact, lin, invR, perc, work, token, log, sink);
                }
            }
            foreach (int ax in axisList)
            {
                var st = states[ax];
                if (st == null) continue;
                result.Channels.AddRange(st.Mains);
                result.Channels.AddRange(st.Branches);
            }

            int smoothing = Math.Max(0, opt.SmoothingIterations);
            if (smoothing != SEARCH_SMOOTHING) result.Channels = Resmooth(field, result.Channels, smoothing);
            else foreach (var ch in result.Channels) ch.Pieces = BuildPieces(field, ch);
            result.Volumes = RebuildVolumes(field, result.Channels, opt, token, sink);
            sink.Done();
            return result;
        }

        /// <summary>Volumes of the channel networks (one per axis) for the given envelope, without a new search.</summary>
        public static List<ChannelVolume> RebuildVolumes(ChannelField field, IReadOnlyList<CrystalChannel> channels,
                                                         ChannelTraceOptions opt, CancellationToken token,
                                                         Action<int, string>? progress = null)
        {
            var sink = new ProgressSink(progress, null);
            var list = RebuildVolumes(field, channels, opt, token, sink);
            sink.Done();
            return list;
        }

        private static List<ChannelVolume> RebuildVolumes(ChannelField field, IReadOnlyList<CrystalChannel> channels,
                                                          ChannelTraceOptions opt, CancellationToken token, ProgressSink sink)
        {
            var list = new List<ChannelVolume>();
            var axesWithPaths = Enumerable.Range(0, 3)
                .Where(a => channels.Any(c => c.Axis == a && c.Radius.Length >= 2)).ToList();
            int parts = axesWithPaths.Count;
            if (parts == 0) return list;
            var built = new ChannelVolume?[parts];
            var fractions = new float[parts];
            void Build(int i)
            {
                int ax = axesWithPaths[i];
                token.ThrowIfCancellationRequested();
                var polys = channels.Where(c => c.Axis == ax && c.Radius.Length >= 2).ToList();
                built[i] = BuildAxisVolume(field, ax, polys, opt, token, frac =>
                {
                    float total;
                    lock (fractions)
                    {
                        fractions[i] = Math.Max(fractions[i], frac);
                        total = fractions.Sum() / parts;
                    }
                    sink.Volume(total, ax);
                });
            }
            // the axes in parallel unless the grids are very large (one grid of floats per axis)
            long nodes = (long)(field.Res[0] + 3) * (field.Res[1] + 3) * (field.Res[2] + 3);
            if (parts > 1 && nodes <= 15_000_000L)
                Parallel.For(0, parts, new ParallelOptions { CancellationToken = token }, Build);
            else
                for (int i = 0; i < parts; i++) Build(i);
            foreach (var v in built) if (v != null) list.Add(v);
            return list;
        }

        /// <summary>
        /// Progress of a search: the axes (searched in parallel) make 0–80 %, the volumes 80–100 %. A rebuild of the
        /// volumes alone makes 0–100 %. Reported to the main window through the callback (throttled there).
        /// </summary>
        private sealed class ProgressSink
        {
            private readonly Action<int, string>? _callback;
            private readonly float[] _axis = new float[3];
            private readonly int _axisCount;
            private readonly bool _withSearch;
            private readonly object _lock = new object();
            private int _last = -1;

            public ProgressSink(Action<int, string>? callback, bool[]? axes)
            {
                _callback = callback;
                _withSearch = axes != null;
                _axisCount = axes == null ? 0 : Math.Max(1, axes.Count(a => a));
            }

            public void Axis(int ax, float fraction)
            {
                if (_callback == null || ax < 0 || ax > 2) return;
                float total;
                lock (_lock)
                {
                    _axis[ax] = Math.Clamp(fraction, _axis[ax], 1f);
                    total = (_axis[0] + _axis[1] + _axis[2]) / _axisCount;
                }
                Send((int)(80f * total), "Channels: searching along a, b and c...");
            }

            public void Volume(float fraction, int ax)
            {
                if (_callback == null) return;
                float f = Math.Clamp(fraction, 0f, 1f);
                int p = _withSearch ? 80 + (int)(20f * f) : (int)(100f * f);
                Send(p, $"Channels: volume along {(ax == 0 ? "a" : ax == 1 ? "b" : "c")}...");
            }

            public void Done() => Send(100, "Channels: done");

            private void Send(int percent, string message)
            {
                lock (_lock)
                {
                    if (percent <= _last && percent < 100) return;
                    _last = percent;
                }
                _callback?.Invoke(percent, message);
            }
        }

        #region Search

        private sealed class SearchWork
        {
            /// <summary>One array of structures: cost, parent and stamp of a state are used together.</summary>
            public struct Node { public float G; public int Parent; public int Stamp; }

            public readonly Node[] Nodes;
            public int Id;
            public readonly PriorityQueue<int, float> Queue = new PriorityQueue<int, float>();
            public readonly List<int> Closed = new List<int>();

            public SearchWork(int states) { Nodes = new Node[states]; }
        }

        /// <summary>
        /// Connected parts of the free void (26 neighbours, periodic) with the lattice translations that join a part to itself.
        /// A channel along an axis from a voxel exists only when these translations can be combined to one period along
        /// the axis, so the hopeless searches (closed pockets, channels along another axis) are skipped.
        /// </summary>
        private sealed class Percolation
        {
            private readonly int[] _part;
            private readonly List<int[]> _gcd = new List<int[]>();

            public Percolation(ChannelField f, int[] compact, int[] lin, CancellationToken token)
            {
                int[] res = f.Res;
                int mc = lin.Length;
                _part = new int[mc];
                Array.Fill(_part, -1);
                var shift = new int[mc * 3];       // cell in which the voxel was reached
                var queue = new int[mc];
                for (int seed = 0; seed < mc; seed++)
                {
                    if (_part[seed] >= 0) continue;
                    token.ThrowIfCancellationRequested();
                    int id = _gcd.Count;
                    var gcd = new int[3];
                    _gcd.Add(gcd);
                    _part[seed] = id;
                    int head = 0, tail = 0;
                    queue[tail++] = seed;
                    while (head < tail)
                    {
                        if ((head & 0xFFFF) == 0) token.ThrowIfCancellationRequested();
                        int c = queue[head++];
                        int q = lin[c];
                        int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
                        int sa = shift[c * 3], sb = shift[c * 3 + 1], sc = shift[c * 3 + 2];
                        for (int d = 0; d < Dx.Length; d++)
                        {
                            int ni = i + Dx[d], nj = j + Dy[d], nk = k + Dz[d];
                            int na = sa, nb = sb, nc = sc;
                            if (ni < 0) { ni += res[0]; na--; } else if (ni >= res[0]) { ni -= res[0]; na++; }
                            if (nj < 0) { nj += res[1]; nb--; } else if (nj >= res[1]) { nj -= res[1]; nb++; }
                            if (nk < 0) { nk += res[2]; nc--; } else if (nk >= res[2]) { nk -= res[2]; nc++; }
                            int m = compact[(ni * res[1] + nj) * res[2] + nk];
                            if (m < 0) continue;
                            if (_part[m] < 0)
                            {
                                _part[m] = id;
                                shift[m * 3] = na; shift[m * 3 + 1] = nb; shift[m * 3 + 2] = nc;
                                queue[tail++] = m;
                                continue;
                            }
                            // reached again in another cell: the difference is a translation of this part
                            int da = na - shift[m * 3], db = nb - shift[m * 3 + 1], dc = nc - shift[m * 3 + 2];
                            if (da != 0) gcd[0] = Gcd(gcd[0], Math.Abs(da));
                            if (db != 0) gcd[1] = Gcd(gcd[1], Math.Abs(db));
                            if (dc != 0) gcd[2] = Gcd(gcd[2], Math.Abs(dc));
                        }
                    }
                }
            }

            private static int Gcd(int a, int b) { while (b != 0) (a, b) = (b, a % b); return a; }

            public bool Along(int compactVoxel, int axis) => _gcd[_part[compactVoxel]][axis] == 1;
        }

        /// <summary>Channels, branches and the voxels inside them, for one axis.</summary>
        private sealed class AxisState
        {
            public readonly List<CrystalChannel> Mains = new List<CrystalChannel>();
            public readonly List<CrystalChannel> Branches = new List<CrystalChannel>();
            public readonly byte[] Lumen;
            public AxisState(int n) { Lumen = new byte[n]; }
            public List<CrystalChannel> All() { var l = new List<CrystalChannel>(Mains); l.AddRange(Branches); return l; }
        }

        private static AxisState TraceAxis(ChannelField f, ChannelTraceOptions opt, int ax, float thr,
                                           int[] compact, int[] lin, float[] invR, Percolation perc, SearchWork work,
                                           CancellationToken token, Action<string>? log, ProgressSink sink)
        {
            var heuristic = SliceHeuristic(f, opt, ax, thr, null);
            int[] res = f.Res;
            int o1 = ax == 0 ? 1 : 0, o2 = ax == 2 ? 1 : 2;
            int r2 = res[o2];
            var st = new AxisState(f.S.Length);
            var touched = new bool[res[o1] * r2];   // face voxels reached by a found path or a failed search
            int maxChannels = Math.Max(1, opt.MaxChannelsPerAxis);

            // pass 1: openings of voxels from which the void runs on along the axis for ±1.5 Å, so that a channel lying
            // in the face (e.g. along b in the face a = 0) does not join the openings of the channels along a;
            // pass 2: all free voxels of the face (narrow oblique channels), except openings already reached
            int column = Math.Max(1, (int)Math.Round(1.5f / Math.Max(1e-4f, f.PlaneSpacing[ax])));
            int pass = 0;
            foreach (int half in new[] { column, 0 })
            {
                float passFrom = pass == 0 ? 0f : 0.6f, passTo = pass == 0 ? 0.6f : 0.75f;
                pass++;
                var (lab, openings) = FaceOpenings(f, ax, o1, o2, thr, half);
                int processed = 0;
                var done = new bool[openings.Count];   // indexed by opening id
                for (int x = 0; x < touched.Length; x++)
                    if (touched[x] && lab[x] >= 0) done[lab[x]] = true;

                int tried = 0;
                int maxTries = 4 * maxChannels + 16;   // small closed pockets on the face fail quickly
                foreach (var op in openings)
                {
                    processed++;
                    sink.Axis(ax, passFrom + (passTo - passFrom) * processed / Math.Max(1, openings.Count));
                    if (done[op.id]) continue;
                    if (st.Mains.Count >= maxChannels || tried >= maxTries) break;
                    token.ThrowIfCancellationRequested();
                    done[op.id] = true;
                    touched[op.i1 * r2 + op.i2] = true;

                    var start = new int[3];
                    start[ax] = 0; start[o1] = op.i1; start[o2] = op.i2;
                    int startCompact = compact[f.Lin(start[0], start[1], start[2])];
                    if (startCompact < 0 || !perc.Along(startCompact, ax)) continue;
                    tried++;

                    var states = Search(f, opt, ax, compact, lin, invR, work, startCompact, token, null, heuristic, null);

                    // openings crossed by the path or reached by a failed search are not tried again
                    var reached = states ?? work.Closed;
                    foreach (int s in reached)
                    {
                        int fx = FaceIndex(f, ax, o1, o2, lin, s);
                        if (fx < 0) continue;
                        touched[fx] = true;
                        if (lab[fx] >= 0) done[lab[fx]] = true;
                    }
                    if (states == null) continue;

                    var cand = MakeChannel(f, opt, ax, states, lin);
                    if (cand != null) Consider(f, opt, ax, thr, cand, st, null);
                }
            }

            // further routes from every channel: loops and forks without an opening of their own
            var mainsNow = st.Mains.ToList();
            int mainNo = 0;
            foreach (var main in mainsNow)
            {
                sink.Axis(ax, 0.75f + 0.25f * mainNo++ / Math.Max(1, mainsNow.Count));
                if (main.Voxels.Length == 0) continue;
                int sc = compact[main.Voxels[0]];
                if (sc < 0) continue;
                for (int attempt = 0; attempt < ALTERNATIVE_ROUTES; attempt++)
                {
                    if (st.Branches.Count >= opt.MaxBranchesPerAxis) break;
                    token.ThrowIfCancellationRequested();
                    var states = SearchAlternative(f, opt, ax, thr, compact, lin, invR, work, sc, token, st.Lumen);
                    if (states == null) break;
                    var cand = MakeChannel(f, opt, ax, states, lin);
                    if (cand == null || Consider(f, opt, ax, thr, cand, st, main) == 0) break;
                }
            }

            sink.Axis(ax, 1f);
            int nb = st.Branches.Count;
            if (st.Mains.Count > 0)
                log?.Invoke($"[Channels] along {(ax == 0 ? "a" : ax == 1 ? "b" : "c")}: {st.Mains.Count} channel(s), {nb} branch(es)");
            return st;
        }

        /// <summary>
        /// Openings on the face of the axis: 8-connected components (periodic in the face) of the voxels whose free
        /// radius stays ≥ thr from −half to +half voxels along the axis; start = the voxel with the largest such radius.
        /// Sorted from the widest. The label array is indexed (i1 · N2 + i2).
        /// </summary>
        private static (int[] lab, List<(float best, int i1, int i2, int id)> openings) FaceOpenings(
            ChannelField f, int ax, int o1, int o2, float thr, int half)
        {
            int[] res = f.Res;
            int r1 = res[o1], r2 = res[o2];
            var score = new float[r1 * r2];
            var c = new int[3];
            for (int a = 0; a < r1; a++)
                for (int b = 0; b < r2; b++)
                {
                    c[o1] = a; c[o2] = b;
                    float m = float.MaxValue;
                    for (int j = -half; j <= half; j++)
                    {
                        c[ax] = j;
                        m = Math.Min(m, f.At(c[0], c[1], c[2]));
                    }
                    score[a * r2 + b] = m;
                }

            var lab = new int[r1 * r2];
            Array.Fill(lab, -1);
            var openings = new List<(float best, int i1, int i2, int id)>();
            var stack = new Stack<(int, int)>();
            for (int a = 0; a < r1; a++)
                for (int b = 0; b < r2; b++)
                {
                    if (lab[a * r2 + b] >= 0 || score[a * r2 + b] < thr) continue;
                    int id = openings.Count;
                    float best = -1f; int bi = a, bj = b;
                    lab[a * r2 + b] = id;
                    stack.Push((a, b));
                    while (stack.Count > 0)
                    {
                        var (p, q) = stack.Pop();
                        float v = score[p * r2 + q];
                        if (v > best) { best = v; bi = p; bj = q; }
                        for (int dp = -1; dp <= 1; dp++)
                            for (int dq = -1; dq <= 1; dq++)
                            {
                                int pp = ChannelField.Wrap(p + dp, r1), qq = ChannelField.Wrap(q + dq, r2);
                                if (lab[pp * r2 + qq] >= 0 || score[pp * r2 + qq] < thr) continue;
                                lab[pp * r2 + qq] = id;
                                stack.Push((pp, qq));
                            }
                    }
                    openings.Add((best, bi, bj, id));
                }
            openings.Sort((x, y) => y.best.CompareTo(x.best));
            return (lab, openings);
        }

        /// <summary>Face index (i1 · N2 + i2) of the voxel of a search state, or −1 when it is not on the face.</summary>
        private static int FaceIndex(ChannelField f, int ax, int o1, int o2, int[] lin, int state)
        {
            int q = lin[state / 3];
            int[] res = f.Res;
            int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
            int ca = ax == 0 ? i : ax == 1 ? j : k;
            if (ca != 0) return -1;
            int c1 = o1 == 0 ? i : j;
            int c2 = o2 == 1 ? j : k;
            return c1 * res[o2] + c2;
        }

        /// <summary>
        /// Admissible and consistent heuristic of the search along an axis, as a cumulative cost over the grid planes
        /// u = −W ... N + W: crossing from plane u to u + 1 costs at least spacing × (1 + w · ½ (1/r_u + 1/r_u+1)),
        /// with r_u the largest free radius in plane u. h(u) = |H[u + W] − H[N + W]|. Much closer to the true cost than
        /// the global largest radius, so the search goes almost straight along narrow channels. With
        /// <paramref name="penalty"/> a plane whose free voxels all lie in the found channels counts with the higher cost.
        /// </summary>
        private static float[] SliceHeuristic(ChannelField f, ChannelTraceOptions opt, int ax, float thr, byte[]? penalty)
            => SliceHeuristic(f.S, f.Res, f.PlaneSpacing[ax], Math.Max(0f, opt.Centring), ax, thr, penalty);

        private static float[] SliceHeuristic(float[] s, int[] res, float sp, float wgt, int ax, float thr, byte[]? penalty)
        {
            int rax = res[ax];
            int window = Math.Max(2, rax / 2);
            var rFree = new float[rax];     // largest free radius outside and inside the penalised voxels
            var rPen = new float[rax];
            for (int i = 0, q = 0; i < res[0]; i++)
                for (int j = 0; j < res[1]; j++)
                    for (int k = 0; k < res[2]; k++, q++)
                    {
                        float v = s[q];
                        if (v < thr) continue;
                        int u = ax == 0 ? i : ax == 1 ? j : k;
                        if (penalty != null && penalty[q] != 0) { if (v > rPen[u]) rPen[u] = v; }
                        else if (v > rFree[u]) rFree[u] = v;
                    }

            // smallest relative cost of a step from plane u into plane v
            float Enter(int u, int v)
            {
                float iu = 1f / Math.Max(0.1f, Math.Max(rFree[u], rPen[u]));
                float c = float.MaxValue;
                if (rFree[v] > 0f) c = 1f + wgt * 0.5f * (iu + 1f / Math.Max(0.1f, rFree[v]));
                if (rPen[v] > 0f) c = Math.Min(c, (1f + INSIDE_PENALTY) * (1f + wgt * 0.5f * (iu + 1f / Math.Max(0.1f, rPen[v]))));
                return c < float.MaxValue ? c : 1f + wgt * 0.5f * (iu + 10f);
            }

            var h = new float[rax + 2 * window + 1];
            for (int idx = 1; idx < h.Length; idx++)
            {
                int u = ChannelField.Wrap(idx - 1 - window, rax), v = ChannelField.Wrap(idx - window, rax);
                h[idx] = h[idx - 1] + sp * Math.Min(Enter(u, v), Enter(v, u));
            }
            return h;
        }

        /// <summary>
        /// Weighted A* over the states (free voxel, period p ∈ {−1, 0, 1}) from the start voxel (p = 0)
        /// to the same voxel in period 1. Steps into voxels marked in <paramref name="penalty"/> cost
        /// (1 + <see cref="INSIDE_PENALTY"/>) times more; with <paramref name="corridor"/> only the marked voxels are used.
        /// Returns the state sequence or null.
        /// </summary>
        private static List<int>? Search(ChannelField f, ChannelTraceOptions opt, int ax,
                                         int[] compact, int[] lin, float[] invR, SearchWork w, int startCompact,
                                         CancellationToken token, byte[]? penalty, float[] heuristic, byte[]? corridor)
        {
            var stepLen = new float[Dx.Length];
            for (int d = 0; d < Dx.Length; d++) stepLen[d] = f.Vec(Dx[d], Dy[d], Dz[d]).Length();
            return Search(f.Res, stepLen, Math.Max(0f, opt.Centring), ax, compact, lin, invR, w, startCompact, token,
                          penalty, heuristic, corridor);
        }

        private static List<int>? Search(int[] res, float[] stepLen, float wgt, int ax,
                                         int[] compact, int[] lin, float[] invR, SearchWork w, int startCompact,
                                         CancellationToken token, byte[]? penalty, float[] heuristic, byte[]? corridor)
        {
            int r0 = res[0], r1 = res[1], r2 = res[2], r12 = r1 * r2;
            int rax = res[ax];
            int window = Math.Max(2, rax / 2);
            float half = 0.5f * wgt;
            float hGoal = heuristic[rax + window];
            int nDir = Dx.Length;

            var step = new int[nDir];       // change of the linear index and of the axial coordinate
            var stepAx = new int[nDir];
            for (int d = 0; d < nDir; d++)
            {
                step[d] = (Dx[d] * r1 + Dy[d]) * r2 + Dz[d];
                stepAx[d] = ax == 0 ? Dx[d] : ax == 1 ? Dy[d] : Dz[d];
            }

            w.Id++;
            var nodes = w.Nodes;
            if (w.Id == int.MaxValue) { Array.Clear(nodes); w.Id = 1; }
            int id = w.Id;
            w.Queue.Clear();
            w.Closed.Clear();

            int start = startCompact * 3 + 1;
            int goal = startCompact * 3 + 2;
            nodes[start].Stamp = id; nodes[start].G = 0f; nodes[start].Parent = -1;
            w.Queue.Enqueue(start, Math.Abs(heuristic[window] - hGoal));

            int iter = 0;
            while (w.Queue.TryDequeue(out int s, out _))
            {
                if ((++iter & 0xFFF) == 0) token.ThrowIfCancellationRequested();
                float gs = nodes[s].G;
                if (gs < 0f) continue;                                 // closed already
                nodes[s].G = -1f - gs;                                 // closed, keeps g as −1 − g
                w.Closed.Add(s);
                if (s == goal)
                {
                    var path = new List<int>();
                    for (int t = s; t >= 0; t = nodes[t].Parent) path.Add(t);
                    path.Reverse();
                    return path;
                }

                int cid = s / 3, p = s - cid * 3 - 1;
                int q = lin[cid];
                int i = q / r12, rest = q - i * r12;
                int j = rest / r2, k = rest - j * r2;
                float invHere = invR[q];
                int cAx = (ax == 0 ? i : ax == 1 ? j : k) + p * rax;
                bool interior = i > 0 && j > 0 && k > 0 && i < r0 - 1 && j < r1 - 1 && k < r2 - 1;

                for (int d = 0; d < nDir; d++)
                {
                    int uAx = cAx + stepAx[d];
                    if (uAx < -window || uAx > rax + window) continue;
                    int np = p, nq;
                    if (interior) nq = q + step[d];
                    else
                    {
                        int ni = i + Dx[d], nj = j + Dy[d], nk = k + Dz[d];
                        int cross = 0;
                        if (ni < 0) { ni += r0; if (ax == 0) cross = -1; } else if (ni >= r0) { ni -= r0; if (ax == 0) cross = 1; }
                        if (nj < 0) { nj += r1; if (ax == 1) cross = -1; } else if (nj >= r1) { nj -= r1; if (ax == 1) cross = 1; }
                        if (nk < 0) { nk += r2; if (ax == 2) cross = -1; } else if (nk >= r2) { nk -= r2; if (ax == 2) cross = 1; }
                        np += cross;
                        if (np < -1 || np > 1) continue;
                        nq = (ni * r1 + nj) * r2 + nk;
                    }
                    int ncid = compact[nq];
                    if (ncid < 0 || (corridor != null && corridor[nq] == 0)) continue;
                    int ns = ncid * 3 + (np + 1);
                    ref var node = ref nodes[ns];
                    bool seen = node.Stamp == id;
                    if (seen && node.G < 0f) continue;
                    float cost = stepLen[d] * (1f + half * (invHere + invR[nq]));
                    if (penalty != null && penalty[nq] != 0) cost *= 1f + INSIDE_PENALTY;
                    float ng = gs + cost;
                    if (!seen || ng < node.G)
                    {
                        node.Stamp = id;
                        node.G = ng;
                        node.Parent = s;
                        w.Queue.Enqueue(ns, ng + Math.Abs(heuristic[uAx + window] - hGoal));
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Further route from a channel, with the found channels made more expensive. This search spreads over nearly the
        /// whole void, so it runs first on blocks of 2 × 2 × 2 voxels (the widest voxel of a block counts, so no passage is
        /// lost) and then exactly, on the full grid, in a corridor around that route. When the corridor does not
        /// connect, and in small voids, the whole grid is searched.
        /// </summary>
        private static List<int>? SearchAlternative(ChannelField f, ChannelTraceOptions opt, int ax, float thr,
                                                    int[] compact, int[] lin, float[] invR, SearchWork w, int startCompact,
                                                    CancellationToken token, byte[] penalty)
        {
            var heuristic = SliceHeuristic(f, opt, ax, thr, penalty);
            int[] res = f.Res;
            if (lin.Length >= COARSE_MIN_FREE_VOXELS && Math.Min(res[0], Math.Min(res[1], res[2])) >= 16)
            {
                var corridor = CoarseCorridor(f, opt, ax, thr, lin, startCompact, token, penalty);
                if (corridor != null)
                {
                    var states = Search(f, opt, ax, compact, lin, invR, w, startCompact, token, penalty, heuristic, corridor);
                    if (states != null) return states;
                }
            }
            return Search(f, opt, ax, compact, lin, invR, w, startCompact, token, penalty, heuristic, null);
        }

        /// <summary>Voxels around the cheapest route on the blocks of 2 × 2 × 2 voxels; null when there is none.</summary>
        private static byte[]? CoarseCorridor(ChannelField f, ChannelTraceOptions opt, int ax, float thr,
                                              int[] lin, int startCompact, CancellationToken token, byte[] penalty)
        {
            int[] res = f.Res;
            var cr = new[] { (res[0] + 1) / 2, (res[1] + 1) / 2, (res[2] + 1) / 2 };
            int cn = cr[0] * cr[1] * cr[2];
            int Block(int q)
            {
                int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
                return ((i >> 1) * cr[1] + (j >> 1)) * cr[2] + (k >> 1);
            }

            // a block with a free voxel outside the found channels counts as outside
            var rFree = new float[cn];
            var rPen = new float[cn];
            foreach (int q in lin)
            {
                int b = Block(q);
                float v = f.S[q];
                if (penalty[q] != 0) { if (v > rPen[b]) rPen[b] = v; }
                else if (v > rFree[b]) rFree[b] = v;
            }
            var cs = new float[cn];
            var cPen = new byte[cn];
            var cInv = new float[cn];
            var cCompact = new int[cn];
            var cLin = new List<int>();
            for (int b = 0; b < cn; b++)
            {
                if (rFree[b] > 0f) cs[b] = rFree[b];
                else if (rPen[b] > 0f) { cs[b] = rPen[b]; cPen[b] = 1; }
                else cs[b] = -1f;
                cInv[b] = 1f / Math.Max(cs[b], 0.1f);
                cCompact[b] = -1;
                if (cs[b] >= thr) { cCompact[b] = cLin.Count; cLin.Add(b); }
            }
            int cStart = cCompact[Block(lin[startCompact])];
            if (cStart < 0) return null;

            float wgt = Math.Max(0f, opt.Centring);
            var scale = new float[3];
            for (int a = 0; a < 3; a++) scale[a] = (float)res[a] / cr[a];
            var stepLen = new float[Dx.Length];
            for (int d = 0; d < Dx.Length; d++)
                stepLen[d] = f.Vec(Dx[d] * scale[0], Dy[d] * scale[1], Dz[d] * scale[2]).Length();
            var h = SliceHeuristic(cs, cr, f.PlaneSpacing[ax] * scale[ax], wgt, ax, thr, cPen);
            var work = new SearchWork(3 * cLin.Count);
            var cl = cLin.ToArray();
            var route = Search(cr, stepLen, wgt, ax, cCompact, cl, cInv, work, cStart, token, cPen, h, null);
            if (route == null) return null;

            var near = new bool[cn];
            foreach (int s in route)
            {
                int b = cl[s / 3];
                int k = b % cr[2], j = (b / cr[2]) % cr[1], i = b / (cr[1] * cr[2]);
                for (int di = -CORRIDOR_BLOCKS; di <= CORRIDOR_BLOCKS; di++)
                    for (int dj = -CORRIDOR_BLOCKS; dj <= CORRIDOR_BLOCKS; dj++)
                        for (int dk = -CORRIDOR_BLOCKS; dk <= CORRIDOR_BLOCKS; dk++)
                            near[(ChannelField.Wrap(i + di, cr[0]) * cr[1] + ChannelField.Wrap(j + dj, cr[1])) * cr[2]
                                 + ChannelField.Wrap(k + dk, cr[2])] = true;
            }
            var corridor = new byte[f.S.Length];
            foreach (int q in lin) if (near[Block(q)]) corridor[q] = 1;
            return corridor;
        }

        #endregion

        #region Channels and branches

        private static CrystalChannel? MakeChannel(ChannelField f, ChannelTraceOptions opt, int ax, List<int> states, int[] lin)
        {
            if (states.Count < 3) return null;
            int[] res = f.Res;
            int m = states.Count;
            var u = new float[m * 3];
            var vox = new int[m];
            float minR = float.MaxValue; int minAt = 0;
            int pi = 0, pj = 0, pk = 0;
            for (int t = 0; t < m; t++)
            {
                int q = lin[states[t] / 3];
                vox[t] = q;
                int k = q % res[2], j = (q / res[2]) % res[1], i = q / (res[1] * res[2]);
                if (t == 0)
                {
                    u[0] = i; u[1] = j; u[2] = k;
                }
                else
                {
                    u[t * 3] = u[(t - 1) * 3] + WrapStep(i - pi, res[0]);
                    u[t * 3 + 1] = u[(t - 1) * 3 + 1] + WrapStep(j - pj, res[1]);
                    u[t * 3 + 2] = u[(t - 1) * 3 + 2] + WrapStep(k - pk, res[2]);
                }
                pi = i; pj = j; pk = k;
                float r = f.S[q];
                if (r < minR) { minR = r; minAt = t; }
            }

            // period translation in index space (multiples of the resolution)
            var tu = new float[3];
            for (int a = 0; a < 3; a++) tu[a] = u[(m - 1) * 3 + a] - u[a];
            int na = (int)Math.Round(tu[0] / res[0]), nb = (int)Math.Round(tu[1] / res[1]), nc = (int)Math.Round(tu[2] / res[2]);
            tu[0] = na * res[0]; tu[1] = nb * res[1]; tu[2] = nc * res[2];

            // smoothed path of the m − 1 distinct points, closed by the period
            int nPts = m - 1;
            var raw = new float[nPts * 3];
            Array.Copy(u, raw, nPts * 3);

            var ch = new CrystalChannel
            {
                Axis = ax,
                ShiftA = na, ShiftB = nb, ShiftC = nc,
                Translation = f.Vec(tu[0], tu[1], tu[2]),
                MinFreeRadius = Math.Max(0f, minR),
                Voxels = vox,
                BottleneckFractional = Frac3(f, u[minAt * 3], u[minAt * 3 + 1], u[minAt * 3 + 2])
            };
            for (int a = 0; a < 3; a++) ch.TranslationIndex[a] = tu[a];

            ch.RawRoute = raw;
            ch.IndexPath = SmoothRoute(raw, tu, SEARCH_SMOOTHING);
            FillGeometry(f, ch, nPts);
            ch.StartFractional = new XnaVector3(u[0] / res[0], u[1] / res[1], u[2] / res[2]);
            return ch;
        }

        /// <summary>Periodic Laplacian smoothing of a route of one period; the closing point is added at the end.</summary>
        private static float[] SmoothRoute(float[] raw, float[] tu, int iterations)
        {
            int nPts = raw.Length / 3;
            var pts = (float[])raw.Clone();
            var tmp = new float[pts.Length];
            for (int it = 0; it < iterations; it++)
            {
                for (int t = 0; t < nPts; t++)
                    for (int a = 0; a < 3; a++)
                    {
                        float pv = t > 0 ? pts[(t - 1) * 3 + a] : pts[(nPts - 1) * 3 + a] - tu[a];
                        float nx = t < nPts - 1 ? pts[(t + 1) * 3 + a] : pts[a] + tu[a];
                        float cur = pts[t * 3 + a];
                        tmp[t * 3 + a] = cur + 0.5f * (0.5f * (pv + nx) - cur);
                    }
                (pts, tmp) = (tmp, pts);
            }
            var path = new float[(nPts + 1) * 3];
            Array.Copy(pts, path, nPts * 3);
            for (int a = 0; a < 3; a++) path[nPts * 3 + a] = pts[a] + tu[a];
            return path;
        }

        /// <summary>
        /// The same channels and branches with another number of smoothing passes, without a new search. Returns copies
        /// (the given objects may be on the screen); a branch is joined again to the smoothed network.
        /// </summary>
        public static List<CrystalChannel> Resmooth(ChannelField field, IReadOnlyList<CrystalChannel> channels, int iterations)
        {
            iterations = Math.Max(0, iterations);
            var map = new Dictionary<CrystalChannel, CrystalChannel>();
            var list = new List<CrystalChannel>(channels.Count);
            // channels come before the branches of their axis, and a branch is joined only to what was found before it
            foreach (var old in channels)
            {
                var ch = old.ShallowClone();
                if (old.RawRoute.Length >= 6)
                {
                    var route = SmoothRoute(old.RawRoute, old.TranslationIndex, iterations);
                    if (!old.IsBranch)
                    {
                        ch.IndexPath = route;
                        FillGeometry(field, ch, old.RawRoute.Length / 3);
                    }
                    else
                    {
                        ch.Network = old.Network.Select(c => map.TryGetValue(c, out var mapped) ? mapped : c).ToList();
                        ch.IndexPath = BranchPath(field, route, old.RouteIndices, old.JunctionAtStart, old.JunctionAtEnd, ch.Network);
                        FillGeometry(field, ch, ch.IndexPath.Length / 3);
                        ch.StartFractional = Frac3(field, ch.IndexPath[0], ch.IndexPath[1], ch.IndexPath[2]);
                    }
                }
                ch.Pieces = BuildPieces(field, ch);
                map[old] = ch;
                list.Add(ch);
            }
            return list;
        }

        /// <summary>Points of a branch: the part of the route, joined at the chosen ends to the nearest network point.</summary>
        private static float[] BranchPath(ChannelField f, float[] route, IReadOnlyList<int> idx,
                                          bool junctionAtStart, bool junctionAtEnd, List<CrystalChannel> network)
        {
            float[] At(int t) => new[] { route[t * 3], route[t * 3 + 1], route[t * 3 + 2] };
            var pts = new List<float>((idx.Count + 2) * 3);
            if (junctionAtStart) pts.AddRange(NearestOn(f, network, At(idx[0])).point);
            foreach (int t in idx) pts.AddRange(At(t));
            if (junctionAtEnd) pts.AddRange(NearestOn(f, network, At(idx[idx.Count - 1])).point);
            return pts.ToArray();
        }

        private static int WrapStep(int d, int n)
        {
            if (d > n / 2) return d - n;
            if (d < -n / 2) return d + n;
            return d;
        }

        private static XnaVector3 Frac3(ChannelField f, float u, float v, float w)
            => new XnaVector3(Frac(u, f.Res[0]), Frac(v, f.Res[1]), Frac(w, f.Res[2]));

        private static float Frac(float v, int n)
        {
            float x = v / n;
            return x - (float)Math.Floor(x);
        }

        /// <summary>Cartesian path, radii, length and mean radius from <see cref="CrystalChannel.IndexPath"/>.</summary>
        private static void FillGeometry(ChannelField f, CrystalChannel ch, int meanCount)
        {
            int np = ch.IndexPath.Length / 3;
            ch.Path = new List<XnaVector3>(np);
            ch.Radius = new float[np];
            double sumR = 0, len = 0;
            for (int t = 0; t < np; t++)
            {
                float x = ch.IndexPath[t * 3], y = ch.IndexPath[t * 3 + 1], z = ch.IndexPath[t * 3 + 2];
                ch.Path.Add(f.Pos(x, y, z));
                ch.Radius[t] = Math.Max(0f, f.Sample(x, y, z));
                if (t < meanCount) sumR += ch.Radius[t];
                if (t > 0) len += (ch.Path[t] - ch.Path[t - 1]).Length();
            }
            ch.Length = (float)len;
            ch.MeanFreeRadius = (float)(sumR / Math.Max(1, Math.Min(meanCount, np)));
            ch.EndFractional = Frac3(f, ch.IndexPath[(np - 1) * 3], ch.IndexPath[(np - 1) * 3 + 1], ch.IndexPath[(np - 1) * 3 + 2]);
        }

        private static float[] Point(CrystalChannel ch, int t) =>
            new[] { ch.IndexPath[t * 3], ch.IndexPath[t * 3 + 1], ch.IndexPath[t * 3 + 2] };

        /// <summary>
        /// Takes a found route into the network: a new channel when it runs mostly outside the found ones and a
        /// wall separates it from them, otherwise its separated parts outside them become branches. Returns
        /// the number of added channels and branches.
        /// </summary>
        private static int Consider(ChannelField f, ChannelTraceOptions opt, int ax, float thr, CrystalChannel cand,
                                    AxisState st, CrystalChannel? source)
        {
            var all = st.All();
            if (all.Count == 0)
            {
                AddMain(f, st, cand);
                return 1;
            }
            int n = cand.Voxels.Length - 1;   // distinct points (the last one closes the period)
            if (n < 2) return 0;
            var outside = new bool[n];
            int nOut = 0;
            for (int t = 0; t < n; t++)
            {
                outside[t] = st.Lumen[cand.Voxels[t]] == 0;
                if (outside[t]) nOut++;
            }
            if (nOut == 0) return 0;

            if (nOut >= n / 2)
            {
                // mostly outside: a new channel, unless it is the same wide passage
                if (st.Mains.Count >= Math.Max(1, opt.MaxChannelsPerAxis)) return 0;
                int sep = 0;
                for (int t = 0; t < n; t++)
                    if (outside[t] && Separated(f, thr, Point(cand, t), Partner(f, ax, all, Point(cand, t)))) sep++;
                if (sep < SEPARATED_FRACTION * nOut) return 0;
                AddMain(f, st, cand);
                return 1;
            }

            // mostly inside: runs of consecutive outside points (cyclic over the period)
            int firstInside = 0;
            while (firstInside < n && outside[firstInside]) firstInside++;
            var runs = new List<List<int>>();
            List<int>? cur = null;
            for (int s = 1; s <= n; s++)
            {
                int t = (firstInside + s) % n;
                if (outside[t]) { cur ??= new List<int>(); cur.Add(t); }
                else if (cur != null) { runs.Add(cur); cur = null; }
            }
            if (cur != null) runs.Add(cur);

            float lmin = Math.Max(1.5f, 4f * f.VoxelSize);
            int added = 0;
            foreach (var run in runs)
            {
                if (st.Branches.Count >= opt.MaxBranchesPerAxis) break;
                float length = 0f;
                int wrapAt = -1;
                for (int q = 1; q < run.Count; q++)
                {
                    if (run[q] < run[q - 1]) { wrapAt = q; continue; }
                    length += (cand.Path[run[q]] - cand.Path[run[q - 1]]).Length();
                }
                if (length < lmin) continue;
                int sep = 0;
                foreach (int t in run)
                    if (Separated(f, thr, Point(cand, t), Partner(f, ax, all, Point(cand, t)))) sep++;
                if (sep < SEPARATED_FRACTION * run.Count) continue;

                if (wrapAt > 0)
                {
                    // crosses the period boundary: one part ends on the far face, the other starts on the near face
                    var p1 = run.GetRange(0, wrapAt); p1.Add(n);
                    var p2 = run.GetRange(wrapAt, run.Count - wrapAt);
                    added += AddBranch(f, st, cand, p1, true, false, source, all);
                    added += AddBranch(f, st, cand, p2, false, true, source, all);
                }
                else
                {
                    added += AddBranch(f, st, cand, run, run[0] != 0, true, source, all);
                }
            }
            return added;
        }

        private static void AddMain(ChannelField f, AxisState st, CrystalChannel ch)
        {
            ch.Index = st.Mains.Count + 1;
            ch.IsBranch = false;
            st.Mains.Add(ch);
            MarkLumen(f, st.Lumen, ch);
        }

        /// <summary>Branch from the points <paramref name="idx"/> of <paramref name="cand"/>, joined to the network at the chosen ends.</summary>
        private static int AddBranch(ChannelField f, AxisState st, CrystalChannel cand, List<int> idx,
                                     bool junctionAtStart, bool junctionAtEnd, CrystalChannel? source, List<CrystalChannel> network)
        {
            if (idx.Count == 0) return 0;
            float minR = float.MaxValue; int minAt = 0;
            for (int n = 0; n < idx.Count; n++)
            {
                int v = cand.Voxels[Math.Min(idx[n], cand.Voxels.Length - 1)];
                if (f.S[v] < minR) { minR = f.S[v]; minAt = n + (junctionAtStart ? 1 : 0); }
            }
            var branchPath = BranchPath(f, cand.IndexPath, idx, junctionAtStart, junctionAtEnd, network);
            if (branchPath.Length < 6) return 0;

            var br = new CrystalChannel
            {
                Axis = cand.Axis,
                IsBranch = true,
                IndexPath = branchPath,
                RawRoute = cand.RawRoute,
                RouteIndices = idx.ToArray(),
                JunctionAtStart = junctionAtStart,
                JunctionAtEnd = junctionAtEnd,
                Network = network,
                Translation = cand.Translation,
                ShiftA = cand.ShiftA, ShiftB = cand.ShiftB, ShiftC = cand.ShiftC,
                MinFreeRadius = Math.Max(0f, minR)
            };
            for (int a = 0; a < 3; a++) br.TranslationIndex[a] = cand.TranslationIndex[a];
            FillGeometry(f, br, br.IndexPath.Length / 3);
            br.StartFractional = Frac3(f, br.IndexPath[0], br.IndexPath[1], br.IndexPath[2]);
            br.BottleneckFractional = Frac3(f, br.IndexPath[minAt * 3], br.IndexPath[minAt * 3 + 1], br.IndexPath[minAt * 3 + 2]);

            // the channel the branch belongs to: the source of the route, or the nearest channel
            if (source != null) br.ParentIndex = source.Index;
            else
            {
                var (_, pi) = NearestOn(f, st.Mains, Point(br, br.IndexPath.Length / 6));
                br.ParentIndex = pi >= 0 ? st.Mains[pi].Index : 1;
            }
            br.Index = st.Branches.Count + 1;
            st.Branches.Add(br);
            MarkLumen(f, st.Lumen, br);
            return 1;
        }

        /// <summary>Marks the voxels within the free radius (at least one voxel, at most 4 Å) of the path points.</summary>
        private static void MarkLumen(ChannelField f, byte[] lumen, CrystalChannel ch)
        {
            int[] res = f.Res;
            int np = ch.IndexPath.Length / 3;
            int lastKept = -1;
            for (int t = 0; t < np; t++)
            {
                float r = Math.Clamp(t < ch.Radius.Length ? ch.Radius[t] : 0f, f.VoxelSize, 4f);
                // spheres closer than 0.3 r to the previous one add almost nothing to the union
                if (lastKept >= 0 && t < np - 1 && t < ch.Path.Count && lastKept < ch.Path.Count
                    && (ch.Path[t] - ch.Path[lastKept]).Length() < 0.3f * r) continue;
                lastKept = t;
                float u = ch.IndexPath[t * 3], v = ch.IndexPath[t * 3 + 1], w = ch.IndexPath[t * 3 + 2];
                int ea = (int)Math.Ceiling(r / f.PlaneSpacing[0]) + 1;
                int eb = (int)Math.Ceiling(r / f.PlaneSpacing[1]) + 1;
                int ec = (int)Math.Ceiling(r / f.PlaneSpacing[2]) + 1;
                int ci = (int)Math.Round(u), cj = (int)Math.Round(v), ck = (int)Math.Round(w);
                float r2 = r * r;
                for (int di = -ea; di <= ea; di++)
                    for (int dj = -eb; dj <= eb; dj++)
                        for (int dk = -ec; dk <= ec; dk++)
                        {
                            int i = ci + di, j = cj + dj, k = ck + dk;
                            if (f.Vec(i - u, j - v, k - w).LengthSquared() > r2) continue;
                            lumen[f.Lin(ChannelField.Wrap(i, res[0]), ChannelField.Wrap(j, res[1]), ChannelField.Wrap(k, res[2]))] = 1;
                        }
            }
        }

        /// <summary>Index-space difference b − a reduced to the nearest lattice image.</summary>
        private static void MinImage(ChannelField f, float[] d)
        {
            for (int a = 0; a < 3; a++) d[a] -= f.Res[a] * (float)Math.Round(d[a] / f.Res[a]);
        }

        /// <summary>Nearest centre-line point of the network to <paramref name="u"/>, as the image next to u.</summary>
        private static (float[] point, int poly) NearestOn(ChannelField f, List<CrystalChannel> polys, float[] u)
        {
            float best = float.MaxValue;
            var bestPt = new[] { u[0], u[1], u[2] };
            int bestPoly = -1;
            var d = new float[3];
            for (int pi = 0; pi < polys.Count; pi++)
            {
                var ip = polys[pi].IndexPath;
                for (int t = 0; t < ip.Length / 3; t++)
                {
                    d[0] = ip[t * 3] - u[0]; d[1] = ip[t * 3 + 1] - u[1]; d[2] = ip[t * 3 + 2] - u[2];
                    MinImage(f, d);
                    float dd = f.Vec(d[0], d[1], d[2]).LengthSquared();
                    if (dd < best)
                    {
                        best = dd; bestPoly = pi;
                        bestPt[0] = u[0] + d[0]; bestPt[1] = u[1] + d[1]; bestPt[2] = u[2] + d[2];
                    }
                }
            }
            return (bestPt, bestPoly);
        }

        /// <summary>
        /// Point of the network in the cross-section of <paramref name="u"/>: per path the point with the closest
        /// axial coordinate (lattice images included), the nearest of them in space. Image next to u.
        /// </summary>
        private static float[] Partner(ChannelField f, int ax, List<CrystalChannel> polys, float[] u)
        {
            float best = float.MaxValue;
            var bestPt = new[] { u[0], u[1], u[2] };
            var d = new float[3];
            var dBest = new float[3];
            foreach (var pl in polys)
            {
                var ip = pl.IndexPath;
                float axBest = float.MaxValue;
                for (int t = 0; t < ip.Length / 3; t++)
                {
                    d[0] = ip[t * 3] - u[0]; d[1] = ip[t * 3 + 1] - u[1]; d[2] = ip[t * 3 + 2] - u[2];
                    MinImage(f, d);
                    if (Math.Abs(d[ax]) < axBest) { axBest = Math.Abs(d[ax]); Array.Copy(d, dBest, 3); }
                }
                if (axBest == float.MaxValue) continue;
                float dd = f.Vec(dBest[0], dBest[1], dBest[2]).LengthSquared();
                if (dd < best)
                {
                    best = dd;
                    bestPt[0] = u[0] + dBest[0]; bestPt[1] = u[1] + dBest[1]; bestPt[2] = u[2] + dBest[2];
                }
            }
            return bestPt;
        }

        /// <summary>True when a wall (free radius below the threshold) lies on the segment p–q.</summary>
        private static bool Separated(ChannelField f, float thr, float[] p, float[] q)
        {
            float len = f.Vec(q[0] - p[0], q[1] - p[1], q[2] - p[2]).Length();
            int steps = Math.Max(2, (int)Math.Ceiling(len / (0.5f * f.VoxelSize)));
            for (int s = 1; s < steps; s++)
            {
                float t = (float)s / steps;
                if (f.Sample(p[0] + t * (q[0] - p[0]), p[1] + t * (q[1] - p[1]), p[2] + t * (q[2] - p[2])) < thr) return true;
            }
            return false;
        }

        #endregion

        #region Channel volume

        /// <summary>
        /// Surface of the channel network of one axis inside the unit cell: iso-surface F = 0 of
        /// F = min(free radius, envelope), where the envelope is max_i (R_i − |x − p_i|) over the points of all channels
        /// and branches of the axis and of all their lattice translates that reach the cell, R_i = min(k·r_i, r_i + extra)
        /// and at least r_i + 0.3 Å. F is cut at the six cell faces and the caps there are removed: a channel on a face
        /// or an edge of the cell appears as its parts on all the equivalent faces or edges, and the volumes of
        /// neighbouring cells join without a seam. Junctions of channels and branches are one surface.
        /// </summary>
        private static ChannelVolume? BuildAxisVolume(ChannelField f, int ax, List<CrystalChannel> polys,
                                                      ChannelTraceOptions opt, CancellationToken token,
                                                      Action<float>? progress = null)
        {
            int[] res = f.Res;
            float k = Math.Max(1f, opt.EnvelopeFactor);
            float extra = Math.Max(0.3f, opt.EnvelopeMaxExtra);

            // envelope radii and the reach of the envelope in index units
            float rMaxEnv = 0f;
            foreach (var pl in polys)
                foreach (float r in pl.Radius)
                    rMaxEnv = Math.Max(rMaxEnv, Math.Max(Math.Min(k * r, r + extra), r + 0.3f));
            var reach = new float[3];
            for (int a = 0; a < 3; a++) reach[a] = rMaxEnv / Math.Max(1e-4f, f.PlaneSpacing[a]) + 1f;

            // envelope points: every path translated by all lattice vectors that bring it near the cell
            var pu = new List<float>();
            var pr = new List<float>();
            var prad = new List<float>();
            foreach (var pl in polys)
            {
                int np = pl.IndexPath.Length / 3;
                if (!LatticeRange(f, pl.IndexPath, reach, out var lFrom, out var lTo)) continue;
                // points closer than min(R/4, 0.5 Å) to the previous kept one change the union of balls by < 0.03 Å
                var kept = new List<int>();
                for (int t = 0; t < np; t++)
                {
                    float r = t < pl.Radius.Length ? pl.Radius[t] : 0f;
                    float rr = Math.Max(Math.Min(k * r, r + extra), r + 0.3f);
                    if (kept.Count > 0 && t < np - 1 && t < pl.Path.Count && kept[^1] < pl.Path.Count
                        && (pl.Path[t] - pl.Path[kept[^1]]).Length() < Math.Min(0.25f * rr, 0.5f)) continue;
                    kept.Add(t);
                }
                for (int la = lFrom[0]; la <= lTo[0]; la++)
                    for (int lb = lFrom[1]; lb <= lTo[1]; lb++)
                        for (int lc = lFrom[2]; lc <= lTo[2]; lc++)
                            foreach (int t in kept)
                            {
                                float r = t < pl.Radius.Length ? pl.Radius[t] : 0f;
                                pu.Add(pl.IndexPath[t * 3] + la * res[0]);
                                pu.Add(pl.IndexPath[t * 3 + 1] + lb * res[1]);
                                pu.Add(pl.IndexPath[t * 3 + 2] + lc * res[2]);
                                pr.Add(Math.Max(Math.Min(k * r, r + extra), r + 0.3f));
                                prad.Add(r);
                            }
            }
            int nPoints = pr.Count;
            if (nPoints == 0) return null;
            // domain: the unit cell with one layer outside each face
            var lo = new int[] { -1, -1, -1 };
            var hi = new int[] { res[0] + 1, res[1] + 1, res[2] + 1 };
            int nx = hi[0] - lo[0] + 1, ny = hi[1] - lo[1] + 1, nz = hi[2] - lo[2] + 1;
            long nodes = (long)nx * ny * nz;
            if (nodes > 40_000_000L || nodes <= 0) return null;

            var px = new XnaVector3[nPoints];
            for (int q = 0; q < nPoints; q++) px[q] = f.Vec(pu[q * 3], pu[q * 3 + 1], pu[q * 3 + 2]);
            var prArr = pr.ToArray();
            var buckets = new PointBuckets(f, lo, hi, rMaxEnv, pu, nPoints);

            var F = new float[nodes];
            float wallValue = -0.5f * f.VoxelSize;
            var po = new ParallelOptions { CancellationToken = token };
            int slabsDone = 0;
            Parallel.For(0, nx, po, ii =>
            {
                int doneNow = Interlocked.Increment(ref slabsDone);
                if ((doneNow & 3) == 0) progress?.Invoke(0.7f * doneNow / nx);
                for (int jj = 0; jj < ny; jj++)
                    for (int kk = 0; kk < nz; kk++)
                    {
                        long li = ((long)ii * ny + jj) * nz + kk;
                        int ui = lo[0] + ii, uj = lo[1] + jj, uk = lo[2] + kk;
                        if (ui < 0 || ui > res[0] || uj < 0 || uj > res[1] || uk < 0 || uk > res[2]) { F[li] = -1e6f; continue; }
                        float s = f.At(ui, uj, uk);
                        // walls carry −1 in the cavity grid; −½ voxel puts the wall surface about halfway
                        // between a wall node and the next free node
                        if (s <= 0f) { F[li] = s < 0f ? wallValue : 0f; continue; }
                        var x = f.Vec(ui, uj, uk);
                        // the scan stops as soon as the envelope reaches the free radius (F = s then)
                        float env = buckets.Envelope(ui, uj, uk, x, px, prArr, out _, s);
                        F[li] = Math.Min(s, env);
                    }
            });

            // marching cubes on the index lattice (vertices welded per lattice edge)
            var verts = new List<XnaVector3>();
            var vIdx = new List<float>();     // index coordinates of the vertices (3 per vertex)
            var idx = new List<int>();
            // vertex ids of the lattice edges that start in the two planes of the current slab (3 directions per node)
            int planeEdges = ny * nz * 3;
            var edgeIds0 = new int[planeEdges];
            var edgeIds1 = new int[planeEdges];
            Array.Fill(edgeIds0, -1);
            Array.Fill(edgeIds1, -1);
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
            {
                token.ThrowIfCancellationRequested();
                if (ii > 0)
                {
                    (edgeIds0, edgeIds1) = (edgeIds1, edgeIds0);
                    Array.Fill(edgeIds1, -1);
                }
                if ((ii & 7) == 0) progress?.Invoke(0.7f + 0.25f * ii / nx);
                for (int jj = 0; jj < ny - 1; jj++)
                {
                    // the upper four corners of a cube are the lower four of the next one along the row
                    int c00 = (ii * ny + jj) * nz, c10 = c00 + ny * nz, c11 = c10 + nz, c01 = c00 + nz;
                    int upper = 0;
                    val[4] = F[c00]; val[5] = F[c10]; val[6] = F[c11]; val[7] = F[c01];
                    for (int c = 4; c < 8; c++) if (val[c] > 0f) upper |= 1 << c;
                    for (int kk = 0; kk < nz - 1; kk++)
                    {
                        int cube = upper >> 4;
                        val[0] = val[4]; val[1] = val[5]; val[2] = val[6]; val[3] = val[7];
                        val[4] = F[c00 + kk + 1]; val[5] = F[c10 + kk + 1]; val[6] = F[c11 + kk + 1]; val[7] = F[c01 + kk + 1];
                        upper = 0;
                        for (int c = 4; c < 8; c++) if (val[c] > 0f) upper |= 1 << c;
                        cube |= upper;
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
                            var edgeIds = mi == ii ? edgeIds0 : edgeIds1;
                            int key = (mj * nz + mk) * 3 + dir;
                            int vid = edgeIds[key];
                            if (vid < 0)
                            {
                                float va = val[c0], vb = val[c1];
                                float t = Math.Abs(vb - va) > 1e-12f ? (0f - va) / (vb - va) : 0.5f;
                                t = Math.Clamp(t, 0f, 1f);
                                float uu = lo[0] + ai + t * (bi - ai);
                                float vv = lo[1] + aj + t * (bj - aj);
                                float ww = lo[2] + ak + t * (bk - ak);
                                vid = verts.Count;
                                verts.Add(f.Pos(uu, vv, ww));
                                vIdx.Add(uu); vIdx.Add(vv); vIdx.Add(ww);
                                edgeIds[key] = vid;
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
                            // caps on the six cell faces are left out (the surface stays open there)
                            bool cap = false;
                            for (int fa = 0; fa < 3 && !cap; fa++)
                                cap = OnFace(vIdx, fa, a0, a1, a2, 0f) || OnFace(vIdx, fa, a0, a1, a2, res[fa]);
                            if (cap) continue;
                            // "inside = above iso" gives inward normals in the table order: e0, e2, e1 turns them out
                            idx.Add(a0);
                            if (flip) { idx.Add(a1); idx.Add(a2); }
                            else { idx.Add(a2); idx.Add(a1); }
                        }
                    }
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

            // free diameter of the path point that shapes the envelope at each vertex
            var diam = new float[verts.Count];
            var vertsArr = verts.ToArray();
            Parallel.For(0, vertsArr.Length, po, i =>
            {
                float u = vIdx[i * 3], v = vIdx[i * 3 + 1], w = vIdx[i * 3 + 2];
                buckets.Envelope((int)Math.Round(u), (int)Math.Round(v), (int)Math.Round(w), f.Vec(u, v, w), px, prArr, out int best, float.MaxValue);
                diam[i] = best >= 0 ? 2f * prad[best] : 0f;
            });

            progress?.Invoke(1f);
            return new ChannelVolume
            {
                Axis = ax,
                Vertices = vertsArr,
                Normals = normals,
                Indices = idx.ToArray(),
                FreeDiameter = diam
            };
        }

        /// <summary>
        /// Lattice translations (in cells) that bring the points of a path within <paramref name="reach"/> (index
        /// units) of the unit cell [0, N] along every axis. False when there are none.
        /// </summary>
        private static bool LatticeRange(ChannelField f, float[] ip, float[] reach, out int[] lFrom, out int[] lTo)
        {
            lFrom = new int[3];
            lTo = new int[3];
            int np = ip.Length / 3;
            if (np == 0) return false;
            for (int a = 0; a < 3; a++)
            {
                float mn = float.MaxValue, mx = float.MinValue;
                for (int t = 0; t < np; t++) { mn = Math.Min(mn, ip[t * 3 + a]); mx = Math.Max(mx, ip[t * 3 + a]); }
                int n = f.Res[a];
                lFrom[a] = (int)Math.Ceiling((-reach[a] - mx) / n);
                lTo[a] = (int)Math.Floor((n + reach[a] - mn) / n);
                if (lTo[a] < lFrom[a]) return false;
            }
            return true;
        }

        /// <summary>
        /// Parts of the path and of its lattice translates inside the unit cell (with a tolerance of half a voxel),
        /// for the ribbons: a channel on a face or an edge is drawn on all the equivalent faces or edges.
        /// </summary>
        private static List<ChannelPiece> BuildPieces(ChannelField f, CrystalChannel ch)
        {
            var pieces = new List<ChannelPiece>();
            var ip = ch.IndexPath;
            int np = ip.Length / 3;
            if (np < 2) return pieces;
            const float tol = 0.5f;
            int[] res = f.Res;
            var reach = new[] { tol, tol, tol };
            if (!LatticeRange(f, ip, reach, out var lFrom, out var lTo)) return pieces;
            var lo = new[] { -tol, -tol, -tol };
            var hi = new[] { res[0] + tol, res[1] + tol, res[2] + tol };
            var p = new float[3];
            var q = new float[3];
            for (int la = lFrom[0]; la <= lTo[0]; la++)
                for (int lb = lFrom[1]; lb <= lTo[1]; lb++)
                    for (int lc = lFrom[2]; lc <= lTo[2]; lc++)
                    {
                        float sa = la * res[0], sb = lb * res[1], sc = lc * res[2];
                        List<float>? cur = null;   // index coordinates + radius, 4 per point
                        for (int t = 0; t + 1 < np; t++)
                        {
                            p[0] = ip[t * 3] + sa; p[1] = ip[t * 3 + 1] + sb; p[2] = ip[t * 3 + 2] + sc;
                            q[0] = ip[t * 3 + 3] + sa; q[1] = ip[t * 3 + 4] + sb; q[2] = ip[t * 3 + 5] + sc;
                            if (!ClipSegment(p, q, lo, hi, out float t0, out float t1))
                            {
                                Flush(f, ref cur, pieces);
                                continue;
                            }
                            float r0 = ch.Radius[t], r1 = ch.Radius[t + 1];
                            if (cur == null || t0 > 1e-6f)
                            {
                                Flush(f, ref cur, pieces);
                                cur = new List<float>();
                                AddPoint(cur, p, q, t0, r0, r1);
                            }
                            AddPoint(cur, p, q, t1, r0, r1);
                            if (t1 < 1f - 1e-6f) Flush(f, ref cur, pieces);
                        }
                        Flush(f, ref cur, pieces);
                    }
            return pieces;
        }

        private static void AddPoint(List<float> cur, float[] p, float[] q, float t, float r0, float r1)
        {
            cur.Add(p[0] + t * (q[0] - p[0]));
            cur.Add(p[1] + t * (q[1] - p[1]));
            cur.Add(p[2] + t * (q[2] - p[2]));
            cur.Add(r0 + t * (r1 - r0));
        }

        private static void Flush(ChannelField f, ref List<float>? cur, List<ChannelPiece> pieces)
        {
            if (cur != null && cur.Count >= 8 && PieceLength(f, cur) >= f.VoxelSize)
            {
                int n = cur.Count / 4;
                var piece = new ChannelPiece { Radius = new float[n] };
                for (int i = 0; i < n; i++)
                {
                    piece.Points.Add(f.Pos(cur[i * 4], cur[i * 4 + 1], cur[i * 4 + 2]));
                    piece.Radius[i] = cur[i * 4 + 3];
                }
                pieces.Add(piece);
            }
            cur = null;
        }

        private static float PieceLength(ChannelField f, List<float> cur)
        {
            float len = 0f;
            for (int i = 4; i + 3 < cur.Count; i += 4)
                len += f.Vec(cur[i] - cur[i - 4], cur[i + 1] - cur[i - 3], cur[i + 2] - cur[i - 2]).Length();
            return len;
        }

        /// <summary>Liang–Barsky clipping of the segment p–q to the box [lo, hi]; the inside part is t ∈ [t0, t1].</summary>
        private static bool ClipSegment(float[] p, float[] q, float[] lo, float[] hi, out float t0, out float t1)
        {
            t0 = 0f; t1 = 1f;
            for (int a = 0; a < 3; a++)
            {
                float d = q[a] - p[a];
                if (Math.Abs(d) < 1e-12f)
                {
                    if (p[a] < lo[a] || p[a] > hi[a]) return false;
                    continue;
                }
                float ta = (lo[a] - p[a]) / d, tb = (hi[a] - p[a]) / d;
                if (ta > tb) (ta, tb) = (tb, ta);
                t0 = Math.Max(t0, ta);
                t1 = Math.Min(t1, tb);
                if (t0 > t1) return false;
            }
            return true;
        }

        private static bool OnFace(List<float> vIdx, int ax, int a, int b, int c, float plane)
        {
            const float tol = 1e-3f;
            return Math.Abs(vIdx[a * 3 + ax] - plane) < tol && Math.Abs(vIdx[b * 3 + ax] - plane) < tol
                && Math.Abs(vIdx[c * 3 + ax] - plane) < tol;
        }

        /// <summary>
        /// Envelope points sorted into buckets of the index lattice. A bucket is at least as large as the
        /// largest envelope radius along each axis, so every point that can reach a node lies in the 27
        /// buckets around the node.
        /// </summary>
        private sealed class PointBuckets
        {
            private readonly int[] _lo = new int[3], _bs = new int[3], _nb = new int[3];
            private readonly int[] _start, _items;

            public PointBuckets(ChannelField f, int[] lo, int[] hi, float rMax, List<float> pu, int nPoints)
            {
                for (int a = 0; a < 3; a++)
                {
                    _bs[a] = Math.Max(1, (int)Math.Ceiling(rMax / Math.Max(1e-4f, f.PlaneSpacing[a])));
                    _lo[a] = lo[a] - _bs[a];                       // one bucket of margin
                    _nb[a] = (hi[a] + _bs[a] - _lo[a]) / _bs[a] + 1;
                }
                int total = _nb[0] * _nb[1] * _nb[2];
                var bucketOf = new int[nPoints];
                var count = new int[total + 1];
                for (int q = 0; q < nPoints; q++)
                {
                    int b = Bucket(pu[q * 3], pu[q * 3 + 1], pu[q * 3 + 2]);
                    bucketOf[q] = b;
                    if (b >= 0) count[b + 1]++;
                }
                for (int b = 0; b < total; b++) count[b + 1] += count[b];
                _start = count;
                _items = new int[count[total]];
                var fill = new int[total];
                for (int q = 0; q < nPoints; q++)
                {
                    int b = bucketOf[q];
                    if (b < 0) continue;
                    _items[_start[b] + fill[b]++] = q;
                }
            }

            private int Coord(float u, int a)
            {
                int c = (int)Math.Floor((u - _lo[a]) / _bs[a]);
                return c < 0 || c >= _nb[a] ? -1 : c;
            }

            private int Bucket(float u, float v, float w)
            {
                int a = Coord(u, 0), b = Coord(v, 1), c = Coord(w, 2);
                if (a < 0 || b < 0 || c < 0) return -1;
                return (a * _nb[1] + b) * _nb[2] + c;
            }

            /// <summary>
            /// max_i (R_i − |x − p_i|) over the points near the node; <paramref name="best"/> = its point. Returns as soon as
            /// a value reaches <paramref name="stopAt"/>.
            /// </summary>
            public float Envelope(int ui, int uj, int uk, XnaVector3 x, XnaVector3[] px, float[] pr, out int best, float stopAt)
            {
                best = -1;
                float env = -1e6f;
                int ca = (int)Math.Floor((float)(ui - _lo[0]) / _bs[0]);
                int cb = (int)Math.Floor((float)(uj - _lo[1]) / _bs[1]);
                int cc = (int)Math.Floor((float)(uk - _lo[2]) / _bs[2]);
                // the bucket of the node first: it holds the points that usually decide, so the scan stops early
                for (int n = 0; n < 27; n++)
                {
                    int o = n == 0 ? 13 : n <= 13 ? n - 1 : n;
                    int a = ca + o / 9 - 1, b = cb + (o / 3) % 3 - 1, c = cc + o % 3 - 1;
                    if (a < 0 || a >= _nb[0] || b < 0 || b >= _nb[1] || c < 0 || c >= _nb[2]) continue;
                    int bucket = (a * _nb[1] + b) * _nb[2] + c;
                    for (int s = _start[bucket]; s < _start[bucket + 1]; s++)
                    {
                        int q = _items[s];
                        float reach = pr[q] - env;             // a point further away than this cannot raise the envelope
                        float d2 = XnaVector3.DistanceSquared(x, px[q]);
                        if (reach <= 0f || d2 >= reach * reach) continue;
                        env = pr[q] - MathF.Sqrt(d2);
                        best = q;
                        if (env >= stopAt) return env;
                    }
                }
                return env;
            }
        }

        #endregion
    }
}
