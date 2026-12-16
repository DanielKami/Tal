// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Covalent partners of a hydrogen atom (since 3.8.0).

namespace Tal.Calculate
{
    /// <summary>
    /// A hydrogen atom has one covalent bond. When a poorly refined H atom, or poorly placed neighbours,
    /// put it within the bond distance of two atoms, only the nearer one is bonded. "Nearer" is measured
    /// relative to the expected bond length, d / (r_cov(H) + r_cov(X)), so that X–H bonds of different
    /// elements can be compared.
    /// Exceptions, where H keeps more than one bond:
    /// <list type="bullet">
    /// <item>bridging hydrogen of electron-deficient compounds and hydrides: B–H–B (three-centre,
    /// "half" bonds in boranes and carboranes), Al, Ga, In, Tl, Be, Mg, the other s-block metals and the
    /// d- and f-block metals (M–H–M hydrides, M–H–B in coordinated BH4−);</item>
    /// <item>disorder: partners in different disorder groups (neither 0) exclude each other, so the
    /// nearest partner of each group is kept.</item>
    /// </list>
    /// A C–H bond close to a metal (agostic contact) keeps only the C–H bond.
    /// </summary>
    public static class HydrogenPartners
    {
        /// <summary>Elements that can share a hydrogen atom in a bridge.</summary>
        public static bool CanBridge(int z)
        {
            return z == 5 || z == 13 || z == 31 || z == 49 || z == 81            // B, Al, Ga, In, Tl
                || z == 3 || z == 4 || z == 11 || z == 12                         // Li, Be, Na, Mg
                || z == 19 || z == 20 || z == 37 || z == 38 || z == 55 || z == 56 || z == 87 || z == 88
                || (z >= 21 && z <= 30) || (z >= 39 && z <= 48)                   // d block
                || (z >= 57 && z <= 80) || (z >= 89 && z <= 112);                 // f and d block
        }

        /// <summary>Distance relative to the sum of the covalent radii of H and the partner.</summary>
        public static float Relative(int partnerZ, float distance)
        {
            return distance / (CovalentRadius(1) + CovalentRadius(partnerZ));
        }

        /// <summary>
        /// Covalent radii (Å, Cordero et al. 2008), the same values as Compare.Geometry.CovalentRadius;
        /// kept here so that this file has no other dependencies (it is linked into the unit tests).
        /// </summary>
        private static float CovalentRadius(int z) => z switch
        {
            1 => 0.31f, 2 => 0.28f, 3 => 1.28f, 4 => 0.96f, 5 => 0.84f, 6 => 0.76f, 7 => 0.71f, 8 => 0.66f, 9 => 0.57f,
            11 => 1.66f, 12 => 1.41f, 13 => 1.21f, 14 => 1.11f, 15 => 1.07f, 16 => 1.05f, 17 => 1.02f,
            19 => 2.03f, 20 => 1.76f, 22 => 1.60f, 23 => 1.53f, 24 => 1.39f, 25 => 1.39f, 26 => 1.32f, 27 => 1.26f,
            28 => 1.24f, 29 => 1.32f, 30 => 1.22f, 31 => 1.22f, 32 => 1.20f, 33 => 1.19f, 34 => 1.20f, 35 => 1.20f,
            44 => 1.46f, 45 => 1.42f, 46 => 1.39f, 47 => 1.45f, 48 => 1.44f, 50 => 1.39f, 51 => 1.39f, 52 => 1.38f, 53 => 1.39f,
            77 => 1.41f, 78 => 1.36f, 79 => 1.36f, 80 => 1.32f, 82 => 1.46f,
            _ => 1.50f
        };

        /// <summary>
        /// Marks which partners of one hydrogen atom stay bonded. A partner is dropped when another partner
        /// is nearer (relative distance; on a tie the lower index wins), both can be present together
        /// (same disorder group, or one of them in group 0) and they cannot share the hydrogen in a bridge.
        /// </summary>
        /// <param name="z">Atomic numbers of the partners.</param>
        /// <param name="distance">H–partner distances (Å).</param>
        /// <param name="disorderGroup">Disorder groups of the partners (0 = ordered).</param>
        /// <param name="keep">Result, one flag per partner.</param>
        public static void Select(int[] z, float[] distance, int[] disorderGroup, bool[] keep)
        {
            int n = z.Length;
            var rel = new float[n];
            for (int k = 0; k < n; k++) { rel[k] = Relative(z[k], distance[k]); keep[k] = true; }
            if (n < 2) return;

            for (int p = 0; p < n; p++)
                for (int q = 0; q < n; q++)
                {
                    if (p == q) continue;
                    bool nearer = rel[q] < rel[p] || (rel[q] == rel[p] && q < p);
                    if (!nearer) continue;
                    bool together = disorderGroup[p] == disorderGroup[q] || disorderGroup[p] == 0 || disorderGroup[q] == 0;
                    if (!together) continue;
                    if (CanBridge(z[p]) && CanBridge(z[q])) continue;
                    keep[p] = false;
                    break;
                }
        }
    }
}
