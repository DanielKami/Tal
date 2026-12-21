// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: PowderDiffractionWindow, radiation (X-ray / neutron / electron) and ADP controls.

using System.Globalization;
using Tal.Core.PowderDiffraction;

namespace Tal.Forms
{
    public partial class PowderDiffractionWindow
    {
        #region Fields

        /// <summary>Caption drawn in the top-left corner of the plot (radiation, wavelength, ADP model).</summary>
        private string _calculationCaption = "";

        /// <summary>Guards the radiation controls while they are filled from code.</summary>
        private bool _updatingRadiationUI;

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        #endregion

        #region Setup

        private void SetupRadiationControls()
        {
            toolTip.SetToolTip(comboRadiation,
                "X-ray: Cromer-Mann atomic form factors f0(sinθ/λ), Lorentz-polarization correction.\n" +
                "Neutron: coherent scattering lengths b (Sears 1992 / NIST), independent of the angle; Lorentz factor only.\n" +
                "Electron: Mott-Bethe scattering factors from the X-ray f0, relativistic wavelength and factor γ;\n" +
                "kinematical (single scattering) approximation, Lorentz factor only.");
            toolTip.SetToolTip(comboSource,
                "X-ray: anode. Neutron: wavelength (with the X-ray anode wavelengths for a direct comparison).\n" +
                "Electron: accelerating voltage. A value typed in the field below appears as 'Custom'.");
            toolTip.SetToolTip(chkIsotropicAdp,
                "On: every atom uses one isotropic U (Uiso, or Ueq for atoms refined anisotropically).\n" +
                "Off: anisotropic Uij from the file, exp(-2π² hᵀU*h), rotated for every symmetry image;\n" +
                "atoms refined isotropically keep their Uiso.");

            comboRadiation.SelectedIndexChanged += ComboRadiation_SelectedIndexChanged;
            comboSource.SelectedIndexChanged += ComboSource_SelectedIndexChanged;
            numericEnergy.ValueChanged += NumericEnergy_ValueChanged;
            chkIsotropicAdp.CheckedChanged += (s, e) =>
            {
                _settings.IsotropicAdp = chkIsotropicAdp.Checked;
                CalculatePattern();
            };
        }

        /// <summary>Fills the Source list and the λ / kV field for the current radiation.</summary>
        private void LoadRadiationToUI()
        {
            _updatingRadiationUI = true;
            try
            {
                comboRadiation.SelectedIndex = (int)_settings.Radiation;
                comboSource.Items.Clear();

                switch (_settings.Radiation)
                {
                    case RadiationType.Neutron:
                        foreach (double w in RadiationPresets.NeutronWavelengths)
                            comboSource.Items.Add(RadiationPresets.NeutronLabel(w));
                        comboSource.Items.Add("Custom λ");
                        labelSource.Text = "λ preset:";
                        labelEnergy.Text = "λ (Å):";
                        numericEnergy.Enabled = true;
                        numericEnergy.DecimalPlaces = 4;
                        numericEnergy.Increment = 0.01m;
                        numericEnergy.Minimum = 0.3m;
                        numericEnergy.Maximum = 10m;
                        numericEnergy.Value = ClampDecimal(_settings.NeutronWavelength, numericEnergy);
                        comboSource.SelectedIndex = PresetIndex(RadiationPresets.NeutronWavelengths, _settings.NeutronWavelength);
                        break;

                    case RadiationType.Electron:
                        foreach (double kv in RadiationPresets.ElectronKilovolts)
                            comboSource.Items.Add(RadiationPresets.ElectronLabel(kv));
                        comboSource.Items.Add("Custom voltage");
                        labelSource.Text = "Voltage:";
                        labelEnergy.Text = "U (kV):";
                        numericEnergy.Enabled = true;
                        numericEnergy.DecimalPlaces = 0;
                        numericEnergy.Increment = 10m;
                        numericEnergy.Minimum = 10m;
                        numericEnergy.Maximum = 3000m;
                        numericEnergy.Value = ClampDecimal(_settings.ElectronKilovolts, numericEnergy);
                        comboSource.SelectedIndex = PresetIndex(RadiationPresets.ElectronKilovolts, _settings.ElectronKilovolts);
                        break;

                    default:
                        comboSource.Items.AddRange(XRaySourceHelper.GetAllDisplayNames());
                        labelSource.Text = "Anode:";
                        labelEnergy.Text = "λ (Å):";
                        numericEnergy.Enabled = false;   // fixed by the anode
                        numericEnergy.DecimalPlaces = 4;
                        numericEnergy.Increment = 0.01m;
                        numericEnergy.Minimum = 0.1m;
                        numericEnergy.Maximum = 10m;
                        numericEnergy.Value = ClampDecimal(XRaySourceHelper.GetWavelength(_settings.Source), numericEnergy);
                        comboSource.SelectedIndex = (int)_settings.Source;
                        break;
                }

                // Electron patterns span a few degrees 2θ; three decimals keep the range editable,
                // and the FWHM needs thousandths of a degree.
                bool electron = _settings.Radiation == RadiationType.Electron;
                numericFWHM.DecimalPlaces = electron ? 4 : 2;
                numericFWHM.Increment = electron ? 0.0005m : 0.01m;
                int dec = electron ? 3 : 1;
                numericMinTheta.DecimalPlaces = dec;
                numericMaxTheta.DecimalPlaces = dec;
                numericMinTheta.Increment = dec == 3 ? 0.1m : 1m;
                numericMaxTheta.Increment = dec == 3 ? 0.1m : 1m;
            }
            finally
            {
                _updatingRadiationUI = false;
            }

            UpdateRadiationInfo();
        }

