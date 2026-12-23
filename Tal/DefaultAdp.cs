// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Displacement parameters for atoms whose file gives none, and the isotropic (U_eq) form of an ADP.
//
// Missing U (no Uani, no Uiso in the file):
//   non-hydrogen atoms: Debye model of one atom of effective mass m in a solid with Debye temperature Θ_D,
//       U(T) = 3ħ² / (m k_B Θ_D) · [ (T/Θ_D) Φ(Θ_D/T) + 1/4 ],   Φ(x) = (1/x) ∫₀ˣ y / (eʸ − 1) dy,
//       with m = 12.011 u and Θ_D = 266 K, chosen so that U ≈ 0.020 Å² at 100 K and U ≈ 0.051 Å² at 293 K,
//       the typical U_eq of carbon atoms in molecular crystals; T = measurement temperature of the file,
//       293 K when the file gives none. The term 1/4 is the zero-point motion (U ≈ 0.012 Å² at 20 K).
//   hydrogen atoms: riding model, U_iso(H) = 1.2 U_eq(parent) (1.5 for O–H), the parent being the nearest
//       non-hydrogen atom within 1.3 Å; without a parent the Debye value is used.
// Values given in the file are used as they are (no lower limit other than 1e-4 Å²).
//
// Isotropic form: U_eq = tr(U_cart) / 3 = (λ₁ + λ₂ + λ₃) / 3 = mean of the squared semi-axes σ_k².

using Microsoft.Xna.Framework;

namespace Tal
{
    public static partial class DefaultAdp
    {
        /// <summary>U_eq (Å²) of an axis matrix whose rows are σ_k·e_k (Molecule.AtomSimple.Un).</summary>
        public static float UeqFromAxes(Matrix un)
        {
            double s = (double)un.M11 * un.M11 + (double)un.M12 * un.M12 + (double)un.M13 * un.M13
                     + (double)un.M21 * un.M21 + (double)un.M22 * un.M22 + (double)un.M23 * un.M23
                     + (double)un.M31 * un.M31 + (double)un.M32 * un.M32 + (double)un.M33 * un.M33;
            return (float)(s / 3.0);
        }

        /// <summary>Axis matrix of the isotropic atom with the same U_eq: diag(√U_eq).</summary>
        public static Matrix IsotropicAxes(Matrix un)
        {
            float s = (float)Math.Sqrt(Math.Max(UeqFromAxes(un), 0f));
            var m = Matrix.Identity;
            m.M11 = m.M22 = m.M33 = s;
            return m;
        }

        /// <summary>Axis matrix and U matrix of an isotropic atom with the given U (Å²).</summary>
        public static void SetIsotropic(ref Matrix ue, ref Matrix un, float u)
        {
            ue = Matrix.Identity;
            ue.M11 = ue.M22 = ue.M33 = u;
            un = Matrix.Identity;
            un.M11 = un.M22 = un.M33 = (float)Math.Sqrt(u);
        }

        /// <summary>
        /// Rows of the axis matrix (σ_k·e_k) must not vanish, otherwise the eigenvector of that row is lost
        /// (division by zero in the Gram–Schmidt step of the SDF). A row shorter than 1e-3 Å is replaced by
        /// a vector of length 1e-3 Å perpendicular to the other rows. Rows of normal length are not touched,
        /// unlike the former "+0.001 on the diagonal element", which changed the direction and length of
        /// every axis whose diagonal component happened to be negative.
        /// </summary>
        public static void EnsureNonDegenerate(ref Matrix un)
        {
            const float minLen = 1e-3f;
            var r0 = new Vector3(un.M11, un.M12, un.M13);
            var r1 = new Vector3(un.M21, un.M22, un.M23);
            var r2 = new Vector3(un.M31, un.M32, un.M33);
            bool b0 = r0.Length() < minLen, b1 = r1.Length() < minLen, b2 = r2.Length() < minLen;
            if (!b0 && !b1 && !b2) return;

            if (b0 && b1 && b2) { r0 = Vector3.UnitX; r1 = Vector3.UnitY; r2 = Vector3.UnitZ; }
            else if (b0 && b1) { r0 = Perp(r2); r1 = Vector3.Cross(r2, r0); }
            else if (b0 && b2) { r0 = Perp(r1); r2 = Vector3.Cross(r0, r1); }
            else if (b1 && b2) { r1 = Perp(r0); r2 = Vector3.Cross(r0, r1); }
            else if (b0) r0 = Vector3.Cross(r1, r2);
            else if (b1) r1 = Vector3.Cross(r2, r0);
            else r2 = Vector3.Cross(r0, r1);

            if (b0) r0 = Vector3.Normalize(r0) * minLen;
            if (b1) r1 = Vector3.Normalize(r1) * minLen;
            if (b2) r2 = Vector3.Normalize(r2) * minLen;
            un.M11 = r0.X; un.M12 = r0.Y; un.M13 = r0.Z;
            un.M21 = r1.X; un.M22 = r1.Y; un.M23 = r1.Z;
            un.M31 = r2.X; un.M32 = r2.Y; un.M33 = r2.Z;

            static Vector3 Perp(Vector3 v)
            {
                var a = Math.Abs(v.X) < 0.9f * v.Length() ? Vector3.UnitX : Vector3.UnitY;
                return Vector3.Normalize(Vector3.Cross(v, a));
            }
        }

