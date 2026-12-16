using Tal.Calculate;
using Xunit;

namespace Tal.Tests
{
    public class HydrogenPartnersTests
    {
        private static bool[] Run(int[] z, float[] d, int[] g)
        {
            var keep = new bool[z.Length];
            HydrogenPartners.Select(z, d, g, keep);
            return keep;
        }

        [Fact]
        public void PoorlyPlacedH_BondsToNearerCarbonOnly() =>
            Assert.Equal(new[] { true, false }, Run(new[] { 6, 6 }, new[] { 1.02f, 1.38f }, new[] { 0, 0 }));

        [Fact]
        public void NearerIsRelativeToBondLength() =>
            // 1.05 Å from C is closer to a C–H bond than 1.20 Å from N to an N–H bond
            Assert.Equal(new[] { true, false }, Run(new[] { 6, 7 }, new[] { 1.05f, 1.20f }, new[] { 0, 0 }));

        [Fact]
        public void BoraneBridge_KeepsBothHalfBonds() =>
            Assert.Equal(new[] { true, true }, Run(new[] { 5, 5 }, new[] { 1.33f, 1.35f }, new[] { 0, 0 }));

        [Fact]
        public void BorohydrideOnMetal_KeepsBoth() =>
            Assert.Equal(new[] { true, true }, Run(new[] { 5, 26 }, new[] { 1.15f, 1.85f }, new[] { 0, 0 }));

        [Fact]
        public void MetalHydrideBridge_KeepsBoth() =>
            Assert.Equal(new[] { true, true }, Run(new[] { 26, 26 }, new[] { 1.70f, 1.75f }, new[] { 0, 0 }));

        [Fact]
        public void AgosticContact_KeepsOnlyCH() =>
            Assert.Equal(new[] { true, false }, Run(new[] { 6, 44 }, new[] { 1.08f, 2.05f }, new[] { 0, 0 }));

        [Fact]
        public void DisorderedParents_EachPartKeepsItsBond() =>
            Assert.Equal(new[] { true, true }, Run(new[] { 6, 6 }, new[] { 0.98f, 1.05f }, new[] { 1, 2 }));

        [Fact]
        public void DisorderedPartAndOrderedAtom_ExcludeEachOther() =>
            Assert.Equal(new[] { true, false }, Run(new[] { 6, 6 }, new[] { 0.98f, 1.30f }, new[] { 1, 0 }));

        [Fact]
        public void SinglePartner_IsKept() =>
            Assert.Equal(new[] { true }, Run(new[] { 8 }, new[] { 0.96f }, new[] { 0 }));
    }
}