        #endregion

        #region Event handlers

        private void ComboRadiation_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_updatingRadiationUI || comboRadiation.SelectedIndex < 0) return;

            var newRadiation = (RadiationType)comboRadiation.SelectedIndex;
            if (newRadiation == _settings.Radiation) return;

            double oldWavelength = _settings.Wavelength;
            _settings.Radiation = newRadiation;
            LoadRadiationToUI();
            KeepDRangeForNewWavelength(oldWavelength, _settings.Wavelength);
            CalculatePattern();
        }

        private void ComboSource_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (_updatingRadiationUI || comboSource.SelectedIndex < 0) return;
            int i = comboSource.SelectedIndex;

            switch (_settings.Radiation)
            {
                case RadiationType.Neutron:
                    if (i >= RadiationPresets.NeutronWavelengths.Length) return;   // "Custom": keep the typed value
                    _settings.NeutronWavelength = RadiationPresets.NeutronWavelengths[i];
                    break;
                case RadiationType.Electron:
                    if (i >= RadiationPresets.ElectronKilovolts.Length) return;
                    double oldW = _settings.Wavelength;
                    _settings.ElectronKilovolts = RadiationPresets.ElectronKilovolts[i];
                    // electron patterns are compared at the same d; follow the wavelength
                    LoadRadiationToUI();
                    KeepDRangeForNewWavelength(oldW, _settings.Wavelength);
                    CalculatePattern();
                    return;
                default:
                    _settings.Source = (XRaySource)i;
                    break;
            }

            LoadRadiationToUI();
            CalculatePattern();
        }

        private void NumericEnergy_ValueChanged(object sender, EventArgs e)
        {
            if (_updatingRadiationUI) return;
            double v = (double)numericEnergy.Value;

            switch (_settings.Radiation)
            {
                case RadiationType.Neutron:
                    _settings.NeutronWavelength = v;
                    break;
                case RadiationType.Electron:
                    double oldW = _settings.Wavelength;
                    _settings.ElectronKilovolts = v;
                    KeepDRangeForNewWavelength(oldW, _settings.Wavelength);
                    break;
                default:
                    return;   // X-ray wavelength is fixed by the anode
            }

            _updatingRadiationUI = true;
            try
            {
                double[] presets = _settings.Radiation == RadiationType.Neutron
                    ? RadiationPresets.NeutronWavelengths
                    : RadiationPresets.ElectronKilovolts;
                comboSource.SelectedIndex = PresetIndex(presets, v);
            }
            finally
            {
                _updatingRadiationUI = false;
            }

            UpdateRadiationInfo();
            CalculatePattern();
        }

        #endregion

        #region Range and texts

        /// <summary>
        /// After a change of the wavelength the 2θ range is recalculated so that it covers the same
        /// d-spacings (Bragg: d = λ / 2 sinθ). Needed above all for electrons, whose λ is ~60× shorter.
        /// </summary>
        private void KeepDRangeForNewWavelength(double oldWavelength, double newWavelength)
        {
            if (!(oldWavelength > 0) || !(newWavelength > 0) || Math.Abs(oldWavelength - newWavelength) < 1e-12)
                return;

            double ConvertTwoTheta(double twoTheta)
            {
                if (twoTheta <= 0) return 0;
                double sin = Math.Sin(twoTheta / 2.0 * Math.PI / 180.0) * newWavelength / oldWavelength;
                if (sin >= 1.0) return 180.0;
                return 2.0 * Math.Asin(sin) * 180.0 / Math.PI;
            }

            double oldMin = _settings.MinTwoTheta, oldMax = _settings.MaxTwoTheta;
            double newMin = ConvertTwoTheta(oldMin);
            double newMax = ConvertTwoTheta(oldMax);
            SetTwoThetaRange(newMin, newMax);

            // FWHM is given in degrees 2θ. For the same relative peak width Δd/d the angular width is
            // Δ2θ = 2 tanθ · Δd/d, so it scales with tanθ (in the middle of the range). Without this a
            // 0.05° X-ray FWHM stayed 0.05° for 200 kV electrons, whose whole pattern spans ~1.3°,
            // and the peaks merged into one broad hump.
            double oldMid = 0.5 * (oldMin + oldMax), newMid = 0.5 * (newMin + newMax);
            double tOld = Math.Tan(oldMid / 2.0 * Math.PI / 180.0);
            double tNew = Math.Tan(newMid / 2.0 * Math.PI / 180.0);
            if (tOld > 1e-9 && tNew > 1e-9 && double.IsFinite(tNew))
            {
                double fwhm = _settings.FWHM * tNew / tOld;
                fwhm = Math.Clamp(fwhm, (double)numericFWHM.Minimum, (double)numericFWHM.Maximum);
                _settings.FWHM = fwhm;
                numericFWHM.Value = (decimal)fwhm;
            }
        }

        /// <summary>Default range after a double click: 0–90° 2θ, for electrons down to d = 0.8 Å.</summary>
        private (double Min, double Max) DefaultTwoThetaRange()
        {
            if (_settings.Radiation != RadiationType.Electron)
                return (0.0, 90.0);

            const double dMin = 0.8;
            double sin = _settings.Wavelength / (2.0 * dMin);
            double max = sin >= 1.0 ? 180.0 : 2.0 * Math.Asin(sin) * 180.0 / Math.PI;
            return (0.0, Math.Round(max, 3));
        }

        private void SetTwoThetaRange(double min, double max)
        {
            min = Math.Clamp(min, (double)numericMinTheta.Minimum, (double)numericMinTheta.Maximum);
            max = Math.Clamp(max, (double)numericMaxTheta.Minimum, (double)numericMaxTheta.Maximum);
            if (max <= min) max = Math.Min(180.0, min + 1.0);

            _settings.MinTwoTheta = min;
            _settings.MaxTwoTheta = max;

            _isUpdatingUI = true;
            try
            {
                // full precision (the control only rounds the display), so zooming stays smooth
                numericMinTheta.Value = (decimal)min;
                numericMaxTheta.Value = (decimal)max;
            }
            finally
            {
                _isUpdatingUI = false;
            }
        }

        /// <summary>Energy / wavelength line under the λ field, the note line and the d range.</summary>
        private void UpdateRadiationInfo()
        {
            double w = _settings.Wavelength;
            switch (_settings.Radiation)
            {
                case RadiationType.Neutron:
                    labelEnergyInfo.Text = string.Create(Inv, $"{Radiation.NeutronEnergyMeV(w):0.00} meV");
                    labelRadiationNote.Text = "b_c (Sears / NIST), no form factor; no polarization";
                    break;
                case RadiationType.Electron:
                    labelEnergyInfo.Text = string.Create(Inv, $"λ = {w:0.00000} Å");
                    labelRadiationNote.Text = string.Create(Inv,
                        $"Mott-Bethe, γ = {_settings.ElectronGamma:0.0000}; kinematical, no polarization");
                    break;
                default:
                    labelEnergyInfo.Text = string.Create(Inv, $"{Radiation.XRayEnergyKeV(w):0.000} keV");
                    labelRadiationNote.Text = "Cromer-Mann f0; Lorentz-polarization";
                    break;
            }
            UpdateDRangeLabel();
        }

        private void UpdateDRangeLabel()
        {
            double w = _settings.Wavelength;
            string D(double twoTheta)
            {
                if (twoTheta <= 0) return "∞";
                double d = w / (2.0 * Math.Sin(twoTheta / 2.0 * Math.PI / 180.0));
                return d.ToString(d >= 100 ? "0" : "0.000", Inv);
            }
            labelRangeD.Text = $"d: {D(_settings.MinTwoTheta)} – {D(_settings.MaxTwoTheta)} Å";
        }

        /// <summary>
        /// One-line description of the calculation, drawn on the plot and shown in the status tooltip:
        /// radiation, wavelength / energy and the displacement model with the atom counts.
        /// </summary>
        private string BuildCalculationCaption(AdpUsage usage, bool useAtomicU, bool isotropic, double scale)
        {
            double w = _settings.Wavelength;
            string radiation = _settings.Radiation switch
            {
                RadiationType.Neutron => string.Create(Inv,
                    $"Neutron diffraction · λ = {w:0.0000} Å ({Radiation.NeutronEnergyMeV(w):0.0} meV)"),
                RadiationType.Electron => string.Create(Inv,
                    $"Electron diffraction · {_settings.ElectronKilovolts:0} kV, λ = {w:0.00000} Å"),
                _ => string.Create(Inv,
                    $"X-ray diffraction · {XRaySourceHelper.GetShortName(_settings.Source)} Kα, λ = {w:0.0000} Å")
            };

            string adp;
            if (!useAtomicU)
                adp = string.Create(Inv, $"ADP: reference B = {_settings.DebyeWallerB:0.00} Å² for all atoms");
            else
            {
                var parts = new List<string>();
                if (usage.Anisotropic > 0) parts.Add($"anisotropic Uij ({usage.Anisotropic} atoms)");
                if (usage.Isotropic > 0)
                    parts.Add(isotropic ? $"isotropic Uiso/Ueq ({usage.Isotropic} atoms)"
                                        : $"Uiso ({usage.Isotropic} atoms)");
                if (usage.Reference > 0)
                    parts.Add(string.Create(Inv, $"reference B {_settings.DebyeWallerB:0.00} Å² ({usage.Reference} atoms)"));
                adp = "ADP from file: " + (parts.Count > 0 ? string.Join(", ", parts) : "none");
            }

            if (Math.Abs(scale - 1.0) > 1e-9)
                adp += string.Create(Inv, $", scale × {scale:0.00}");

            return radiation + "   |   " + adp;
        }

        private static int PresetIndex(double[] presets, double value)
        {
            for (int i = 0; i < presets.Length; i++)
                if (Math.Abs(presets[i] - value) < 1e-6) return i;
            return presets.Length;   // "Custom"
        }

        private static decimal ClampDecimal(double value, NumericUpDown n)
        {
            decimal v = (decimal)Math.Round(value, n.DecimalPlaces);
            if (v < n.Minimum) v = n.Minimum;
            if (v > n.Maximum) v = n.Maximum;
            return v;
        }

        #endregion
    }
}
