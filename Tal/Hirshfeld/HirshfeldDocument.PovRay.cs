// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Hirshfeld surface module: POV-Ray export of the Hirshfeld view (since 3.8.3).

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Tal.DrawMethods;
using Color = Microsoft.Xna.Framework.Color;

namespace Tal.Hirshfeld
{
    public partial class HirshfeldDocument
    {
        private Button _btnExportPov;

        /// <summary>Adds the "Save POV-Ray" button under "Save png" (called from the constructor).</summary>
        private void CreatePovButton()
        {
            // size, font and margin copied from "Save png": the designer controls are already scaled to the
            // screen DPI when this runs, a fixed 260 × 28 was smaller than the other buttons at 125–150 %
            _btnExportPov = new Button
            {
                FlatStyle = _btnExportPng.FlatStyle,
                BackColor = _btnExportPng.BackColor,
                Font = _btnExportPng.Font,
                Margin = _btnExportPng.Margin,
                Name = "_btnExportPov",
                Size = _btnExportPng.Size,
                Text = "Save POV-Ray (.pov)",
                UseVisualStyleBackColor = false
            };
            _btnExportPov.Click += (s, e) => SavePovRay();
            _controls.Controls.Add(_btnExportPov);
            _controls.Controls.SetChildIndex(_btnExportPov, _controls.Controls.GetChildIndex(_btnExportPng) + 1);
        }

        private static string Pf(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);
        private static string Pv(Vector3 v) => $"<{Pf(v.X)}, {Pf(v.Y)}, {Pf(v.Z)}>";

