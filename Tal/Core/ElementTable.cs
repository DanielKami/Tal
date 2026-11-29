// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Element table and small helpers shared by the file parsers, the structure storage,
// the PEOE charge model and the structure-info window (previously copied into each of them).

namespace Tal
{
    internal static class ElementTable
    {
        /// <summary>Element symbols H..Cf; index = Z − 1.</summary>
        public static readonly string[] Symbols =
        {
            "H","He","Li","Be","B","C","N","O","F","Ne","Na","Mg",
            "Al","Si","P","S","Cl","Ar","K","Ca","Sc","Ti","V","Cr",
            "Mn","Fe","Co","Ni","Cu","Zn","Ga","Ge","As","Se","Br",
            "Kr","Rb","Sr","Y","Zr","Nb","Mo","Tc","Ru","Rh","Pd",
            "Ag","Cd","In","Sn","Sb","Te","I","Xe","Cs","Ba","La",
            "Ce","Pr","Nd","Pm","Sm","Eu","Gd","Tb","Dy","Ho","Er",
            "Tm","Yb","Lu","Hf","Ta","W","Re","Os","Ir","Pt","Au",
            "Hg","Tl","Pb","Bi","Po","At","Rn","Fr","Ra","Ac","Th",
            "Pa","U","Np","Pu","Am","Cm","Bk","Cf"
        };

        /// <summary>Z → element symbol (H..Cf); <paramref name="fallback"/> outside that range.</summary>
        public static string GetSymbol(int atomicNumber, string fallback)
        {
            if (atomicNumber > 0 && atomicNumber <= Symbols.Length)
                return Symbols[atomicNumber - 1];
            return fallback;
        }

        /// <summary>
        /// Element symbol → Z (case-insensitive). Falls back to the first letter
        /// ("CA1" → C); unknown or empty → 6 (carbon). Used by the MOL, MOL2, PDB, XYZ and
        /// Gaussian parsers (CifParser has its own, CIF-label-aware variant).
        /// </summary>
        public static int GetAtomicNumber(string symbol)
        {
            if (string.IsNullOrEmpty(symbol)) return 6;
            string clean = symbol.Trim();
            for (int i = 0; i < Symbols.Length; i++)
                if (string.Equals(Symbols[i], clean, StringComparison.OrdinalIgnoreCase))
                    return i + 1;
            if (clean.Length >= 1)
            {
                string one = clean.Substring(0, 1);
                for (int i = 0; i < Symbols.Length; i++)
                    if (string.Equals(Symbols[i], one, StringComparison.OrdinalIgnoreCase))
                        return i + 1;
            }
            return 6;
        }

        /// <summary>Unit-cell volume (Å³); angles in radians.</summary>
        public static float CellVolume(float a, float b, float c, double alpha, double beta, double gamma)
        {
            double cosA = Math.Cos(alpha), cosB = Math.Cos(beta), cosG = Math.Cos(gamma);
            double vol = a * b * c * Math.Sqrt(1 - cosA * cosA - cosB * cosB - cosG * cosG + 2 * cosA * cosB * cosG);
            return (float)vol;
        }
    }
}
