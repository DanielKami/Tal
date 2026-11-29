// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Crystal morphology / Wulff module: CrystalMorphology.

using Microsoft.Xna.Framework;

namespace Tal
{
    public class CrystalFace
    {
        /// <summary>Primitive Miller indices of the face (used for all geometry).</summary>
        public int H, K, L;

        /// <summary>
        /// Effective spacing used by BFDH: d(hkl) / DhOrder, i.e. the spacing of the first
        /// non-extinct reflection n·(hkl) (Donnay–Harker). Equals DSpacingGeom when n = 1.
        /// </summary>
        public float DSpacing;

        /// <summary>Geometric interplanar spacing of the primitive (hkl).</summary>
        public float DSpacingGeom;

        /// <summary>Donnay–Harker order n: smallest n with n·(hkl) not systematically absent.</summary>
        public int DhOrder = 1;

        public int Multiplicity;
        public float RelativeGrowthRate;
        public float RelativeArea;
        public Vector3 NormalCart;
        public bool Visible = true;

        public float Weight = 1f;
        public float DistFrac = 1f;

        /// <summary>Face label with the Donnay–Harker indices n·(hkl), e.g. (020) in P2₁/c.</summary>
        public string Name => FormatHkl(H * DhOrder, K * DhOrder, L * DhOrder);

        /// <summary>
        /// ⭐ Formats (hkl) using the ASCII minus '-'.
        /// Instead of the combining macron '̄' (U+0304), which is not in the SpriteFont.
        /// </summary>
        public static string FormatHkl(int h, int k, int l)
        {
            string Format(int v) => v < 0 ? $"-{-v}" : v.ToString();
            return $"({Format(h)}{Format(k)}{Format(l)})";
        }
    }

    public class CrystalMorphologyResult
    {
        public List<CrystalFace> Faces = new List<CrystalFace>();
        public float CellA, CellB, CellC;
        public float CellAlpha, CellBeta, CellGamma;
        public float CellVolume;

        public string Habitus = "unknown";

        /// <summary>Principal lengths of the pure BFDH polyhedron, (1, L2/L1, L3/L1).</summary>
        public Vector3 AspectRatio = new Vector3(1, 1, 1);

        /// <summary>Form of the face with the smallest central distance, e.g. "{002}".</summary>
        public string DominantForm = "";

        /// <summary>Where the symmetry operations came from ("structure", "space-group table", ...).</summary>
        public string SymmetrySource = "";

        /// <summary>True when the Donnay–Harker extinction rule was applied.</summary>
        public bool DonnayHarkerApplied;

        public float MaxDSpacing = 1f;
        public float MinDSpacing = 1f;

        public Molecule Molecule;
    }
}