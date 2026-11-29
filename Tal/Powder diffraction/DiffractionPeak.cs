// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: DiffractionPeak.

namespace Tal.Core.PowderDiffraction
{
    public class DiffractionPeak
    {
        public int H { get; set; }
        public int K { get; set; }
        public int L { get; set; }

        public double TwoTheta { get; set; }      // 2θ in degrees
        public double DSpacing { get; set; }      // d in Å
        public double Q { get; set; }             // Q = 4π·sin(θ)/λ in Å⁻¹
        public double ReciprocalD { get; set; }   // 1/d in Å⁻¹

        public double Intensity { get; set; }
        public int Multiplicity { get; set; }
        public double StructureFactor { get; set; }

        /// <summary>Miller indices, space-separated so that multi-digit and negative indices stay unambiguous.</summary>
        public string HKL => $"({H} {K} {L})";

        public override string ToString()
        {
            return $"hkl={HKL}, 2θ={TwoTheta:F2}°, d={DSpacing:F3}Å, I={Intensity:F0}";
        }
    }
}