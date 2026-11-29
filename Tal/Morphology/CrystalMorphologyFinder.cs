// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Crystal morphology / Wulff module: CrystalMorphologyFinder.

using System.Diagnostics;
using Microsoft.Xna.Framework;

namespace Tal.Calculate
{
    /// <summary>
    /// BFDH softening modes (DistFrac compression).
    /// NOTE: these are NOT physical models — this is a visual heuristic.
    /// </summary>
    public enum SofteningMode
    {
        None = 0,     // no compression — pure BFDH
        Clamp = 1,    // hard clamp to maxAllowedDist
        Sqrt = 2,     // sqrt compression — natural
        Tanh = 3,     // tanh compression — the most flexible
        Linear = 4    // linear compression — keeps the proportions
    }

    public static class CrystalMorphologyFinder
    {
        #region Cache (żeby nie liczyć 2× dla tego samego kryształu)

        private static string _lastCacheKey;
        private static CrystalMorphologyResult _lastResult;

        private static string MakeCacheKey(Molecule mol, int maxIdx, float minD,
                                            float softening, SofteningMode mode, bool donnayHarker)
        {
            return $"{mol?.Name}|{mol?.a:F3}|{mol?.b:F3}|{mol?.c:F3}|" +
                   $"{mol?.alpha:F4}|{mol?.beta:F4}|{mol?.gamma:F4}|" +
                   $"{mol?.SpaceGroupNumber}|{mol?.SpaceGroupName}|" +
                   $"ops={mol?.SymmetryOperations?.Count ?? 0}|" +
                   $"{maxIdx}|{minD:F3}|{softening:F3}|{(int)mode}|dh={donnayHarker}";
        }

        public static void ClearCache()
        {
            _lastCacheKey = null;
            _lastResult = null;
        }

        #endregion

        #region Public API

