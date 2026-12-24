// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: ChannelPercolation.
// Exact periodic percolation of the void on the cell grid and the limiting diameter along a, b and c.
// The nodes are added in order of decreasing SDF and joined with a union-find structure that keeps the
// lattice shift of every node relative to the root of its set. When a new connection closes a cycle with a
// non-zero net lattice shift, the void at the current threshold t percolates along the axes of that shift:
// the limiting diameter of that axis is 2t, i.e. the largest sphere (probe radius already included in the SDF)
// that can travel through the crystal along that axis. This is the max-min (bottleneck) path over all
// periodic paths, independent of any path search.

namespace Tal.Cavity
{
    public static class ChannelPercolation
    {
        public sealed class Result
        {
            /// <summary>True when the void (SDF ≥ 0) percolates along a, b, c.</summary>
            public bool[] Percolates = new bool[3];
            /// <summary>Limiting diameter 2t* (Å) along a, b, c; 0 when the void does not percolate.</summary>
            public float[] LimitingDiameter = new float[3];
            public bool Valid;
        }

        /// <param name="sdf">SDF on the periodic cell grid (N_a × N_b × N_c), void where ≥ 0.</param>
        public static Result Analyze(float[,,]? sdf)
        {
            var res = new Result();
            if (sdf == null) return res;
            int nx = sdf.GetLength(0), ny = sdf.GetLength(1), nz = sdf.GetLength(2);
            if (nx < 2 || ny < 2 || nz < 2) return res;
            int n = nx * ny * nz;
            var f = new float[n];
            Buffer.BlockCopy(sdf, 0, f, 0, n * sizeof(float));

            int m = 0;
            for (int i = 0; i < n; i++) if (f[i] >= 0) m++;
            if (m == 0) { res.Valid = true; return res; }
            var order = new int[m];
            var keys = new float[m];
            for (int i = 0, k = 0; i < n; i++)
                if (f[i] >= 0) { order[k] = i; keys[k] = -f[i]; k++; }
            Array.Sort(keys, order);                       // decreasing SDF

            var parent = new int[n];
            var sx = new int[n]; var sy = new int[n]; var sz = new int[n];   // shift of node relative to its parent
            var active = new bool[n];
            for (int i = 0; i < n; i++) parent[i] = i;
            var path = new List<int>(64);

            // root of i and the shift of i relative to the root (path compression keeps the shifts)
            int Find(int i, out int ox, out int oy, out int oz)
            {
                path.Clear();
                int r = i;
                while (parent[r] != r) { path.Add(r); r = parent[r]; }
                // compress from the node nearest the root
                for (int p = path.Count - 1; p >= 0; p--)
                {
                    int q = path[p], pq = parent[q];
                    if (pq != r) { sx[q] += sx[pq]; sy[q] += sy[pq]; sz[q] += sz[pq]; parent[q] = r; }
                }
                ox = i == r ? 0 : sx[i]; oy = i == r ? 0 : sy[i]; oz = i == r ? 0 : sz[i];
                return r;
            }

            int found = 0;
            int nyz = ny * nz;
            for (int k = 0; k < m && found < 3; k++)
            {
                int u = order[k];
                active[u] = true;
                float t = f[u];
                int x = u / nyz, y = (u / nz) % ny, z = u % nz;
                for (int dir = 0; dir < 6 && found < 3; dir++)
                {
                    int vx = x, vy = y, vz = z, dx = 0, dy = 0, dz = 0;
                    switch (dir)
                    {
                        case 0: vx = x + 1; if (vx == nx) { vx = 0; dx = 1; } break;
                        case 1: vx = x - 1; if (vx < 0) { vx = nx - 1; dx = -1; } break;
                        case 2: vy = y + 1; if (vy == ny) { vy = 0; dy = 1; } break;
                        case 3: vy = y - 1; if (vy < 0) { vy = ny - 1; dy = -1; } break;
                        case 4: vz = z + 1; if (vz == nz) { vz = 0; dz = 1; } break;
                        default: vz = z - 1; if (vz < 0) { vz = nz - 1; dz = -1; } break;
                    }
                    int v = (vx * ny + vy) * nz + vz;
                    if (!active[v]) continue;
                    // node u (shift 0) touches the image of v at shift d
                    int ru = Find(u, out int ux, out int uy, out int uz);
                    int rv = Find(v, out int wx, out int wy, out int wz);
                    if (ru != rv)
                    {
                        // place rv so that S_v = S_u + d:  S_v = s(v→rv) + s(rv→ru)
                        parent[rv] = ru;
                        sx[rv] = ux + dx - wx; sy[rv] = uy + dy - wy; sz[rv] = uz + dz - wz;
                    }
                    else
                    {
                        int ex = dx - (wx - ux), ey = dy - (wy - uy), ez = dz - (wz - uz);
                        if (ex != 0 && !res.Percolates[0]) { res.Percolates[0] = true; res.LimitingDiameter[0] = 2f * t; found++; }
                        if (ey != 0 && !res.Percolates[1]) { res.Percolates[1] = true; res.LimitingDiameter[1] = 2f * t; found++; }
                        if (ez != 0 && !res.Percolates[2]) { res.Percolates[2] = true; res.LimitingDiameter[2] = 2f * t; found++; }
                    }
                }
            }
            res.Valid = true;
            return res;
        }
    }
}
