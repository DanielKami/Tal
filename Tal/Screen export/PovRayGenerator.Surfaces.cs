// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Screen capture / export: PovRayGenerator, surfaces added in 3.7.8 (crystal channels, molecular surface)
// and scenes of other 3D views (crystal morphology).

using Microsoft.Xna.Framework;
using System.Text;
using Tal.Cavity;

namespace Tal
{
    /// <summary>Camera of a 3D view that is not the structure view (camera position, projection, world matrix).</summary>
    internal sealed class PovView
    {
        public string Title = "";
        public Vector3 CameraPos = new Vector3(0, 0, 100);
        public Vector3 Target = Vector3.Zero;
        public float FovVerticalDeg = 45f;
        public bool Orthographic;
        public float OrthoHalfHeight = 40f;
        public float Aspect = 16f / 9f;
        public Matrix World = Matrix.Identity;
    }

    internal partial class PovRayGenerator
    {
        #region Scene of another view

        /// <summary>
        /// Writes a scene with the TAL lights and background and the camera of <see cref="PovView"/>; the objects
        /// written by <paramref name="body"/> are transformed by the view's world matrix.
        /// </summary>
        public void SaveScene(string filePath, Action body)
        {
            _sb.Clear();
            WriteHeader();
            WriteCamera();
            WriteLights();
            WriteBackground();

            _sb.AppendLine("union {");
            body();
            WriteWorldMatrixInline();
            _sb.AppendLine("}");

            WriteFooter();
            File.WriteAllText(filePath, _sb.ToString(), Encoding.UTF8);
        }

        private void WriteViewCamera()
        {
            var v = _view!;
            float aspect = GetAspectRatio();
            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine($"//  Camera of the view: {v.Title}");
            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("camera {");
            if (v.Orthographic)
            {
                _sb.AppendLine("    orthographic");
                _sb.AppendLine($"    location {V3(v.CameraPos)}");
                _sb.AppendLine($"    look_at  {V3(v.Target)}");
                _sb.AppendLine($"    up <0, {F(2f * v.OrthoHalfHeight)}, 0>");
                _sb.AppendLine($"    right <{F(-2f * v.OrthoHalfHeight)} * image_width/image_height, 0, 0>");
            }
            else
            {
                float halfV = MathHelper.ToRadians(Math.Max(0.1f, v.FovVerticalDeg)) * 0.5f;
                float angle = MathHelper.ToDegrees(2f * MathF.Atan(MathF.Tan(halfV) * aspect));
                angle = Math.Clamp(angle * CAMERA_FOV_STRETCH, 0.1f, 170f);
                _sb.AppendLine($"    location {V3(v.CameraPos)}");
                _sb.AppendLine($"    look_at  {V3(v.Target)}");
                _sb.AppendLine("    up <0, 1, 0>");
                _sb.AppendLine("    right <-image_width/image_height, 0, 0>");
                _sb.AppendLine($"    angle {F(angle)}");
            }
            _sb.AppendLine("}");
            _sb.AppendLine();
        }

        #endregion

        #region Building blocks

        private string SurfaceFinishBlock(bool plane)
        {
            var sb = new StringBuilder();
            sb.Append("finish { ");
            if (plane)
                sb.Append($"ambient {F(GetAmbient() * 1.3f)} diffuse {F(GetDiffuse() * 0.8f)} phong {F(GetPhong() * 0.5f)} ");
            else
                sb.Append($"ambient {F(GetAmbient() * 1.5f)} diffuse {F(GetDiffuse() * 0.9f)} phong {F(GetPhong() * 0.7f)} ");
            sb.Append($"phong_size {F(Math.Max(1f, GetPhongSize()))} brilliance {(plane ? "1.0" : "0.6")} }}");
            return sb.ToString();
        }

