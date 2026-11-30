// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Aromaticity — numerical core (no WinForms / MonoGame / Molecule dependency,
// so the file can be linked into Tal.Tests):
//   * HOMA (Kruszewski & Krygowski 1972; Krygowski 1993 heteroatom parameters)
//     with the exact EN / GEO split per bond type and esd propagation;
//   * TLS rigid-body fit (Schomaker & Trueblood 1968) to Cartesian ADPs;
//   * libration correction of bond vectors;
//   * Hirshfeld rigid-bond test (Δ = z²_A − z²_B along the bond).

using System;
using System.Collections.Generic;

namespace Tal.Calculate
{
    #region HOMA

    /// <summary>One bond entering a HOMA sum.</summary>
    public struct HomaBond
    {
        public int Z1, Z2;
        /// <summary>Bond length, Å.</summary>
        public double R;
        /// <summary>Bond-length esd, Å (0 = unknown).</summary>
        public double Sigma;

        public HomaBond(int z1, int z2, double r, double sigma)
        {
            Z1 = z1; Z2 = z2; R = r; Sigma = sigma;
        }
    }

    /// <summary>HOMA reference parameters R_opt (Å) and α (Å⁻²).</summary>
    public static class HomaParameters
    {
        // Krygowski, J. Chem. Inf. Comput. Sci. 33 (1993) 70;
        // C–P from Krygowski & Cyrański, Chem. Rev. 101 (2001) 1385.
        private static readonly Dictionary<(int, int), (double Ropt, double Alpha)> Table =
            new Dictionary<(int, int), (double, double)>
            {
                { (6, 6),  (1.388, 257.70) },
                { (6, 7),  (1.334,  93.52) },
                { (6, 8),  (1.265, 157.38) },
                { (6, 15), (1.698, 118.91) },
                { (6, 16), (1.677,  94.09) },
                { (7, 7),  (1.309, 130.33) },
                { (7, 8),  (1.248,  57.21) },
            };

        /// <summary>Elements that can occur in a ring handled by HOMA.</summary>
        public static bool IsSupportedElement(int z)
            => z == 6 || z == 7 || z == 8 || z == 15 || z == 16;

        public static bool TryGet(int z1, int z2, out double ropt, out double alpha)
        {
            if (z1 > z2) (z1, z2) = (z2, z1);
            if (Table.TryGetValue((z1, z2), out var p))
            {
                ropt = p.Ropt; alpha = p.Alpha;
                return true;
            }
            ropt = 0; alpha = 0;
            return false;
        }

        /// <summary>"C–N" style label (lighter element first).</summary>
        public static string BondType(int z1, int z2)
        {
            if (z1 > z2) (z1, z2) = (z2, z1);
            return Symbol(z1) + "–" + Symbol(z2);
        }

        private static string Symbol(int z) => z switch
        {
            1 => "H", 5 => "B", 6 => "C", 7 => "N", 8 => "O",
            15 => "P", 16 => "S", 34 => "Se",
            _ => "Z" + z
        };
    }

    /// <summary>Result of one HOMA evaluation.</summary>
    public sealed class HomaResult
    {
        public bool Valid;
        public string Message = "";
        public int N;
        public double Homa = double.NaN;
        /// <summary>Energetic (bond-elongation) term; HOMA = 1 − EN − GEO.</summary>
        public double EN = double.NaN;
        /// <summary>Geometric (bond-alternation) term.</summary>
        public double GEO = double.NaN;
        /// <summary>esd of HOMA propagated from the bond-length esds (NaN if none known).</summary>
        public double Sigma = double.NaN;
        /// <summary>Mean bond length (only meaningful for a single bond type).</summary>
        public double MeanR = double.NaN;
    }

