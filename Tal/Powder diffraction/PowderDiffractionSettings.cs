// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: PowderDiffractionSettings.

using Tal.Core.PowderDiffraction;

namespace Tal.Forms
{
    /// <summary>
    /// Settings for the powder diffraction simulation.
    /// </summary>
    public class PowderDiffractionSettings
    {
        #region Defaults — jedno źródło prawdy

        public const double DefaultMinTwoTheta = 5.0;
        public const double DefaultMaxTwoTheta = 90.0;
        public const XRaySource DefaultSource = XRaySource.CuKα;
        public const double DefaultFWHM = 0.05;
        public const PeakBroadening.ProfileType DefaultProfileType = PeakBroadening.ProfileType.PseudoVoigt;
        public const double DefaultPseudoVoigtEta = 0.5;
        public const double DefaultDebyeWallerB = 0.5;
        public const double DefaultDisplacementScale = 1.0;
        public const bool DefaultShowHKL = true;
        public const bool DefaultShowLabels = true;
        public const bool DefaultShowBackground = true;
        public const bool DefaultNormalizeIntensities = true;
        public const XAxisMode DefaultXAxisMode = XAxisMode.TwoTheta;
        public const bool DefaultUseLPCorrection = true;
        public const bool DefaultUseDebyeWaller = true;
        public const bool DefaultUseAtomicDisplacement = true;
        public const double DefaultMinIntensityFraction = 0.01;
        public const int DefaultMaxLabelsToShow = 25;
        public const int DefaultProfileResolution = 6;
        public const RadiationType DefaultRadiation = RadiationType.XRay;
        public const double DefaultNeutronWavelength = 1.5406;
        public const double DefaultElectronKilovolts = 200.0;
        public const bool DefaultIsotropicAdp = true;

        #endregion

        #region Zakres 2θ

        /// <summary>Minimum 2θ angle in degrees.</summary>
        public double MinTwoTheta { get; set; } = DefaultMinTwoTheta;

        /// <summary>Maximum 2θ angle in degrees.</summary>
        public double MaxTwoTheta { get; set; } = DefaultMaxTwoTheta;

        #endregion

        #region Źródło promieniowania

        /// <summary>X-ray, neutron or electron diffraction.</summary>
        public RadiationType Radiation { get; set; } = DefaultRadiation;

        /// <summary>Selected X-ray source (anode), used when <see cref="Radiation"/> is X-ray.</summary>
        public XRaySource Source { get; set; } = DefaultSource;

        /// <summary>Neutron wavelength (Å), used when <see cref="Radiation"/> is Neutron.</summary>
        public double NeutronWavelength { get; set; } = DefaultNeutronWavelength;

        /// <summary>Accelerating voltage (kV), used when <see cref="Radiation"/> is Electron.</summary>
        public double ElectronKilovolts { get; set; } = DefaultElectronKilovolts;

        /// <summary>
        /// Wavelength in Ångström, always derived from the radiation: the X-ray anode, the neutron
        /// wavelength or the relativistic electron wavelength of the accelerating voltage.
        /// The setter is intentionally empty (kept for code that assigns it) so the value can never
        /// get out of step with the selected radiation.
        /// </summary>
        public double Wavelength
        {
            get => Radiation switch
            {
                RadiationType.Neutron => NeutronWavelength,
                RadiationType.Electron => Tal.Core.PowderDiffraction.Radiation.ElectronWavelength(ElectronKilovolts),
                _ => XRaySourceHelper.GetWavelength(Source)
            };
            set { /* no-op: value is derived from the radiation */ }
        }

        /// <summary>Relativistic factor γ of the electrons (1 for X-rays and neutrons).</summary>
        public double ElectronGamma => Radiation == RadiationType.Electron
            ? Tal.Core.PowderDiffraction.Radiation.ElectronGamma(ElectronKilovolts)
            : 1.0;

        #endregion

        #region Parametry pików

        /// <summary>Peak full width at half maximum (FWHM) in X-axis units.</summary>
        public double FWHM { get; set; } = DefaultFWHM;

        /// <summary>Typ profilu peaku.</summary>
        public PeakBroadening.ProfileType ProfileType { get; set; } = DefaultProfileType;

        /// <summary>Mixing parameter for Pseudo-Voigt (0 = Gaussian, 1 = Lorentzian).</summary>
        public double PseudoVoigtEta { get; set; } = DefaultPseudoVoigtEta;

        #endregion

        #region Debye-Waller

        /// <summary>Debye-Waller factor B in Å².</summary>
        /// <summary>
        /// Reference isotropic B (Å²) of atoms that have no displacement parameter in the file
        /// (U = B / 8π²). Not shown in the UI; it is scaled by <see cref="DisplacementScale"/>.
        /// </summary>
        public double DebyeWallerB { get; set; } = DefaultDebyeWallerB;