        public static CrystalMorphologyResult Calculate(
            Molecule molecule,
            int maxIndex = 3,
            float minDSpacing = 0.5f,
            float softening = 3.0f,
            SofteningMode mode = SofteningMode.Sqrt,
            bool donnayHarker = true)
        {
            // ═══ CACHE HIT ═══
            string key = MakeCacheKey(molecule, maxIndex, minDSpacing, softening, mode, donnayHarker);
            if (_lastCacheKey == key && _lastResult != null)
            {
                Debug.WriteLine($"[CrystalMorphologyFinder] ✅ CACHE HIT — returning the previous result");
                return _lastResult;
            }

            Debug.WriteLine($"[CrystalMorphologyFinder] 🔄 CACHE MISS — recalculating");

            var result = new CrystalMorphologyResult();

            if (molecule == null)
            {
                Debug.WriteLine("[CrystalMorphologyFinder] No molecule");
                return result;
            }

            if (molecule.a <= 0 || molecule.b <= 0 || molecule.c <= 0)
            {
                Debug.WriteLine("[CrystalMorphologyFinder] Invalid cell parameters");
                return result;
            }

            result.CellA = molecule.a;
            result.CellB = molecule.b;
            result.CellC = molecule.c;
            result.CellAlpha = MathHelperTal.ToDegrees(molecule.alpha);
            result.CellBeta = MathHelperTal.ToDegrees(molecule.beta);
            result.CellGamma = MathHelperTal.ToDegrees(molecule.gamma);
            result.CellVolume = molecule.Volume;
            result.Molecule = molecule;

            Debug.WriteLine($"[CrystalMorphologyFinder] Cell: " +
                            $"a={molecule.a:F3} b={molecule.b:F3} c={molecule.c:F3}");
            Debug.WriteLine($"[CrystalMorphologyFinder] SpaceGroup: " +
                            $"{molecule.SpaceGroupNumber} ({molecule.SpaceGroupName})");

            // ═══ 1. Generate planes ═══
            var uniquePlanes = GenerateUniquePlanes(maxIndex);
            Debug.WriteLine($"[CrystalMorphologyFinder] Generated {uniquePlanes.Count} planes");

            // ═══ 2. Symmetry operations — read once, shared by Donnay–Harker and multiplicity ═══
            var ops = GetSymmetryOperations(molecule, out string opsSource);
            result.SymmetrySource = opsSource;
            result.DonnayHarkerApplied = donnayHarker && ops != null;
            Debug.WriteLine($"[CrystalMorphologyFinder] Symmetry: {ops?.Count ?? 0} ops ({opsSource}), " +
                            $"Donnay–Harker={result.DonnayHarkerApplied}");

            // ═══ 3. d_hkl (Donnay–Harker effective) and multiplicity ═══
            // BFDH (Donnay–Harker): the morphological importance of the face (hkl) follows the spacing of the
            // FIRST NON-EXTINCT reflection n·(hkl). Centring, screw axes and glide planes make (hkl) itself
            // systematically absent, e.g. (010) → (020) and (001) → (002) in P2₁/c; the face then grows as a
            // plane with d/n. The face keeps its primitive Miller indices for geometry; Name shows n·(hkl).
            var faces = new List<CrystalFace>();

            foreach (var (h, k, l) in uniquePlanes)
            {
                float dGeom = CalculateDSpacing(molecule, h, k, l);
                if (dGeom <= 0) continue;

                int n = result.DonnayHarkerApplied ? DonnayHarkerOrder(h, k, l, ops) : 1;
                float d = dGeom / n;
                if (d < minDSpacing) continue;

                int multiplicity = ops != null
                    ? CountEquivalentPlanes(h, k, l, ops)
                    : CountEquivalentPlanesCubic(h, k, l);

                var face = new CrystalFace
                {
                    H = h,
                    K = k,
                    L = l,
                    DhOrder = n,
                    DSpacingGeom = dGeom,
                    DSpacing = d,
                    Multiplicity = multiplicity,
                    NormalCart = ComputeCartesianNormal(molecule, h, k, l)
                };

                faces.Add(face);
            }

            Debug.WriteLine($"[CrystalMorphologyFinder] Kept {faces.Count} faces");
            if (faces.Count == 0) return result;

            // ═══ 3. maxD ═══
            float maxD = 0f;
            foreach (var f in faces)
                if (f.DSpacing > maxD) maxD = f.DSpacing;

            // ═══ 4. RelativeGrowthRate ∝ 1/d ═══
            foreach (var f in faces)
                f.RelativeGrowthRate = 1.0f / f.DSpacing;

            // ═══ 4b. DistFrac = RelativeGrowthRate / minGrowth ═══
            float minGrowth = float.MaxValue;
            foreach (var f in faces)
                if (f.RelativeGrowthRate > 1e-9f && f.RelativeGrowthRate < minGrowth)
                    minGrowth = f.RelativeGrowthRate;

            foreach (var f in faces)
            {
                f.DistFrac = (minGrowth < float.MaxValue && minGrowth > 1e-9f)
                    ? f.RelativeGrowthRate / minGrowth
                    : 1f;
            }

            // ═══ 4c. Habitus from the PURE BFDH polyhedron (before the visual softening) ═══
            ClassifyHabitus(faces, result);

            // ═══ 4d. SOFTENING — visual only (does not change the habitus) ═══
            ApplySoftening(faces, softening, mode);

            // ═══ 5. RelativeArea — ONLY as info, NOT for sorting ═══
            // ⚠️ Physically: the face area depends on DistFrac (cutting depth),
            // not on Multiplicity. Therefore we do NOT multiply by Multiplicity.
            float maxArea = 0f;
            foreach (var f in faces)
            {
                f.RelativeArea = 1.0f / f.DistFrac;   // the smaller DistFrac, the larger the face
                if (f.RelativeArea > maxArea) maxArea = f.RelativeArea;
            }

            if (maxArea > 0)
                foreach (var f in faces)
                    f.RelativeArea /= maxArea;

            // ═══ 6. Sort by DistFrac (largest face first = smallest DistFrac) ═══
            faces.Sort((a, b) => a.DistFrac.CompareTo(b.DistFrac));

            result.Faces = faces;

            Debug.WriteLine($"[CrystalMorphologyFinder] Habitus: {result.Habitus} " +
                            $"(L1:L2:L3 = 1 : {result.AspectRatio.Y:F2} : {result.AspectRatio.Z:F2}), mode={mode}");
            for (int i = 0; i < Math.Min(10, faces.Count); i++)
            {
                var f = faces[i];
                Debug.WriteLine($"  {f.Name}  d={f.DSpacing:F3}  n={f.DhOrder}  mult={f.Multiplicity}  DistFrac={f.DistFrac:F3}");
            }

            // ═══ CACHE STORE ═══
            _lastCacheKey = key;
            _lastResult = result;

            return result;
        }

        #endregion