        /// <summary>
        /// Writes the current view as a POV-Ray scene: the surface with the colours and transparency of the screen
        /// (mesh2 with one colour per vertex), the molecule in the styles of the view (CPK, balls, sticks,
        /// ellipsoids), the camera of the view (perspective with the vertical field of view of the screen, 45°, or
        /// orthographic with the same height) and the colour legend. The geometry is written in the coordinates of
        /// the molecule and moved by the same transformations as on the screen (scale, camera rotation and
        /// translation); the final z mirror turns the right-handed frame of the view into the left-handed one of
        /// POV-Ray, so the picture is not mirrored.
        /// </summary>
        private void SavePovRay()
        {
            if (_surface == null || !_surface.IsValid || _camera == null)
            {
                MessageBox.Show("Generate a surface first.", "Hirshfeld", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            using var dlg = new SaveFileDialog
            {
                Title = "Export view as POV-Ray scene",
                Filter = "POV-Ray scene (*.pov)|*.pov|All files (*.*)|*.*",
                FileName = $"hirshfeld_{_surface.TargetMoleculeId}.pov",
                DefaultExt = "pov"
            };
            if (dlg.ShowDialog() != DialogResult.OK) return;

            try
            {
                var sb = new StringBuilder(1 << 20);
                WritePovScene(sb);
                File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(false));
                _lblStatus.Text = $"Saved: {Path.GetFileName(dlg.FileName)}";
                LogSuccess($"[Hirshfeld] Saved POV-Ray scene: {dlg.FileName}");
                MessageBox.Show(
                    $"Saved {Path.GetFileName(dlg.FileName)}.\n\nRender e.g. with\npovray +W1920 +H1080 +A0.1 \"{Path.GetFileName(dlg.FileName)}\"\n" +
                    "(any image size: the vertical field of view is that of the screen).",
                    "Hirshfeld", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"POV-Ray export failed:\n{ex.Message}", "Hirshfeld", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void WritePovScene(StringBuilder sb)
        {
            var f = Flags.Instance;
            Color bg = f.color1;
            bool ortho = !f.PerspectiveMode;
            float s = _sceneScale * _zoomFactor;
            Matrix world = _camera.Rotate * _camera.Translate;

            sb.AppendLine("// TAL – Hirshfeld surface, POV-Ray 3.7 scene");
            sb.AppendLine($"// target molecule #{_surface.TargetMoleculeId}, {_surface.VertexCount} vertices, {_surface.TriangleCount} triangles");
            sb.AppendLine("#version 3.7;");
            sb.AppendLine("global_settings { assumed_gamma 2.2 max_trace_level 64 }   // as the main POV-Ray export (colours as on the screen)");
            sb.AppendLine($"background {{ color rgb <{Pf(bg.R / 255f)}, {Pf(bg.G / 255f)}, {Pf(bg.B / 255f)}> }}");
            sb.AppendLine();

            // camera: the view looks from (0, 0, 100) to the origin, mirrored in z
            sb.AppendLine("#declare TalAR = image_width / image_height;");
            if (ortho)
            {
                sb.AppendLine("camera { orthographic location <0, 0, -100>");
                sb.AppendLine("         right x * 80 * TalAR up y * 80 look_at <0, 0, 0> }");
                sb.AppendLine("#declare TalHH = 40;   // half image height in the plane of the legend");
            }
            else
            {
                sb.AppendLine("// vertical field of view 45° as on the screen; the horizontal angle follows the image size");
                sb.AppendLine("camera { perspective location <0, 0, -100>");
                sb.AppendLine("         right x * TalAR up y angle degrees(2 * atan(tan(radians(22.5)) * TalAR)) look_at <0, 0, 0> }");
                sb.AppendLine("#declare TalHH = 1 * tan(radians(22.5));   // half image height 1 unit in front of the camera");
            }
            sb.AppendLine();

            // lights: the directional light of the view (fixed relative to the screen) and a weak fill light
            Vector3 ld = f.LightDirection;
            if (ld.LengthSquared() < 1e-8f) ld = new Vector3(-0.5f, -0.6f, -0.6f);
            ld = Vector3.Normalize(ld);
            Vector3 lp = -ld * 1000f;
            lp.Z = -lp.Z;
            float di = Math.Clamp(f.DiffuseIntensity, 0.2f, 1.5f);
            sb.AppendLine($"light_source {{ {Pv(lp)} color rgb {Pf(di)} parallel point_at <0, 0, 0> }}");
            sb.AppendLine("light_source { <0, 0, -1000> color rgb 0.35 shadowless }");
            sb.AppendLine();

            sb.AppendLine("#declare TalAtomFinish = finish { ambient 0.18 diffuse 0.75 phong 0.45 phong_size 40 }");
            sb.AppendLine("#declare TalSurfFinish = finish { ambient 0.30 diffuse 0.65 phong 0.15 phong_size 30 }");
            sb.AppendLine();

            sb.AppendLine("union {");
            if (_showMolecule) WritePovMolecule(sb);
            if (_showMesh) WritePovSurface(sb);
            sb.AppendLine($"    scale {Pf(s)}");
            sb.AppendLine("    matrix <");
            sb.AppendLine($"        {Pf(world.M11)}, {Pf(world.M12)}, {Pf(world.M13)},");
            sb.AppendLine($"        {Pf(world.M21)}, {Pf(world.M22)}, {Pf(world.M23)},");
            sb.AppendLine($"        {Pf(world.M31)}, {Pf(world.M32)}, {Pf(world.M33)},");
            sb.AppendLine($"        {Pf(world.M41)}, {Pf(world.M42)}, {Pf(world.M43)}");
            sb.AppendLine("    >");
            sb.AppendLine("    scale <1, 1, -1>   // right-handed view frame → left-handed POV-Ray frame");
            sb.AppendLine("}");
            sb.AppendLine();

            if (_showLegend && _showMesh) WritePovLegend(sb, ortho);
        }

        private void WritePovMolecule(StringBuilder sb)
        {
            if (_molecule == null || _molecule.atom == null) return;
            var f = Flags.Instance;
            bool showH = f.ShowHydrogens;
            float stickR = Math.Max(f.StickRadius, 0.005f);
            // the rod model of the screen runs from x = 0 to x = −BASE_LENGTH (39.37) and is scaled by
            // StickRadiusFactor × bond length (default 0.0127 × 39.37 = 0.5: a half bond in the colour of each atom)
            float halfFactor = Math.Abs(f.StickRadiusFactor * RuntimeCylinder.BASE_LENGTH);
            if (halfFactor < 1e-4f) halfFactor = 0.5f;

            sb.AppendLine("    // molecule (styles of the view)");
            for (int i = 0; i < _molecule.NumberOfAtoms; i++)
            {
                var atom = _molecule.atom[i];
                if (!atom.show) continue;
                if (!showH && atom.AtomicNumber == 1) continue;

                Vector3 c = GetAtomColorVec(atom);
                string pig = $"pigment {{ color rgb <{Pf(c.X)}, {Pf(c.Y)}, {Pf(c.Z)}> }} finish {{ TalAtomFinish }}";
                Vector3 p = atom.Coordinate;
                float ball = (IsMetal(atom.AtomicNumber) ? f.BallRadiusMetal : f.BallRadiusNonMetal)
                             * (atom.AtomicNumber == 1 ? f.HydrogenBallScale : 1f) * RuntimeIcosphere.BASE_RADIUS;

                // bonds exactly as DrawAtomSticks: the stored length and angles of every bond, a hidden partner
                // (or a hidden hydrogen) gets no half bond. Until the fix the half bond was 0.0127 of the bond length.
                bool sticks = atom.style == 1 || atom.style == 2 || atom.style == 3 || atom.style == 4;
                if (sticks && atom.Distance != null && atom.AngleZ != null && atom.AngleXY != null)
                {
                    for (int j = 0; j < atom.NrBondedAtoms && j < atom.Distance.Length && j < atom.AngleZ.Length && j < atom.AngleXY.Length; j++)
                    {
                        if (atom.BondedAtom != null && j < atom.BondedAtom.Length)
                        {
                            int q = atom.BondedAtom[j];
                            if (q >= 0 && q < _molecule.NumberOfAtoms)
                            {
                                if (!_molecule.atom[q].show) continue;
                                if (!showH && _molecule.atom[q].AtomicNumber == 1) continue;
                            }
                        }
                        float dist = atom.Distance[j];
                        if (dist <= 0f) continue;
                        Vector3 v = Vector3.Transform(new Vector3(halfFactor * dist, 0f, 0f),
                            Matrix.CreateRotationY(atom.AngleZ[j]) * Matrix.CreateRotationZ(atom.AngleXY[j]));
                        if (v.LengthSquared() < 1e-8f) continue;
                        sb.AppendLine($"    cylinder {{ {Pv(p)}, {Pv(p + v)}, {Pf(stickR)} {pig} }}");
                    }
                }

                switch (atom.style)
                {
                    case 0:
                        sb.AppendLine($"    sphere {{ {Pv(p)}, {Pf(_molecule.GetVdwRadius(atom.AtomicNumber))} {pig} }}   // {atom.name}");
                        break;
                    case 1:
                        sb.AppendLine($"    sphere {{ {Pv(p)}, {Pf(stickR)} {pig} }}   // {atom.name}");
                        break;
                    case 3 when atom.isAnisotropic && atom.Un != Matrix.Identity:
                        {
                            float prob = f.ATP_Probability;
                            Matrix m = atom.Transformation * (atom.Un * Matrix.CreateScale(prob, prob, prob)) * Matrix.CreateTranslation(p);
                            float r0 = RuntimeIcosphere.BASE_RADIUS;
                            sb.AppendLine($"    sphere {{ <0, 0, 0>, 1 matrix < {Pf(m.M11 * r0)}, {Pf(m.M12 * r0)}, {Pf(m.M13 * r0)}, " +
                                          $"{Pf(m.M21 * r0)}, {Pf(m.M22 * r0)}, {Pf(m.M23 * r0)}, {Pf(m.M31 * r0)}, {Pf(m.M32 * r0)}, {Pf(m.M33 * r0)}, " +
                                          $"{Pf(m.M41)}, {Pf(m.M42)}, {Pf(m.M43)} > {pig} }}   // {atom.name}");
                            break;
                        }
                    default:
                        sb.AppendLine($"    sphere {{ {Pv(p)}, {Pf(ball)} {pig} }}   // {atom.name}");
                        break;
                }
            }
        }

        private void WritePovSurface(StringBuilder sb)
        {
            int n = _surface.VertexCount;
            Vector3 shift = _molecule?.MoleculeShift ?? Vector3.Zero;
            Vector3[] normals = EnsureSurfaceNormals();

            sb.AppendLine("    // Hirshfeld surface: one colour per vertex, as on the screen (transmit = 1 − alpha)");
            sb.AppendLine("    mesh2 {");
            sb.AppendLine($"        vertex_vectors {{ {n},");
            for (int i = 0; i < n; i++)
                sb.AppendLine($"            {Pv(_surface.Vertices[i] - shift)}{(i < n - 1 ? "," : "")}");
            sb.AppendLine("        }");

            if (normals != null && normals.Length == n)
            {
                sb.AppendLine($"        normal_vectors {{ {n},");
                for (int i = 0; i < n; i++)
                {
                    Vector3 nv = normals[i];
                    if (nv.LengthSquared() < 1e-12f) nv = Vector3.UnitZ;
                    sb.AppendLine($"            {Pv(nv)}{(i < n - 1 ? "," : "")}");
                }
                sb.AppendLine("        }");
            }

            sb.AppendLine($"        texture_list {{ {n},");
            for (int i = 0; i < n; i++)
            {
                Color c = ResolveVertexColor(i);
                float t = 1f - c.A / 255f;
                sb.AppendLine($"            texture {{ pigment {{ rgbt <{Pf(c.R / 255f)}, {Pf(c.G / 255f)}, {Pf(c.B / 255f)}, {Pf(t)}> }} finish {{ TalSurfFinish }} }}{(i < n - 1 ? "," : "")}");
            }
            sb.AppendLine("        }");

            int tc = _surface.Indices.Count / 3;
            sb.AppendLine($"        face_indices {{ {tc},");
            for (int k = 0; k < tc; k++)
            {
                int a = _surface.Indices[3 * k], b = _surface.Indices[3 * k + 1], c = _surface.Indices[3 * k + 2];
                sb.AppendLine($"            <{a}, {b}, {c}>, {a}, {b}, {c}{(k < tc - 1 ? "," : "")}");
            }
            sb.AppendLine("        }");
            sb.AppendLine("        double_illuminate");
            sb.AppendLine("        no_shadow   // the surface does not darken the molecule inside it");
            sb.AppendLine("    }");
        }

        /// <summary>Colour legend in the lower right corner, as on the screen (title, gradient, values, meaning of the ends).</summary>
        private void WritePovLegend(StringBuilder sb, bool ortho)
        {
            if (!GetPropertyScale(out float lo, out float hi, out string title, out string loNote, out string hiNote)) return;

            string Fv(float v) => Math.Abs(hi - lo) < 0.05f
                ? v.ToString("+0.0000;-0.0000;0", CultureInfo.InvariantCulture)
                : v.ToString("+0.00;-0.00;0", CultureInfo.InvariantCulture);
            bool symmetric = Math.Abs(lo + hi) < 1e-6f;
            string loText = symmetric ? Fv(lo) : lo.ToString("0.00", CultureInfo.InvariantCulture);
            string hiText = symmetric ? Fv(hi) : hi.ToString("0.00", CultureInfo.InvariantCulture);
            string midText = symmetric ? "0" : (0.5f * (lo + hi)).ToString("0.00", CultureInfo.InvariantCulture);
            static string Esc(string t) => (t ?? "").Replace("\\", "/").Replace("\"", "'")
                .Replace('−', '-').Replace('–', '-').Replace("Å", "A").Replace('→', '>');

            const float z = -99f;   // 1 unit in front of the camera (camera at z = -100)
            sb.AppendLine("// ------------------------------------------------------------");
            sb.AppendLine($"//  Colour legend: {Esc(title)}");
            sb.AppendLine("// ------------------------------------------------------------");
            sb.AppendLine("#declare TalHW = TalHH * TalAR;");
            sb.AppendLine("#declare TalBw = 0.62 * TalHH; #declare TalBh = 0.055 * TalHH;");
            sb.AppendLine("#declare TalBx0 = TalHW - 0.08 * TalHH - TalBw; #declare TalBy0 = -0.72 * TalHH;");
            sb.AppendLine("#declare TalTh = 0.045 * TalHH;");
            sb.AppendLine("// text of height H, shrunk when it would be wider than MW (it stays inside the panel); A: 0 left, 0.5 centre, 1 right");
            sb.AppendLine("#macro TalText(S, X, Y, H, A, MW)");
            sb.AppendLine("    #local T = text { ttf \"timrom.ttf\" S 0.01, 0 }");
            sb.AppendLine("    #local TW = max_extent(T).x - min_extent(T).x;");
            sb.AppendLine("    #local Hs = (TW * H > MW ? MW / TW : H);");
            sb.AppendLine("    object { T translate -<min_extent(T).x + A * TW, 0, 0> scale Hs translate <X, Y, -0.002 * TalHH>");
            sb.AppendLine("        pigment { color rgb 1 } finish { ambient 0 diffuse 0 emission 1 } }");
            sb.AppendLine("#end");
            sb.AppendLine("union {");
            sb.AppendLine("    box { <TalBx0 - 0.06 * TalHH, TalBy0 - 2.9 * TalTh, 0.001 * TalHH>, <TalBx0 + TalBw + 0.06 * TalHH, TalBy0 + TalBh + 2.0 * TalTh, 0.002 * TalHH>");
            sb.AppendLine("        pigment { color rgbt <0, 0, 0, 0.42> } finish { ambient 0 diffuse 0 emission 0 } }");
            sb.AppendLine("    box { <0, 0, 0>, <0.99999, 1, 0.0005>");
            sb.AppendLine("        pigment { gradient x color_map {");
            const int N = 40;
            for (int i = 0; i <= N; i++)
            {
                float t = i / (float)N;
                MapColor(OrientU(t), out byte r, out byte g, out byte b);
                sb.AppendLine($"            [{Pf(t)} color rgb <{Pf(r / 255f)}, {Pf(g / 255f)}, {Pf(b / 255f)}>]");
            }
            sb.AppendLine("        } }");
            sb.AppendLine("        finish { ambient 0 diffuse 0 emission 1 }");
            sb.AppendLine("        scale <TalBw, TalBh, TalHH> translate <TalBx0, TalBy0, 0> }");
            sb.AppendLine($"    TalText(\"{Esc(title)}\", TalBx0 + TalBw / 2, TalBy0 + TalBh + 0.5 * TalTh, 1.1 * TalTh, 0.5, TalBw + 0.08 * TalHH)");
            sb.AppendLine($"    TalText(\"{Esc(loText)}\", TalBx0, TalBy0 - 1.25 * TalTh, TalTh, 0, 0.32 * TalBw)");
            sb.AppendLine($"    TalText(\"{Esc(midText)}\", TalBx0 + TalBw / 2, TalBy0 - 1.25 * TalTh, TalTh, 0.5, 0.30 * TalBw)");
            sb.AppendLine($"    TalText(\"{Esc(hiText)}\", TalBx0 + TalBw, TalBy0 - 1.25 * TalTh, TalTh, 1, 0.32 * TalBw)");
            if (!string.IsNullOrEmpty(loNote))
                sb.AppendLine($"    TalText(\"{Esc(loNote)}\", TalBx0, TalBy0 - 2.45 * TalTh, 0.85 * TalTh, 0, 0.45 * TalBw)");
            if (!string.IsNullOrEmpty(hiNote))
                sb.AppendLine($"    TalText(\"{Esc(hiNote)}\", TalBx0 + TalBw, TalBy0 - 2.45 * TalTh, 0.85 * TalTh, 1, 0.45 * TalBw)");
            sb.AppendLine("    no_shadow");
            sb.AppendLine($"    translate <0, 0, {Pf(z)}>");
            sb.AppendLine("}");
        }
    }
}
