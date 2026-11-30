using System.Globalization;
using Tal.Calculate;
using Tal.Saver;
using Xunit;

namespace Tal.Tests
{
    /// <summary>
    /// Synthetic structure in P2₁/c transformed by TAL (SpaceGroupTransformer) to P2₁/n.
    /// Everything that does not depend on the setting must agree:
    ///   • cell volume;
    ///   • void volume and N_void (V ≥ 1 Å³) of a periodic grid flood fill (static spheres, f = 1.0, 1.3, 1.7)
    ///     — within 0.5 %, as required for the real P2₁/c ↔ P2₁/n pair (CCDC 2464537 / 2503906);
    ///   • σ_k (1σ r.m.s. displacements, eigenvalues of the Cartesian U) of every atom;
    ///   • the ADP orientation: mean-square displacement along the vector to the nearest neighbour.
    /// The evaluator below is independent of TAL's detector: it expands the asymmetric unit with the
    /// operation strings stored in the structure, so it also checks that TAL writes operations that
    /// match the transformed coordinates.
    /// Components below 1 Å³ are grid noise (their number changes with the grid) and are not compared.
    /// </summary>
    public class SettingInvarianceTests
    {
        private const double MinVoidVolume = 1.0;
        private const int GridN = 80;

        private static readonly Dictionary<int, double> VdW = new() { { 1, 1.20 }, { 6, 1.70 }, { 7, 1.55 }, { 8, 1.52 } };

        private static SimpleAtom Atom(string name, int z, float x, float y, float zz,
                                       float u11, float u22, float u33, float u12, float u13, float u23)
            => new SimpleAtom
            {
                Name = name, AtomicNumber = z, Symbol = z switch { 6 => "C", 7 => "N", 8 => "O", _ => "H" },
                X = x, Y = y, Z = zz, AdpType = "Uani",
                U11 = u11, U22 = u22, U33 = u33, U12 = u12, U13 = u13, U23 = u23
            };

        private static StructureData SyntheticP21c()
        {
            var s = new StructureData
            {
                Name = "synthetic P21/c",
                a = 7.4f, b = 9.6f, c = 11.3f, alpha = 90f, beta = 104.5f, gamma = 90f,
                SpaceGroup = 14,
                SpaceGroupName = "P21/c"
            };
            s.SymmetryOperations.AddRange(new[] { "x,y,z", "-x,y+1/2,-z+1/2", "-x,-y,-z", "x,-y+1/2,z+1/2" });
            s.Atoms.AddRange(new[]
            {
                Atom("C1", 6, 0.12f, 0.21f, 0.33f, 0.013467f, 0.022693f, 0.023069f, 0.000556f, 0.009093f, -0.001119f),
                Atom("C2", 6, 0.25f, 0.11f, 0.41f, 0.011627f, 0.015618f, 0.025999f, -0.001151f, -0.001255f, 0.008560f),
                Atom("N1", 7, 0.31f, 0.29f, 0.18f, 0.078777f, 0.021106f, 0.050919f, 0.009028f, 0.041117f, -0.003089f),
                Atom("O1", 8, 0.05f, 0.38f, 0.27f, 0.013716f, 0.032573f, 0.025564f, 0.007001f, 0.008215f, 0.009734f),
                Atom("C3", 6, 0.41f, 0.05f, 0.12f, 0.015959f, 0.010184f, 0.031459f, 0.000769f, 0.003627f, 0.001484f),
                Atom("O2", 8, 0.18f, 0.02f, 0.06f, 0.035757f, 0.041963f, 0.021369f, 0.019541f, 0.017670f, 0.008691f),
            });
            return s;
        }

        private static StructureData TransformedToP21n(out SpaceGroupTransformer.TransformResult result)
        {
            var s = SyntheticP21c();
            result = SpaceGroupTransformer.TransformTo(s, "P21/n");
            return s;
        }

        // ───────────────────────── tests ─────────────────────────

        [Fact]
        public void Transformation_Succeeds_And_Changes_Setting()
        {
            var t = TransformedToP21n(out var r);
            Assert.True(r.Success, r.Message);
            Assert.True(r.AppliedTransform.HasValue);
            Assert.Equal(1f, Math.Abs(r.AppliedTransform!.Value.Determinant), 4);
            Assert.Contains("n", t.SpaceGroupName);
            Assert.Equal(4, t.SymmetryOperations.Count);
        }

