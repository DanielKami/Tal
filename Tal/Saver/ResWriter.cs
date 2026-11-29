// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Structure / image export: ResWriter.

using System.Globalization;
using System.Text;
using Tal.Saver;

namespace Tal
{
    public static class ResWriter
    {
        public static bool Write(StructureData s, string path)
        {
            if (s == null || s.Atoms == null || s.Atoms.Count == 0)
                return false;

            var sb = new StringBuilder();
            var inv = CultureInfo.InvariantCulture;

            // ── TITL ──────────────────────────────────────────────
            string title = string.IsNullOrWhiteSpace(s.Name) ? "TAL_structure" : s.Name;
            sb.AppendLine($"TITL {title}");

            // ── Symmetry: full operation list (also needed for UNIT and site multiplicities) ──
            var ops = SymmetryHelper.GetOperationStrings(s);
            var parsedOps = ShelxSymmetry.ParseOperations(ops);
            int nOps = parsedOps.Count;

            // ── CELL / ZERR ────────────────────────────────────────
            // ZERR starts with Z (formula units per cell). Until 3.7.6 the atom count was written there.
            // Z from the source file when known; otherwise the number of general positions (Z' = 1).
            float wavelength = 0.71073f; // Mo default – can be made a parameter later
            sb.AppendLine(string.Format(inv,
                "CELL {0:F5} {1:F4} {2:F4} {3:F4} {4:F3} {5:F3} {6:F3}",
                wavelength, s.a, s.b, s.c, s.alpha, s.beta, s.gamma));

            double z = s.FormulaUnitsZ > 0.01f ? s.FormulaUnitsZ : nOps;
            sb.AppendLine(string.Format(inv,
                "ZERR {0} {1:F4} {2:F4} {3:F4} {4:F3} {5:F3} {6:F3}",
                MathHelperTal.FormatCount(z),
                s.a_Error > 0 ? s.a_Error : 0.0001f,
                s.b_Error > 0 ? s.b_Error : 0.0001f,
                s.c_Error > 0 ? s.c_Error : 0.0001f,
                s.alpha_Error > 0 ? s.alpha_Error : 0.01f,
                s.beta_Error > 0 ? s.beta_Error : 0.01f,
                s.gamma_Error > 0 ? s.gamma_Error : 0.01f));

            // ── LATT + SYMM ────────────────────────────────────────
            // SHELX: |LATT| = lattice type (1 P, 2 I, 3 R obverse, 4 F, 5 A, 6 B, 7 C), LATT > 0 =
            // centrosymmetric with the inversion centre at the origin. SHELX adds the identity, the
            // inversion images and the centring translations itself, so SYMM lists only the rest.
            // (Until 3.7.6: always LATT ±1 with every operation, so a centrosymmetric or centred
            // structure had its inversion images / centring translations listed twice or as SYMM.)
            var symmCards = ShelxSymmetry.Reduce(ops, out int latt);

            sb.AppendLine("LATT " + latt.ToString(inv));
            foreach (var op in symmCards)
                sb.AppendLine($"SYMM {op}");

            // ── Occupancies and cell contents ──────────────────────
            // SHELX site occupation factor (sof) = chemical occupancy × m / N, where m is the number of
            // images of the site in the cell and N the number of general positions (sof = 0.5 for a fully
            // occupied atom on a 2-fold site in a centrosymmetric group, etc.).
            // Structures read from .res/.ins already store the SHELX sof; others (CIF, ...) store the
            // chemical occupancy. Cell contents per atom = chemical occupancy × m.
            bool shelxOccupancies = IsShelxSource(s);
            int n = s.Atoms.Count;
            var sof = new double[n];
            var cellContent = new double[n];
            for (int i = 0; i < n; i++)
            {
                var a = s.Atoms[i];
                int m = ShelxSymmetry.SiteMultiplicity(parsedOps, a.X, a.Y, a.Z);
                double occ = a.Occupancy;

                if (occ > 1.0001)
                {
                    // free-variable reference from a SHELX file (e.g. 21.000 read as 11): keep as it was
                    sof[i] = occ;
                    cellContent[i] = m;
                    continue;
                }
                if (occ <= 0.0001) occ = 1.0;   // missing occupancy → fully occupied

                double chemical = shelxOccupancies ? Math.Min(1.0, occ * nOps / m) : occ;
                sof[i] = shelxOccupancies ? occ : chemical * m / nOps;
                cellContent[i] = chemical * m;
            }

            // ── SFAC / UNIT ────────────────────────────────────────
            // UNIT = number of atoms of each element in the unit cell (until 3.7.6: the count in the
            // asymmetric unit).
            var elements = s.Atoms
                .Select(a => string.IsNullOrEmpty(a.Symbol) ? "C" : a.Symbol)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            sb.Append("SFAC");
            foreach (var el in elements)
                sb.Append(" ").Append(el);
            sb.AppendLine();

            sb.Append("UNIT");
            foreach (var el in elements)
            {
                double count = 0;
                for (int i = 0; i < n; i++)
                {
                    string sym = string.IsNullOrEmpty(s.Atoms[i].Symbol) ? "C" : s.Atoms[i].Symbol;
                    if (string.Equals(sym, el, StringComparison.OrdinalIgnoreCase))
                        count += cellContent[i];
                }
                sb.Append(" ").Append(MathHelperTal.FormatCount(count));
            }
            sb.AppendLine();

            // ── Atom names (SHELXL: at most 4 characters, starting with a letter, unique) ──
            var labels = MakeShelxLabels(s.Atoms, out var renamed);
            for (int i = 0; i < renamed.Count; i += 6)
                sb.AppendLine("REM renamed for SHELXL (max 4 characters): " + string.Join(", ", renamed.Skip(i).Take(6)));

            sb.AppendLine("FVAR 1.00000");

            // ── Atoms ──────────────────────────────────────────────
            var sfacMap = elements
                .Select((e, i) => (e, idx: i + 1))
                .ToDictionary(x => x.e, x => x.idx, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < n; i++)
            {
                var a = s.Atoms[i];
                string label = labels[i];
                int type = sfacMap.TryGetValue(string.IsNullOrEmpty(a.Symbol) ? "C" : a.Symbol, out int t) ? t : 1;

                // occupancy as a fixed value: 10 + sof (11.00000 = fully occupied general position)
                double occField = 10.0 + sof[i];

                if (string.Equals(a.AdpType, "Uani", StringComparison.OrdinalIgnoreCase) &&
                    (Math.Abs(a.U11) > 1e-6 || Math.Abs(a.U22) > 1e-6))
                {
                    // anisotropic (continued on a second line with '=')
                    sb.AppendLine(string.Format(inv,
                        "{0,-6} {1} {2,9:F5} {3,9:F5} {4,9:F5} {5,8:F5} {6,7:F4} =",
                        label, type, a.X, a.Y, a.Z, occField, a.U11));
                    sb.AppendLine(string.Format(inv,
                        "            {0,7:F4} {1,7:F4} {2,7:F4} {3,7:F4} {4,7:F4}",
                        a.U22, a.U33, a.U23, a.U13, a.U12));
                }
                else
                {
                    // isotropic
                    float uiso = a.iso > 0 ? a.iso : 0.05f;
                    sb.AppendLine(string.Format(inv,
                        "{0,-6} {1} {2,9:F5} {3,9:F5} {4,9:F5} {5,8:F5} {6,7:F4}",
                        label, type, a.X, a.Y, a.Z, occField, uiso));
                }
            }

            sb.AppendLine("HKLF 4");
            sb.AppendLine("END");

            File.WriteAllText(path, sb.ToString(), Encoding.ASCII);
            return true;
        }

