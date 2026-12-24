// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Cavity detection / analysis module: DisorderModel.
// A structure with positional disorder is treated as a mixture of ordered configurations. Each
// configuration contains the atoms without a disorder group and one group of every independent
// disorder assembly; its weight is the product of the group occupancies. The cavity analysis is run
// for each configuration (VoxelScanner skips the atoms of the other groups) and the results are
// combined according to the weights (DisorderAnalysis).

using System.Globalization;
using System.Numerics;

namespace Tal.Cavity
{
    /// <summary>One ordered configuration of a disordered structure.</summary>
    public sealed class DisorderConfiguration
    {
        /// <summary>1-based number of the configuration.</summary>
        public int Index;
        /// <summary>Groups contained, e.g. "A1+B2" ("*1" when the assemblies were merged).</summary>
        public string Label = "";
        public double Weight;
        /// <summary>Keys (assembly + group) of the disorder groups present in this configuration.</summary>
        public HashSet<string> Keys = new HashSet<string>();
        /// <summary>Number of atoms of the asymmetric unit in this configuration.</summary>
        public int AtomsInAsymmetricUnit;
    }

    /// <summary>Configurations of a disordered structure and the atom filter used during a configuration run.</summary>
    public static class DisorderModel
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>Configuration whose atoms are used by the cavity analysis; null = every site occupied (default).</summary>
        public static DisorderConfiguration? Active { get; private set; }
        private static bool _activeMerged;

        public static void SetActive(DisorderConfiguration? c, bool assembliesMerged)
        {
            Active = c;
            _activeMerged = assembliesMerged;
        }

        /// <summary>Assembly label of an atom ("" when not given).</summary>
        private static string Asm(string? a) => string.IsNullOrWhiteSpace(a) || a == "." || a == "?" ? "" : a.Trim();

        private static string Key(string? assembly, int group, bool merged) =>
            (merged ? "*" : (Asm(assembly).Length == 0 ? "_" : Asm(assembly))) + group.ToString(Inv);

        /// <summary>True when the atom belongs to a disorder group that is not part of the active configuration.</summary>
        public static bool IsExcluded(int disorderGroup, string? assembly)
        {
            var c = Active;
            if (c == null || disorderGroup == 0) return false;
            return !c.Keys.Contains(Key(assembly, disorderGroup, _activeMerged));
        }

        /// <summary>Result of <see cref="Build"/>.</summary>
        public sealed class Model
        {
            public List<DisorderConfiguration> Configurations = new List<DisorderConfiguration>();
            public bool AssembliesMerged;
            public List<string> Notes = new List<string>();
            public int DisorderedAtoms;
            public bool HasDisorder => Configurations.Count > 1;
        }

        /// <summary>
        /// Builds the configurations from the asymmetric unit:
        /// atoms with group 0 are common; groups are collected per assembly; an assembly with a single group is
        /// not an alternative (Olex2/SHELXL write PART -1 / PART 1 of one site with different assembly letters),
        /// so in that case all assemblies are merged and the groups are distinguished by their number;
        /// the weight of a group is the median occupancy of its atoms; occupancies summing to less than 1 add a
        /// configuration without the atoms of that assembly (vacancy); configurations are the product over the
        /// assemblies. A negative group (PART -n) with an atom on a symmetry element is reported (not handled).
        /// </summary>
        public static Model Build(Molecule m)
        {
            var res = new Model();
            if (m?.AsymmetricPart == null || m.AsymmetricPart.Count == 0) return res;

            var groups = new SortedDictionary<string, SortedDictionary<int, List<int>>>(StringComparer.Ordinal);
            for (int i = 0; i < m.AsymmetricPart.Count; i++)
            {
                var a = m.AsymmetricPart[i];
                if (a.disorder_group == 0) continue;
                string asm = Asm(a.disorder_assembly);
                if (asm.Length == 0) asm = "_";
                if (!groups.TryGetValue(asm, out var g)) groups[asm] = g = new SortedDictionary<int, List<int>>();
                if (!g.TryGetValue(a.disorder_group, out var list)) g[a.disorder_group] = list = new List<int>();
                list.Add(i);
                res.DisorderedAtoms++;
            }
            if (groups.Count == 0)
            {
                res.Configurations.Add(new DisorderConfiguration { Index = 1, Label = "ordered", Weight = 1, AtomsInAsymmetricUnit = m.AsymmetricPart.Count });
                return res;
            }

            if (groups.Count > 1 && groups.Values.Any(g => g.Count < 2))
            {
                res.AssembliesMerged = true;
                res.Notes.Add("assemblies " + string.Join(", ", groups.Keys) + " contain single groups: merged into one disorder site");
                var merged = new SortedDictionary<int, List<int>>();
                foreach (var g in groups.Values)
                    foreach (var kv in g)
                    {
                        if (!merged.TryGetValue(kv.Key, out var l)) merged[kv.Key] = l = new List<int>();
                        l.AddRange(kv.Value);
                    }
                groups = new SortedDictionary<string, SortedDictionary<int, List<int>>>(StringComparer.Ordinal) { ["*"] = merged };
            }

            var choices = new List<List<(string label, double w, string? key)>>();
            foreach (var kv in groups)
            {
                string asmName = kv.Key;
                var opts = new List<(string, double, string?)>();
                foreach (var g in kv.Value)
                {
                    var occ = g.Value.Select(i => (double)m.AsymmetricPart[i].occupancy).OrderBy(x => x).ToList();
                    double w = occ.Count % 2 == 1 ? occ[occ.Count / 2] : 0.5 * (occ[occ.Count / 2 - 1] + occ[occ.Count / 2]);
                    string key = (res.AssembliesMerged ? "*" : asmName) + g.Key.ToString(Inv);
                    string shown = (res.AssembliesMerged ? "" : (asmName == "_" ? "" : asmName)) + g.Key.ToString(Inv);
                    opts.Add((shown, w, key));
                    if (g.Key < 0 && g.Value.Any(i => OnSymmetryElement(m, m.AsymmetricPart[i])))
                        res.Notes.Add(F("group {0}: atoms on a symmetry element (PART −n); the symmetry copies overlap and are not separated", shown));
                }
                double tot = opts.Sum(o => o.Item2);
                if (tot < 0.99)
                {
                    opts.Add(((asmName == "_" || asmName == "*" ? "" : asmName) + "vacant", 1 - tot, null));
                    res.Notes.Add(F("site {0}: group occupancies sum to {1:F3}; configuration without these atoms added ({2:F3})", asmName, tot, 1 - tot));
                }
                else if (tot > 1.01)
                {
                    res.Notes.Add(F("site {0}: group occupancies sum to {1:F3}; normalised", asmName, tot));
                    for (int i = 0; i < opts.Count; i++) opts[i] = (opts[i].Item1, opts[i].Item2 / tot, opts[i].Item3);
                }
                choices.Add(opts);
            }

            int common = m.AsymmetricPart.Count(a => a.disorder_group == 0);
            int index = 0;
            foreach (var combo in Product(choices))
            {
                var c = new DisorderConfiguration { Index = ++index, Weight = 1 };
                var labels = new List<string>();
                foreach (var (label, w, key) in combo)
                {
                    c.Weight *= w;
                    labels.Add(label);
                    if (key != null) c.Keys.Add(key);
                }
                c.Label = string.Join("+", labels);
                c.AtomsInAsymmetricUnit = common + m.AsymmetricPart.Count(a => a.disorder_group != 0 &&
                    c.Keys.Contains(Key(a.disorder_assembly, a.disorder_group, res.AssembliesMerged)));
                res.Configurations.Add(c);
            }
            return res;
        }

