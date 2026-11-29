// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// SHELX symmetry cards: LATT + SYMM <-> full list of general positions.
// Expand is used by ResParser (reading), Reduce by ResWriter (writing).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Tal
{
    /// <summary>
    /// Conversion between SHELX LATT/SYMM cards and the full list of general positions.
    /// SHELX semantics: |LATT| is the lattice type (1 P, 2 I, 3 R obverse, 4 F, 5 A, 6 B, 7 C);
    /// LATT &gt; 0 means centrosymmetric with the inversion centre at the origin. The identity,
    /// the inversion images and the centring translations are implied and never listed as SYMM.
    /// </summary>
    internal static class ShelxSymmetry
    {
        private const double Tol = 1e-4;

        /// <summary>Centring translations for |LATT| = 1..7 (index 0 unused).</summary>
        private static readonly double[][][] CentringByLatt =
        {
            Array.Empty<double[]>(),                                                   // (unused)
            Array.Empty<double[]>(),                                                   // 1 P
            new[] { new[] { 0.5, 0.5, 0.5 } },                                         // 2 I
            new[] { new[] { 2.0 / 3, 1.0 / 3, 1.0 / 3 }, new[] { 1.0 / 3, 2.0 / 3, 2.0 / 3 } }, // 3 R (obverse)
            new[] { new[] { 0.0, 0.5, 0.5 }, new[] { 0.5, 0.0, 0.5 }, new[] { 0.5, 0.5, 0.0 } }, // 4 F
            new[] { new[] { 0.0, 0.5, 0.5 } },                                         // 5 A
            new[] { new[] { 0.5, 0.0, 0.5 } },                                         // 6 B
            new[] { new[] { 0.5, 0.5, 0.0 } },                                         // 7 C
        };

        #region Expand (LATT + SYMM -> general positions)

        /// <summary>
        /// Expands SHELX SYMM cards with the LATT instruction into the full list of general
        /// positions: identity + SYMM, then the inversion images when LATT &gt; 0 (centrosymmetric,
        /// inversion at the origin), then every operation combined with the lattice-centring
        /// translations of |LATT|. Translations are reduced to [0, 1) and duplicates removed;
        /// the identity comes first.
        /// </summary>
        public static List<string> Expand(List<string> symmCards, int latt)
        {
            var baseOps = new List<(int[,] M, double[] t)> { (Identity3(), new double[3]) };

            foreach (var card in symmCards)
            {
                if (TryParse(card, out var M, out var t))
                    baseOps.Add((M, t));
            }

            var all = ApplyLattice(baseOps, latt);

            var result = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (M, t) in all)
            {
                string op = FormatOperation(M, t);
                if (seen.Add(op)) result.Add(op);
            }

            Debug.WriteLine($"[SHELX] LATT {latt}: {symmCards.Count} SYMM card(s) → {result.Count} general positions");
            return result;
        }

        /// <summary>
        /// Adds the inversion images (LATT &gt; 0) and the centring translations of |LATT| to a list
        /// of operations, in the same order SHELX uses: inversion first, then centring.
        /// </summary>
        private static List<(int[,] M, double[] t)> ApplyLattice(List<(int[,] M, double[] t)> ops, int latt)
        {
            var baseOps = new List<(int[,] M, double[] t)>(ops);

            // centrosymmetric: add -W, -w for every operation
            if (latt > 0)
            {
                int n = baseOps.Count;
                for (int i = 0; i < n; i++)
                {
                    var (M, t) = baseOps[i];
                    baseOps.Add((Negate(M), new[] { -t[0], -t[1], -t[2] }));
                }
            }

            int type = Math.Abs(latt);
            var centring = type >= 1 && type <= 7 ? CentringByLatt[type] : Array.Empty<double[]>();

            var all = new List<(int[,] M, double[] t)>(baseOps);
            foreach (var cv in centring)
                foreach (var (M, t) in baseOps)
                    all.Add((M, new[] { t[0] + cv[0], t[1] + cv[1], t[2] + cv[2] }));
            return all;
        }

        #endregion

        #region Reduce (general positions -> LATT + SYMM)

        /// <summary>
        /// Inverse of <see cref="Expand"/>: from the full list of general positions finds the LATT
        /// value (lattice type from the pure centring translations, positive when the inversion centre
        /// is at the origin) and the SYMM cards SHELX needs — one operation per coset, in the order of
        /// the input list, with the identity, the inversion images and the centring translations left out.
        /// The input strings are returned unchanged for the operations that are kept.
        /// When the centring cannot be expressed by LATT (e.g. R reverse) or the result does not
        /// expand back to the input set, falls back to LATT -1 with every non-identity operation.
        /// </summary>
        public static List<string> Reduce(IList<string> ops, out int latt)
        {
            var parsed = new List<(int[,] M, double[] t, string text)>();
            var inputKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var op in ops)
            {
                if (!TryParse(op, out var M, out var t)) continue;
                string key = FormatOperation(M, t);
                if (!inputKeys.Add(key)) continue;
                parsed.Add((M, t, op.Trim()));
            }

            // 1. lattice type from the pure translations (W = I, t != 0)
            var centring = new List<double[]>();
            foreach (var (M, t, _) in parsed)
                if (IsIdentity(M) && !IsZeroMod1(t)) centring.Add(Mod1(t));

            int type = 0;
            for (int n = 1; n <= 7; n++)
                if (SameTranslationSet(centring, CentringByLatt[n])) { type = n; break; }

            if (type == 0)
            {
                Debug.WriteLine($"[SHELX] ⚠️ Centring {centring.Count} translation(s) not expressible by LATT — writing LATT -1 with all operations");
                return Fallback(parsed, out latt);
            }

            // 2. centrosymmetric with the inversion at the origin (modulo centring)?
            bool centro = inputKeys.Contains(FormatOperation(Negate(Identity3()), new double[3]));
            latt = centro ? type : -type;

            // 3. one representative per coset of {identity, inversion} x centring
            var covered = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (M, t) in ApplyLattice(new List<(int[,] M, double[] t)> { (Identity3(), new double[3]) }, latt))
                covered.Add(FormatOperation(M, t));

            var symm = new List<string>();
            var symmOps = new List<(int[,] M, double[] t)>();
            foreach (var (M, t, text) in parsed)
            {
                if (covered.Contains(FormatOperation(M, t))) continue;
                symm.Add(text);
                symmOps.Add((M, t));
                foreach (var (Mc, tc) in ApplyLattice(new List<(int[,] M, double[] t)> { (M, t) }, latt))
                    covered.Add(FormatOperation(Mc, tc));
            }

            // 4. check: SHELX expansion of LATT + SYMM must give back exactly the input set
            var expanded = new HashSet<string>(StringComparer.Ordinal);
            var withIdentity = new List<(int[,] M, double[] t)> { (Identity3(), new double[3]) };
            withIdentity.AddRange(symmOps);
            foreach (var (M, t) in ApplyLattice(withIdentity, latt))
                expanded.Add(FormatOperation(M, t));
            inputKeys.Add(FormatOperation(Identity3(), new double[3]));

            if (!expanded.SetEquals(inputKeys))
            {
                Debug.WriteLine($"[SHELX] ⚠️ LATT {latt} + {symm.Count} SYMM does not reproduce the {inputKeys.Count} operations — writing LATT -1 with all operations");
                return Fallback(parsed, out latt);
            }

            Debug.WriteLine($"[SHELX] {parsed.Count} operations → LATT {latt} + {symm.Count} SYMM");
            return symm;
        }

        private static List<string> Fallback(List<(int[,] M, double[] t, string text)> parsed, out int latt)
        {
            latt = -1;
            var result = new List<string>();
            foreach (var (M, t, text) in parsed)
                if (!(IsIdentity(M) && IsZeroMod1(t))) result.Add(text);
            return result;
        }

        private static bool SameTranslationSet(List<double[]> a, double[][] b)
        {
            if (a.Count != b.Length) return false;
            foreach (var v in b)
            {
                bool found = false;
                foreach (var u in a)
                    if (IsZeroMod1(new[] { u[0] - v[0], u[1] - v[1], u[2] - v[2] })) { found = true; break; }
                if (!found) return false;
            }
            return true;
        }

        #endregion

        #region Site multiplicity

        /// <summary>
        /// Parses "x,y,z"-style operations (unparsable entries skipped, duplicates removed).
        /// The identity is always included (first), so the result is never empty.
        /// </summary>
        internal static List<(int[,] M, double[] t)> ParseOperations(IList<string> ops)
        {
            var list = new List<(int[,] M, double[] t)> { (Identity3(), new double[3]) };
            var seen = new HashSet<string>(StringComparer.Ordinal) { FormatOperation(Identity3(), new double[3]) };
            if (ops != null)
            {
                foreach (var op in ops)
                {
                    if (TryParse(op, out var M, out var t) && seen.Add(FormatOperation(M, t)))
                        list.Add((M, t));
                }
            }
            return list;
        }

        /// <summary>
        /// Number of distinct images of the fractional position (x, y, z) under the operations,
        /// compared modulo lattice translations with tolerance <paramref name="tol"/> (fractional units).
        /// Equals the number of operations for a general position and is smaller on a special position.
        /// </summary>
        internal static int SiteMultiplicity(List<(int[,] M, double[] t)> ops, double x, double y, double z, double tol = 1e-3)
        {
            var images = new List<double[]>();
            foreach (var (M, t) in ops)
            {
                var p = new double[3];
                for (int r = 0; r < 3; r++)
                    p[r] = M[r, 0] * x + M[r, 1] * y + M[r, 2] * z + t[r];

                bool duplicate = false;
                foreach (var q in images)
                {
                    bool same = true;
                    for (int r = 0; r < 3 && same; r++)
                    {
                        double d = p[r] - q[r];
                        if (Math.Abs(d - Math.Round(d)) > tol) same = false;
                    }
                    if (same) { duplicate = true; break; }
                }
                if (!duplicate) images.Add(p);
            }
            return Math.Max(1, images.Count);
        }

        #endregion

        #region Helpers

        /// <summary>Parses an "x,y,z"-style operation into an integer matrix and a translation.</summary>
        private static bool TryParse(string text, out int[,] M, out double[] t)
        {
            M = new int[3, 3];
            t = new double[3];
            if (string.IsNullOrWhiteSpace(text)) return false;

            var rs = SymmetryElements.RetriveTransformation(text);
            if (rs.pos1 == null || rs.sign1 == null || rs.pos2 == null || rs.sign2 == null) return false;

            for (int row = 0; row < 3; row++)
            {
                if (rs.pos1[row] >= 0 && rs.pos1[row] < 3 && rs.sign1[row] != 0)
                    M[row, rs.pos1[row]] += rs.sign1[row];
                if (rs.pos2[row] >= 0 && rs.pos2[row] < 3 && rs.sign2[row] != 0)
                    M[row, rs.pos2[row]] += rs.sign2[row];
                t[row] = rs.shift != null ? rs.shift[row] : 0.0;
            }
            return true;
        }

        private static int[,] Identity3() => new int[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

        private static int[,] Negate(int[,] M)
        {
            var R = new int[3, 3];
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    R[r, c] = -M[r, c];
            return R;
        }

        private static bool IsIdentity(int[,] M)
        {
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 3; c++)
                    if (M[r, c] != (r == c ? 1 : 0)) return false;
            return true;
        }

        private static double[] Mod1(double[] t)
        {
            var r = new double[3];
            for (int i = 0; i < 3; i++)
            {
                r[i] = t[i] - Math.Floor(t[i]);
                if (r[i] > 1.0 - Tol) r[i] = 0.0;
            }
            return r;
        }

        private static bool IsZeroMod1(double[] t)
        {
            for (int i = 0; i < 3; i++)
                if (Math.Abs(t[i] - Math.Round(t[i])) > Tol) return false;
            return true;
        }

        /// <summary>"x,y,z"-style text with the translation reduced to [0, 1) as an exact fraction.</summary>
        internal static string FormatOperation(int[,] M, double[] t)
        {
            string[] vars = { "x", "y", "z" };
            var parts = new string[3];
            for (int row = 0; row < 3; row++)
            {
                var sb = new StringBuilder();
                for (int col = 0; col < 3; col++)
                {
                    int v = M[row, col];
                    if (v == 0) continue;
                    if (v < 0) sb.Append('-');
                    else if (sb.Length > 0) sb.Append('+');
                    if (Math.Abs(v) != 1) sb.Append(Math.Abs(v).ToString(CultureInfo.InvariantCulture));
                    sb.Append(vars[col]);
                }

                double tr = t[row] - Math.Floor(t[row]);
                if (tr > 1.0 - 1e-6) tr = 0.0;
                if (tr > 1e-6)
                {
                    if (sb.Length > 0) sb.Append('+');
                    sb.Append(FormatExactFraction(tr));
                }

                parts[row] = sb.Length > 0 ? sb.ToString() : "0";
            }
            return $"{parts[0]},{parts[1]},{parts[2]}";
        }

        /// <summary>Fraction with denominator 2, 3, 4, 6, 8 or 12 when it matches, otherwise decimals.</summary>
        private static string FormatExactFraction(double v)
        {
            foreach (int d in new[] { 2, 3, 4, 6, 8, 12 })
            {
                double num = v * d;
                double rounded = Math.Round(num);
                if (Math.Abs(num - rounded) < 1e-4 * d)
                {
                    int n = (int)rounded;
                    int g = Gcd(n, d);
                    return $"{n / g}/{d / g}";
                }
            }
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static int Gcd(int a, int b)
        {
            a = Math.Abs(a); b = Math.Abs(b);
            while (b != 0) { int r = a % b; a = b; b = r; }
            return a == 0 ? 1 : a;
        }

        #endregion
    }
}
