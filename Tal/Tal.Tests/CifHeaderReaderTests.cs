using Tal.Parsers;
using Xunit;

namespace Tal.Tests
{
    /// <summary>Block index and header scan of multi-structure CIF files (lazy listing, 3.8.1).</summary>
    public class CifHeaderReaderTests
    {
        private static string MultiCif(int count)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("data_global\r\n_journal_name_full 'Acta Cryst'\r\n_publ_section_title\r\n;\r\n_cell_length_a 99\r\n;\r\n");
            for (int i = 0; i < count; i++)
            {
                sb.Append($"data_s{i}\r\n_chemical_formula_sum 'C{i + 1} H4 O2'\r\n_space_group_name_H-M_alt 'P 21/c'\r\n");
                sb.Append("_space_group_IT_number 14\r\n_cell_length_a 7.123(3)\r\n_cell_length_b\r\n 9.5\r\n_cell_angle_beta 101.25(2)\r\n");
                sb.Append("loop_\r\n_atom_site_label\r\n_atom_site_fract_x\r\n_atom_site_fract_y\r\n_atom_site_fract_z\r\nC1 0.1 0.2 0.3\r\n");
                sb.Append("_diffrn_ambient_temperature 100(2)\r\n");
            }
            return sb.ToString();
        }

        [Fact]
        public void IndexBlocks_SameBlocksAsDivide()
        {
            string text = MultiCif(50);
            var ranges = CifDivider.IndexBlocks(text);
            var blocks = CifDivider.Divide(text);
            Assert.Equal(51, ranges.Count);
            Assert.Equal(blocks.Select(b => b.Name), ranges.Select(r => r.Name));
            Assert.StartsWith("data_s7", text.Substring(ranges[8].Start, ranges[8].Length));
        }

        [Fact]
        public void Header_ReadsCellGroupFormula_SkipsTextFields()
        {
            string text = MultiCif(3);
            var ranges = CifDivider.IndexBlocks(text);

            var global = CifHeaderReader.Read(text, ranges[0].Start, ranges[0].Length);
            Assert.False(global.HasAtomSites);
            Assert.Equal(0f, global.A);                  // the value inside ; … ; is text, not a cell

            var h = CifHeaderReader.Read(text, ranges[2].Start, ranges[2].Length);
            Assert.True(h.HasAtomSites);
            Assert.Equal("C2 H4 O2", h.Formula);
            Assert.Equal("P 21/c", h.SpaceGroupName);
            Assert.Equal(14, h.SpaceGroupNumber);
            Assert.Equal(7.123f, h.A, 3);
            Assert.Equal(9.5f, h.B, 3);                  // value on the next line
            Assert.Equal(101.25f, h.Beta, 3);
            Assert.Equal(100f, h.Temperature, 3);        // single item after a loop
        }

        [Fact]
        public void IndexBlocks_NoDataLine_OneBlock()
        {
            var r = CifDivider.IndexBlocks("_cell_length_a 5\n", "dir/foo.cif");
            Assert.Single(r);
            Assert.Equal("foo", r[0].Name);
        }
    }
}