        [Fact]
        public void CellVolume_Is_Invariant()
        {
            double v0 = Cell.From(SyntheticP21c()).Volume;
            double v1 = Cell.From(TransformedToP21n(out _)).Volume;
            Assert.Equal(v0, v1, 2);
        }

        [Theory]
        [InlineData(1.0)]
        [InlineData(1.3)]
        [InlineData(1.7)]
        public void VoidVolume_And_NVoid_Are_Invariant(double f)
        {
            var e0 = Voids(SyntheticP21c(), f);
            var e1 = Voids(TransformedToP21n(out _), f);

            var big0 = e0.Where(v => v >= MinVoidVolume).ToList();
            var big1 = e1.Where(v => v >= MinVoidVolume).ToList();

            Assert.NotEmpty(big0);
            Assert.Equal(big0.Count, big1.Count);                       // N_void (V ≥ 1 Å³)
            double v0 = big0.Sum(), v1 = big1.Sum();
            Assert.True(Math.Abs(v1 / v0 - 1) < 0.005,
                string.Format(CultureInfo.InvariantCulture, "f = {0:F2}: V = {1:F3} vs {2:F3} Å³", f, v0, v1));
        }

        [Fact]
        public void SigmaK_Are_Invariant()
        {
            var s0 = SyntheticP21c();
            var s1 = TransformedToP21n(out _);
            var c0 = Cell.From(s0);
            var c1 = Cell.From(s1);
            foreach (var a0 in s0.Atoms)
            {
                var a1 = s1.Atoms.Single(x => x.Name == a0.Name);
                var k0 = SigmaK(c0, a0);
                var k1 = SigmaK(c1, a1);
                for (int i = 0; i < 3; i++)
                    Assert.True(Math.Abs(k1[i] / k0[i] - 1) < 0.005, $"{a0.Name}: σ_{i + 1} {k0[i]} vs {k1[i]}");
            }
        }

        [Fact]
        public void AdpOrientation_Relative_To_Nearest_Neighbour_Is_Invariant()
        {
            var s0 = SyntheticP21c();
            var s1 = TransformedToP21n(out _);
            var m0 = BondMsd(s0);
            var m1 = BondMsd(s1);
            foreach (var kv in m0)
            {
                var (d0, u0) = kv.Value;
                var (d1, u1) = m1[kv.Key];
                Assert.Equal(d0, d1, 3);                                    // same nearest-neighbour distance
                Assert.True(Math.Abs(u1 / u0 - 1) < 0.005, $"{kv.Key}: ⟨u²⟩ {u0} vs {u1}");
            }
        }

        [Fact]
        public void RoundTrip_Returns_Same_Crystal()
        {
            var s0 = SyntheticP21c();
            var s2 = TransformedToP21n(out _);
            var back = SpaceGroupTransformer.TransformTo(s2, "P21/c");
            Assert.True(back.Success, back.Message);
            var c0 = Cell.From(s0);
            var c2 = Cell.From(s2);
            Assert.Equal(c0.Volume, c2.Volume, 2);
            Assert.Equal(s0.a, s2.a, 3);
            Assert.Equal(s0.b, s2.b, 3);
            Assert.Equal(s0.c, s2.c, 3);
            Assert.Equal(s0.beta, s2.beta, 2);
            foreach (var a0 in s0.Atoms)
            {
                var a2 = s2.Atoms.Single(x => x.Name == a0.Name);
                // same position modulo a lattice translation (and the symmetry operations of P2₁/c)
                var images = Expand(s2).Where(x => x.Name == a0.Name).Select(x => x.Frac).ToList();
                Assert.Contains(images, p => FracClose(p, new[] { (double)a0.X, a0.Y, a0.Z }));
                Assert.Equal(a0.U22, a2.U22, 4);
            }
        }

        // ───────────────────────── independent evaluator ─────────────────────────

        private sealed class Cell
        {
            public double[,] A = new double[3, 3];   // columns = a, b, c (Cartesian, Å)
            public double Volume;