        #region Softening

        private static void ApplySoftening(List<CrystalFace> faces, float strength, SofteningMode mode)
        {
            switch (mode)
            {
                case SofteningMode.None:
                    Debug.WriteLine("[Softening] None — no compression");
                    break;

                case SofteningMode.Clamp:
                    Debug.WriteLine($"[Softening] Clamp — max={strength:F3}");
                    foreach (var f in faces)
                        if (f.DistFrac > strength)
                            f.DistFrac = strength;
                    break;

                case SofteningMode.Sqrt:
                    Debug.WriteLine("[Softening] Sqrt");
                    foreach (var f in faces)
                        f.DistFrac = (float)Math.Sqrt(f.DistFrac);
                    break;

                case SofteningMode.Tanh:
                    {
                        float s = Math.Max(strength, 0.05f);
                        Debug.WriteLine($"[Softening] Tanh — strength={s:F3}");
                        foreach (var f in faces)
                        {
                            float x = f.DistFrac - 1.0f;
                            f.DistFrac = 1.0f + (float)Math.Tanh(x * s) / s;
                        }
                    }
                    break;

                case SofteningMode.Linear:
                    {
                        float c = Math.Max(strength, 0.05f);
                        Debug.WriteLine($"[Softening] Linear — compression={c:F3}");
                        foreach (var f in faces)
                            f.DistFrac = 1.0f + (f.DistFrac - 1.0f) / c;
                    }
                    break;
            }
        }

        #endregion

        #region Plane Generation

        private static List<(int h, int k, int l)> GenerateUniquePlanes(int maxIndex)
        {
            var result = new List<(int, int, int)>();

            for (int h = -maxIndex; h <= maxIndex; h++)
                for (int k = -maxIndex; k <= maxIndex; k++)
                    for (int l = -maxIndex; l <= maxIndex; l++)
                    {
                        if (h == 0 && k == 0 && l == 0) continue;
                        if (Gcd3(h, k, l) > 1) continue;
                        result.Add((h, k, l));
                    }

            return result;
        }

        private static int Gcd3(int a, int b, int c)
            => Gcd(Gcd(Math.Abs(a), Math.Abs(b)), Math.Abs(c));

        private static int Gcd(int a, int b)
        {
            while (b != 0) { int t = b; b = a % b; a = t; }
            return a;
        }

        #endregion

        #region Symmetry operations

        /// <summary>
        /// Integer rotation part and translation of one space-group operation:
        /// x'_row = Σ_col M[row, col] · x_col + T[row].
        /// </summary>
        private sealed class SymOp
        {
            public readonly int[,] M = new int[3, 3];
            public readonly double[] T = new double[3];
        }

        /// <summary>
        /// Operations of the structure: the list the structure was built with (CIF/RES/table,
        /// i.e. the setting that matches the cell); the space-group table only when the structure
        /// carries no operations. Returns null when neither is available (cubic fallback).
        /// </summary>
        private static List<SymOp> GetSymmetryOperations(Molecule molecule, out string source)
        {
            List<SymmetryElements.ReadSymm> raw = null;
            source = "none (cubic fallback)";

            if (molecule.SymmetryOperations != null && molecule.SymmetryOperations.Count > 0)
            {
                raw = molecule.SymmetryOperations;
                source = "structure";
            }
            else if (molecule.SpaceGroupNumber >= 1 && molecule.SpaceGroupNumber <= 230)
            {
                try
                {
                    raw = SymmetryElements.CreateTransformations(
                        molecule.SpaceGroupNumber, molecule.SpaceGroupName, explicitOperations: null);
                    source = "space-group table";
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[CrystalMorphologyFinder] CreateTransformations failed: {ex.Message}");
                    raw = null;
                }
            }

            if (raw == null || raw.Count == 0)
            {
                source = "none (cubic fallback)";
                return null;
            }

            var ops = new List<SymOp>(raw.Count);
            foreach (var op in raw)
            {
                if (op.pos1 == null || op.sign1 == null || op.pos2 == null || op.sign2 == null) continue;

                var so = new SymOp();
                for (int row = 0; row < 3; row++)
                {
                    if (op.pos1[row] >= 0 && op.pos1[row] < 3 && op.sign1[row] != 0)
                        so.M[row, op.pos1[row]] += op.sign1[row];

                    if (op.pos2[row] >= 0 && op.pos2[row] < 3 && op.sign2[row] != 0)
                        so.M[row, op.pos2[row]] += op.sign2[row];

                    so.T[row] = op.shift != null ? op.shift[row] : 0.0;
                }
                ops.Add(so);
            }

            if (ops.Count == 0)
            {
                source = "none (cubic fallback)";
                return null;
            }
            return ops;
        }