    public static class Homa
    {
        /// <summary>
        /// HOMA = 1 − (1/n) Σ α_i (R_opt,i − R_i)².
        /// EN/GEO are split per bond type t (exact, because
        /// Σ_t∈t (R_opt − R_i)² = n_t (R_opt − R̄_t)² + Σ (R̄_t − R_i)²):
        ///   EN  = Σ_t (n_t/n) α_t (R_opt,t − R̄_t)²
        ///   GEO = Σ_t (α_t/n) Σ_{i∈t} (R̄_t − R_i)²
        /// For a carbocycle this is the classic Krygowski–Cyrański split.
        /// σ(HOMA)² = Σ_i [ 2 α_i (R_opt,i − R_i) / n ]² σ_i²  (bond lengths taken as uncorrelated).
        /// </summary>
        public static HomaResult Compute(IReadOnlyList<HomaBond> bonds)
        {
            var res = new HomaResult();
            if (bonds == null || bonds.Count < 3)
            {
                res.Message = "fewer than 3 bonds";
                return res;
            }

            int n = bonds.Count;
            var groups = new Dictionary<(int, int), List<int>>();
            double sum = 0, variance = 0, sumR = 0;
            bool anySigma = false;

            for (int i = 0; i < n; i++)
            {
                var b = bonds[i];
                if (!HomaParameters.TryGet(b.Z1, b.Z2, out double ropt, out double alpha))
                {
                    res.Message = "no HOMA parameters for " + HomaParameters.BondType(b.Z1, b.Z2);
                    return res;
                }
                double d = ropt - b.R;
                sum += alpha * d * d;
                sumR += b.R;
                if (b.Sigma > 0)
                {
                    anySigma = true;
                    double g = 2.0 * alpha * d / n;
                    variance += g * g * b.Sigma * b.Sigma;
                }

                var key = b.Z1 <= b.Z2 ? (b.Z1, b.Z2) : (b.Z2, b.Z1);
                if (!groups.TryGetValue(key, out var list))
                    groups[key] = list = new List<int>();
                list.Add(i);
            }

            double en = 0, geo = 0;
            foreach (var kv in groups)
            {
                HomaParameters.TryGet(kv.Key.Item1, kv.Key.Item2, out double ropt, out double alpha);
                double mean = 0;
                foreach (int i in kv.Value) mean += bonds[i].R;
                mean /= kv.Value.Count;

                en += (double)kv.Value.Count / n * alpha * (ropt - mean) * (ropt - mean);
                foreach (int i in kv.Value)
                {
                    double d = mean - bonds[i].R;
                    geo += alpha / n * d * d;
                }
            }

            res.Valid = true;
            res.N = n;
            res.Homa = 1.0 - sum / n;
            res.EN = en;
            res.GEO = geo;
            res.Sigma = anySigma ? Math.Sqrt(variance) : double.NaN;
            res.MeanR = sumR / n;
            return res;
        }
    }

    #endregion

    #region TLS

    /// <summary>Result of a TLS rigid-body fit. Tensors in Å² (T), rad² (L), Å·rad (S).</summary>
    public sealed class TlsResult
    {
        public bool Ok;
        public string Message = "";
        public int NAtoms;
        public double[,] T = new double[3, 3];
        public double[,] L = new double[3, 3];
        public double[,] S = new double[3, 3];
        /// <summary>Origin used in the fit (centroid of the group), Å.</summary>
        public double[] Origin = new double[3];
        /// <summary>wR = sqrt(Σ(Uo−Uc)² / ΣUo²) over all six components.</summary>
        public double RFactor = double.NaN;
        /// <summary>rms(Uo − Uc), Å².</summary>
        public double RmsDeltaU = double.NaN;
        /// <summary>Smallest / largest eigenvalue of the normal matrix (conditioning).</summary>
        public double Conditioning = double.NaN;

        /// <summary>Eigenvalues of L converted to rms librations in degrees.</summary>
        public double[] LibrationRmsDeg()
        {
            JacobiEigen.Symmetric(L, out double[] ev, out _);
            var r = new double[3];
            for (int i = 0; i < 3; i++)
                r[i] = Math.Sqrt(Math.Max(ev[i], 0)) * 180.0 / Math.PI;
            Array.Sort(r);
            Array.Reverse(r);
            return r;
        }
    }