        /// <summary>
        /// Triangle mesh (mesh2) with smooth normals when given. Per-vertex colours are quantised to a small texture
        /// list (48 levels per channel), so large coloured surfaces stay compact.
        /// </summary>
        public void AddSurface(ExportSurface s, bool planeFinish = false)
        {
            int n = s.Vertices.Length, tri = s.Indices.Length / 3;
            if (n == 0 || tri == 0) return;
            float transmit = Math.Clamp(1f - s.Alpha, 0f, 1f);
            string finish = SurfaceFinishBlock(planeFinish);
            bool useNormals = s.Normals != null && s.Normals.Length == n;
            bool useColors = s.Colors != null && s.Colors.Length == n;

            _sb.AppendLine($"    // {s.Name}: V={n}, T={tri}");
            _sb.AppendLine("    mesh2 {");
            _sb.AppendLine("        vertex_vectors {");
            _sb.AppendLine($"            {n},");
            for (int i = 0; i < n; i++)
                _sb.AppendLine($"            {V3(s.Vertices[i])}{(i == n - 1 ? "" : ",")}");
            _sb.AppendLine("        }");

            if (useNormals)
            {
                _sb.AppendLine("        normal_vectors {");
                _sb.AppendLine($"            {n},");
                for (int i = 0; i < n; i++)
                {
                    var nv = s.Normals![i];
                    if (!IsFiniteVector(nv) || nv.LengthSquared() < 1e-12f) nv = Vector3.UnitZ;
                    _sb.AppendLine($"            {V3(nv)}{(i == n - 1 ? "" : ",")}");
                }
                _sb.AppendLine("        }");
            }

            int[]? texOfVertex = null;
            if (useColors)
            {
                const int Levels = 48;
                var keyToTex = new Dictionary<int, int>();
                var texColors = new List<Vector3>();
                texOfVertex = new int[n];
                for (int i = 0; i < n; i++)
                {
                    var c = s.Colors![i];
                    int r = (int)MathF.Round(Math.Clamp(c.X, 0f, 1f) * (Levels - 1));
                    int g = (int)MathF.Round(Math.Clamp(c.Y, 0f, 1f) * (Levels - 1));
                    int b = (int)MathF.Round(Math.Clamp(c.Z, 0f, 1f) * (Levels - 1));
                    int key = (r * Levels + g) * Levels + b;
                    if (!keyToTex.TryGetValue(key, out int t))
                    {
                        t = texColors.Count;
                        keyToTex[key] = t;
                        texColors.Add(new Vector3(r, g, b) / (Levels - 1));
                    }
                    texOfVertex[i] = t;
                }
                _sb.AppendLine("        texture_list {");
                _sb.AppendLine($"            {texColors.Count},");
                for (int t = 0; t < texColors.Count; t++)
                {
                    var cv = Saturate(texColors[t], _saturationBoost);
                    _sb.AppendLine($"            texture {{ pigment {{ color rgbt <{F(cv.X)}, {F(cv.Y)}, {F(cv.Z)}, {F(transmit)}> }} {finish} }}{(t == texColors.Count - 1 ? "" : ",")}");
                }
                _sb.AppendLine("        }");
            }

            _sb.AppendLine("        face_indices {");
            _sb.AppendLine($"            {tri},");
            for (int t = 0; t < tri; t++)
            {
                int i0 = s.Indices[t * 3], i1 = s.Indices[t * 3 + 1], i2 = s.Indices[t * 3 + 2];
                string sep = t == tri - 1 ? "" : ",";
                if (texOfVertex != null)
                    _sb.AppendLine($"            <{i0}, {i1}, {i2}>, {texOfVertex[i0]}, {texOfVertex[i1]}, {texOfVertex[i2]}{sep}");
                else
                    _sb.AppendLine($"            <{i0}, {i1}, {i2}>{sep}");
            }
            _sb.AppendLine("        }");

            if (texOfVertex == null)
            {
                var cv = Saturate(new Vector3(s.Color.X, s.Color.Y, s.Color.Z), _saturationBoost);
                _sb.AppendLine($"        texture {{ pigment {{ color rgbt <{F(cv.X)}, {F(cv.Y)}, {F(cv.Z)}, {F(transmit)}> }} {finish} }}");
            }
            _sb.AppendLine("    }");
            _sb.AppendLine();
        }

        /// <summary>Tube along the points: cylinders between the points and spheres at the joints, colour per point.</summary>
        public void AddTube(ExportTube tube)
        {
            if (tube.Points.Count < 2) return;
            Vector3 Col(int i)
            {
                var c = tube.Colors.Length == 0 ? new Vector4(0.6f) : tube.Colors[Math.Min(i, tube.Colors.Length - 1)];
                return Saturate(new Vector3(c.X, c.Y, c.Z), _saturationBoost);
            }
            string finish = $"finish {{ ambient {F(GetAmbient())} diffuse {F(GetDiffuse())} phong {F(GetPhong() * 0.4f)} phong_size {F(Math.Max(1f, GetPhongSize()))} }}";

            _sb.AppendLine("    union {");
            for (int i = 0; i + 1 < tube.Points.Count; i++)
            {
                Vector3 a = tube.Points[i], b = tube.Points[i + 1];
                if (!IsValidSegment(a, b)) continue;
                var c = (Col(i) + Col(i + 1)) * 0.5f;
                _sb.AppendLine($"        cylinder {{ {V3(a)}, {V3(b)}, {F(tube.Radius)} texture {{ pigment {{ color rgb {V3(c)} }} {finish} }} }}");
            }
            for (int i = 0; i < tube.Points.Count; i++)
            {
                if (!IsFiniteVector(tube.Points[i])) continue;
                _sb.AppendLine($"        sphere {{ {V3(tube.Points[i])}, {F(tube.Radius)} texture {{ pigment {{ color rgb {V3(Col(i))} }} {finish} }} }}");
            }
            _sb.AppendLine("    }");
        }

