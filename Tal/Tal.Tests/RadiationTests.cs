using Tal.Core.PowderDiffraction;
using Xunit;

namespace Tal.Tests
{
    /// <summary>
    /// X-ray / neutron / electron scattering factors, wavelengths, and the isotropic / anisotropic
    /// displacement factor of the powder structure factor (StructureFactorModel).
    /// </summary>
    public class RadiationTests
    {
        private static double Rad(double deg) => deg * Math.PI / 180.0;

        [Fact]
        public void ElectronWavelength_IsRelativistic()
        {
            Assert.Equal(0.025079, Radiation.ElectronWavelength(200), 5);
            Assert.Equal(0.019687, Radiation.ElectronWavelength(300), 5);
            Assert.Equal(0.037014, Radiation.ElectronWavelength(100), 5);
            Assert.Equal(1.39139, Radiation.ElectronGamma(200), 4);
        }

        [Fact]
        public void NeutronAndXRayEnergies()
        {
            Assert.Equal(25.30, Radiation.NeutronEnergyMeV(1.798), 1);
            Assert.Equal(8.048, Radiation.XRayEnergyKeV(1.5406), 3);
        }

        [Fact]
        public void MottBethe_MatchesDirectFormula()
        {
            foreach (double s in new[] { 0.3, 0.8, 1.5 })
            {
                double s2 = s * s;
                double direct = Radiation.MottBetheConstant * (8 - CromerMannTable.FormFactor(8, s2)) / s2;
                Assert.InRange(Radiation.ElectronFactor(8, s2), direct * 0.999, direct * 1.001);
            }
        }

        [Fact]
        public void MottBethe_FiniteAtZero()
        {
            double f0 = Radiation.ElectronFactor(6, 0.0);
            Assert.InRange(f0, 2.45, 2.55);                                    // carbon, ~2.5 Å
            Assert.Equal(f0, Radiation.ElectronFactor(6, 1e-10), 6);
        }

        [Fact]
        public void Neutron_HydrogenNegative_DeuteriumPositive()
        {
            Assert.True(NeutronScatteringLengths.Get(1) < 0);
            var model = new StructureFactorModel(5, 5, 5, Rad(90), Rad(90), Rad(90),
                new[] { new ScatteringAtom { AtomicNumber = 1, Deuterium = true } }, null)
            { Radiation = RadiationType.Neutron };
            Assert.Equal(NeutronScatteringLengths.Deuterium, model.CalculateAtS(1, 0, 0, 0.1, 0, false, 0), 9);
        }

        [Fact]
        public void Neutron_NaCl_StructureFactors()
        {
            var ops = new List<FractionalOperation>();
            foreach (var t in new[] { new[] { 0.0, 0, 0 }, new[] { 0.0, 0.5, 0.5 }, new[] { 0.5, 0, 0.5 }, new[] { 0.5, 0.5, 0 } })
                ops.Add(new FractionalOperation(new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, t));
            var atoms = new[]
            {
                new ScatteringAtom { AtomicNumber = 11 },
                new ScatteringAtom { AtomicNumber = 17, X = 0.5, Y = 0.5, Z = 0.5 }
            };
            var m = new StructureFactorModel(5.64, 5.64, 5.64, Rad(90), Rad(90), Rad(90), atoms, ops)
            { Radiation = RadiationType.Neutron };
            double bNa = NeutronScatteringLengths.Get(11), bCl = NeutronScatteringLengths.Get(17);
            Assert.Equal(4 * (bNa + bCl), m.CalculateAtS(2, 0, 0, 0.1, 0, false, 0), 9);
            Assert.Equal(4 * Math.Abs(bNa - bCl), m.CalculateAtS(1, 1, 1, 0.1, 0, false, 0), 9);
        }

        [Fact]
        public void Neutron_UnsupportedElement_Throws()
        {
            var m = new StructureFactorModel(5, 5, 5, Rad(90), Rad(90), Rad(90),
                new[] { new ScatteringAtom { AtomicNumber = 84 } }, null) { Radiation = RadiationType.Neutron };
            Assert.Throws<UnsupportedElementException>(() => m.PrepareCell());
        }

        /// <summary>Monoclinic cell with a 2₁ axis, a c glide and inversion (P2₁/c).</summary>
        private static (StructureFactorModel Iso, StructureFactorModel Aniso, double[,] Q) MonoclinicIsotropicAsUij()
        {
            double a = 7.1, b = 9.3, c = 11.2, beta = Rad(104.5);
            ReflectionGeometry.TryBuildReciprocalMetric(a, b, c, Rad(90), beta, Rad(90), out var q);
            double u = 0.031;
            double[] rl = { Math.Sqrt(q[0, 0]), Math.Sqrt(q[1, 1]), Math.Sqrt(q[2, 2]) };
            double Uij(int i, int j) => u * q[i, j] / (rl[i] * rl[j]);   // isotropic U written as Uij
            var atom = new ScatteringAtom
            {
                AtomicNumber = 8, X = 0.13, Y = 0.27, Z = 0.41, Uiso = u, HasAniso = true,
                U11 = Uij(0, 0), U22 = Uij(1, 1), U33 = Uij(2, 2), U12 = Uij(0, 1), U13 = Uij(0, 2), U23 = Uij(1, 2)
            };
            var ops = new[]
            {
                FractionalOperation.Identity,
                new FractionalOperation(new[] { -1, 0, 0, 0, 1, 0, 0, 0, -1 }, new[] { 0.0, 0.5, 0.5 }),
                new FractionalOperation(new[] { -1, 0, 0, 0, -1, 0, 0, 0, -1 }, new[] { 0.0, 0.0, 0.0 }),
                new FractionalOperation(new[] { 1, 0, 0, 0, -1, 0, 0, 0, 1 }, new[] { 0.0, 0.5, 0.5 })
            };
            var iso = new StructureFactorModel(a, b, c, Rad(90), beta, Rad(90), new[] { atom }, ops);
            var aniso = new StructureFactorModel(a, b, c, Rad(90), beta, Rad(90), new[] { atom }, ops) { AnisotropicAdp = true };
            return (iso, aniso, q);
        }