        /// <summary>
        /// (hkl) transformed by the rotation part as a row vector: h' = h·R
        /// (the reciprocal-space action; equal to Rᵀ·h).
        /// </summary>
        private static (int h, int k, int l) TransformHkl(int h, int k, int l, SymOp op)
        {
            int[,] M = op.M;
            return (M[0, 0] * h + M[1, 0] * k + M[2, 0] * l,
                    M[0, 1] * h + M[1, 1] * k + M[2, 1] * l,
                    M[0, 2] * h + M[1, 2] * k + M[2, 2] * l);
        }

        #endregion

        #region Donnay–Harker

        /// <summary>
        /// Smallest n ≥ 1 for which the reflection n·(hkl) is not systematically absent.
        /// A reflection h is extinct when some operation (R, t) of the group leaves it invariant
        /// (h·R = h) while h·t is not an integer — F(h) then cancels exactly. For n·h the phase
        /// becomes n·(h·t), so n must make every such phase integral: n = lcm of the denominators.
        /// The phase h·t of an operation with h·R = h does not depend on the origin choice.
        /// Covers lattice centring (identity + translation), screw axes and glide planes.
        /// </summary>
        private static int DonnayHarkerOrder(int h, int k, int l, List<SymOp> ops)
        {
            const double TOL = 1e-3;
            int order = 1;

            foreach (var op in ops)
            {
                var (hn, kn, ln) = TransformHkl(h, k, l, op);
                if (hn != h || kn != k || ln != l) continue;

                double phase = h * op.T[0] + k * op.T[1] + l * op.T[2];
                double frac = phase - Math.Floor(phase);
                if (frac < TOL || frac > 1.0 - TOL) continue;   // integral → no condition

                int n = 0;
                for (int m = 2; m <= 12; m++)
                {
                    double x = m * frac;
                    if (Math.Abs(x - Math.Round(x)) < m * TOL) { n = m; break; }
                }
                if (n == 0)
                {
                    Debug.WriteLine($"[Donnay–Harker] ({h}{k}{l}): unexpected translation phase {frac:F4} — ignored");
                    continue;
                }

                order = order / Gcd(order, n) * n;   // lcm
                if (order > 12) { order = 12; break; }
            }

            return order;
        }

        #endregion

        #region Equivalent Planes — real symmetry

        /// <summary>
        /// Multiplicity of (hkl): size of its orbit under the rotation parts of the space-group
        /// operations, counted as plane sets ((hkl) and (−h−k−l) folded by CanonicalHkl).
        /// Translations do not change the orientation of a plane.
        /// </summary>
        private static int CountEquivalentPlanes(int h, int k, int l, List<SymOp> ops)
        {
            var orbit = new HashSet<(int, int, int)>();

            foreach (var op in ops)
            {
                var (hNew, kNew, lNew) = TransformHkl(h, k, l, op);
                orbit.Add(CanonicalHkl(hNew, kNew, lNew));
            }

            return Math.Max(1, orbit.Count);
        }

        /// <summary>
        /// ⭐ Canonical form of (hkl) — reduced by the GCD and with a fixed sign.
        /// The faces (hkl) and (-h-k-l) are geometrically the same face.
        /// </summary>
        private static (int h, int k, int l) CanonicalHkl(int h, int k, int l)
        {
            // Remove the common divisor
            int g = Gcd3(h, k, l);
            if (g > 1)
            {
                h /= g;
                k /= g;
                l /= g;
            }

            // Fix the sign: the first non-zero index must be positive
            if (h < 0 || (h == 0 && k < 0) || (h == 0 && k == 0 && l < 0))
            {
                h = -h;
                k = -k;
                l = -l;
            }

            return (h, k, l);
        }