        /// <summary>
        /// Riding U for hydrogen atoms marked FromDebye: 1.2 U_eq of the nearest non-hydrogen atom
        /// within ParentSearchRadius (1.5 for O–H). Distances use the cell metric and the nearest
        /// lattice translation. Returns the number of hydrogen atoms changed.
        /// </summary>
        public static int ApplyRiding(List<Molecule.AtomSimple> atoms, double a, double b, double c,
                                      double alphaRad, double betaRad, double gammaRad)
        {
            double ca = Math.Cos(alphaRad), cb = Math.Cos(betaRad), cg = Math.Cos(gammaRad);
            double g11 = a * a, g22 = b * b, g33 = c * c;
            double g12 = a * b * cg, g13 = a * c * cb, g23 = b * c * ca;
            int changed = 0;
            for (int i = 0; i < atoms.Count; i++)
            {
                var h = atoms[i];
                if (h.AtomicNumber != 1 || h.UDefault != FromDebye) continue;
                int best = -1;
                double bestD = ParentSearchRadius;
                for (int j = 0; j < atoms.Count; j++)
                {
                    var p = atoms[j];
                    if (j == i || p.AtomicNumber <= 1) continue;
                    double dx = p.x - h.x, dy = p.y - h.y, dz = p.z - h.z;
                    dx -= Math.Round(dx); dy -= Math.Round(dy); dz -= Math.Round(dz);
                    double d2 = g11 * dx * dx + g22 * dy * dy + g33 * dz * dz
                              + 2 * (g12 * dx * dy + g13 * dx * dz + g23 * dy * dz);
                    double d = Math.Sqrt(Math.Max(d2, 0));
                    if (d < bestD) { bestD = d; best = j; }
                }
                if (best < 0) continue;
                var parent = atoms[best];
                float ueqParent = UeqFromAxes(parent.Un);
                if (!(ueqParent > 0)) continue;
                double k = parent.AtomicNumber == 8 ? RidingFactorOH : RidingFactor;
                float u = (float)(k * ueqParent);
                SetIsotropic(ref h.Ue, ref h.Un, u);
                h.Ue.M44 = 1; h.Un.M44 = 1;
                h.iso = u;
                h.UDefault = FromRiding;
                atoms[i] = h;
                changed++;
            }
            return changed;
        }

        /// <summary>One-line summary for reports (empty when every atom has U from the file).</summary>
        public static string Summary(List<Molecule.AtomSimple> atoms, float temperature)
        {
            int nDebye = atoms.Count(x => x.UDefault == FromDebye);
            int nRiding = atoms.Count(x => x.UDefault == FromRiding);
            if (nDebye == 0 && nRiding == 0) return "";
            double t = temperature > 0 ? temperature : RoomTemperature;
            string tNote = temperature > 0 ? "" : " (no temperature in the file)";
            var parts = new List<string>();
            if (nDebye > 0)
                parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} atom(s) without U: Debye model, Θ_D = {1:F0} K, m = {2:F1} u, T = {3:F0} K{4} → U = {5:F4} Å²",
                    nDebye, DebyeTemperature, EffectiveMass, t, tNote, DebyeU(t)));
            if (nRiding > 0)
                parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0} H atom(s) without U: riding, {1:F1} × U_eq(parent) ({2:F1} for O–H)", nRiding, RidingFactor, RidingFactorOH));
            return string.Join("; ", parts);
        }
    }
}