            public static Cell From(StructureData s)
            {
                double al = s.alpha * Math.PI / 180, be = s.beta * Math.PI / 180, ga = s.gamma * Math.PI / 180;
                double sg = Math.Sin(ga);
                double cx = s.c * Math.Cos(be);
                double cy = s.c * (Math.Cos(al) - Math.Cos(be) * Math.Cos(ga)) / sg;
                double cz = Math.Sqrt(s.c * s.c - cx * cx - cy * cy);
                var c = new Cell();
                c.A[0, 0] = s.a; c.A[0, 1] = s.b * Math.Cos(ga); c.A[0, 2] = cx;
                c.A[1, 0] = 0; c.A[1, 1] = s.b * sg; c.A[1, 2] = cy;
                c.A[2, 0] = 0; c.A[2, 1] = 0; c.A[2, 2] = cz;
                c.Volume = Math.Abs(Det(c.A));
                return c;
            }

            public double[] Cart(double[] f) => new[]
            {
                A[0, 0] * f[0] + A[0, 1] * f[1] + A[0, 2] * f[2],
                A[1, 0] * f[0] + A[1, 1] * f[1] + A[1, 2] * f[2],
                A[2, 0] * f[0] + A[2, 1] * f[1] + A[2, 2] * f[2]
            };

            /// <summary>Cartesian U = A·N·U_cif·Nᵀ·Aᵀ, N = diag(a*, b*, c*).</summary>
            public double[,] CartesianU(SimpleAtom at)
            {
                var inv = Inverse(A);
                var n = new double[3];
                for (int i = 0; i < 3; i++)
                    n[i] = Math.Sqrt(inv[i, 0] * inv[i, 0] + inv[i, 1] * inv[i, 1] + inv[i, 2] * inv[i, 2]);
                double[,] u =
                {
                    { at.U11, at.U12, at.U13 },
                    { at.U12, at.U22, at.U23 },
                    { at.U13, at.U23, at.U33 }
                };
                var an = new double[3, 3];
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        an[i, j] = A[i, j] * n[j];
                return Mul(Mul(an, u), Tr(an));
            }
        }

        private sealed record Image(string Name, int Z, double[] Frac, SimpleAtom Source);

        private static List<Image> Expand(StructureData s)
        {
            var ops = s.SymmetryOperations.Select(ParseOp).ToList();
            var list = new List<Image>();
            foreach (var at in s.Atoms)
            {
                foreach (var (r, t) in ops)
                {
                    double[] x = { at.X, at.Y, at.Z };
                    var y = new double[3];
                    for (int i = 0; i < 3; i++)
                    {
                        y[i] = r[i, 0] * x[0] + r[i, 1] * x[1] + r[i, 2] * x[2] + t[i];
                        y[i] -= Math.Floor(y[i]);
                    }
                    if (!list.Any(o => o.Name == at.Name && FracClose(o.Frac, y)))
                        list.Add(new Image(at.Name, at.AtomicNumber, y, at));
                }
            }
            return list;
        }

        /// <summary>Volumes (Å³) of the connected void components of a periodic grid, spheres f·r_vdW.</summary>
        private static List<double> Voids(StructureData s, double f)
        {
            var cell = Cell.From(s);
            var images = Expand(s);
            var centres = new List<(double x, double y, double z, double r2)>();
            foreach (var im in images)
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                        for (int k = -1; k <= 1; k++)
                        {
                            var p = cell.Cart(new[] { im.Frac[0] + i, im.Frac[1] + j, im.Frac[2] + k });
                            double r = f * VdW[im.Z];
                            centres.Add((p[0], p[1], p[2], r * r));
                        }

            int n = GridN;
            var free = new bool[n * n * n];
            Parallel.For(0, n, ia =>
            {
                for (int ib = 0; ib < n; ib++)
                    for (int ic = 0; ic < n; ic++)
                    {
                        var p = cell.Cart(new[] { (ia + 0.5) / n, (ib + 0.5) / n, (ic + 0.5) / n });
                        bool ok = true;
                        foreach (var c in centres)
                        {
                            double dx = p[0] - c.x, dy = p[1] - c.y, dz = p[2] - c.z;
                            if (dx * dx + dy * dy + dz * dz <= c.r2) { ok = false; break; }
                        }
                        free[(ia * n + ib) * n + ic] = ok;
                    }
            });

            var label = new int[n * n * n];
            Array.Fill(label, -1);
            var volumes = new List<double>();
            double vVoxel = cell.Volume / ((double)n * n * n);
            var queue = new Queue<int>();
            var nb = new int[6];
            for (int start = 0; start < free.Length; start++)
            {
                if (!free[start] || label[start] >= 0) continue;
                int id = volumes.Count, count = 0;
                label[start] = id;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    int q = queue.Dequeue();
                    count++;
                    int ia = q / (n * n), ib = (q / n) % n, ic = q % n;
                    nb[0] = (((ia + 1) % n) * n + ib) * n + ic;
                    nb[1] = (((ia + n - 1) % n) * n + ib) * n + ic;
                    nb[2] = (ia * n + (ib + 1) % n) * n + ic;
                    nb[3] = (ia * n + (ib + n - 1) % n) * n + ic;
                    nb[4] = (ia * n + ib) * n + (ic + 1) % n;
                    nb[5] = (ia * n + ib) * n + (ic + n - 1) % n;
                    foreach (int m in nb)
                        if (free[m] && label[m] < 0) { label[m] = id; queue.Enqueue(m); }
                }
                volumes.Add(count * vVoxel);
            }
            return volumes;
        }