        /// <summary>
        /// Global multiplier of all atomic displacement parameters: U_eff = scale × U for atoms with U
        /// in the file, and scale × (reference B / 8π²) for atoms without. 1.0 = values as given.
        /// </summary>
        public double DisplacementScale { get; set; } = DefaultDisplacementScale;

        #endregion

        #region Opcje wyświetlania

        /// <summary>Whether to show HKL labels when hovering over a peak.</summary>
        public bool ShowHKL { get; set; } = DefaultShowHKL;

        /// <summary>Whether to show labels at the peaks.</summary>
        public bool ShowLabels { get; set; } = DefaultShowLabels;

        /// <summary>Whether to show the fill under the curve.</summary>
        public bool ShowBackground { get; set; } = DefaultShowBackground;

        /// <summary>Whether to normalise the intensities to the 0-1 range.</summary>
        public bool NormalizeIntensities { get; set; } = DefaultNormalizeIntensities;

        /// <summary>X-axis display mode.</summary>
        public XAxisMode XAxisMode { get; set; } = DefaultXAxisMode;

        #endregion

        #region Zaawansowane opcje obliczeniowe

        /// <summary>Whether to apply the Lorentz-polarisation correction.</summary>
        public bool UseLPCorrection { get; set; } = DefaultUseLPCorrection;

        /// <summary>Whether to apply the Debye-Waller factor.</summary>
        public bool UseDebyeWaller { get; set; } = DefaultUseDebyeWaller;

        /// <summary>
        /// Use the isotropic / equivalent displacement U (Å²) of each atom from the structure file
        /// (exp(−8π²U·s²)); atoms without U use the global B.
        /// </summary>
        public bool UseAtomicDisplacement { get; set; } = DefaultUseAtomicDisplacement;

        /// <summary>
        /// True = isotropic displacement (Uiso, or Ueq for anisotropic atoms);
        /// false = anisotropic Uij from the file (atoms refined isotropically keep Uiso).
        /// Only used with <see cref="UseAtomicDisplacement"/>.
        /// </summary>
        public bool IsotropicAdp { get; set; } = DefaultIsotropicAdp;

        /// <summary>Minimum peak intensity to display (as a fraction of the maximum).</summary>
        public double MinIntensityFraction { get; set; } = DefaultMinIntensityFraction;

        /// <summary>Maximum number of peaks with labels.</summary>
        public int MaxLabelsToShow { get; set; } = DefaultMaxLabelsToShow;

        /// <summary>
        /// Profile sampling density: number of calculated profile points per screen pixel of the plot width.
        /// Affects only how smoothly the curve is drawn; it is not an instrumental resolution and does not
        /// change peak positions, intensities or FWHM.
        /// </summary>
        public int ProfileResolution { get; set; } = DefaultProfileResolution;

        #endregion

        #region Metody pomocnicze

        /// <summary>Creates a copy of the settings.</summary>
        public PowderDiffractionSettings Clone()
        {
            return new PowderDiffractionSettings
            {
                MinTwoTheta = MinTwoTheta,
                MaxTwoTheta = MaxTwoTheta,
                Radiation = Radiation,
                Source = Source,
                NeutronWavelength = NeutronWavelength,
                ElectronKilovolts = ElectronKilovolts,
                IsotropicAdp = IsotropicAdp,
                FWHM = FWHM,
                ProfileType = ProfileType,
                PseudoVoigtEta = PseudoVoigtEta,
                DebyeWallerB = DebyeWallerB,
                DisplacementScale = DisplacementScale,
                ShowHKL = ShowHKL,
                ShowLabels = ShowLabels,
                ShowBackground = ShowBackground,
                NormalizeIntensities = NormalizeIntensities,
                XAxisMode = XAxisMode,
                UseLPCorrection = UseLPCorrection,
                UseDebyeWaller = UseDebyeWaller,
                UseAtomicDisplacement = UseAtomicDisplacement,
                MinIntensityFraction = MinIntensityFraction,
                MaxLabelsToShow = MaxLabelsToShow,
                ProfileResolution = ProfileResolution
            };
        }

        /// <summary>Resets the settings to the defaults.</summary>
        public void ResetToDefaults()
        {
            MinTwoTheta = DefaultMinTwoTheta;
            MaxTwoTheta = DefaultMaxTwoTheta;
            Radiation = DefaultRadiation;
            Source = DefaultSource;
            NeutronWavelength = DefaultNeutronWavelength;
            ElectronKilovolts = DefaultElectronKilovolts;
            IsotropicAdp = DefaultIsotropicAdp;
            FWHM = DefaultFWHM;
            ProfileType = DefaultProfileType;
            PseudoVoigtEta = DefaultPseudoVoigtEta;
            DebyeWallerB = DefaultDebyeWallerB;
            DisplacementScale = DefaultDisplacementScale;
            ShowHKL = DefaultShowHKL;
            ShowLabels = DefaultShowLabels;
            ShowBackground = DefaultShowBackground;
            NormalizeIntensities = DefaultNormalizeIntensities;
            XAxisMode = DefaultXAxisMode;
            UseLPCorrection = DefaultUseLPCorrection;
            UseDebyeWaller = DefaultUseDebyeWaller;
            UseAtomicDisplacement = DefaultUseAtomicDisplacement;
            MinIntensityFraction = DefaultMinIntensityFraction;
            MaxLabelsToShow = DefaultMaxLabelsToShow;
            ProfileResolution = DefaultProfileResolution;
        }