    public static class TlsFit
    {
        /// <summary>
        /// Relative eigenvalue threshold of the normal matrix below which the fit is rejected.
        /// Typical rigid groups (substituted benzene, bare naphthalene) give 5e-3 … 2e-2;
        /// a bare, near-regular six-membered ring gives ~1e-5 or less (T33 vs L11+L22 degenerate).
        /// </summary>
        public const double ConditionLimit = 1e-3;

        // Unknowns (20): T11 T22 T33 T12 T13 T23 | L11 L22 L33 L12 L13 L23 |
        //                S11 S22 (S33 = −S11 − S22) S12 S13 S21 S23 S31 S32
        private const int NP = 20;

        /// <summary>
        /// Least-squares TLS fit:  U_i = T + A_i L A_iᵀ + A_i S + Sᵀ A_iᵀ,
        /// A_i = [[0, z, −y], [−z, 0, x], [y, −x, 0]] for r_i = (x, y, z) relative to the centroid.
        /// tr(S) is fixed to 0 (it is not determined by the Uij). Unit weights.
        /// </summary>
        /// <param name="positions">Cartesian positions, Å.</param>
        /// <param name="u">Cartesian U tensors, Å² (symmetric 3×3).</param>
        public static TlsResult Fit(IReadOnlyList<double[]> positions, IReadOnlyList<double[,]> u)
        {
            var res = new TlsResult();
            int n = positions?.Count ?? 0;
            res.NAtoms = n;
            if (n < 5 || u == null || u.Count != n)
            {
                res.Message = $"TLS needs ≥5 anisotropic atoms (have {n})";
                return res;
            }

            for (int k = 0; k < 3; k++)
            {
                double s = 0;
                for (int i = 0; i < n; i++) s += positions[i][k];
                res.Origin[k] = s / n;
            }

            var N = new double[NP, NP];
            var b = new double[NP];
            var col = new double[NP][];
            for (int p = 0; p < NP; p++) col[p] = new double[6];

            for (int i = 0; i < n; i++)
            {
                double[] r =
                {
                    positions[i][0] - res.Origin[0],
                    positions[i][1] - res.Origin[1],
                    positions[i][2] - res.Origin[2]
                };
                for (int p = 0; p < NP; p++)
                    Vec6(BasisContribution(p, r), col[p]);

                double[] uo = Vec6(u[i], new double[6]);
                for (int c = 0; c < 6; c++)
                {
                    for (int p = 0; p < NP; p++)
                    {
                        b[p] += col[p][c] * uo[c];
                        for (int q = p; q < NP; q++)
                            N[p, q] += col[p][c] * col[q][c];
                    }
                }
            }
            for (int p = 0; p < NP; p++)
                for (int q = 0; q < p; q++)
                    N[p, q] = N[q, p];

            JacobiEigen.Symmetric(N, out double[] ev, out double[,] V);
            double max = 0, min = double.MaxValue;
            for (int p = 0; p < NP; p++) { max = Math.Max(max, ev[p]); min = Math.Min(min, ev[p]); }
            res.Conditioning = max > 0 ? min / max : 0;
            if (!(max > 0) || res.Conditioning < ConditionLimit)
            {
                res.Message = "TLS is ill-conditioned for this atom group (e.g. a bare ring: T33 and L11+L22 cannot be separated)";
                return res;
            }

            // x = V diag(1/λ) Vᵀ b
            var tmp = new double[NP];
            for (int k = 0; k < NP; k++)
            {
                double s = 0;
                for (int p = 0; p < NP; p++) s += V[p, k] * b[p];
                tmp[k] = s / ev[k];
            }
            var x = new double[NP];
            for (int p = 0; p < NP; p++)
            {
                double s = 0;
                for (int k = 0; k < NP; k++) s += V[p, k] * tmp[k];
                x[p] = s;
            }

            Unpack(x, res.T, res.L, res.S);

            double num = 0, den = 0;
            for (int i = 0; i < n; i++)
            {
                double[] r =
                {
                    positions[i][0] - res.Origin[0],
                    positions[i][1] - res.Origin[1],
                    positions[i][2] - res.Origin[2]
                };
                double[,] uc = Model(r, res.T, res.L, res.S);
                double[] c6 = Vec6(uc, new double[6]);
                double[] o6 = Vec6(u[i], new double[6]);
                for (int c = 0; c < 6; c++)
                {
                    double d = o6[c] - c6[c];
                    num += d * d;
                    den += o6[c] * o6[c];
                }
            }
            res.RFactor = den > 0 ? Math.Sqrt(num / den) : double.NaN;
            res.RmsDeltaU = Math.Sqrt(num / (6.0 * n));
            res.Ok = true;
            return res;
        }