        private static double[] SigmaK(Cell cell, SimpleAtom at)
        {
            JacobiEigen.Symmetric(cell.CartesianU(at), out var ev, out _);
            var s = ev.Select(x => Math.Sqrt(Math.Max(0, x))).OrderBy(x => x).ToArray();
            return s;
        }

        /// <summary>For every atom: nearest-neighbour distance and ⟨u²⟩ along that vector.</summary>
        private static Dictionary<string, (double d, double msd)> BondMsd(StructureData s)
        {
            var cell = Cell.From(s);
            var images = Expand(s);
            var res = new Dictionary<string, (double, double)>();
            foreach (var at in s.Atoms)
            {
                double[] x = { at.X, at.Y, at.Z };
                double best = double.MaxValue;
                double[] bestV = null!;
                foreach (var im in images)
                    for (int i = -2; i <= 2; i++)
                        for (int j = -2; j <= 2; j++)
                            for (int k = -2; k <= 2; k++)
                            {
                                var v = cell.Cart(new[] { im.Frac[0] + i - x[0], im.Frac[1] + j - x[1], im.Frac[2] + k - x[2] });
                                double d = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
                                if (d > 1e-3 && d < best) { best = d; bestV = v; }
                            }
                var u = cell.CartesianU(at);
                double msd = 0;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        msd += bestV[i] * u[i, j] * bestV[j];
                res[at.Name] = (best, msd / (best * best));
            }
            return res;
        }

        // ───────────────────────── helpers ─────────────────────────

        private static (double[,] r, double[] t) ParseOp(string op)
        {
            var r = new double[3, 3];
            var t = new double[3];
            var parts = op.Replace(" ", "").ToLowerInvariant().Split(',');
            for (int row = 0; row < 3; row++)
            {
                string p = parts[row].Replace("-", "+-");
                foreach (var raw in p.Split('+', StringSplitOptions.RemoveEmptyEntries))
                {
                    string tok = raw;
                    double sign = 1;
                    if (tok.StartsWith("-")) { sign = -1; tok = tok.Substring(1); }
                    int axis = "xyz".IndexOf(tok, StringComparison.Ordinal);
                    if (tok.Length == 1 && axis >= 0)
                        r[row, axis] = sign;
                    else if (tok.Contains('/'))
                    {
                        var fr = tok.Split('/');
                        t[row] += sign * double.Parse(fr[0], CultureInfo.InvariantCulture) / double.Parse(fr[1], CultureInfo.InvariantCulture);
                    }
                    else
                        t[row] += sign * double.Parse(tok, CultureInfo.InvariantCulture);
                }
            }
            return (r, t);
        }

        private static bool FracClose(double[] a, double[] b)
        {
            for (int i = 0; i < 3; i++)
            {
                double d = a[i] - b[i];
                d -= Math.Round(d);
                if (Math.Abs(d) > 1e-3) return false;
            }
            return true;
        }

        private static double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) -
            m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) +
            m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

        private static double[,] Inverse(double[,] m)
        {
            double d = Det(m);
            var r = new double[3, 3];
            r[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / d;
            r[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / d;
            r[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / d;
            r[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / d;
            r[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / d;
            r[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / d;
            r[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / d;
            r[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / d;
            r[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / d;
            return r;
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            var c = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    for (int k = 0; k < 3; k++)
                        c[i, j] += a[i, k] * b[k, j];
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
    }
}
