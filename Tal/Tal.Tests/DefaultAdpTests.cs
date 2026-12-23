using Xunit;

namespace Tal.Tests
{
    /// <summary>
    /// Debye model used for atoms without displacement parameters (DefaultAdp.DebyeU):
    /// calibrated to typical U_eq of carbon atoms in molecular crystals.
    /// </summary>
    public class DefaultAdpTests
    {
        [Fact]
        public void Phi_LimitsAndKnownValue()
        {
            Assert.Equal(1.0, DefaultAdp.DebyePhi(0.0), 9);
            // Φ(1) = ∫₀¹ y/(eʸ−1) dy = 0.777505
            Assert.Equal(0.777505, DefaultAdp.DebyePhi(1.0), 5);
        }

        [Fact]
        public void DebyeU_TypicalOrganicValues()
        {
            Assert.Equal(0.0203, DefaultAdp.DebyeU(100), 3);
            Assert.Equal(0.0513, DefaultAdp.DebyeU(293), 3);
            Assert.Equal(0.0118, DefaultAdp.DebyeU(20), 3);   // zero-point motion
        }

        [Fact]
        public void DebyeU_NoTemperature_UsesRoomTemperature()
        {
            Assert.Equal(DefaultAdp.DebyeU(293), DefaultAdp.DebyeU(0), 9);
        }

        [Fact]
        public void DebyeU_HighTemperature_IsLinearInT()
        {
            double u1 = DefaultAdp.DebyeU(600), u2 = DefaultAdp.DebyeU(1200);
            Assert.InRange((u2 - u1) / 600.0, 0.95 * 3 * 48.50873 / (12.011 * 266 * 266), 1.05 * 3 * 48.50873 / (12.011 * 266 * 266));
        }
    }
}