        /// <summary>U predicted by the TLS model at position r (relative to the origin).</summary>
        public static double[,] Model(double[] r, double[,] T, double[,] L, double[,] S)
        {
            double[,] A = AMatrix(r);
            double[,] ALAt = Mul(Mul(A, L), Transpose(A));
            double[,] AS = Mul(A, S);
            var U = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    U[i, j] = T[i, j] + ALAt[i, j] + AS[i, j] + AS[j, i];
            return U;
        }

        /// <summary>
        /// Libration-corrected bond vector (Schomaker & Trueblood; Cruickshank):
        /// Δr = ½ (tr L · 𝟙 − L) r. The correction is linear in r, so for a bond
        /// vector b = r_A − r_B it does not depend on the libration origin.
        /// </summary>
        public static double[] CorrectBondVector(double[] bond, double[,] L)
        {
            double tr = L[0, 0] + L[1, 1] + L[2, 2];
            var c = new double[3];
            for (int i = 0; i < 3; i++)
            {
                double lr = L[i, 0] * bond[0] + L[i, 1] * bond[1] + L[i, 2] * bond[2];
                c[i] = bond[i] + 0.5 * (tr * bond[i] - lr);
            }
            return c;
        }

        /// <summary>Libration-corrected bond length, Å.</summary>
        public static double CorrectedLength(double[] rA, double[] rB, double[,] L)
        {
            double[] b = { rA[0] - rB[0], rA[1] - rB[1], rA[2] - rB[2] };
            double[] c = CorrectBondVector(b, L);
            return Math.Sqrt(c[0] * c[0] + c[1] * c[1] + c[2] * c[2]);
        }

        /// <summary>
        /// Hirshfeld rigid-bond test: Δ = uᵀU_A u − uᵀU_B u (Å²), u = unit bond vector.
        /// |Δ| ≲ 0.001 Å² for a well-behaved bond between atoms at least as heavy as C.
        /// </summary>
        public static double RigidBondDelta(double[] rA, double[,] uA, double[] rB, double[,] uB)
        {
            double[] d = { rB[0] - rA[0], rB[1] - rA[1], rB[2] - rA[2] };
            double len = Math.Sqrt(d[0] * d[0] + d[1] * d[1] + d[2] * d[2]);
            if (len < 1e-6) return double.NaN;
            for (int i = 0; i < 3; i++) d[i] /= len;
            return Quad(uA, d) - Quad(uB, d);
        }

        #region helpers

        private static double Quad(double[,] m, double[] v)
        {
            double s = 0;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    s += v[i] * m[i, j] * v[j];
            return s;
        }

        private static double[,] AMatrix(double[] r)
        {
            double x = r[0], y = r[1], z = r[2];
            return new double[,]
            {
                {  0,  z, -y },
                { -z,  0,  x },
                {  y, -x,  0 }
            };
        }

