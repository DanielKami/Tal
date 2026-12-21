// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: neutron coherent scattering lengths.

namespace Tal.Core.PowderDiffraction
{
    /// <summary>
    /// Bound coherent neutron scattering lengths b_c (fm) of the natural elements for thermal neutrons,
    /// from V. F. Sears, Neutron News 3 (1992) 26-37, with the later NIST corrections
    /// (NIST Center for Neutron Research table, as distributed with the "periodictable" package).
    /// Only the real part is used. For the strong absorbers (B, Cd, Sm, Eu, Gd, Dy) b depends on the
    /// neutron energy; the tabulated value is the one for 2200 m/s (1.798 Å).
    /// Deuterium (b = 6.671 fm) is used for hydrogen atoms whose label starts with "D".
    /// Elements without a measured value (Po, At, Rn, Fr, Ac, Bk, Cf) are reported as unsupported, never set to zero.
    /// </summary>
    public static class NeutronScatteringLengths
    {
        /// <summary>Coherent scattering length of deuterium (fm).</summary>
        public const double Deuterium = 6.671;

        private static readonly Dictionary<int, double> _b = new Dictionary<int, double>
        {
            [1] = -3.7409, // H
            [2] = 3.0985, // He
            [3] = -1.93, // Li
            [4] = 7.79, // Be
            [5] = 5.3, // B
            [6] = 6.6472, // C
            [7] = 9.36, // N
            [8] = 5.8037, // O
            [9] = 5.654, // F
            [10] = 4.566, // Ne
            [11] = 3.63, // Na
            [12] = 5.375, // Mg
            [13] = 3.449, // Al
            [14] = 4.15071, // Si
            [15] = 5.13, // P
            [16] = 2.847, // S
            [17] = 9.5792, // Cl
            [18] = 1.909, // Ar
            [19] = 3.67, // K
            [20] = 4.7, // Ca
            [21] = 12.1, // Sc
            [22] = -3.37, // Ti
            [23] = -0.443, // V
            [24] = 3.635, // Cr
            [25] = -3.75, // Mn
            [26] = 9.45, // Fe
            [27] = 2.49, // Co
            [28] = 10.3, // Ni
            [29] = 7.718, // Cu
            [30] = 5.68, // Zn
            [31] = 7.288, // Ga
            [32] = 8.185, // Ge
            [33] = 6.58, // As
            [34] = 7.97, // Se
            [35] = 6.79, // Br
            [36] = 7.81, // Kr
            [37] = 7.08, // Rb
            [38] = 7.02, // Sr
            [39] = 7.75, // Y
            [40] = 7.16, // Zr
            [41] = 7.054, // Nb
            [42] = 6.715, // Mo
            [43] = 6.8, // Tc
            [44] = 7.02, // Ru
            [45] = 5.9, // Rh
            [46] = 5.91, // Pd
            [47] = 5.922, // Ag
            [48] = 4.83, // Cd
            [49] = 4.065, // In
            [50] = 6.2239, // Sn
            [51] = 5.57, // Sb
            [52] = 5.68, // Te
            [53] = 5.28, // I
            [54] = 4.69, // Xe
            [55] = 5.42, // Cs
            [56] = 5.07, // Ba
            [57] = 8.24, // La
            [58] = 4.84, // Ce
            [59] = 4.44, // Pr
            [60] = 7.87, // Nd
            [61] = 12.6, // Pm
            [62] = 0.0, // Sm
            [63] = 5.3, // Eu
            [64] = 9.5, // Gd
            [65] = 7.34, // Tb
            [66] = 16.9, // Dy
            [67] = 8.44, // Ho
            [68] = 7.79, // Er
            [69] = 7.07, // Tm
            [70] = 12.41, // Yb
            [71] = 7.21, // Lu
            [72] = 7.77, // Hf
            [73] = 6.91, // Ta
            [74] = 4.755, // W
            [75] = 9.2, // Re
            [76] = 10.7, // Os
            [77] = 10.6, // Ir
            [78] = 9.6, // Pt
            [79] = 7.9, // Au
            [80] = 12.595, // Hg
            [81] = 8.776, // Tl
            [82] = 9.4024, // Pb
            [83] = 8.5242, // Bi
            [88] = 10.0, // Ra
            [90] = 10.31, // Th
            [91] = 9.1, // Pa
            [92] = 8.417, // U
            [93] = 10.55, // Np
            [94] = 7.7, // Pu
            [95] = 8.3, // Am
            [96] = 9.5, // Cm
        };

        /// <summary>True when a coherent scattering length is tabulated for this element.</summary>
        public static bool Has(int atomicNumber) => _b.ContainsKey(atomicNumber);

        /// <summary>b_c in fm; throws for an element without a tabulated value.</summary>
        public static double Get(int atomicNumber)
        {
            if (!_b.TryGetValue(atomicNumber, out double b))
                throw new InvalidOperationException(
                    "No neutron scattering length tabulated for " + CromerMannTable.Symbol(atomicNumber) + ".");
            return b;
        }
    }
}
