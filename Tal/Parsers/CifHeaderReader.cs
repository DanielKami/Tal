// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Structure file parsers: quick header scan of one CIF data block (no atom list, no symmetry).

using System.Globalization;

namespace Tal.Parsers
{
    /// <summary>
    /// The few items of a CIF data block that the Structures list shows before the structure is read:
    /// cell, space group, formula, names, temperature, R1 and whether the block has atom sites at all.
    /// </summary>
    public sealed class CifHeader
    {
        public float A, B, C, Alpha, Beta, Gamma, Volume;
        public int SpaceGroupNumber;
        public string SpaceGroupName = "";
        public string SpaceGroupHall = "";
        public string Formula = "";
        public string ChemicalName = "";
        public string CcdcCode = "";
        public float Temperature;
        public float RFactor;
        /// <summary>True when the block has an atom_site loop with coordinates.</summary>
        public bool HasAtomSites;
    }

    /// <summary>
    /// Reads the single-valued items of one CIF data block in one pass over its lines, without
    /// building any atom or symmetry list. Loops (except for noticing _atom_site coordinates) and
    /// semicolon text fields are skipped. Used to list the blocks of a large multi-CIF instantly;
    /// the full <see cref="CifParser"/> runs only when a structure is opened.
    /// </summary>
    public static class CifHeaderReader
    {
        public static CifHeader Read(string content, int start, int length)
        {
            var h = new CifHeader();
            if (string.IsNullOrEmpty(content) || length <= 0) return h;

            int end = Math.Min(content.Length, start + length);
            int pos = Math.Max(0, start);

            bool inText = false;          // inside ; ... ; text field
            bool inLoopHeader = false;    // after loop_, while the lines are _tags
            string pendingTag = null;     // tag whose value is on the next line

            while (pos < end)
            {
                int lineEnd = content.IndexOf('\n', pos, end - pos);
                int next = lineEnd < 0 ? end : lineEnd + 1;
                string line = content.Substring(pos, (lineEnd < 0 ? end : lineEnd) - pos).TrimEnd('\r');
                pos = next;

                if (line.StartsWith(";"))
                {
                    inText = !inText;
                    pendingTag = null;
                    continue;
                }
                if (inText) continue;

                string t = line.Trim();
                if (t.Length == 0 || t[0] == '#') continue;

                if (t.StartsWith("loop_", StringComparison.OrdinalIgnoreCase))
                {
                    inLoopHeader = true;
                    pendingTag = null;
                    continue;
                }

                if (t[0] == '_')
                {
                    SplitTag(t, out string tag, out string value);

                    if (inLoopHeader)
                    {
                        if (tag == "_atom_site_fract_x" || tag == "_atom_site_cartn_x")
                            h.HasAtomSites = true;
                        continue;
                    }

                    if (tag == "_atom_site_fract_x" || tag == "_atom_site_cartn_x")
                        h.HasAtomSites = true;   // single-atom block written without loop_

                    if (value.Length == 0)
                        pendingTag = tag;
                    else
                        Assign(h, tag, value);
                    continue;
                }

                // a data line
                inLoopHeader = false;
                if (pendingTag != null)
                {
                    Assign(h, pendingTag, t);
                    pendingTag = null;
                }
            }

            return h;
        }

        private static void SplitTag(string line, out string tag, out string value)
        {
            int i = 0;
            while (i < line.Length && !char.IsWhiteSpace(line[i])) i++;
            tag = line.Substring(0, i).ToLowerInvariant();
            value = i < line.Length ? line.Substring(i).Trim() : "";
        }

        private static void Assign(CifHeader h, string tag, string raw)
        {
            string v = Unquote(raw);
            if (v == "?" || v == ".") return;

            switch (tag)
            {
                case "_cell_length_a": h.A = Number(v); break;
                case "_cell_length_b": h.B = Number(v); break;
                case "_cell_length_c": h.C = Number(v); break;
                case "_cell_angle_alpha": h.Alpha = Number(v); break;
                case "_cell_angle_beta": h.Beta = Number(v); break;
                case "_cell_angle_gamma": h.Gamma = Number(v); break;
                case "_cell_volume": h.Volume = Number(v); break;

                case "_space_group_it_number":
                case "_symmetry_int_tables_number":
                    if (h.SpaceGroupNumber == 0) h.SpaceGroupNumber = (int)Number(v);
                    break;

                case "_space_group_name_h-m_alt":
                case "_symmetry_space_group_name_h-m":
                    if (h.SpaceGroupName.Length == 0) h.SpaceGroupName = v;
                    break;

                case "_space_group_name_hall":
                case "_symmetry_space_group_name_hall":
                    if (h.SpaceGroupHall.Length == 0) h.SpaceGroupHall = v;
                    break;

                case "_chemical_formula_sum": h.Formula = v; break;
                case "_chemical_name_common": h.ChemicalName = v; break;
                case "_chemical_name_systematic":
                    if (h.ChemicalName.Length == 0) h.ChemicalName = v;
                    break;
                case "_database_code_depnum_ccdc_archive": h.CcdcCode = v; break;

                case "_diffrn_ambient_temperature":
                case "_cell_measurement_temperature":
                    if (h.Temperature == 0f) h.Temperature = Number(v);
                    break;

                case "_refine_ls_r_factor_gt":
                case "_refine_ls_r_factor_obs":
                    if (h.RFactor == 0f) h.RFactor = Number(v);
                    break;
            }
        }

        private static string Unquote(string v)
        {
            v = v.Trim();
            if (v.Length >= 2 && (v[0] == '\'' || v[0] == '"') && v[v.Length - 1] == v[0])
                return v.Substring(1, v.Length - 2).Trim();
            return v;
        }

        /// <summary>"10.123(4)" → 10.123; unparsable → 0.</summary>
        private static float Number(string v)
        {
            int p = v.IndexOf('(');
            if (p >= 0) v = v.Substring(0, p);
            return float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) ? f : 0f;
        }
    }
}