        /// <summary>True when the structure was read from a SHELX .res/.ins file (occupancies are SHELX sof).</summary>
        private static bool IsShelxSource(StructureData s)
        {
            string src = !string.IsNullOrEmpty(s.FilePath) ? s.FilePath : s.SourceFileName;
            if (string.IsNullOrEmpty(src)) return false;
            string ext = Path.GetExtension(src);
            return ext.Equals(".res", StringComparison.OrdinalIgnoreCase) ||
                   ext.Equals(".ins", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// SHELXL atom names: at most 4 characters, letters and digits only, starting with a letter,
        /// unique (case-insensitive). Names that already qualify are kept; the others become the element
        /// symbol + the first free number that fits (e.g. C10AB → C3 when C1 and C2 are taken). <paramref name="renamed"/> lists
        /// "old->new" for the REM lines.
        /// </summary>
        internal static List<string> MakeShelxLabels(IList<SimpleAtom> atoms, out List<string> renamed)
        {
            var result = new string[atoms.Count];
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            renamed = new List<string>();

            // pass 1: keep valid, unique names
            for (int i = 0; i < atoms.Count; i++)
            {
                string name = atoms[i].Name ?? "";
                string clean = new string(name.Where(char.IsLetterOrDigit).ToArray());
                if (clean.Length >= 1 && clean.Length <= 4 && char.IsLetter(clean[0]) &&
                    clean.All(ch => ch < 128) && clean == name && used.Add(clean))
                    result[i] = clean;
            }

            // pass 2: generate the rest
            for (int i = 0; i < atoms.Count; i++)
            {
                if (result[i] != null) continue;
                string sym = new string((atoms[i].Symbol ?? "").Where(ch => ch < 128 && char.IsLetter(ch)).ToArray());
                if (sym.Length == 0) sym = "X";
                if (sym.Length > 2) sym = sym.Substring(0, 2);

                string label = null;
                for (int k = 1; label == null && k < 10000; k++)
                {
                    string cand = sym + k.ToString(CultureInfo.InvariantCulture);
                    if (cand.Length > 4) break;
                    if (used.Add(cand)) label = cand;
                }
                if (label == null)
                {
                    // more than 99/999 atoms of one element: symbol letter + base-36 counter
                    const string digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ";
                    for (int k = 0; label == null; k++)
                    {
                        int v = k;
                        var tail = new StringBuilder();
                        do { tail.Insert(0, digits[v % 36]); v /= 36; } while (v > 0);
                        string cand = sym.Substring(0, 1) + tail.ToString().PadLeft(3, '0');
                        if (cand.Length > 4) { cand = "X" + k.ToString(CultureInfo.InvariantCulture); }
                        if (used.Add(cand)) label = cand;
                    }
                }

                result[i] = label;
                string old = string.IsNullOrEmpty(atoms[i].Name) ? "(no name)" : atoms[i].Name;
                renamed.Add(old + "->" + label);
            }

            return result.ToList();
        }
    }
}