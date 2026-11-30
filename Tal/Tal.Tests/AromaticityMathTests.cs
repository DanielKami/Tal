using Tal.Calculate;
using Xunit;

namespace Tal.Tests
{
    public class AromaticityMathTests
    {
        private static List<HomaBond> Ring(params double[] r)
            => r.Select(x => new HomaBond(6, 6, x, 0.002)).ToList();

        [Fact]
        public void RegularBenzene_HomaClose_To_One_And_GeoZero()
        {
            var h = Homa.Compute(Ring(1.390, 1.390, 1.390, 1.390, 1.390, 1.390));
            Assert.True(h.Valid);
            Assert.Equal(1 - 257.7 * 0.002 * 0.002, h.Homa, 10);
            Assert.Equal(0.0, h.GEO, 12);
            Assert.Equal(1 - h.Homa, h.EN + h.GEO, 12);
        }

        [Fact]
        public void KekuleAlternation_GivesExpected_Homa_And_Split()
        {
            var h = Homa.Compute(Ring(1.34, 1.54, 1.34, 1.54, 1.34, 1.54));
            double expected = 1 - 257.7 * ((1.388 - 1.34) * (1.388 - 1.34) + (1.388 - 1.54) * (1.388 - 1.54)) / 2;
            Assert.Equal(expected, h.Homa, 10);
            Assert.Equal(257.7 * (1.388 - 1.44) * (1.388 - 1.44), h.EN, 10);
            Assert.Equal(257.7 * 0.1 * 0.1, h.GEO, 10);
        }

        [Fact]
        public void Heteroatom_Split_IsExact()
        {
            var bonds = new List<HomaBond>
            {
                new HomaBond(6, 7, 1.33, 0.002), new HomaBond(6, 6, 1.38, 0.002), new HomaBond(6, 6, 1.39, 0.002),
                new HomaBond(6, 6, 1.38, 0.002), new HomaBond(6, 6, 1.39, 0.002), new HomaBond(7, 6, 1.34, 0.002)
            };
            var h = Homa.Compute(bonds);
            Assert.True(h.Valid);
            Assert.Equal(1 - h.Homa, h.EN + h.GEO, 12);
        }

        [Fact]
        public void Sigma_Is_Propagated()
        {
            var h = Homa.Compute(Ring(1.38, 1.40, 1.38, 1.40, 1.38, 1.40));
            double s = 0;
            foreach (double r in new[] { 1.38, 1.40, 1.38, 1.40, 1.38, 1.40 })
            {
                double g = 2 * 257.7 * (1.388 - r) / 6;
                s += g * g * 0.002 * 0.002;
            }
            Assert.Equal(Math.Sqrt(s), h.Sigma, 12);
        }

        [Fact]
        public void MissingParameters_AreReported()
        {
            var h = Homa.Compute(new List<HomaBond>
            {
                new HomaBond(6, 6, 1.39, 0), new HomaBond(6, 5, 1.50, 0), new HomaBond(6, 6, 1.39, 0)
            });
            Assert.False(h.Valid);
        }

        // ── TLS ──

        private static (List<double[]> pos, List<double[,]> u) Synthetic(double[,] T, double[,] L, double[,] S, bool withSubstituents)
        {
            var pos = new List<double[]>();
            for (int k = 0; k < 6; k++)
            {
                double a = k * Math.PI / 3;
                pos.Add(new[] { 1.39 * Math.Cos(a) + 0.3, 1.39 * Math.Sin(a) - 0.2, 0.05 * (k % 2) });
            }
            if (withSubstituents)
                for (int k = 0; k < 6; k += 2)
                {
                    double a = k * Math.PI / 3;
                    pos.Add(new[] { 2.90 * Math.Cos(a) + 0.3, 2.90 * Math.Sin(a) - 0.2, 0.0 });
                }

            double[] c = new double[3];
            foreach (var p in pos) for (int i = 0; i < 3; i++) c[i] += p[i] / pos.Count;
            var u = pos.Select(p => TlsFit.Model(new[] { p[0] - c[0], p[1] - c[1], p[2] - c[2] }, T, L, S)).ToList();
            return (pos, u);
        }

        [Fact]
        public void Tls_Recovers_Model_Exactly()
        {
            var T = new double[,] { { 0.020, 0.002, 0.001 }, { 0.002, 0.025, -0.001 }, { 0.001, -0.001, 0.030 } };
            var L = new double[,] { { 0.004, 0.0005, 0.0 }, { 0.0005, 0.006, 0.0002 }, { 0.0, 0.0002, 0.010 } };
            var S = new double[,] { { 0.0002, 0.0001, 0.0 }, { -0.0001, 0.0001, 0.00005 }, { 0.0, 0.0001, -0.0003 } };
            var (pos, u) = Synthetic(T, L, S, true);

            var fit = TlsFit.Fit(pos, u);
            Assert.True(fit.Ok, fit.Message);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    Assert.Equal(L[i, j], fit.L[i, j], 8);
            Assert.True(fit.RFactor < 1e-8);
        }

        [Fact]
        public void Tls_On_Bare_Planar_Ring_Is_Rejected()
        {
            var T = new double[,] { { 0.02, 0, 0 }, { 0, 0.02, 0 }, { 0, 0, 0.03 } };
            var L = new double[,] { { 0.004, 0, 0 }, { 0, 0.004, 0 }, { 0, 0, 0.01 } };
            var S = new double[3, 3];
            var pos = new List<double[]>();
            for (int k = 0; k < 6; k++)
            {
                double a = k * Math.PI / 3;
                pos.Add(new[] { 1.39 * Math.Cos(a), 1.39 * Math.Sin(a), 0.0 });
            }
            var u = pos.Select(p => TlsFit.Model(p, T, L, S)).ToList();
            Assert.False(TlsFit.Fit(pos, u).Ok);
        }

        [Fact]
        public void LibrationCorrection_Isotropic_ScalesBond()
        {
            double l = 0.005;
            var L = new double[,] { { l, 0, 0 }, { 0, l, 0 }, { 0, 0, l } };
            double r = TlsFit.CorrectedLength(new[] { 0.0, 0, 0 }, new[] { 1.38, 0, 0 }, L);
            Assert.Equal(1.38 * (1 + l), r, 12);
        }

        [Fact]
        public void LibrationCorrection_AboutBondAxis_DoesNothing()
        {
            var L = new double[,] { { 0.01, 0, 0 }, { 0, 0, 0 }, { 0, 0, 0 } };
            double r = TlsFit.CorrectedLength(new[] { 0.0, 0, 0 }, new[] { 1.38, 0, 0 }, L);
            Assert.Equal(1.38, r, 12);
        }

        [Fact]
        public void RigidBond_EqualTensors_GiveZero()
        {
            var U = new double[,] { { 0.03, 0.004, 0 }, { 0.004, 0.02, 0 }, { 0, 0, 0.05 } };
            Assert.Equal(0.0, TlsFit.RigidBondDelta(new[] { 0.0, 0, 0 }, U, new[] { 1.0, 1.0, 0.2 }, U), 14);
        }

        [Fact]
        public void Jacobi_Diagonalises()
        {
            var a = new double[,] { { 4, 1, 2 }, { 1, 3, 0.5 }, { 2, 0.5, 5 } };
            JacobiEigen.Symmetric(a, out var w, out var v);
            for (int k = 0; k < 3; k++)
                for (int i = 0; i < 3; i++)
                {
                    double av = 0;
                    for (int j = 0; j < 3; j++) av += a[i, j] * v[j, k];
                    Assert.Equal(w[k] * v[i, k], av, 10);
                }
        }
    }
}
