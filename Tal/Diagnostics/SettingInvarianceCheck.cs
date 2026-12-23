// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Setting-invariance check: a structure is transformed to another setting of its space group
// with TAL's SpaceGroupTransformer (e.g. P2₁/c → P2₁/n) and every setting-independent quantity
// is compared: cell volume, void volume and N_void (V ≥ MinVoidVolume) of a periodic flood fill,
// σ_k of the ADPs, the ADP projection on the nearest-neighbour vector and the round trip back.
// The evaluator is independent of the cavity detector; it expands the asymmetric unit with the
// symmetry-operation strings stored in the structure, so it also checks that the operations
// written by the transformer match the transformed coordinates.
// No WinForms / MonoGame drawing dependency: used by Window → Setting Invariance Test and by
// Tal.Tests (SettingInvarianceTests).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Tal.Calculate;
using Tal.Saver;

namespace Tal.Diagnostics
{
    public sealed class InvarianceRow
    {
        public string Quantity = "";
        public string Original = "";
        public string Transformed = "";
        /// <summary>Relative or absolute deviation shown in the table.</summary>
        public string Deviation = "";
        /// <summary>null = information only (not judged).</summary>
        public bool? Pass;
        public string Note = "";
    }

    public sealed class InvarianceReport
    {
        public bool Success;
        public string Message = "";
        public string StructureName = "";
        public string SourceSetting = "";
        public string TargetSetting = "";
        public string Transform = "";
        public int GridA, GridB, GridC;
        public double Tolerance;
        /// <summary>Requested grid step h (Å).</summary>
        public double GridStep;
        public double[] Scales = Array.Empty<double>();
        public List<InvarianceRow> Rows = new List<InvarianceRow>();
        public bool AllPass => Success && Rows.Where(r => r.Pass.HasValue).All(r => r.Pass!.Value);
        public double Seconds;
    }

    public static class SettingInvarianceCheck
    {
        public const double DefaultTolerance = 0.005;
        public const double DefaultGridStep = 0.12;
        public const double MinVoidVolume = 1.0;
        public static readonly double[] DefaultScales = { 1.0, 1.3, 1.7 };

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        #region Synthetic structure

        /// <summary>Synthetic P2₁/c structure (6 atoms, anisotropic ADPs, β = 104.5°).</summary>
        public static StructureData SyntheticP21c()
        {
            var s = new StructureData
            {
                Name = "synthetic P21/c (TAL test)",
                a = 7.4f, b = 9.6f, c = 11.3f, alpha = 90f, beta = 104.5f, gamma = 90f,
                SpaceGroup = 14,
                SpaceGroupName = "P21/c"
            };
            s.SymmetryOperations.AddRange(new[] { "x,y,z", "-x,y+1/2,-z+1/2", "-x,-y,-z", "x,-y+1/2,z+1/2" });
            s.Atoms.AddRange(new[]
            {
                A("C1", 6, 0.12f, 0.21f, 0.33f, 0.013467f, 0.022693f, 0.023069f, 0.000556f, 0.009093f, -0.001119f),
                A("C2", 6, 0.25f, 0.11f, 0.41f, 0.011627f, 0.015618f, 0.025999f, -0.001151f, -0.001255f, 0.008560f),
                A("N1", 7, 0.31f, 0.29f, 0.18f, 0.078777f, 0.021106f, 0.050919f, 0.009028f, 0.041117f, -0.003089f),
                A("O1", 8, 0.05f, 0.38f, 0.27f, 0.013716f, 0.032573f, 0.025564f, 0.007001f, 0.008215f, 0.009734f),
                A("C3", 6, 0.41f, 0.05f, 0.12f, 0.015959f, 0.010184f, 0.031459f, 0.000769f, 0.003627f, 0.001484f),
                A("O2", 8, 0.18f, 0.02f, 0.06f, 0.035757f, 0.041963f, 0.021369f, 0.019541f, 0.017670f, 0.008691f),
            });
            return s;
        }

        private static SimpleAtom A(string name, int z, float x, float y, float zz,
                                    float u11, float u22, float u33, float u12, float u13, float u23)
            => new SimpleAtom
            {
                Name = name, AtomicNumber = z, Symbol = z switch { 6 => "C", 7 => "N", 8 => "O", _ => "H" },
                X = x, Y = y, Z = zz, AdpType = "Uani",
                U11 = u11, U22 = u22, U33 = u33, U12 = u12, U13 = u13, U23 = u23
            };