        private static IEnumerable<List<T>> Product<T>(List<List<T>> sets)
        {
            IEnumerable<List<T>> acc = new[] { new List<T>() };
            foreach (var s in sets)
                acc = acc.SelectMany(prefix => s.Select(x => new List<T>(prefix) { x }));
            return acc;
        }

        /// <summary>True when the atom lies within 0.5 Å of one of its own symmetry images.</summary>
        private static bool OnSymmetryElement(Molecule m, Molecule.AtomSimple a)
        {
            var ops = m.SymmetryOperations;
            if (ops == null || ops.Count < 2) return false;
            var x = new Vector3(a.x, a.y, a.z);
            var probe = new Vector3(0.1234f, 0.4567f, 0.7891f);
            var U = Microsoft.Xna.Framework.Matrix.Transpose(m.FractionaltoCarttesianMatrix(0, 0, 0));
            foreach (var op in ops)
            {
                if ((Apply(op, probe) - probe).Length() < 1e-4f) continue;   // identity
                var d = Apply(op, x) - x;
                var df = new Microsoft.Xna.Framework.Vector3(d.X - MathF.Round(d.X), d.Y - MathF.Round(d.Y), d.Z - MathF.Round(d.Z));
                if (Microsoft.Xna.Framework.Vector3.Transform(df, U).Length() < 0.5f) return true;
            }
            return false;
        }

        private static Vector3 Apply(SymmetryElements.ReadSymm op, Vector3 v)
        {
            float[] p = { v.X, v.Y, v.Z };
            float Axis(int k)
            {
                float r = op.shift != null && op.shift.Length > k ? op.shift[k] : 0f;
                if (op.pos1 != null && op.pos1[k] >= 0 && op.pos1[k] < 3 && op.sign1[k] != 0) r += op.sign1[k] * p[op.pos1[k]];
                if (op.pos2 != null && op.pos2[k] >= 0 && op.pos2[k] < 3 && op.sign2[k] != 0) r += op.sign2[k] * p[op.pos2[k]];
                return r;
            }
            return new Vector3(Axis(0), Axis(1), Axis(2));
        }

        /// <summary>Short description of the configurations for the report headers.</summary>
        public static List<string> Describe(Model model)
        {
            var lines = new List<string>();
            if (!model.HasDisorder) { lines.Add("no disorder groups: ordered structure"); return lines; }
            lines.Add(F("{0} disordered atoms in the asymmetric unit, {1} configurations:", model.DisorderedAtoms, model.Configurations.Count));
            foreach (var c in model.Configurations)
                lines.Add(F("  conf{0}  groups {1,-10} weight {2:F4}  atoms (asym. unit) {3}", c.Index, c.Label, c.Weight, c.AtomsInAsymmetricUnit));
            foreach (var n in model.Notes) lines.Add("  note: " + n);
            return lines;
        }

        private static string F(string f, params object[] a) => string.Format(Inv, f, a);
    }
}