        #endregion
    }

    #region Enums

    /// <summary>X-ray sources.</summary>
    public enum XRaySource
    {
        CuKα,
        MoKα,
        CoKα,
        FeKα,
        CrKα,
        AgKα
    }

    /// <summary>X-axis display modes.</summary>
    public enum XAxisMode
    {
        TwoTheta,   // 2θ in degrees
        Q,          // Q = 4π·sin(θ)/λ in Å⁻¹
        DSpacing,   // d in Å
        Reciprocal  // 1/d in Å⁻¹
    }

    #endregion

    #region Helpers

    /// <summary>Preset wavelengths (neutrons) and voltages (electrons) offered in the Source list.</summary>
    public static class RadiationPresets
    {
        /// <summary>
        /// Neutron wavelengths (Å): the two common X-ray anodes for a direct comparison, typical
        /// monochromator wavelengths of reactor powder diffractometers, and 1.798 Å (25.3 meV, 2200 m/s).
        /// </summary>
        public static readonly double[] NeutronWavelengths = { 1.5406, 0.7107, 1.0, 1.2, 1.594, 1.798, 2.0, 2.41 };

        /// <summary>Accelerating voltages (kV) of transmission electron microscopes.</summary>
        public static readonly double[] ElectronKilovolts = { 60, 80, 100, 120, 200, 300 };

        public static string NeutronLabel(double wavelength)
        {
            string note = Math.Abs(wavelength - 1.5406) < 1e-4 ? " (= Cu Kα)"
                        : Math.Abs(wavelength - 0.7107) < 1e-4 ? " (= Mo Kα)"
                        : Math.Abs(wavelength - 1.798) < 1e-4 ? " (thermal)"
                        : "";
            return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{wavelength:0.0###} Å · {Radiation.NeutronEnergyMeV(wavelength):0.0} meV{note}");
        }

        public static string ElectronLabel(double kilovolts)
        {
            return string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"{kilovolts:0} kV · λ = {Radiation.ElectronWavelength(kilovolts):0.00000} Å");
        }
    }

    /// <summary>Helper methods for the X-ray sources.</summary>
    public static class XRaySourceHelper
    {
        /// <summary>Gets the wavelength of the given source in Ångström.</summary>
        public static double GetWavelength(XRaySource source)
        {
            return source switch
            {
                XRaySource.CuKα => 1.5406,
                XRaySource.MoKα => 0.7107,
                XRaySource.CoKα => 1.7889,
                XRaySource.FeKα => 1.9360,
                XRaySource.CrKα => 2.2910,
                XRaySource.AgKα => 0.5609,
                _ => 1.5406
            };
        }

        /// <summary>Gets the display name of the given source.</summary>
        public static string GetDisplayName(XRaySource source)
        {
            return source switch
            {
                XRaySource.CuKα => "Cu Kα (1.5406 Å)",
                XRaySource.MoKα => "Mo Kα (0.7107 Å)",
                XRaySource.CoKα => "Co Kα (1.7889 Å)",
                XRaySource.FeKα => "Fe Kα (1.9360 Å)",
                XRaySource.CrKα => "Cr Kα (2.2910 Å)",
                XRaySource.AgKα => "Ag Kα (0.5609 Å)",
                _ => "Cu Kα (1.5406 Å)"
            };
        }

        /// <summary>Gets the short name of the source.</summary>
        public static string GetShortName(XRaySource source)
        {
            return source switch
            {
                XRaySource.CuKα => "Cu",
                XRaySource.MoKα => "Mo",
                XRaySource.CoKα => "Co",
                XRaySource.FeKα => "Fe",
                XRaySource.CrKα => "Cr",
                XRaySource.AgKα => "Ag",
                _ => "Cu"
            };
        }

        /// <summary>Gets the source energy in keV.</summary>
        public static double GetEnergy(XRaySource source)
        {
            double wavelength = GetWavelength(source);
            return 12.398 / wavelength; // E = hc/λ in keV
        }

        /// <summary>Gets all sources as a list of display names.</summary>
        public static string[] GetAllDisplayNames()
        {
            return Enum.GetValues(typeof(XRaySource))
                .Cast<XRaySource>()
                .Select(s => GetDisplayName(s))
                .ToArray();
        }
    }

    #endregion
}