        /// <summary>
        /// ⭐ Fallback — assumes cubic symmetry.
        /// Used ONLY when we do not have the space group of the crystal
        /// or when CreateTransformations returned 0 operations.
        /// </summary>
        private static int CountEquivalentPlanesCubic(int h, int k, int l)
        {
            int ah = Math.Abs(h), ak = Math.Abs(k), al = Math.Abs(l);
            int nonzero = (ah != 0 ? 1 : 0) + (ak != 0 ? 1 : 0) + (al != 0 ? 1 : 0);
            if (nonzero == 0) return 1;

            int uniq = 0;
            if (ah != 0)
            {
                uniq++;
                if (ak != 0 && ak != ah) uniq++;
                if (al != 0 && al != ah && (ak == 0 || al != ak)) uniq++;
            }
            else if (ak != 0)
            {
                uniq++;
                if (al != 0 && al != ak) uniq++;
            }
            else uniq++;

            // Face counts of the m-3m forms, halved: the space-group path counts plane sets
            // (hkl and -h-k-l folded by CanonicalHkl), so the fallback must do the same
            // ({100} → 3, {110} → 6, {111} → 4, {hk0} → 12, {hhl} → 12, {hkl} → 24).
            int faces;
            switch (nonzero)
            {
                case 1: faces = 6; break;
                case 2: faces = uniq == 1 ? 12 : 24; break;
                case 3:
                    if (uniq == 1) faces = 8;
                    else if (uniq == 2) faces = 24;
                    else faces = 48;
                    break;
                default: faces = 2; break;
            }
            return Math.Max(1, faces / 2);
        }

        #endregion

        #region d-Spacing

        private static float CalculateDSpacing(Molecule mol, int h, int k, int l)
        {
            double a = mol.a, b = mol.b, c = mol.c;
            double al = mol.alpha, be = mol.beta, ga = mol.gamma;

            double cosAl = Math.Cos(al), cosBe = Math.Cos(be), cosGa = Math.Cos(ga);
            double sinAl = Math.Sin(al);

            double V = a * b * c * Math.Sqrt(
                1 - cosAl * cosAl - cosBe * cosBe - cosGa * cosGa
                + 2 * cosAl * cosBe * cosGa);

            if (V < 1e-9) return 0;

            double s11 = b * b * c * c * sinAl * sinAl;
            double s22 = a * a * c * c * Math.Sin(be) * Math.Sin(be);
            double s33 = a * a * b * b * Math.Sin(ga) * Math.Sin(ga);
            double s12 = a * b * c * c * (cosAl * cosBe - cosGa);
            double s23 = a * a * b * c * (cosBe * cosGa - cosAl);
            double s13 = a * b * b * c * (cosGa * cosAl - cosBe);

            double invD2 = (s11 * h * h + s22 * k * k + s33 * l * l
                          + 2 * s12 * h * k + 2 * s23 * k * l + 2 * s13 * h * l) / (V * V);

            if (invD2 <= 0) return 0;

            float d = (float)(1.0 / Math.Sqrt(invD2));
            float maxCell = (float)Math.Sqrt(a * a + b * b + c * c);
            if (d > maxCell * 1.05f) return 0;

            return d;
        }

        #endregion

        #region Cartesian Normal

        private static Vector3 ComputeCartesianNormal(Molecule mol, int h, int k, int l)
        {
            Matrix A = mol.FractionaltoCarttesianMatrix(0, 0, 0);
            Matrix invA = Matrix.Invert(A);
            Vector3 hkl = new Vector3(h, k, l);
            Vector3 n = Vector3.TransformNormal(hkl, invA);
            if (n.LengthSquared() > 1e-9f) n.Normalize();
            return n;
        }

        #endregion

        #region Habitus

        /// <summary>Number of directions sampled on the unit sphere for the shape analysis.</summary>
        private const int HabitusDirections = 2000;