        /// <summary>
        /// Ball-and-stick molecules (balls 0.22 × van der Waals radius, bonds split in the colours of both atoms),
        /// scaled by <paramref name="scale"/>; one declared texture per element keeps the file small.
        /// </summary>
        public void AddBallAndStick(IReadOnlyList<Vector3> positions, IReadOnlyList<int> z,
                                    IReadOnlyList<(int A, int B)> bonds, float scale)
        {
            if (positions.Count == 0) return;
            var elements = new SortedSet<int>(z);
            foreach (int e in elements)
            {
                var c = Saturate(GetVdwColor(e), _saturationBoost);
                _sb.AppendLine($"    #declare TalMolEl{e} = texture {{ pigment {{ color rgb {V3(c)} }} " +
                               $"finish {{ ambient {F(GetAmbient())} diffuse {F(GetDiffuse())} phong {F(GetPhong())} phong_size {F(Math.Max(1f, GetPhongSize()))} specular 0.4 roughness 0.01 }} }}");
            }

            _sb.AppendLine($"    // Molecules: {positions.Count} atoms, {bonds.Count} bonds");
            _sb.AppendLine("    union {");
            for (int i = 0; i < positions.Count; i++)
            {
                float r = 0.22f * VdwParameters.GetRadius(z[i]);
                _sb.AppendLine($"        sphere {{ {V3(positions[i])}, {F(r)} texture {{ TalMolEl{z[i]} }} }}");
            }
            const float BondRadius = 0.11f;
            foreach (var (a, b) in bonds)
            {
                Vector3 pa = positions[a], pb = positions[b], mid = (pa + pb) * 0.5f;
                if (!IsValidSegment(pa, pb)) continue;
                _sb.AppendLine($"        cylinder {{ {V3(pa)}, {V3(mid)}, {F(BondRadius)} texture {{ TalMolEl{z[a]} }} }}");
                _sb.AppendLine($"        cylinder {{ {V3(mid)}, {V3(pb)}, {F(BondRadius)} texture {{ TalMolEl{z[b]} }} }}");
            }
            _sb.AppendLine($"        scale {F(scale)}");
            _sb.AppendLine("    }");
            _sb.AppendLine();
        }

        /// <summary>Line segments (pairs of points) as thin cylinders of one colour.</summary>
        public void AddLines(IReadOnlyList<Vector3> pairs, float radius, Vector3 color)
        {
            if (pairs.Count < 2) return;
            string tex = $"texture {{ pigment {{ color rgb {V3(color)} }} finish {{ ambient {F(GetAmbient())} diffuse {F(GetDiffuse())} }} }}";
            _sb.AppendLine("    union {");
            for (int i = 0; i + 1 < pairs.Count; i += 2)
            {
                if (!IsValidSegment(pairs[i], pairs[i + 1])) continue;
                _sb.AppendLine($"        cylinder {{ {V3(pairs[i])}, {V3(pairs[i + 1])}, {F(radius)} }}");
            }
            _sb.AppendLine($"        {tex}");
            _sb.AppendLine("    }");
        }

        #endregion

        #region Structure view: crystal channels and molecular surface

        private void WriteCrystalChannels()
        {
            var renderer = MainForm.Instance?.GetActiveDocument()?.GetCavityRenderer();
            if (renderer == null) return;

            var volumes = renderer.GetChannelVolumesForExport();
            var tubes = renderer.GetChannelRibbonsForExport();
            if (volumes.Count == 0 && tubes.Count == 0) return;

            _sb.AppendLine("    // ------------------------------------------------------------");
            _sb.AppendLine("    //  Crystal channels (volumes and ribbons)");
            _sb.AppendLine("    // ------------------------------------------------------------");
            foreach (var v in volumes) AddSurface(v);
            foreach (var t in tubes) AddTube(t);
            _sb.AppendLine();
        }

        private void WriteMolecularSurfaces()
        {
            var renderer = MainForm.Instance?.GetActiveDocument()?.GetCavityRenderer();
            if (renderer == null) return;

            var surfaces = renderer.GetMolecularSurfacesForExport();
            if (surfaces.Count == 0) return;

            _sb.AppendLine("    // ------------------------------------------------------------");
            _sb.AppendLine("    //  Molecular surface");
            _sb.AppendLine("    // ------------------------------------------------------------");
            foreach (var s in surfaces) AddSurface(s);
            _sb.AppendLine();
        }

        #endregion
    }
}