        #endregion

        #region Run

        /// <summary>Settings of the same space group other than the current one.</summary>
        public static List<string> OtherSettings(StructureData s)
        {
            int g = GroupOf(s);
            if (g < 1) return new List<string>();
            string cur = SymmetryElements.NormalizeSpaceGroupName(s.SpaceGroupName ?? "");
            return SpaceGroupTransformer.GetAvailableSettings(g)
                .Where(n => !string.Equals(SymmetryElements.NormalizeSpaceGroupName(n), cur, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        public static InvarianceReport Run(
            StructureData original, string targetSetting,
            double[] scales = null, double gridStep = DefaultGridStep, double tolerance = DefaultTolerance,
            IProgress<string> progress = null, CancellationToken ct = default)
        {
            var t0 = DateTime.UtcNow;
            scales ??= DefaultScales;
            var rep = new InvarianceReport { Tolerance = tolerance, GridStep = gridStep, Scales = scales };
            if (original == null || original.Atoms == null || original.Atoms.Count == 0)
            {
                rep.Message = "No structure (or no atoms).";
                return rep;
            }

            var s0 = Clone(original);
            EnsureOperations(s0);
            rep.StructureName = s0.Name;
            rep.SourceSetting = s0.SpaceGroupName;
            rep.TargetSetting = targetSetting;

            progress?.Report("Transforming " + s0.SpaceGroupName + " → " + targetSetting + "…");
            var s1 = Clone(s0);
            var tr = SpaceGroupTransformer.TransformTo(s1, targetSetting);
            if (!tr.Success || !tr.AppliedTransform.HasValue)
            {
                rep.Message = "Transformation failed: " + tr.Message;
                return rep;
            }
            rep.Transform = tr.AppliedTransform.Value.ToString();
            EnsureOperations(s1);

            var c0 = Cell.From(s0);
            var c1 = Cell.From(s1);

            // cell
            rep.Rows.Add(Rel("Cell volume (Å³)", c0.Volume, c1.Volume, "F3", 1e-4));
            rep.Rows.Add(new InvarianceRow
            {
                Quantity = "Cell a, b, c (Å)",
                Original = F("{0:F3} {1:F3} {2:F3}", s0.a, s0.b, s0.c),
                Transformed = F("{0:F3} {1:F3} {2:F3}", s1.a, s1.b, s1.c),
                Note = "setting-dependent (information)"
            });
            rep.Rows.Add(new InvarianceRow
            {
                Quantity = "Cell α, β, γ (°)",
                Original = F("{0:F2} {1:F2} {2:F2}", s0.alpha, s0.beta, s0.gamma),
                Transformed = F("{0:F2} {1:F2} {2:F2}", s1.alpha, s1.beta, s1.gamma),
                Note = "setting-dependent (information)"
            });

            // voids
            var e0 = Expand(s0, out string n0);
            var e1 = Expand(s1, out string n1);
            if (n0.Length > 0 || n1.Length > 0)
                rep.Rows.Add(new InvarianceRow
                {
                    Quantity = "Symmetry operations",
                    Original = s0.SymmetryOperations.Count.ToString(Inv),
                    Transformed = s1.SymmetryOperations.Count.ToString(Inv),
                    Note = string.Join(" | ", new[] { n0, n1 }.Where(x => x.Length > 0))
                });
            rep.Rows.Add(new InvarianceRow
            {
                Quantity = "Atoms in the cell",
                Original = e0.Count.ToString(Inv),
                Transformed = e1.Count.ToString(Inv),
                Pass = e0.Count == e1.Count
            });

            foreach (double f in scales)
            {
                ct.ThrowIfCancellationRequested();
                progress?.Report(F("Voids at f = {0:F2}: original setting…", f));
                var v0 = Voids(c0, e0, f, gridStep, out int na0, out int nb0, out int nc0, ct);
                progress?.Report(F("Voids at f = {0:F2}: {1}…", f, targetSetting));
                var v1 = Voids(c1, e1, f, gridStep, out int na1, out int nb1, out int nc1, ct);
                rep.GridA = na0; rep.GridB = nb0; rep.GridC = nc0;

                var big0 = v0.Where(v => v >= MinVoidVolume).ToList();
                var big1 = v1.Where(v => v >= MinVoidVolume).ToList();
                rep.Rows.Add(new InvarianceRow
                {
                    Quantity = F("N_void (V ≥ {0:F0} Å³), f = {1:F2}", MinVoidVolume, f),
                    Original = big0.Count.ToString(Inv),
                    Transformed = big1.Count.ToString(Inv),
                    Deviation = (big1.Count - big0.Count).ToString("+0;-0;0", Inv),
                    Pass = big0.Count == big1.Count,
                    Note = F("grids {0}×{1}×{2} / {3}×{4}×{5}, h {6:F3} / {7:F3} Å", na0, nb0, nc0, na1, nb1, nc1, MeanStep(c0, na0, nb0, nc0), MeanStep(c1, na1, nb1, nc1))
                });
                if (big0.Count > 0)
                    rep.Rows.Add(Rel(F("V_total (V ≥ {0:F0} Å³), f = {1:F2} (Å³)", MinVoidVolume, f), big0.Sum(), big1.Sum(), "F3", tolerance));
                else
                    rep.Rows.Add(new InvarianceRow { Quantity = F("V_total, f = {0:F2}", f), Original = "0", Transformed = F("{0:F3}", big1.Sum()), Pass = big1.Count == 0, Note = "no void ≥ 1 Å³" });
                rep.Rows.Add(new InvarianceRow
                {
                    Quantity = F("N (all components), f = {0:F2}", f),
                    Original = v0.Count.ToString(Inv),
                    Transformed = v1.Count.ToString(Inv),
                    Note = "grid noise below 1 Å³ — not judged"
                });
            }

            // σ_k and ADP orientation
            progress?.Report("ADPs…");
            double maxSig = 0, maxMsd = 0, maxDist = 0;
            string worstSig = "", worstMsd = "";
            int adpAtoms = 0;
            var m0 = BondMsd(c0, s0, e0);
            var m1 = BondMsd(c1, s1, e1);
            foreach (var a0 in s0.Atoms)
            {
                var a1 = s1.Atoms.FirstOrDefault(x => x.Name == a0.Name);
                if (a1 == null) continue;
                if (a0.AdpType == "Uani")
                {
                    adpAtoms++;
                    var k0 = SigmaK(c0, a0);
                    var k1 = SigmaK(c1, a1);
                    for (int i = 0; i < 3; i++)
                    {
                        double d = k0[i] > 0 ? Math.Abs(k1[i] / k0[i] - 1) : Math.Abs(k1[i] - k0[i]);
                        if (d > maxSig) { maxSig = d; worstSig = a0.Name; }
                    }
                }
                if (m0.TryGetValue(a0.Name, out var p0) && m1.TryGetValue(a0.Name, out var p1))
                {
                    maxDist = Math.Max(maxDist, Math.Abs(p0.d - p1.d));
                    if (a0.AdpType == "Uani" && p0.msd > 0)
                    {
                        double d = Math.Abs(p1.msd / p0.msd - 1);
                        if (d > maxMsd) { maxMsd = d; worstMsd = a0.Name; }
                    }
                }
            }
            rep.Rows.Add(new InvarianceRow
            {
                Quantity = "Nearest-neighbour distances, max |Δ| (Å)",
                Original = "", Transformed = "",
                Deviation = F("{0:E2}", maxDist),
                Pass = maxDist < 1e-3
            });
            if (adpAtoms > 0)
            {
                rep.Rows.Add(new InvarianceRow
                {
                    Quantity = F("σ_k (1σ), {0} anisotropic atoms, max rel. Δ", adpAtoms),
                    Deviation = F("{0:P3}", maxSig),
                    Pass = maxSig < tolerance,
                    Note = maxSig >= 5e-6 ? "worst: " + worstSig : ""
                });
                rep.Rows.Add(new InvarianceRow
                {
                    Quantity = "⟨u²⟩ along nearest-neighbour vector, max rel. Δ",
                    Deviation = F("{0:P3}", maxMsd),
                    Pass = maxMsd < tolerance,
                    Note = (maxMsd >= 5e-6 ? "worst: " + worstMsd + "; " : "") + "checks the ellipsoid orientation"
                });
            }
            else
            {
                rep.Rows.Add(new InvarianceRow { Quantity = "σ_k", Note = "no anisotropic atoms" });
            }

            // round trip
            progress?.Report("Round trip…");
            var s2 = Clone(s1);
            var back = SpaceGroupTransformer.TransformTo(s2, s0.SpaceGroupName);
            if (back.Success)
            {
                EnsureOperations(s2);
                var c2 = Cell.From(s2);
                var img2 = Expand(s2);
                double maxPos = 0;
                foreach (var a0 in s0.Atoms)
                {
                    double best = double.MaxValue;
                    foreach (var im in img2.Where(x => x.Name == a0.Name))
                    {
                        var d = new double[3];
                        d[0] = im.Frac[0] - a0.X; d[1] = im.Frac[1] - a0.Y; d[2] = im.Frac[2] - a0.Z;
                        for (int i = 0; i < 3; i++) d[i] -= Math.Round(d[i]);
                        var v = c0.Cart(d);
                        best = Math.Min(best, Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]));
                    }
                    if (best < double.MaxValue) maxPos = Math.Max(maxPos, best);
                }
                rep.Rows.Add(new InvarianceRow
                {
                    Quantity = "Round trip → " + s0.SpaceGroupName + ": max position Δ (Å)",
                    Deviation = F("{0:E2}", maxPos),
                    Pass = maxPos < 1e-3 && Math.Abs(c2.Volume - c0.Volume) < 1e-3 * c0.Volume,
                    Note = F("cell back: {0:F3} {1:F3} {2:F3}, β {3:F2}", s2.a, s2.b, s2.c, s2.beta)
                });
            }
            else
            {
                rep.Rows.Add(new InvarianceRow { Quantity = "Round trip", Pass = false, Note = back.Message });
            }

            rep.Success = true;
            rep.Seconds = (DateTime.UtcNow - t0).TotalSeconds;
            rep.Message = rep.AllPass ? "PASS — all setting-independent quantities agree." : "FAIL — see the rows marked FAIL.";
            return rep;
        }

        /// <summary>Plain-text table (invariant culture).</summary>
        public static string ToText(InvarianceReport r)
        {
            var sb = new System.Text.StringBuilder();
            const string row = "{0,-46} {1,-22} {2,-22} {3,10} {4,-5} {5}";
            sb.AppendLine(F("TAL {0} — setting invariance test", typeof(SettingInvarianceCheck).Assembly.GetName().Version?.ToString(3) ?? ""));
            sb.AppendLine(F("Structure:  {0}", r.StructureName));
            sb.AppendLine(F("Setting:    {0} → {1}, transform {2}", r.SourceSetting, r.TargetSetting, r.Transform));
            sb.AppendLine(F("Model:      static spheres f·r_vdW, periodic flood fill (6-connected), voids ≥ {0:F0} Å³", MinVoidVolume));
            sb.AppendLine(F("Grid step:  h = {0:F3} Å requested (N_i = round(edge_i / h); actual steps in the Note column)", r.GridStep));
            sb.AppendLine(F("Scales f:   {0}", string.Join(", ", r.Scales.Select(x => x.ToString("F2", Inv)))));
            sb.AppendLine(F("Tolerance:  {0:P2} (relative)", r.Tolerance));
            sb.AppendLine();
            sb.AppendLine(F(row, "Quantity", "Original", "Transformed", "Δ", "", "Note"));
            sb.AppendLine(new string('-', 130));
            foreach (var x in r.Rows)
                sb.AppendLine(F(row, x.Quantity, x.Original, x.Transformed, x.Deviation,
                    x.Pass.HasValue ? (x.Pass.Value ? "PASS" : "FAIL") : "info", x.Note).TrimEnd());
            sb.AppendLine();
            sb.AppendLine(r.Message + F(" ({0:F1} s)", r.Seconds));
            return sb.ToString();
        }

        /// <summary>Mean grid step (Å) along the cell edges.</summary>
        private static double MeanStep(Cell c, int na, int nb, int nc)
            => (c.La / na + c.Lb / nb + c.Lc / nc) / 3.0;

        #endregion

        #region Evaluator

        internal sealed class Cell
        {
            public double[,] A = new double[3, 3];
            public double Volume;
            public double La, Lb, Lc;

            public static Cell From(StructureData s)
            {
                double al = s.alpha * Math.PI / 180, be = s.beta * Math.PI / 180, ga = s.gamma * Math.PI / 180;
                double sg = Math.Sin(ga);
                double cx = s.c * Math.Cos(be);
                double cy = s.c * (Math.Cos(al) - Math.Cos(be) * Math.Cos(ga)) / sg;
                double cz = Math.Sqrt(Math.Max(0, s.c * s.c - cx * cx - cy * cy));
                var c = new Cell { La = s.a, Lb = s.b, Lc = s.c };
                c.A[0, 0] = s.a; c.A[0, 1] = s.b * Math.Cos(ga); c.A[0, 2] = cx;
                c.A[1, 1] = s.b * sg; c.A[1, 2] = cy;
                c.A[2, 2] = cz;
                c.Volume = Math.Abs(Det(c.A));
                return c;
            }

            public double[] Cart(double[] f) => new[]
            {
                A[0, 0] * f[0] + A[0, 1] * f[1] + A[0, 2] * f[2],
                A[1, 0] * f[0] + A[1, 1] * f[1] + A[1, 2] * f[2],
                A[2, 0] * f[0] + A[2, 1] * f[1] + A[2, 2] * f[2]
            };

            /// <summary>U_cart = A·N·U_cif·Nᵀ·Aᵀ, N = diag(a*, b*, c*); Uiso → U·𝟙.</summary>
            public double[,] CartesianU(SimpleAtom at)
            {
                if (at.AdpType != "Uani")
                    return new double[,] { { at.iso, 0, 0 }, { 0, at.iso, 0 }, { 0, 0, at.iso } };
                var inv = Inverse(A);
                var n = new double[3];
                for (int i = 0; i < 3; i++)
                    n[i] = Math.Sqrt(inv[i, 0] * inv[i, 0] + inv[i, 1] * inv[i, 1] + inv[i, 2] * inv[i, 2]);
                double[,] u = { { at.U11, at.U12, at.U13 }, { at.U12, at.U22, at.U23 }, { at.U13, at.U23, at.U33 } };
                var an = new double[3, 3];
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        an[i, j] = A[i, j] * n[j];
                return Mul(Mul(an, u), Tr(an));
            }
        }

        internal sealed class Image
        {
            public string Name = "";
            public int Z;
            public double[] Frac = new double[3];
        }

        internal static List<Image> Expand(StructureData s) => Expand(s, out _);

        /// <summary>
        /// Expands the asymmetric unit with the structure's operation strings, parsed with TAL's own
        /// parser (SymmetryElements.CreateTransformationFromFile — the same one used when a CIF is read,
        /// so quotes, upper case, "1/2-x", "0.5+y", "x-y" are handled exactly as in the program).
        /// If any string cannot be read, the operations of the setting from the symmetry table are used
        /// instead and <paramref name="note"/> says so.
        /// </summary>
        internal static List<Image> Expand(StructureData s, out string note)
        {
            note = "";
            var ops = new List<(double[,] r, double[] t)>();
            bool ok = true;
            foreach (var o in s.SymmetryOperations)
            {
                if (string.IsNullOrWhiteSpace(o)) continue;
                if (TryParseOp(o, out var op)) ops.Add(op);
                else { ok = false; note = "could not read operation '" + o.Trim() + "'"; break; }
            }
            if (!ok || ops.Count == 0)
            {
                int g = GroupOf(s);
                var table = g > 0 ? SpaceGroupTransformer.GetOperationStringsForSetting(g, s.SpaceGroupName) : new List<string>();
                var tops = new List<(double[,] r, double[] t)>();
                foreach (var o in table)
                    if (TryParseOp(o, out var op)) tops.Add(op);
                if (tops.Count > 0)
                {
                    ops = tops;
                    note = (note.Length > 0 ? note + "; " : "") + "operations of " + s.SpaceGroupName + " taken from the symmetry table";
                }
                if (ops.Count == 0) ops.Add((Identity(), new double[3]));
            }

            var list = new List<Image>();
            foreach (var at in s.Atoms)
            {
                var mine = new List<double[]>();
                foreach (var (r, t) in ops)
                {
                    double[] x = { at.X, at.Y, at.Z };
                    var y = new double[3];
                    for (int i = 0; i < 3; i++)
                    {
                        y[i] = r[i, 0] * x[0] + r[i, 1] * x[1] + r[i, 2] * x[2] + t[i];
                        y[i] -= Math.Floor(y[i]);
                    }
                    if (!mine.Any(o => FracClose(o, y))) mine.Add(y);
                }
                foreach (var y in mine)
                    list.Add(new Image { Name = at.Name, Z = at.AtomicNumber, Frac = y });
            }
            return list;
        }

        /// <summary>
        /// Volumes (Å³) of the connected void components on a periodic grid with step ≈ <paramref name="h"/> Å;
        /// a grid point is void when it is outside every sphere f·r_vdW (all periodic images).
        /// </summary>
        internal static List<double> Voids(Cell cell, List<Image> images, double f, double h,
                                           out int na, out int nb, out int nc, CancellationToken ct = default)
        {
            na = Math.Max(16, (int)Math.Round(cell.La / h));
            nb = Math.Max(16, (int)Math.Round(cell.Lb / h));
            nc = Math.Max(16, (int)Math.Round(cell.Lc / h));
            long total = (long)na * nb * nc;
            if (total > 30_000_000)
            {
                double k = Math.Pow(total / 30_000_000.0, 1.0 / 3.0);
                na = (int)(na / k); nb = (int)(nb / k); nc = (int)(nc / k);
                total = (long)na * nb * nc;
            }

            // sphere centres (27 images) and a bin grid for fast lookup
            var cx = new List<double>(); var cy = new List<double>(); var cz = new List<double>(); var cr2 = new List<double>();
            double rMax = 0;
            foreach (var im in images)
            {
                double r = f * VdwParameters.GetRadius(im.Z);
                rMax = Math.Max(rMax, r);
                for (int i = -1; i <= 1; i++)
                    for (int j = -1; j <= 1; j++)
                        for (int k = -1; k <= 1; k++)
                        {
                            var p = cell.Cart(new[] { im.Frac[0] + i, im.Frac[1] + j, im.Frac[2] + k });
                            cx.Add(p[0]); cy.Add(p[1]); cz.Add(p[2]); cr2.Add(r * r);
                        }
            }
            double bin = Math.Max(rMax, 0.5);
            double minX = cx.Min(), minY = cy.Min(), minZ = cz.Min();
            int bx = (int)((cx.Max() - minX) / bin) + 1, by = (int)((cy.Max() - minY) / bin) + 1, bz = (int)((cz.Max() - minZ) / bin) + 1;
            var bins = new List<int>[bx * by * bz];
            for (int q = 0; q < cx.Count; q++)
            {
                int ix = (int)((cx[q] - minX) / bin), iy = (int)((cy[q] - minY) / bin), iz = (int)((cz[q] - minZ) / bin);
                int id = (ix * by + iy) * bz + iz;
                (bins[id] ??= new List<int>()).Add(q);
            }

            int NA = na, NB = nb, NC = nc;
            var free = new bool[total];
            Parallel.For(0, NA, new ParallelOptions { CancellationToken = ct }, ia =>
            {
                for (int ib = 0; ib < NB; ib++)
                    for (int ic = 0; ic < NC; ic++)
                    {
                        var p = cell.Cart(new[] { (ia + 0.5) / NA, (ib + 0.5) / NB, (ic + 0.5) / NC });
                        int ix = (int)((p[0] - minX) / bin), iy = (int)((p[1] - minY) / bin), iz = (int)((p[2] - minZ) / bin);
                        bool ok = true;
                        for (int dx = -1; dx <= 1 && ok; dx++)
                            for (int dy = -1; dy <= 1 && ok; dy++)
                                for (int dz = -1; dz <= 1 && ok; dz++)
                                {
                                    int x = ix + dx, y = iy + dy, z = iz + dz;
                                    if (x < 0 || y < 0 || z < 0 || x >= bx || y >= by || z >= bz) continue;
                                    var list = bins[(x * by + y) * bz + z];
                                    if (list == null) continue;
                                    foreach (int q in list)
                                    {
                                        double ddx = p[0] - cx[q], ddy = p[1] - cy[q], ddz = p[2] - cz[q];
                                        if (ddx * ddx + ddy * ddy + ddz * ddz <= cr2[q]) { ok = false; break; }
                                    }
                                }
                        free[((long)ia * NB + ib) * NC + ic] = ok;
                    }
            });

            var label = new int[total];
            Array.Fill(label, -1);
            var volumes = new List<double>();
            double vVoxel = cell.Volume / total;
            var queue = new Queue<long>();
            for (long start = 0; start < total; start++)
            {
                if (!free[start] || label[start] >= 0) continue;
                ct.ThrowIfCancellationRequested();
                int id = volumes.Count;
                long count = 0;
                label[start] = id;
                queue.Enqueue(start);
                while (queue.Count > 0)
                {
                    long q = queue.Dequeue();
                    count++;
                    long ia = q / ((long)NB * NC), ib = (q / NC) % NB, ic = q % NC;
                    long n0 = (((ia + 1) % NA) * NB + ib) * NC + ic;
                    long n1 = (((ia + NA - 1) % NA) * NB + ib) * NC + ic;
                    long n2 = (ia * NB + (ib + 1) % NB) * NC + ic;
                    long n3 = (ia * NB + (ib + NB - 1) % NB) * NC + ic;
                    long n4 = (ia * NB + ib) * NC + (ic + 1) % NC;
                    long n5 = (ia * NB + ib) * NC + (ic + NC - 1) % NC;
                    Visit(n0); Visit(n1); Visit(n2); Visit(n3); Visit(n4); Visit(n5);

                    void Visit(long m)
                    {
                        if (free[m] && label[m] < 0) { label[m] = id; queue.Enqueue(m); }
                    }
                }
                volumes.Add(count * vVoxel);
            }
            return volumes;
        }

        internal static double[] SigmaK(Cell cell, SimpleAtom at)
        {
            JacobiEigen.Symmetric(cell.CartesianU(at), out var ev, out _);
            return ev.Select(x => Math.Sqrt(Math.Max(0, x))).OrderBy(x => x).ToArray();
        }

        /// <summary>For every atom: nearest-neighbour distance and ⟨u²⟩ along that vector.</summary>
        internal static Dictionary<string, (double d, double msd)> BondMsd(Cell cell, StructureData s, List<Image> images)
        {
            var res = new Dictionary<string, (double, double)>();
            foreach (var at in s.Atoms)
            {
                if (res.ContainsKey(at.Name)) continue;
                double[] x = { at.X, at.Y, at.Z };
                double best = double.MaxValue;
                double[] bestV = null;
                foreach (var im in images)
                {
                    var d = new double[3];
                    for (int i = 0; i < 3; i++) { d[i] = im.Frac[i] - x[i]; d[i] -= Math.Round(d[i]); }
                    for (int i = -1; i <= 1; i++)
                        for (int j = -1; j <= 1; j++)
                            for (int k = -1; k <= 1; k++)
                            {
                                var v = cell.Cart(new[] { d[0] + i, d[1] + j, d[2] + k });
                                double len = Math.Sqrt(v[0] * v[0] + v[1] * v[1] + v[2] * v[2]);
                                if (len > 1e-3 && len < best) { best = len; bestV = v; }
                            }
                }
                if (bestV == null) continue;
                var u = cell.CartesianU(at);
                double msd = 0;
                for (int i = 0; i < 3; i++)
                    for (int j = 0; j < 3; j++)
                        msd += bestV[i] * u[i, j] * bestV[j];
                res[at.Name] = (best, msd / (best * best));
            }
            return res;
        }

        #endregion

        #region Helpers

        private static InvarianceRow Rel(string name, double a, double b, string fmt, double tol)
        {
            double d = a != 0 ? b / a - 1 : b - a;
            return new InvarianceRow
            {
                Quantity = name,
                Original = a.ToString(fmt, Inv),
                Transformed = b.ToString(fmt, Inv),
                Deviation = d.ToString("+0.000%;-0.000%;0.000%", Inv),
                Pass = Math.Abs(d) < tol
            };
        }

        private static int GroupOf(StructureData s)
        {
            if (s.SpaceGroup >= 1) return s.SpaceGroup;
            string n = SymmetryElements.NormalizeSpaceGroupName(s.SpaceGroupName ?? "");
            return SymmetryElements.GroupNameToNumber.TryGetValue(n, out int g) ? g : 0;
        }

        /// <summary>Operation strings from the table when the structure has none.</summary>
        private static void EnsureOperations(StructureData s)
        {
            if (s.SymmetryOperations.Count > 0) return;
            int g = GroupOf(s);
            if (g > 0) s.SymmetryOperations.AddRange(SpaceGroupTransformer.GetOperationStringsForSetting(g, s.SpaceGroupName));
        }

        public static StructureData Clone(StructureData s)
        {
            var c = new StructureData
            {
                Name = s.Name, FilePath = s.FilePath,
                a = s.a, b = s.b, c = s.c, alpha = s.alpha, beta = s.beta, gamma = s.gamma, Volume = s.Volume,
                SpaceGroup = s.SpaceGroup, SpaceGroupName = s.SpaceGroupName
            };
            c.SymmetryOperations.AddRange(s.SymmetryOperations);
            foreach (var a in s.Atoms)
                c.Atoms.Add(new SimpleAtom
                {
                    Name = a.Name, Symbol = a.Symbol, AtomicNumber = a.AtomicNumber,
                    X = a.X, Y = a.Y, Z = a.Z, Occupancy = a.Occupancy, iso = a.iso, UisoMissing = a.UisoMissing, AdpType = a.AdpType,
                    U11 = a.U11, U22 = a.U22, U33 = a.U33, U12 = a.U12, U13 = a.U13, U23 = a.U23,
                    DisorderGroup = a.DisorderGroup
                });
            return c;
        }

        /// <summary>Operation string → (R, t) with TAL's parser; false if a row has no x, y or z term.</summary>
        internal static bool TryParseOp(string op, out (double[,] r, double[] t) result)
        {
            result = (Identity(), new double[3]);
            try
            {
                var rs = SymmetryElements.CreateTransformationFromFile(op);
                if (rs.pos1 == null || rs.sign1 == null || rs.shift == null) return false;
                var r = new double[3, 3];
                var t = new double[3];
                for (int i = 0; i < 3; i++)
                {
                    if (rs.pos1[i] < 0 || rs.pos1[i] > 2 || rs.sign1[i] == 0) return false;
                    r[i, rs.pos1[i]] += rs.sign1[i];
                    if (rs.pos2 != null && rs.sign2 != null && rs.pos2[i] >= 0 && rs.pos2[i] <= 2 && rs.sign2[i] != 0)
                        r[i, rs.pos2[i]] += rs.sign2[i];
                    t[i] = rs.shift[i];
                }
                if (Math.Abs(Det(r)) < 0.5) return false;
                result = (r, t);
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static double[,] Identity() => new double[,] { { 1, 0, 0 }, { 0, 1, 0 }, { 0, 0, 1 } };

        private static bool FracClose(double[] a, double[] b)
        {
            for (int i = 0; i < 3; i++)
            {
                double d = a[i] - b[i];
                d -= Math.Round(d);
                if (Math.Abs(d) > 1e-3) return false;
            }
            return true;
        }

        private static string F(string f, params object[] a) => string.Format(Inv, f, a);

        private static double Det(double[,] m) =>
            m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) -
            m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0]) +
            m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

