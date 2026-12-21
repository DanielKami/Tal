// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Structure file parsers: CifDivider.

namespace Tal.Parsers
{
    /// <summary>
    /// Splits a Crystallographic Information File (CIF) into individual data blocks.
    /// Each block starts with a "data_" directive and represents a separate structure
    /// or data set within the file.
    /// </summary>
    public static class CifDivider
    {
        #region Nested Types

        /// <summary>
        /// Represents a single CIF data block extracted from a CIF file.
        /// </summary>
        public class CifBlock
        {
            /// <summary>Gets or sets the name of the data block (without the "data_" prefix).</summary>
            public string Name { get; set; } = "";

            /// <summary>Gets or sets the raw content of the data block.</summary>
            public string RawData { get; set; } = "";
        }

        /// <summary>
        /// Position of one data block inside the file text (no copy of the text).
        /// </summary>
        public readonly struct CifBlockRange
        {
            public CifBlockRange(string name, int start, int length)
            {
                Name = name;
                Start = start;
                Length = length;
            }

            /// <summary>Block name (without the "data_" prefix).</summary>
            public string Name { get; }

            /// <summary>Index of the first character ('d' of "data_") in the file text.</summary>
            public int Start { get; }

            /// <summary>Number of characters up to the next "data_" line or the end of the file.</summary>
            public int Length { get; }
        }

        #endregion

        #region Public Methods

        /// <summary>
        /// Finds the "data_" blocks of a CIF text and returns only their positions, so a file with
        /// hundreds of structures can be listed without copying or parsing them. A line counts as a block
        /// start exactly as in <see cref="Divide"/> (trimmed line starting with "data_").
        /// A text without "data_" gives one block that covers everything.
        /// </summary>
        public static List<CifBlockRange> IndexBlocks(string content, string filePath = "")
        {
            var result = new List<CifBlockRange>();
            if (string.IsNullOrEmpty(content))
                return result;

            int pos = 0;
            int currentStart = -1;
            string currentName = "";

            while (pos < content.Length)
            {
                int lineEnd = content.IndexOf('\n', pos);
                int next = lineEnd < 0 ? content.Length : lineEnd + 1;

                // first non-blank character of the line
                int p = pos;
                while (p < next && (content[p] == ' ' || content[p] == '\t')) p++;

                if (p + 5 <= content.Length && string.CompareOrdinal(content, p, "data_", 0, 5) == 0)
                {
                    if (currentStart >= 0)
                        result.Add(new CifBlockRange(currentName, currentStart, pos - currentStart));

                    currentStart = pos;
                    int nameEnd = lineEnd < 0 ? content.Length : lineEnd;
                    currentName = content.Substring(p + 5, nameEnd - (p + 5)).Trim();
                }

                pos = next;
            }

            if (currentStart >= 0)
                result.Add(new CifBlockRange(currentName, currentStart, content.Length - currentStart));

            if (result.Count == 0)
                result.Add(new CifBlockRange(Path.GetFileNameWithoutExtension(filePath), 0, content.Length));

            return result;
        }

        /// <summary>
        /// Divides the content of a CIF file into individual data blocks.
        /// </summary>
        /// <param name="content">The complete content of the CIF file.</param>
        /// <param name="filePath">Optional file path used to generate a default block name when no "data_" blocks are found.</param>
        /// <returns>A list of CifBlock objects, each representing a separate data block.</returns>
        /// <remarks>
        /// The method searches for lines starting with "data_" to identify block boundaries.
        /// If no "data_" blocks are found, the entire content is treated as a single block.
        /// </remarks>
        public static List<CifBlock> Divide(string content, string filePath = "")
        {
            var blocks = new List<CifBlock>();

            if (string.IsNullOrEmpty(content))
                return blocks;

            // ⭐ Do NOT remove empty lines — keep the file structure
            var lines = content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

            int startIndex = -1;
            string currentName = "";

            for (int i = 0; i < lines.Length; i++)
            {
                string trimmed = lines[i].Trim();
                if (trimmed.StartsWith("data_"))
                {
                    if (startIndex != -1)
                    {
                        // Save the previous block
                        var blockLines = new List<string>();
                        for (int j = startIndex; j < i; j++)
                            blockLines.Add(lines[j]);

                        blocks.Add(new CifBlock
                        {
                            Name = currentName,
                            RawData = string.Join("\n", blockLines)
                        });
                    }
                    startIndex = i;
                    currentName = trimmed.Substring(5).Trim();
                }
            }

            // Save the last block
            if (startIndex != -1 && startIndex < lines.Length)
            {
                var blockLines = new List<string>();
                for (int j = startIndex; j < lines.Length; j++)
                    blockLines.Add(lines[j]);

                blocks.Add(new CifBlock
                {
                    Name = currentName,
                    RawData = string.Join("\n", blockLines)
                });
            }

            // Fallback — no data_
            if (blocks.Count == 0 && !string.IsNullOrEmpty(content))
            {
                blocks.Add(new CifBlock
                {
                    Name = Path.GetFileNameWithoutExtension(filePath),
                    RawData = content
                });
            }

            return blocks;
        }

        #endregion
    }
}