        /// <summary>Contribution of the unit value of unknown p to U at r.</summary>
        private static double[,] BasisContribution(int p, double[] r)
        {
            var T = new double[3, 3];
            var L = new double[3, 3];
            var S = new double[3, 3];
            var x = new double[NP];
            x[p] = 1.0;
            Unpack(x, T, L, S);
            return Model(r, T, L, S);
        }

        private static void Unpack(double[] x, double[,] T, double[,] L, double[,] S)
        {
            T[0, 0] = x[0]; T[1, 1] = x[1]; T[2, 2] = x[2];
            T[0, 1] = T[1, 0] = x[3];
            T[0, 2] = T[2, 0] = x[4];
            T[1, 2] = T[2, 1] = x[5];

            L[0, 0] = x[6]; L[1, 1] = x[7]; L[2, 2] = x[8];
            L[0, 1] = L[1, 0] = x[9];
            L[0, 2] = L[2, 0] = x[10];
            L[1, 2] = L[2, 1] = x[11];

            S[0, 0] = x[12];
            S[1, 1] = x[13];
            S[2, 2] = -x[12] - x[13];
            S[0, 1] = x[14];
            S[0, 2] = x[15];
            S[1, 0] = x[16];
            S[1, 2] = x[17];
            S[2, 0] = x[18];
            S[2, 1] = x[19];
        }

        /// <summary>(U11, U22, U33, U12, U13, U23).</summary>
        private static double[] Vec6(double[,] m, double[] o)
        {
            o[0] = m[0, 0]; o[1] = m[1, 1]; o[2] = m[2, 2];
            o[3] = m[0, 1]; o[4] = m[0, 2]; o[5] = m[1, 2];
            return o;
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            var c = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double s = 0;
                    for (int k = 0; k < 3; k++) s += a[i, k] * b[k, j];
                    c[i, j] = s;
                }
            return c;
        }

        private static double[,] Transpose(double[,] a)
        {
            var t = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    t[i, j] = a[j, i];
            return t;
        }

        #endregion
    }

    #endregion

    #region Jacobi eigen (symmetric n×n)

    public static class JacobiEigen
    {
        /// <summary>
        /// Cyclic Jacobi eigen-decomposition of a symmetric matrix.
        /// Eigenvectors are the COLUMNS of <paramref name="vectors"/>. The input is not modified.
        /// </summary>
        public static void Symmetric(double[,] input, out double[] values, out double[,] vectors)
        {
            int n = input.GetLength(0);
            var a = (double[,])input.Clone();
            var v = new double[n, n];
            for (int i = 0; i < n; i++) v[i, i] = 1.0;

            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0, diag = 0;
                for (int p = 0; p < n; p++)
                {
                    diag += a[p, p] * a[p, p];
                    for (int q = p + 1; q < n; q++) off += a[p, q] * a[p, q];
                }
                if (off <= 1e-30 * Math.Max(diag, 1e-300)) break;

                for (int p = 0; p < n - 1; p++)
                {
                    for (int q = p + 1; q < n; q++)
                    {
                        double apq = a[p, q];
                        if (Math.Abs(apq) < 1e-300) continue;

                        double theta = (a[q, q] - a[p, p]) / (2.0 * apq);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1.0));
                        if (theta == 0) t = 1.0;
                        double c = 1.0 / Math.Sqrt(t * t + 1.0);
                        double s = t * c;

                        for (int k = 0; k < n; k++)
                        {
                            double akp = a[k, p], akq = a[k, q];
                            a[k, p] = c * akp - s * akq;
                            a[k, q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double apk = a[p, k], aqk = a[q, k];
                            a[p, k] = c * apk - s * aqk;
                            a[q, k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < n; k++)
                        {
                            double vkp = v[k, p], vkq = v[k, q];
                            v[k, p] = c * vkp - s * vkq;
                            v[k, q] = s * vkp + c * vkq;
                        }
                    }
                }
            }

            values = new double[n];
            for (int i = 0; i < n; i++) values[i] = a[i, i];
            vectors = v;
        }
    }

    #endregion
}