        /// <summary>
        /// Habitus from the SHAPE of the pure BFDH polyhedron (all faces, before the visual softening).
        ///
        /// The polyhedron is { x : n̂ᵢ·x ≤ Dᵢ } with Dᵢ = DistFrac (∝ 1/d_eff). Its radial function is
        /// r(u) = min over faces with n̂ᵢ·u &gt; 0 of Dᵢ / (n̂ᵢ·u). With u sampled uniformly on the sphere
        /// (Fibonacci lattice) the second-moment tensor of the solid is
        ///   I = (3/5) · Σ r⁵ u uᵀ / Σ r³,
        /// and its eigenvalues give box-equivalent principal lengths Lᵢ = √(12 λᵢ), L1 ≥ L2 ≥ L3.
        /// The class follows Zingg (1935) with the ratios e = L2/L1 and f = L3/L2 and the limit 2/3:
        ///   e ≥ ⅔, f ≥ ⅔ → equant (isometric); e ≥ ⅔, f &lt; ⅔ → plate / tabular;
        ///   e &lt; ⅔, f ≥ ⅔ → needle / prismatic; e &lt; ⅔, f &lt; ⅔ → lath / blade.
        /// Writes Habitus, AspectRatio (1, L2/L1, L3/L1) and DominantForm into the result.
        /// </summary>
        private static void ClassifyHabitus(List<CrystalFace> faces, CrystalMorphologyResult result)
        {
            result.Habitus = "unknown";
            result.AspectRatio = new Vector3(1, 1, 1);
            result.DominantForm = "";

            if (faces == null || faces.Count == 0) return;

            int nf = faces.Count;
            var nx = new double[nf];
            var ny = new double[nf];
            var nz = new double[nf];
            var dist = new double[nf];
            int dominant = -1;

            for (int i = 0; i < nf; i++)
            {
                var n = faces[i].NormalCart;
                nx[i] = n.X; ny[i] = n.Y; nz[i] = n.Z;
                dist[i] = faces[i].DistFrac;
                if (dominant < 0 || faces[i].DistFrac < faces[dominant].DistFrac) dominant = i;
            }

            if (dominant >= 0)
            {
                var df = faces[dominant];
                int n = df.DhOrder;
                result.DominantForm = "{" + CrystalFace.FormatHkl(
                    Math.Abs(df.H) * n, Math.Abs(df.K) * n, Math.Abs(df.L) * n).Trim('(', ')') + "}";
            }

            double s3 = 0;
            var I = new double[3, 3];
            double golden = Math.PI * (1.0 + Math.Sqrt(5.0));

            for (int j = 0; j < HabitusDirections; j++)
            {
                double z = 1.0 - 2.0 * (j + 0.5) / HabitusDirections;
                double rho = Math.Sqrt(Math.Max(0.0, 1.0 - z * z));
                double th = golden * (j + 0.5);
                double ux = Math.Cos(th) * rho, uy = Math.Sin(th) * rho, uz = z;

                double r = double.MaxValue;
                for (int i = 0; i < nf; i++)
                {
                    double c = nx[i] * ux + ny[i] * uy + nz[i] * uz;
                    if (c <= 1e-6) continue;
                    double ri = dist[i] / c;
                    if (ri < r) r = ri;
                }

                // a direction not bounded by any face → the face set is not closed
                if (r == double.MaxValue) return;

                double r3 = r * r * r;
                double r5 = r3 * r * r;
                s3 += r3;
                I[0, 0] += r5 * ux * ux; I[0, 1] += r5 * ux * uy; I[0, 2] += r5 * ux * uz;
                I[1, 1] += r5 * uy * uy; I[1, 2] += r5 * uy * uz; I[2, 2] += r5 * uz * uz;
            }

            if (s3 <= 0) return;

            double scale = 0.6 / s3;   // (3/5) / Σ r³
            I[0, 0] *= scale; I[0, 1] *= scale; I[0, 2] *= scale;
            I[1, 1] *= scale; I[1, 2] *= scale; I[2, 2] *= scale;
            I[1, 0] = I[0, 1]; I[2, 0] = I[0, 2]; I[2, 1] = I[1, 2];

            if (!Tal.Planes.MeanPlaneCalculator.SymmetricEigen3x3(I, out double[] ev, out _))
                return;

            var lengths = new double[3];
            for (int i = 0; i < 3; i++)
                lengths[i] = Math.Sqrt(12.0 * Math.Max(0.0, ev[i]));
            Array.Sort(lengths);                       // ascending
            double L1 = lengths[2], L2 = lengths[1], L3 = lengths[0];
            if (L1 <= 1e-12) return;

            result.AspectRatio = new Vector3(1f, (float)(L2 / L1), (float)(L3 / L1));

            const double ZINGG = 2.0 / 3.0;
            double e = L2 / L1;
            double f = L2 > 1e-12 ? L3 / L2 : 0.0;

            if (e >= ZINGG && f >= ZINGG) result.Habitus = "equant (isometric)";
            else if (e >= ZINGG) result.Habitus = "plate / tabular";
            else if (f >= ZINGG) result.Habitus = "needle / prismatic";
            else result.Habitus = "lath / blade";
        }

        #endregion
    }
}