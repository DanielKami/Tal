using Tal.Cavity;
using Xunit;

namespace Tal.Tests
{
    /// <summary>
    /// Eqs. 10–14 of the article on synthetic series with hand-computed results.
    /// </summary>
    public class MultiScaleDescriptorsTests
    {
        private static ScaleSample S(double f, double v, int n = 1, double vAll = double.NaN, int nAll = -1)
            => new ScaleSample
            {
                F = f,
                Volume = v,
                VolumeAll = double.IsNaN(vAll) ? v : vAll,
                NVoid = n,
                NVoidAll = nAll < 0 ? n : nAll
            };

        private static ScaleSample WithSurface(ScaleSample s, double sq2, double sh2, double mu)
        {
            s.SurfacePoints = 100;
            s.SigmaQ2 = sq2;
            s.SigmaH2 = sh2;
            s.MuX = mu;
            s.MeanZEff = 6.0;
            return s;
        }

        [Fact]
        public void Scan_Is_1_To_2_Step_0_05()
        {
            var f = MultiScaleDescriptors.BuildScan();
            Assert.Equal(21, f.Length);
            Assert.Equal(1.00, f[0], 10);
            Assert.Equal(1.05, f[1], 10);
            Assert.Equal(2.00, f[20], 10);
        }

        [Fact]
        public void FCollapse_Eq18_FirstStepBelowTau()
        {
            var s = new List<ScaleSample>
            {
                S(1.00, 100), S(1.05, 80), S(1.10, 40), S(1.15, 10), S(1.20, 4), S(1.25, 0)
            };
            double f = MultiScaleDescriptors.CollapseScale(s, 0.05, out bool reached);
            Assert.True(reached);
            Assert.Equal(1.20, f, 10);
        }

        [Fact]
        public void FCollapse_Eq18_EqualToTau_Counts()
        {
            var s = new List<ScaleSample> { S(1.00, 100), S(1.05, 5) };
            Assert.Equal(1.05, MultiScaleDescriptors.CollapseScale(s, 0.05, out bool reached), 10);
            Assert.True(reached);
        }

        [Fact]
        public void FCollapse_Eq18_NotReached_Returns_FMax()
        {
            var s = new List<ScaleSample> { S(1.00, 100), S(1.50, 60), S(2.00, 30) };
            double f = MultiScaleDescriptors.CollapseScale(s, 0.05, out bool reached);
            Assert.False(reached);
            Assert.Equal(2.00, f, 10);
        }

        [Fact]
        public void FCollapse_Order_Of_Input_Does_Not_Matter()
        {
            var s = new List<ScaleSample> { S(2.00, 0), S(1.50, 3), S(1.10, 50), S(1.00, 100) };
            Assert.Equal(1.50, MultiScaleDescriptors.CollapseScale(s, 0.05, out _), 10);
        }

        [Fact]
        public void IFrag_Eq19_HandComputed()
        {
            // N = 1, 3, 5, 2; V(1.0) = 200 Å³; V_ref = 100 → (5 − 1)/(200/100) = 2
            var s = new List<ScaleSample> { S(1.00, 200, 1), S(1.05, 150, 3), S(1.10, 90, 5), S(1.15, 20, 2) };
            double i = MultiScaleDescriptors.FragmentationIndex(s, 100, false, out int nMax, out int n1, out double fAt);
            Assert.Equal(2.0, i, 12);
            Assert.Equal(5, nMax);
            Assert.Equal(1, n1);
            Assert.Equal(1.10, fAt, 10);
        }

        [Fact]
        public void IFrag_Eq19_RegressionNumbers_AllComponents()
        {
            // values of the old log of CCDC 2537554 (static model): (24 − 1)/(321.72/100) = 7.149
            var s = new List<ScaleSample>
            {
                S(1.00, 321.0, n: 1, vAll: 321.72, nAll: 1),
                S(1.30, 10.0, n: 6, vAll: 12.0, nAll: 24),
            };
            double i = MultiScaleDescriptors.FragmentationIndex(s, 100, true, out int nMax, out int n1, out _);
            Assert.Equal(24, nMax);
            Assert.Equal(1, n1);
            Assert.Equal(23.0 / 3.2172, i, 9);
            Assert.Equal(7.149, Math.Round(i, 3), 10);
        }

