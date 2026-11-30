using Tal.Diagnostics;
using Tal.Saver;
using Xunit;
using Xunit.Abstractions;

namespace Tal.Tests
{
    /// <summary>
    /// Synthetic P2₁/c structure transformed by TAL (SpaceGroupTransformer) to P2₁/n and back.
    /// Uses the same evaluator as Window → Setting Invariance Test (SettingInvarianceCheck):
    /// cell volume, void volume and N_void (V ≥ 1 Å³) at f = 1.0, 1.3, 1.7 (tolerance 0.5 %),
    /// σ_k, the ADP projection on the nearest-neighbour vector and the round trip.
    /// </summary>
    public class SettingInvarianceTests
    {
        private readonly ITestOutputHelper _out;
        public SettingInvarianceTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void Synthetic_P21c_To_P21n_All_Invariants_Pass()
        {
            var rep = SettingInvarianceCheck.Run(SettingInvarianceCheck.SyntheticP21c(), "P21/n");
            _out.WriteLine(SettingInvarianceCheck.ToText(rep));
            Assert.True(rep.Success, rep.Message);
            foreach (var row in rep.Rows.Where(r => r.Pass.HasValue))
                Assert.True(row.Pass!.Value, $"{row.Quantity}: {row.Original} vs {row.Transformed} ({row.Deviation}) {row.Note}");
            Assert.True(rep.AllPass);
        }

        [Fact]
        public void Synthetic_Has_Voids_At_All_Three_Scales()
        {
            var rep = SettingInvarianceCheck.Run(SettingInvarianceCheck.SyntheticP21c(), "P21/n");
            var nRows = rep.Rows.Where(r => r.Quantity.StartsWith("N_void")).ToList();
            Assert.Equal(3, nRows.Count);
            Assert.All(nRows, r => Assert.True(int.Parse(r.Original) >= 1));
        }

        [Fact]
        public void Transformation_Changes_Cell_And_Keeps_Volume()
        {
            var s = SettingInvarianceCheck.SyntheticP21c();
            var r = SpaceGroupTransformer.TransformTo(s, "P21/n");
            Assert.True(r.Success, r.Message);
            Assert.Equal(1f, Math.Abs(r.AppliedTransform!.Value.Determinant), 4);
            Assert.NotEqual(7.4, s.a, 2);
            var v0 = SettingInvarianceCheck.Cell.From(SettingInvarianceCheck.SyntheticP21c()).Volume;
            var v1 = SettingInvarianceCheck.Cell.From(s).Volume;
            Assert.Equal(v0, v1, 2);
        }

        [Fact]
        public void Other_Settings_Of_P21c_Are_Listed()
        {
            var list = SettingInvarianceCheck.OtherSettings(SettingInvarianceCheck.SyntheticP21c());
            Assert.Contains(list, n => n.Replace(" ", "").Contains("21/n"));
            Assert.DoesNotContain(list, n => n == "P21/c");
        }
    }
}
