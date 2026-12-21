// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: radiation type (X-ray, neutron, electron) and its scattering factors.
// No dependency on Molecule or WinForms, so it can be unit-tested on its own.

namespace Tal.Core.PowderDiffraction
{
    /// <summary>Kind of radiation used for the calculated pattern.</summary>
    public enum RadiationType
    {
        XRay = 0,
        Neutron = 1,
        Electron = 2
    }

    /// <summary>
    /// Scattering factors, wavelengths and energies of the three kinds of radiation.
    ///   X-ray:    f0(s), Cromer-Mann coefficients (International Tables C, Table 6.1.1.4), electrons.
    ///   Neutron:  b_c, bound coherent scattering length (Sears 1992 / NIST), fm, independent of s.
    ///   Electron: f_e(s) from the Mott-Bethe formula f_e = (m0 e² / 8π²ε0h²)(Z − f0(s)) / s²
    ///             = 0.023934 Å · (Z − f0) / s², written with the Cromer-Mann coefficients as
    ///             0.023934 · Σ a_i (1 − exp(−b_i s²)) / s², which stays finite at s → 0
    ///             (f_e(0) = 0.023934 · Σ a_i b_i). Multiplied by the relativistic factor
    ///             γ = 1 + eU / m0c². Kinematical (single-scattering) approximation, Å.
    /// s = sinθ/λ in 1/Å. Only ratios of the factors matter for a normalised pattern.
    /// </summary>
    public static class Radiation
    {
        /// <summary>m0 e² / (8π² ε0 h²) in Å (Mott-Bethe constant, s = sinθ/λ).</summary>
        public const double MottBetheConstant = 0.023934;

        /// <summary>Electron rest energy m0c² in keV.</summary>
        public const double ElectronRestEnergyKeV = 510.99895;

        /// <summary>hc in keV·Å.</summary>
        public const double HcKeVAngstrom = 12.398420;

        /// <summary>h² / (2 m_n) in meV·Å² (neutron energy E = 81.8042 / λ²).</summary>
        public const double NeutronEnergyConstant = 81.80421;

        public static string Name(RadiationType r) => r switch
        {
            RadiationType.Neutron => "Neutron",
            RadiationType.Electron => "Electron",
            _ => "X-ray"
        };

        #region Wavelength / energy

        /// <summary>X-ray photon energy (keV) for a wavelength (Å).</summary>
        public static double XRayEnergyKeV(double wavelength) => HcKeVAngstrom / wavelength;

        /// <summary>Neutron kinetic energy (meV) for a wavelength (Å).</summary>
        public static double NeutronEnergyMeV(double wavelength) => NeutronEnergyConstant / (wavelength * wavelength);

        /// <summary>Neutron wavelength (Å) for a kinetic energy (meV).</summary>
        public static double NeutronWavelength(double energyMeV) => Math.Sqrt(NeutronEnergyConstant / energyMeV);

        /// <summary>
        /// Relativistic electron wavelength (Å) for an accelerating voltage U (kV):
        /// λ = h / sqrt(2 m0 e U (1 + eU / 2m0c²)).
        /// </summary>
        public static double ElectronWavelength(double kilovolts)
        {
            if (!(kilovolts > 0)) return 0.0;
            double volts = kilovolts * 1000.0;
            return 12.264259 / Math.Sqrt(volts * (1.0 + 0.97847557e-6 * volts));
        }

        /// <summary>Relativistic factor γ = 1 + eU / m0c² for an accelerating voltage U (kV).</summary>
        public static double ElectronGamma(double kilovolts) => 1.0 + Math.Max(0.0, kilovolts) / ElectronRestEnergyKeV;

        #endregion

        #region Scattering factors

        /// <summary>True when the scattering factor of this element is tabulated for this radiation.</summary>
        public static bool Has(RadiationType radiation, int atomicNumber)
        {
            return radiation == RadiationType.Neutron
                ? NeutronScatteringLengths.Has(atomicNumber)
                : CromerMannTable.Has(atomicNumber);
        }

        /// <summary>
        /// Scattering factor of one atom: electrons (X-ray), fm (neutron) or Å (electron).
        /// s2 = (sinθ/λ)²; electronGamma is the relativistic factor (electrons only);
        /// deuterium selects b(D) for a hydrogen atom in the neutron case.
        /// </summary>
        public static double Factor(RadiationType radiation, int atomicNumber, double s2,
                                    double electronGamma = 1.0, bool deuterium = false)
        {
            switch (radiation)
            {
                case RadiationType.Neutron:
                    return (deuterium && atomicNumber == 1)
                        ? NeutronScatteringLengths.Deuterium
                        : NeutronScatteringLengths.Get(atomicNumber);

                case RadiationType.Electron:
                    return electronGamma * ElectronFactor(atomicNumber, s2);

                default:
                    return CromerMannTable.FormFactor(atomicNumber, s2);
            }
        }

        /// <summary>
        /// Mott-Bethe electron scattering factor (Å, without the relativistic factor):
        /// 0.023934 · Σ a_i (1 − exp(−b_i s²)) / s².
        /// The constant c of the Cromer-Mann fit and the small residual Z − c − Σ a_i (zero for a neutral
        /// atom) drop out; written this way f_e has no 1/s² singularity at s = 0.
        /// </summary>
        public static double ElectronFactor(int atomicNumber, double s2)
        {
            double[] k = CromerMannTable.Coefficients(atomicNumber);
            double sum = 0.0;
            for (int i = 0; i < 4; i++)
                sum += k[2 * i] * OneMinusExpOverS2(k[2 * i + 1], s2);
            return MottBetheConstant * sum;
        }

        /// <summary>(1 − exp(−b s²)) / s², with its limit b at s → 0.</summary>
        private static double OneMinusExpOverS2(double b, double s2)
        {
            double x = b * s2;
            if (Math.Abs(x) < 1e-6)
                return b * (1.0 - 0.5 * x);          // series, avoids cancellation
            return -ExpM1(-x) / s2;
        }

        /// <summary>exp(x) − 1 without cancellation for small |x| (System.Math has no Expm1).</summary>
        private static double ExpM1(double x)
        {
            if (Math.Abs(x) < 1e-5)
                return x + 0.5 * x * x + x * x * x / 6.0;
            return Math.Exp(x) - 1.0;
        }

        #endregion
    }
}
