// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Database module: Crystallography Open Database (COD) search and CIF download.

using System.Globalization;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace Tal.Database
{
    /// <summary>One entry of a COD search (fields of the COD "data" table).</summary>
    public sealed class CodEntry
    {
        public string Id = "";
        public string Formula = "";
        public string Name = "";
        public string SpaceGroup = "";
        public string Cell = "";
        public double Volume;
        public string Year = "";
        public string Journal = "";
        public string Authors = "";
        public string Title = "";
        public string Doi = "";
    }

    public sealed class CodQuery
    {
        public string Text = "";
        public string Formula = "";
        public List<string> Elements = new List<string>();
        public bool OnlyTheseElements;
        public string SpaceGroup = "";

        public bool IsEmpty => Text.Trim().Length == 0 && Formula.Trim().Length == 0 && Elements.Count == 0 && SpaceGroup.Trim().Length == 0;
    }

    /// <summary>
    /// Client of the COD REST interface: https://www.crystallography.net/cod/result (search, format=json / count)
    /// and https://www.crystallography.net/cod/&lt;ID&gt;.cif (download). The COD is open access (public domain data).
    /// </summary>
    public static class CodClient
    {
        public const string BaseUrl = "https://www.crystallography.net/cod/";
        public const int MaxResults = 1000;

        private static readonly Lazy<HttpClient> Http = new Lazy<HttpClient>(() =>
        {
            var c = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            c.DefaultRequestHeaders.UserAgent.ParseAdd("TAL/" + Flags.VERSION + " (crystallography viewer)");
            return c;
        });

        /// <summary>Folder for downloaded CIFs: %LocalAppData%\Tal\COD (next to RecentFiles.json).</summary>
        public static string DownloadFolder
        {
            get
            {
                string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tal", "COD");
                Directory.CreateDirectory(dir);
                return dir;
            }
        }

        /// <summary>A COD ID is a 7-digit number (optionally written with "COD" in front).</summary>
        public static bool TryParseId(string text, out string id)
        {
            string s = (text ?? "").Trim();
            if (s.StartsWith("COD", StringComparison.OrdinalIgnoreCase)) s = s.Substring(3).Trim(' ', ':', '-', '#');
            id = s;
            return s.Length == 7 && s.All(char.IsDigit);
        }

        private static string BuildQuery(CodQuery q, string format)
        {
            var parts = new List<string> { "format=" + format };
            void Add(string key, string value)
            {
                if (!string.IsNullOrWhiteSpace(value)) parts.Add(key + "=" + Uri.EscapeDataString(value.Trim()));
            }
            Add("text", q.Text);
            Add("formula", NormalizeFormula(q.Formula));
            Add("spacegroup", q.SpaceGroup);
            for (int i = 0; i < q.Elements.Count && i < 8; i++) Add("el" + (i + 1), q.Elements[i]);
            if (q.OnlyTheseElements && q.Elements.Count > 0)
            {
                Add("strictmin", q.Elements.Count.ToString(CultureInfo.InvariantCulture));
                Add("strictmax", q.Elements.Count.ToString(CultureInfo.InvariantCulture));
            }
            return BaseUrl + "result?" + string.Join("&", parts);
        }

        /// <summary>
        /// "C8H10N4O2", "C8 H10 N4 O2" or "o2 n4 c8 h10" → "C8 H10 N4 O2": element symbols with counts in Hill
        /// order (C, H, then alphabetical; alphabetical without C), separated by spaces, as COD stores formulas.
        /// </summary>
        public static string NormalizeFormula(string formula)
        {
            if (string.IsNullOrWhiteSpace(formula)) return "";
            var tokens = new List<(string El, string N)>();
            if (formula.Trim().Contains(' '))
            {
                foreach (string t in formula.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    var m = System.Text.RegularExpressions.Regex.Match(t, @"^([A-Za-z]{1,2})([0-9.]*)$");
                    if (!m.Success) return formula.Trim();
                    string el = m.Groups[1].Value;
                    tokens.Add((char.ToUpperInvariant(el[0]) + el.Substring(1).ToLowerInvariant(), m.Groups[2].Value));
                }
            }
            else
            {
                foreach (System.Text.RegularExpressions.Match m in
                         System.Text.RegularExpressions.Regex.Matches(formula.Trim(), @"([A-Z][a-z]?)([0-9.]*)"))
                    tokens.Add((m.Groups[1].Value, m.Groups[2].Value));
                if (tokens.Count == 0) return formula.Trim();
            }

            bool hasC = tokens.Any(t => t.El == "C");
            var ordered = tokens
                .OrderBy(t => hasC && t.El == "C" ? 0 : hasC && t.El == "H" ? 1 : 2)
                .ThenBy(t => t.El, StringComparer.Ordinal);
            return string.Join(" ", ordered.Select(t => t.N == "1" ? t.El : t.El + t.N));
        }

        public static async Task<int> CountAsync(CodQuery q, CancellationToken token)
        {
            string text = await Http.Value.GetStringAsync(BuildQuery(q, "count"), token).ConfigureAwait(false);
            var digits = new string(text.Trim().TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : -1;
        }

        public static async Task<List<CodEntry>> SearchAsync(CodQuery q, CancellationToken token)
        {
            string json = await Http.Value.GetStringAsync(BuildQuery(q, "json"), token).ConfigureAwait(false);
            var list = new List<CodEntry>();
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Array) return list;

            foreach (var e in root.EnumerateArray())
            {
                if (e.ValueKind != JsonValueKind.Object) continue;
                string Get(string name) => e.TryGetProperty(name, out var v) ? ValueText(v) : "";
                double Num(string name) => double.TryParse(Get(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double d) ? d : double.NaN;

                var entry = new CodEntry
                {
                    Id = Get("file"),
                    Formula = Get("formula").Trim().Trim('-').Trim(),
                    Name = FirstNonEmpty(Get("chemname"), Get("commonname"), Get("mineral")),
                    SpaceGroup = Get("sg"),
                    Year = Get("year"),
                    Journal = Get("journal"),
                    Authors = Get("authors"),
                    Title = Get("title"),
                    Doi = Get("doi")
                };
                double a = Num("a"), b = Num("b"), c = Num("c"), al = Num("alpha"), be = Num("beta"), ga = Num("gamma");
                if (!double.IsNaN(a) && !double.IsNaN(b) && !double.IsNaN(c))
                    entry.Cell = string.Format(CultureInfo.InvariantCulture, "{0:0.###} {1:0.###} {2:0.###}  {3:0.##} {4:0.##} {5:0.##}", a, b, c, al, be, ga);
                entry.Volume = Num("vol");
                if (entry.Id.Length > 0) list.Add(entry);
            }
            return list;
        }

        private static string ValueText(JsonElement v) => v.ValueKind switch
        {
            JsonValueKind.String => v.GetString() ?? "",
            JsonValueKind.Number => v.GetRawText(),
            JsonValueKind.True => "1",
            JsonValueKind.False => "0",
            _ => ""
        };

        private static string FirstNonEmpty(params string[] s) => s.FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? "";

        /// <summary>Downloads &lt;ID&gt;.cif into <see cref="DownloadFolder"/> and returns the path.</summary>
        public static async Task<string> DownloadCifAsync(string id, CancellationToken token)
        {
            if (!TryParseId(id, out string clean))
                throw new ArgumentException("A COD ID has 7 digits, e.g. 1000000.");

            using var resp = await Http.Value.GetAsync(BaseUrl + clean + ".cif", token).ConfigureAwait(false);
            if (resp.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidOperationException($"COD entry {clean} does not exist.");
            resp.EnsureSuccessStatusCode();
            string text = await resp.Content.ReadAsStringAsync(token).ConfigureAwait(false);
            if (!text.Contains("data_"))
                throw new InvalidOperationException($"The answer for COD {clean} is not a CIF file.");

            string path = Path.Combine(DownloadFolder, clean + ".cif");
            await File.WriteAllTextAsync(path, text, token).ConfigureAwait(false);
            return path;
        }
    }
}