        [Fact]
        public void Anisotropic_EqualsIsotropic_ForSphericalUij()
        {
            var (iso, aniso, q) = MonoclinicIsotropicAsUij();
            foreach (var (h, k, l) in new[] { (1, 0, 0), (1, 2, -3), (3, 1, 2), (-2, 4, 5) })
            {
                double s = 0.5 * Math.Sqrt(ReflectionGeometry.DStarSquared(q, h, k, l));
                Assert.Equal(iso.CalculateAtS(h, k, l, s, 0.5, true, 1), aniso.CalculateAtS(h, k, l, s, 0.5, true, 1), 9);
            }
        }

        [Fact]
        public void Anisotropic_SymmetryImageCarriesRotatedTensor()
        {
            double a = 7.1, b = 9.3, c = 11.2, beta = Rad(104.5);
            ReflectionGeometry.TryBuildReciprocalMetric(a, b, c, Rad(90), beta, Rad(90), out var q);
            var atom = new ScatteringAtom
            {
                AtomicNumber = 8, X = 0.13, Y = 0.27, Z = 0.41, Uiso = 0.03, HasAniso = true,
                U11 = 0.01, U22 = 0.08, U33 = 0.02, U12 = 0.005, U13 = 0.003, U23 = -0.004
            };
            // 2-fold axis along b: R = diag(−1, 1, −1); U12 and U23 change sign, U13 does not
            var twoFold = new FractionalOperation(new[] { -1, 0, 0, 0, 1, 0, 0, 0, -1 }, new[] { 0.0, 0.0, 0.0 });
            var bySymmetry = new StructureFactorModel(a, b, c, Rad(90), beta, Rad(90), new[] { atom },
                new[] { FractionalOperation.Identity, twoFold }) { AnisotropicAdp = true };
            var image = new ScatteringAtom
            {
                AtomicNumber = 8, X = -0.13, Y = 0.27, Z = -0.41, Uiso = 0.03, HasAniso = true,
                U11 = 0.01, U22 = 0.08, U33 = 0.02, U12 = -0.005, U13 = 0.003, U23 = 0.004
            };
            var explicitly = new StructureFactorModel(a, b, c, Rad(90), beta, Rad(90), new[] { atom, image },
                new[] { FractionalOperation.Identity }) { AnisotropicAdp = true };

            foreach (var (h, k, l) in new[] { (1, 2, -3), (2, 1, 1), (0, 3, 2) })
            {
                double s = 0.5 * Math.Sqrt(ReflectionGeometry.DStarSquared(q, h, k, l));
                Assert.Equal(explicitly.CalculateAtS(h, k, l, s, 0, true, 1), bySymmetry.CalculateAtS(h, k, l, s, 0, true, 1), 12);
            }
        }

        [Fact]
        public void Ueq_FromUij_WhenUisoMissing()
        {
            var (iso, _, q) = MonoclinicIsotropicAsUij();
            double a = 7.1, b = 9.3, c = 11.2, beta = Rad(104.5);
            double u = 0.031;
            double[] rl = { Math.Sqrt(q[0, 0]), Math.Sqrt(q[1, 1]), Math.Sqrt(q[2, 2]) };
            double Uij(int i, int j) => u * q[i, j] / (rl[i] * rl[j]);
            var noUiso = new ScatteringAtom
            {
                AtomicNumber = 8, X = 0.13, Y = 0.27, Z = 0.41, Uiso = 0, HasAniso = true,
                U11 = Uij(0, 0), U22 = Uij(1, 1), U33 = Uij(2, 2), U12 = Uij(0, 1), U13 = Uij(0, 2), U23 = Uij(1, 2)
            };
            var ops = new[]
            {
                FractionalOperation.Identity,
                new FractionalOperation(new[] { -1, 0, 0, 0, 1, 0, 0, 0, -1 }, new[] { 0.0, 0.5, 0.5 }),
                new FractionalOperation(new[] { -1, 0, 0, 0, -1, 0, 0, 0, -1 }, new[] { 0.0, 0.0, 0.0 }),
                new FractionalOperation(new[] { 1, 0, 0, 0, -1, 0, 0, 0, 1 }, new[] { 0.0, 0.5, 0.5 })
            };
            var m = new StructureFactorModel(a, b, c, Rad(90), beta, Rad(90), new[] { noUiso }, ops);
            double s = 0.5 * Math.Sqrt(ReflectionGeometry.DStarSquared(q, 1, 2, -3));
            Assert.Equal(iso.CalculateAtS(1, 2, -3, s, 0.5, true, 1), m.CalculateAtS(1, 2, -3, s, 0.5, true, 1), 9);
        }

        [Fact]
        public void AdpUsage_CountsAtoms()
        {
            var (_, aniso, _) = MonoclinicIsotropicAsUij();
            var usage = aniso.GetAdpUsage(true);
            Assert.Equal(1, usage.Anisotropic);
            Assert.Equal(0, usage.Isotropic);
            var none = aniso.GetAdpUsage(false);
            Assert.Equal(1, none.Reference);
        }
    }
}