        private static double[,] Inverse(double[,] m)
        {
            double d = Det(m);
            var r = new double[3, 3];
            r[0, 0] = (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) / d;
            r[0, 1] = (m[0, 2] * m[2, 1] - m[0, 1] * m[2, 2]) / d;
            r[0, 2] = (m[0, 1] * m[1, 2] - m[0, 2] * m[1, 1]) / d;
            r[1, 0] = (m[1, 2] * m[2, 0] - m[1, 0] * m[2, 2]) / d;
            r[1, 1] = (m[0, 0] * m[2, 2] - m[0, 2] * m[2, 0]) / d;
            r[1, 2] = (m[0, 2] * m[1, 0] - m[0, 0] * m[1, 2]) / d;
            r[2, 0] = (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]) / d;
            r[2, 1] = (m[0, 1] * m[2, 0] - m[0, 0] * m[2, 1]) / d;
            r[2, 2] = (m[0, 0] * m[1, 1] - m[0, 1] * m[1, 0]) / d;
            return r;
        }

        private static double[,] Mul(double[,] a, double[,] b)
        {
            var c = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    for (int k = 0; k < 3; k++)
                        c[i, j] += a[i, k] * b[k, j];
            return c;
        }

        private static double[,] Tr(double[,] a)
        {
            var t = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    t[i, j] = a[j, i];
            return t;
        }

        #endregion
    }
}