        [Fact]
        public void IFrag_Uses_Threshold_Variant_By_Default()
        {
            var s = new List<ScaleSample>
            {
                S(1.00, 100, n: 2, vAll: 101, nAll: 5),
                S(1.10, 50, n: 4, vAll: 52, nAll: 9),
            };
            Assert.Equal((4 - 2) / 1.0, MultiScaleDescriptors.FragmentationIndex(s, 100, false, out _, out _, out _), 12);
            Assert.Equal((9 - 5) / 1.01, MultiScaleDescriptors.FragmentationIndex(s, 100, true, out _, out _, out _), 12);
        }

        [Fact]
        public void OmegaQ_PsiH_Eq20_21_MeanOfSigma_OnlyStepsWithVolume()
        {
            var s = new List<ScaleSample>
            {
                WithSurface(S(1.00, 100), 0.04, 0.25, 0),
                WithSurface(S(1.05, 50), 0.09, 0.36, 0),
                WithSurface(S(1.10, 10), 0.16, 0.49, 0),
                WithSurface(S(1.15, 0), 1.00, 1.00, 0),   // V = 0 → excluded
            };
            double oq = MultiScaleDescriptors.MeanSigma(s, x => x.SigmaQ2, out int mq);
            double ph = MultiScaleDescriptors.MeanSigma(s, x => x.SigmaH2, out int mh);
            Assert.Equal(3, mq);
            Assert.Equal(3, mh);
            Assert.Equal((0.2 + 0.3 + 0.4) / 3, oq, 12);
            Assert.Equal((0.5 + 0.6 + 0.7) / 3, ph, 12);
        }

        [Fact]
        public void AlphaPolar_Eq22_MaxFiniteDifference()
        {
            var s = new List<ScaleSample>
            {
                WithSurface(S(1.00, 100), 0.01, 0.01, 1.0),
                WithSurface(S(1.05, 80), 0.01, 0.01, 1.5),   // |Δ| = 0.5 → 10
                WithSurface(S(1.10, 40), 0.01, 0.01, 1.6),   // 2
                WithSurface(S(1.15, 20), 0.01, 0.01, 1.3),   // 6
                S(1.20, 0)                                    // no surface → pair skipped
            };
            double a = MultiScaleDescriptors.AlphaPolar(s, out double f1, out double f2, out int pairs);
            Assert.Equal(10.0, a, 9);
            Assert.Equal(1.00, f1, 10);
            Assert.Equal(1.05, f2, 10);
            Assert.Equal(3, pairs);
        }

        [Fact]
        public void SurfaceStatistics_Dipole_And_Variance()
        {
            var sample = new ScaleSample { F = 1.0, Volume = 10 };
            double[] x = { 0, 2, 50 };
            double[] y = { 0, 0, 50 };
            double[] z = { 0, 0, 50 };
            double[] q = { 1, -1, 99 };
            double[] h = { 0.5, -0.5, 9 };
            double[] ze = { 6, 8, 99 };
            bool[] valid = { true, true, false };   // third point has no neighbour → excluded

            MultiScaleDescriptors.FillSurfaceStatistics(sample, x, y, z, q, h, ze, valid);

            Assert.Equal(2, sample.SurfacePoints);
            Assert.Equal(1, sample.SurfacePointsNoNeighbour);
            Assert.Equal(1.0, sample.SigmaQ2, 12);      // mean 0, values ±1
            Assert.Equal(0.25, sample.SigmaH2, 12);
            Assert.Equal(7.0, sample.MeanZEff, 12);
            // centroid (1,0,0): Σ q (x − 1) = 1·(0 − 1) + (−1)·(2 − 1) = −2; mean over 2 points: μ̄_x = −1
            Assert.Equal(-1.0, sample.MuX, 12);
            Assert.Equal(1.0, sample.MuNorm, 12);
        }

        [Fact]
        public void Shepard_Eq15_17_Normalised()
        {
            // Z = 6 at 1 Å, Z = 8 at 2 Å: (6·1 + 8·0.25)/(1 + 0.25) = 6.4 (ε → 0)
            double zEff = MultiScaleDescriptors.ShepardAverage(new[] { 1.0, 2.0 }, new[] { 6.0, 8.0 }, 0.0);
            Assert.Equal(6.4, zEff, 12);
            // dimensionless and between the neighbour values
            Assert.InRange(MultiScaleDescriptors.ShepardAverage(new[] { 0.5, 3.0 }, new[] { 1.0, 17.0 }), 1.0, 17.0);
        }

        [Fact]
        public void Compute_Notes_When_No_Exact_Reference()
        {
            var s = new List<ScaleSample> { S(1.05, 100), S(1.10, 1) };
            var d = MultiScaleDescriptors.Compute(s);
            Assert.Contains(d.Notes, n => n.Contains("no step at f = 1.00"));
        }
    }
}
