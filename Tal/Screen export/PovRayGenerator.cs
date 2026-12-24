// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Screen capture / export: PovRayGenerator.

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System.Globalization;
using System.Text;
using Tal.Cavity;
using Tal.Planes;
using Tal.DrawMethods;
using Tal.Forms;
using Tal.GUI;
using System.Windows.Forms;

namespace Tal
{
    internal partial class PovRayGenerator
    {
        #region Stałe skalowania modeli

        private const float BALL_MODEL_BASE_RADIUS = RuntimeIcosphere.BASE_RADIUS;
        private const float ROD_BASE_RADIUS = 1.0f;

        private const float DISK_THICKNESS_DIVISOR = 1.0f;

        // ⭐ Minimalna length segmentu cylindra
        private const float MIN_SEGMENT_LENGTH = 1e-4f;

        #endregion

        #region Stałe kontrastu / jasności / soczystości

        // ⭐ Tuned — less light, less contrast, less emission, less phong.
        private const float _globalBrightness = 1.00f;
        private const float _lightingContrast = 0.80f;
        private const float _phongBoost = 2.70f;
        private const float _saturationBoost = 2.30f;
        private const float _emissionStrength = 0.18f;

        #endregion

        #region Stałe kamery

        // ⭐ 1.0 = no additional stretch (only the aspect conversion).
        private const float CAMERA_FOV_STRETCH = 1.0f;

        // ⭐ Render height in the comment (+H). The width is computed from the aspect.
        private const int RENDER_HINT_HEIGHT = 1080;

        // ⭐ right in POV-Ray MUST be constant = 1.0.
        // POV-Ray scales the image itself from the render resolution (+W / +H).
        // Setting right = aspect squeezes the image horizontally.
        private const float CAMERA_RIGHT_FIXED = 1.33f;

        #endregion

        #region Formatowanie

        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private static string F(float v) => v.ToString("0.######", Inv);
        private static string F(double v) => v.ToString("0.######", Inv);
        private static string V3(Vector3 v) => $"<{F(v.X)}, {F(v.Y)}, {F(v.Z)}>";

        #endregion

        #region Pola

        private readonly Molecule? _molecule;

        /// <summary>Camera of another view (morphology window); null = the active structure view.</summary>
        private readonly PovView? _view;

        /// <summary>Structure window that is exported; null = the active one.</summary>
        private readonly MonoGameDocument? _exportDoc;
        private readonly StringBuilder _sb = new StringBuilder(1 << 22);

        private readonly Vector3 _bgTop;
        private readonly Vector3 _bgBottom;

        private readonly bool _light1Enabled;
        private readonly Vector3 _light1Direction;
        private readonly float _light1Diffuse;

        private readonly bool _light2Enabled;
        private readonly Vector3 _light2Direction;
        private readonly float _light2Diffuse;

        private readonly float _rawAmbient;
        private readonly float _rawDiffuse;
        private readonly float _rawSpecular;
        private readonly float _rawSpecularPower;

        private readonly Matrix _worldMatrix;

        private readonly float _globalTransmit;

        private readonly float _contrastAmbientFactor;
        private readonly float _contrastDiffuseFactor;
        private readonly float _contrastPhongFactor;
        private readonly float _contrastPhongSizeFactor;

        private readonly int _cavityDrawMode;
        private bool _writingCavities;   // SaveWithCavities: the colour legend may refer to the cavity colour map

        private readonly float _diskThickness;
        private readonly float _diskBaseRadius;
        private readonly bool _disksEnabled;

        #endregion

        #region Konstruktor

        public PovRayGenerator(Molecule molecule, MonoGameDocument? exportDoc = null)
            : this(molecule ?? throw new ArgumentNullException(nameof(molecule)), null, exportDoc)
        {
        }

        /// <summary>Scene of another 3D view (camera, projection and world matrix given), with the TAL lights and background.</summary>
        public PovRayGenerator(PovView view)
            : this(null, view ?? throw new ArgumentNullException(nameof(view)), null)
        {
        }

        private PovRayGenerator(Molecule? molecule, PovView? view, MonoGameDocument? exportDoc)
        {
            _molecule = molecule;
            _view = view;
            _exportDoc = exportDoc;

            var f = Flags.Instance;

            _bgTop = ColorToVector3(f.color1);
            _bgBottom = ColorToVector3(f.color2);

            _light1Enabled = f.Enabled;
            _light1Direction = new Vector3(f.DirectionX, f.DirectionY, f.DirectionZ);
            _light1Diffuse = f.DiffuseIntensity;

            _light2Enabled = f.Light2Enabled;
            _light2Direction = new Vector3(
                f.Light2DirectionX,
                f.Light2DirectionY,
                f.Light2DirectionZ);
            _light2Diffuse = f.Light2DiffuseIntensity;

            _rawAmbient = f.AmbientIntensity;
            _rawDiffuse = f.DiffuseIntensity;
            _rawSpecular = f.SpecularIntensity;
            _rawSpecularPower = f.SpecularPower;

            _contrastAmbientFactor = Math.Clamp(1.2f - _lightingContrast * 0.7f, 0.15f, 1.0f);
            _contrastDiffuseFactor = 0.7f + 0.5f * Math.Clamp(_lightingContrast, 0f, 2f);
            _contrastPhongFactor = Math.Max(0.3f, 0.7f + 0.8f * (_lightingContrast - 0.5f));
            _contrastPhongSizeFactor = Math.Max(0.5f, 1.3f - 0.5f * (_lightingContrast - 0.5f));

            _globalTransmit = Math.Clamp(1.0f - f.transparency / 10.0f, 0f, 1f);

            var activeDoc = _exportDoc ?? MainForm.Instance?.GetActiveDocument();
            var renderer = activeDoc?.GetCavityRenderer();
            _cavityDrawMode = renderer != null
                ? (int)renderer.CurrentDrawMode
                : (int)CavityRenderer.DrawMode.MarchingCubesMesh;

            _diskThickness = f.EllipsoidDiskThickness / DISK_THICKNESS_DIVISOR;
            _diskBaseRadius = f.EllipsoidBaseRadius;
            _disksEnabled = f.EllipsoidDisksEnabled;

            var cam = view != null ? null : MainForm.Instance?.GetActiveCamera();
            if (view != null)
            {
                _worldMatrix = view.World;
            }
            else if (cam != null)
            {
                Matrix scale = Matrix.CreateScale(cam.OneOverZoom);
                Matrix rotate = cam.Rotate;
                Matrix translate = cam.Translate;
                _worldMatrix = scale * rotate * translate;
            }
            else
            {
                _worldMatrix = Matrix.Identity;
            }

            System.Diagnostics.Debug.WriteLine(
                $"[PovRay] DiskThickness (raw)={f.EllipsoidDiskThickness:F4}, " +
                $"DiskThickness (used)={_diskThickness:F4}, " +
                $"BaseRadius={_diskBaseRadius:F3}");

            if (cam != null)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] === CAMERA DEBUG ===");
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] g_cameraPos={cam.g_cameraPos}");
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] g_targetPos={cam.g_targetPos}");
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] PerspectiveAngle={cam.PerspectiveAngle}");
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] zoom={cam.zoom}");
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] OneOverZoom={cam.OneOverZoom}");
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay] aspect={GetAspectRatio()}");
            }
        }

        #endregion

        #region Aspect ratio

        /// <summary>
        /// ⭐ Returns current aspect viewportu TAL. Used do:
        /// - render comment (+W / +H) — so that POV-Ray does not stretch the image
        /// - the vertical → horizontal fov conversion
        /// ⚠️ NOT used in right (right is constant = 1.0)!
        /// </summary>
        private float GetAspectRatio()
        {
            if (_view != null) return _view.Aspect > 0.01f ? _view.Aspect : 16f / 9f;

            var camera = MainForm.Instance?.GetActiveCamera();
            var gd = camera?.GraphicsDevice;

            if (gd != null && gd.Viewport.Height > 0)
            {
                return (float)gd.Viewport.Width / gd.Viewport.Height;
            }

            return 16f / 9f;
        }

        #endregion

        #region Public API

        public void Save(string filePath)
        {
            if (_molecule == null || _molecule.NumberOfAtoms == 0)
                throw new InvalidOperationException("No molecule loaded.");

            _sb.Clear();
            WriteHeader();
            WriteCamera();
            WriteLights();
            WriteBackground();

            _sb.AppendLine("union {");
            WriteAtoms();
            if (Flags.Instance.ShowHBonds) WriteHydrogenBonds();
            WriteShortContacts();
            WriteAromaticRings();
            WriteForceArrows();
            if (Flags.Instance.Draw_cell) WriteUnitCell();
            if (Flags.Instance.Presentation == 4) WritePolyhedrals();
            WriteCrystalPlanes();
            if (Flags.Instance.ShowSymmetryElements) WriteSymmetryElements();
            WriteWorldMatrixInline();
            _sb.AppendLine("}");
            if (Flags.Instance.Draw_cell && Flags.Instance.ShowAxisLabels) WriteCellAxisLabels();
            WriteColorLegend();
            WriteFooter();
            File.WriteAllText(filePath, _sb.ToString(), Encoding.UTF8);

            System.Diagnostics.Debug.WriteLine($"[PovRay] Saved {_sb.Length} chars");
        }

        public void SaveWithCavities(string filePath)
        {
            if (_molecule == null || _molecule.NumberOfAtoms == 0)
                throw new InvalidOperationException("No molecule loaded.");
            _writingCavities = true;

            _sb.Clear();
            WriteHeader();
            WriteCamera();
            WriteLights();
            WriteBackground();

            _sb.AppendLine("union {");
            WriteAtoms();
            if (Flags.Instance.ShowHBonds) WriteHydrogenBonds();
            WriteShortContacts();
            WriteAromaticRings();
            WriteForceArrows();
            if (Flags.Instance.Draw_cell) WriteUnitCell();
            if (Flags.Instance.Presentation == 4) WritePolyhedrals();
            WriteCrystalPlanes();
            if (Flags.Instance.ShowSymmetryElements) WriteSymmetryElements();
            WriteCavities();
            WriteMolecularSurfaces();
            WriteWorldMatrixInline();
            _sb.AppendLine("}");
            if (Flags.Instance.Draw_cell && Flags.Instance.ShowAxisLabels) WriteCellAxisLabels();
            WriteColorLegend();
            WriteFooter();
            File.WriteAllText(filePath, _sb.ToString(), Encoding.UTF8);

            System.Diagnostics.Debug.WriteLine($"[PovRay] Saved with cavities {_sb.Length} chars");
        }

        #endregion

        #region Header / Footer

        private void WriteHeader()
        {
            // ⭐ Render resolution COMPUTED FROM THE viewport ASPECT.
            // POV-Ray must render with the same aspect as the scene right/up,
            // otherwise it distorts the image.
            float aspect = GetAspectRatio();
            int renderH = RENDER_HINT_HEIGHT;
            int renderW = (int)MathF.Round(renderH * aspect);

            _sb.AppendLine("// ============================================================");
            _sb.AppendLine("//  POV-Ray scene generated by TAL");
            _sb.AppendLine($"//  Author: Daniel M. Kaminski, {DateTime.Now:yyyy-MM-dd HH:mm}");
            if (_molecule != null)
            {
                _sb.AppendLine($"//  Molecule: {_molecule.Name}");
                _sb.AppendLine($"//  Atoms: {_molecule.NumberOfAtoms}");
                _sb.AppendLine($"//  Cell: a={F(_molecule.a)} b={F(_molecule.b)} c={F(_molecule.c)}");
            }
            if (_view != null) _sb.AppendLine($"//  View: {_view.Title}");
            _sb.AppendLine($"//  Style: {Flags.Instance.Presentation}");
            _sb.AppendLine($"//  Gamma 2.2 | Sat {F(_saturationBoost)} | Phong {F(_phongBoost)}");
            _sb.AppendLine($"//  Contrast {F(_lightingContrast)} | Brightness {F(_globalBrightness)} | Emission {F(_emissionStrength)}");
            _sb.AppendLine($"//  FOV stretch: ×{F(CAMERA_FOV_STRETCH)}");
            _sb.AppendLine($"//  Aspect: {F(aspect)} (viewport)");
            _sb.AppendLine($"//  Disk thickness: {F(_diskThickness)} Å (flags/{F(DISK_THICKNESS_DIVISOR)})");
            _sb.AppendLine($"//  Render: povray +W{renderW} +H{renderH} +A0.1 +AM2 +R4 +FN16 scene.pov");
            _sb.AppendLine("// ============================================================");
            _sb.AppendLine();
            _sb.AppendLine("#version 3.7;");
            _sb.AppendLine("global_settings {");
            _sb.AppendLine("    assumed_gamma 2.2");
            _sb.AppendLine("    max_trace_level 64");
            _sb.AppendLine("}");
            _sb.AppendLine();
        }

        private void WriteFooter()
        {
            _sb.AppendLine();
            _sb.AppendLine("// --- end of scene ---");
        }

        #endregion

        #region World matrix

        private void WriteMatrix(Matrix m, string indent = "        ", float scale3x3 = 1f)
        {
            _sb.AppendLine($"{indent}matrix <");
            _sb.AppendLine($"{indent}    {F(m.M11 * scale3x3)}, {F(m.M12 * scale3x3)}, {F(m.M13 * scale3x3)},");
            _sb.AppendLine($"{indent}    {F(m.M21 * scale3x3)}, {F(m.M22 * scale3x3)}, {F(m.M23 * scale3x3)},");
            _sb.AppendLine($"{indent}    {F(m.M31 * scale3x3)}, {F(m.M32 * scale3x3)}, {F(m.M33 * scale3x3)},");
            _sb.AppendLine($"{indent}    {F(m.M41)}, {F(m.M42)}, {F(m.M43)}");
            _sb.AppendLine($"{indent}>");
        }

        private void WriteWorldMatrixInline()
        {
            _sb.AppendLine("    // ---- World transform (Scale * Rotate * Translate) ----");
            WriteMatrix(_worldMatrix, "    ", 1f);
        }

        #endregion

        #region Camera

        /// <summary>
        /// ⭐ XNA fov = FULL VERTICAL angle (TAL: Matrix.CreatePerspectiveFieldOfView).
        /// ⭐ POV-Ray `angle` = FULL HORIZONTAL angle.
        ///
        /// Correct conversion (non-linear, through the tangent):
        /// halfV = radians(fovVertical) / 2
        /// halfH = atan(tan(halfV) * aspect)
        /// angle = degrees(2 * halfH)
        ///
        /// ⭐ KEY: `right <-1.0, 0, 0>` FIXED (not the aspect!).
        /// POV-Ray scales the image itself from the render resolution (+W / +H).
        /// Setting right = aspect squeezes the image horizontally.
        /// </summary>
        private void WriteCamera()
        {
            if (_view != null)
            {
                WriteViewCamera();
                return;
            }

            var camera = MainForm.Instance?.GetActiveCamera();

            Vector3 povPos, povTarget;
            float fovVerticalDeg;
            float aspectRatio = GetAspectRatio();

            if (camera != null)
            {
                povPos = camera.g_cameraPos;
                povTarget = camera.g_targetPos;

                fovVerticalDeg = camera.PerspectiveAngle;
                if (fovVerticalDeg < 0.1f) fovVerticalDeg = 0.1f;
            }
            else
            {
                povPos = new Vector3(0, 0, 80);
                povTarget = Vector3.Zero;
                fovVerticalDeg = 45f;
            }

            // ⭐ Vertical (XNA) → horizontal (POV-Ray) conversion through the tangent
            float halfVRad = MathHelper.ToRadians(fovVerticalDeg) * 0.5f;
            float halfHRad = MathF.Atan(MathF.Tan(halfVRad) * aspectRatio);
            float hFovDeg = MathHelper.ToDegrees(halfHRad * 2f);

            // ⭐ Stretch AFTER the conversion
            float povRayAngleDeg = hFovDeg * CAMERA_FOV_STRETCH;

            // Sanity clamp
            if (povRayAngleDeg > 170f) povRayAngleDeg = 170f;
            if (povRayAngleDeg < 0.1f) povRayAngleDeg = 0.1f;

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Camera — POV-Ray native orientation");
            _sb.AppendLine($"//  position:      {V3(povPos)}");
            _sb.AppendLine($"//  target:        {V3(povTarget)}");
            _sb.AppendLine($"//  fov vertical:  {F(fovVerticalDeg)}° (TAL/XNA)");
            _sb.AppendLine($"//  aspect:        {F(aspectRatio)} (viewport)");
            _sb.AppendLine($"//  fov horizontal:{F(hFovDeg)}° (przeliczone)");
            _sb.AppendLine($"//  stretch:       ×{F(CAMERA_FOV_STRETCH)} → angle {F(povRayAngleDeg)}°");
            _sb.AppendLine("//  right = 1.0 — POV-Ray scales itself from resolution +W +H");
            _sb.AppendLine("// ------------------------------------------------------------");
            // The view of TAL must fit in the render whatever its aspect (+W/+H): with a wider image the vertical
            // angle of TAL is kept, with a narrower one the horizontal angle. Up to 3.8.2 the horizontal angle was
            // computed from the aspect of the viewport, so a render wider than the viewport cut off the top and
            // bottom of the view (about 10 % for 16:9 renders of a narrower viewport).
            _sb.AppendLine($"#declare TalAspectView = {F(aspectRatio)};");
            _sb.AppendLine($"#declare TalHalfV = radians({F(fovVerticalDeg)} / 2);");
            _sb.AppendLine($"#declare TalCamAngle = min(170, {F(CAMERA_FOV_STRETCH)} * degrees(2 * atan(tan(TalHalfV) * max(TalAspectView, image_width/image_height))));");
            _sb.AppendLine("#declare TalOrtho = 0;");
            _sb.AppendLine("camera {");
            _sb.AppendLine($"    location {V3(povPos)}");
            _sb.AppendLine($"    look_at  {V3(povTarget)}");
            _sb.AppendLine("    up <0, 1, 0>");
            _sb.AppendLine("    right <-image_width/image_height, 0, 0>");
            _sb.AppendLine("    angle TalCamAngle");
            _sb.AppendLine("}");
            _sb.AppendLine();
        }

        #endregion

        #region Lights

        // A parallel light must stand outside the scene: the shadows are tested only between the object and the plane
        // of the light, so a light in the middle of the crystal shadows one half of it and not the other.
        private const float LIGHT_DISTANCE = 5000f;

        private void WriteLights()
        {
            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Lights");
            _sb.AppendLine("// ------------------------------------------------------------");

            Vector3 l0 = SafeNormalize(_light1Direction, new Vector3(0, 0, -1));
            float diff0 = _light1Diffuse * _globalBrightness;

            if (_light1Enabled)
            {
                _sb.AppendLine("light_source {");
                _sb.AppendLine($"    {V3(l0 * -LIGHT_DISTANCE)}");
                _sb.AppendLine($"    color rgb <{F(diff0)}, {F(diff0)}, {F(diff0)}>");
                _sb.AppendLine("    parallel");
                _sb.AppendLine("    point_at <0, 0, 0>");
                _sb.AppendLine("}");
                _sb.AppendLine();
            }

            if (_light2Enabled)
            {
                Vector3 l1 = SafeNormalize(_light2Direction, new Vector3(1, 0, 0));
                float diff1 = _light2Diffuse * _globalBrightness;

                _sb.AppendLine("light_source {");
                _sb.AppendLine($"    {V3(l1 * -LIGHT_DISTANCE)}");
                _sb.AppendLine($"    color rgb <{F(diff1)}, {F(diff1)}, {F(diff1)}>");
                _sb.AppendLine("    parallel");
                _sb.AppendLine("    point_at <0, 0, 0>");
                _sb.AppendLine("}");
                _sb.AppendLine();
            }

            float ambient1 = _rawAmbient * _contrastAmbientFactor * _globalBrightness;
            float ambient2 = _light2Enabled
                ? Flags.Instance.Light2AmbientIntensity * _contrastAmbientFactor * _globalBrightness
                : 0f;
            float totalAmbient = ambient1 + ambient2 * 0.5f;

            _sb.AppendLine($"#declare GlobalAmbient = {F(totalAmbient)};");
            _sb.AppendLine();
        }

        #endregion

        #region Background — gradient quad FAR behind scene

        private void WriteBackground()
        {
            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Background — gradient quad FAR behind scene");
            _sb.AppendLine("//  (color1 = top, color2 = bottom)");
            _sb.AppendLine("// ------------------------------------------------------------");

            var camera = _view != null ? null : MainForm.Instance?.GetActiveCamera();

            if (camera == null && _view == null)
            {
                WriteBackgroundSkySphere();
                return;
            }

            Vector3 camPos = _view?.CameraPos ?? camera!.g_cameraPos;
            Vector3 camTarget = _view?.Target ?? camera!.g_targetPos;

            Vector3 forward = camTarget - camPos;
            float dist = forward.Length();
            if (dist < 1e-3f)
            {
                WriteBackgroundSkySphere();
                return;
            }
            forward /= dist;

            const float quadDist = 500f;
            Vector3 quadCenter = camPos + forward * quadDist;

            const float halfSize = 400f;

            Vector3 worldUp = Vector3.UnitY;
            Vector3 right = Vector3.Cross(forward, worldUp);
            if (right.LengthSquared() < 1e-6f)
            {
                worldUp = Vector3.UnitZ;
                right = Vector3.Cross(forward, worldUp);
            }
            right = Vector3.Normalize(right);
            Vector3 up = Vector3.Normalize(Vector3.Cross(right, forward));

            Vector3 bl = quadCenter - right * halfSize - up * halfSize;
            Vector3 br = quadCenter + right * halfSize - up * halfSize;
            Vector3 tr = quadCenter + right * halfSize + up * halfSize;
            Vector3 tl = quadCenter - right * halfSize + up * halfSize;

            _sb.AppendLine("mesh2 {");
            _sb.AppendLine("    vertex_vectors {");
            _sb.AppendLine("        4,");
            _sb.AppendLine($"        {V3(bl)},");
            _sb.AppendLine($"        {V3(br)},");
            _sb.AppendLine($"        {V3(tr)},");
            _sb.AppendLine($"        {V3(tl)}");
            _sb.AppendLine("    }");
            _sb.AppendLine("    uv_vectors {");
            _sb.AppendLine("        4,");
            _sb.AppendLine("        <0, 0>, <1, 0>, <1, 1>, <0, 1>");
            _sb.AppendLine("    }");
            _sb.AppendLine("    face_indices {");
            _sb.AppendLine("        2,");
            _sb.AppendLine("        <0, 1, 2>, <0, 2, 3>");
            _sb.AppendLine("    }");
            _sb.AppendLine("    uv_mapping");
            _sb.AppendLine("    texture {");
            _sb.AppendLine("        pigment {");
            _sb.AppendLine("            gradient y");
            _sb.AppendLine("            color_map {");
            _sb.AppendLine($"                [0.0 color rgb {V3(_bgBottom)}]");
            _sb.AppendLine($"                [1.0 color rgb {V3(_bgTop)}]");
            _sb.AppendLine("            }");
            _sb.AppendLine("        }");
            _sb.AppendLine("        finish { ambient 1 diffuse 0 }");
            _sb.AppendLine("    }");
            _sb.AppendLine("    no_shadow");
            _sb.AppendLine("}");
            _sb.AppendLine();
        }

        private void WriteBackgroundSkySphere()
        {
            _sb.AppendLine("sky_sphere {");
            _sb.AppendLine("    pigment {");
            _sb.AppendLine("        gradient y");
            _sb.AppendLine("        color_map {");
            _sb.AppendLine($"            [0.0 color rgb {V3(_bgBottom)}]");
            _sb.AppendLine($"            [1.0 color rgb {V3(_bgTop)}]");
            _sb.AppendLine("        }");
            _sb.AppendLine("    }");
            _sb.AppendLine("}");
            _sb.AppendLine();
        }

        #endregion

        #region Finish helpers

        private float GetAmbient()
            => _rawAmbient * _contrastAmbientFactor * _globalBrightness;

        private float GetDiffuse()
            => _rawDiffuse * _contrastDiffuseFactor * _globalBrightness;

        private float GetPhong()
            => _rawSpecular * _contrastPhongFactor * _phongBoost;

        private float GetPhongSize()
            => _rawSpecularPower * _contrastPhongSizeFactor;

        private static Vector3 Saturate(Vector3 color, float factor)
        {
            float lum = 0.2126f * color.X + 0.7152f * color.Y + 0.0722f * color.Z;
            Vector3 result = new Vector3(
                lum + (color.X - lum) * factor,
                lum + (color.Y - lum) * factor,
                lum + (color.Z - lum) * factor);

            return new Vector3(
                Math.Clamp(result.X, 0f, 1f),
                Math.Clamp(result.Y, 0f, 1f),
                Math.Clamp(result.Z, 0f, 1f));
        }

        private void WriteAtomFinish(Vector3 atomColor)
        {
            Vector3 emission = atomColor * _emissionStrength;

            _sb.AppendLine("    finish {");
            _sb.AppendLine($"        ambient {F(GetAmbient())}");
            _sb.AppendLine($"        diffuse {F(GetDiffuse())}");
            _sb.AppendLine($"        phong {F(GetPhong())}");
            _sb.AppendLine($"        phong_size {F(Math.Max(1f, GetPhongSize()))}");
            _sb.AppendLine("        specular 0.6");
            _sb.AppendLine("        roughness 0.008");
            _sb.AppendLine("        brilliance 0.6");
            _sb.AppendLine("        reflection {");
            _sb.AppendLine("            0.10");
            _sb.AppendLine("            fresnel on");
            _sb.AppendLine("            metallic 0.1");
            _sb.AppendLine("        }");
            _sb.AppendLine($"        emission rgb {V3(emission)}");
            _sb.AppendLine("    }");
        }

        /// <summary>Ambient of the cavity and channel surfaces: both lights, as in the CavitySurface shader.</summary>
        private float GetSurfaceAmbient()
        {
            float second = _light2Enabled
                ? Flags.Instance.Light2AmbientIntensity * 0.3f * _contrastAmbientFactor * _globalBrightness
                : 0f;
            return (GetAmbient() + second) * 1.5f;
        }

        /// <summary>
        /// Modifiers of a transparent open surface (cavity, channel volume, molecular surface): lit from both sides by both
        /// lights, and it does not darken the atoms and walls behind it, as on the screen.
        /// </summary>
        private void WriteOpenSurfaceModifiers()
        {
            _sb.AppendLine("        double_illuminate");
            _sb.AppendLine("        no_shadow");
        }

        private void WriteCavityFinish(Vector3 cavityColor)
        {
            Vector3 emission = cavityColor * _emissionStrength * 0.6f;

            _sb.AppendLine("        finish {");
            _sb.AppendLine($"            ambient {F(GetSurfaceAmbient())}");
            _sb.AppendLine($"            diffuse {F(GetDiffuse() * 0.9f)}");
            _sb.AppendLine($"            phong {F(GetPhong() * 0.7f)}");
            _sb.AppendLine($"            phong_size {F(Math.Max(1f, GetPhongSize()))}");
            _sb.AppendLine("            brilliance 0.6");
            _sb.AppendLine("            reflection {");
            _sb.AppendLine("                0.08");
            _sb.AppendLine("                fresnel on");
            _sb.AppendLine("            }");
            _sb.AppendLine($"            emission rgb {V3(emission)}");
            _sb.AppendLine("        }");
        }

        private void WriteLineFinish(Vector3 color)
        {
            _sb.AppendLine("        finish {");
            _sb.AppendLine($"            ambient {F(GetAmbient())}");
            _sb.AppendLine($"            diffuse {F(GetDiffuse())}");
            _sb.AppendLine($"            phong {F(GetPhong() * 0.4f)}");
            _sb.AppendLine($"            phong_size {F(Math.Max(1f, GetPhongSize()))}");
            _sb.AppendLine("        }");
        }

        private void WritePolyhedronFinish(Vector3 color)
        {
            Vector3 emission = color * _emissionStrength * 0.3f;

            _sb.AppendLine("        finish {");
            _sb.AppendLine($"            ambient {F(GetAmbient() * 0.7f)}");
            _sb.AppendLine($"            diffuse {F(GetDiffuse() * 1.0f)}");
            _sb.AppendLine($"            phong {F(GetPhong() * 1.5f)}");
            _sb.AppendLine($"            phong_size {F(Math.Max(1f, GetPhongSize() * 1.2f))}");
            _sb.AppendLine("            specular 0.3");
            _sb.AppendLine("            roughness 0.02");
            _sb.AppendLine("            brilliance 1.2");
            _sb.AppendLine("            reflection {");
            _sb.AppendLine("                0.25");
            _sb.AppendLine("                fresnel on");
            _sb.AppendLine("                metallic 0.0");
            _sb.AppendLine("            }");
            _sb.AppendLine($"            emission rgb {V3(emission)}");
            _sb.AppendLine("        }");
        }

        private void WriteCrystalPlaneFinish(Vector3 color)
        {
            Vector3 emission = color * _emissionStrength * 0.4f;

            _sb.AppendLine("        finish {");
            _sb.AppendLine($"            ambient {F(GetAmbient() * 1.3f)}");
            _sb.AppendLine($"            diffuse {F(GetDiffuse() * 0.8f)}");
            _sb.AppendLine($"            phong {F(GetPhong() * 0.5f)}");
            _sb.AppendLine($"            phong_size {F(Math.Max(1f, GetPhongSize()))}");
            _sb.AppendLine("            brilliance 1.0");
            _sb.AppendLine("            reflection {");
            _sb.AppendLine("                0.05");
            _sb.AppendLine("                fresnel on");
            _sb.AppendLine("            }");
            _sb.AppendLine($"            emission rgb {V3(emission)}");
            _sb.AppendLine("        }");
        }

        #endregion

        #region Segment guard

        private static bool IsValidSegment(Vector3 a, Vector3 b)
        {
            float dx = a.X - b.X;
            float dy = a.Y - b.Y;
            float dz = a.Z - b.Z;
            return (dx * dx + dy * dy + dz * dz) > MIN_SEGMENT_LENGTH * MIN_SEGMENT_LENGTH;
        }

        private static bool IsFiniteVector(Vector3 v)
        {
            return !float.IsNaN(v.X) && !float.IsInfinity(v.X)
                && !float.IsNaN(v.Y) && !float.IsInfinity(v.Y)
                && !float.IsNaN(v.Z) && !float.IsInfinity(v.Z);
        }

        #endregion

        #region Atoms

        private void WriteAtoms()
        {
            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Atoms");
            _sb.AppendLine("// ------------------------------------------------------------");

            var mol = _molecule;
            int n = mol.NumberOfAtoms;

            // atom[] is the current 3D presentation (asymmetric / selected symmetry ops / packing).
            // Selective symmetry (EnabledSymmetryOps) is already applied when Presentation() rebuilds atom[].
            bool showH = Flags.Instance.ShowHydrogens;

            for (int i = 0; i < n; i++)
            {
                ref var atom = ref mol.atom[i];
                if (!atom.show) continue;
                if (atom.style == 10) continue;
                if (!showH && atom.AtomicNumber == 1) continue;

                if (!IsFiniteVector(atom.Coordinate))
                    continue;

                Vector3 color = GetAtomColorVec(i);
                string colStr = $"{F(color.X)}, {F(color.Y)}, {F(color.Z)}";

                float alpha = Math.Clamp(atom.occupancy, 0.05f, 1.0f);
                float transmit = 1.0f - alpha;

                Vector3 pos = atom.Coordinate;

                switch (atom.style)
                {
                    case 0:
                        WriteAtomSphere(i, pos, colStr, color, transmit,
                            GetVdwRadiusForPov(atom.AtomicNumber) / RuntimeIcosphere.BASE_RADIUS);
                        break;
                    case 1:
                        WriteCovalentBonds(i);
                        break;
                    case 2:
                        WriteCovalentBonds(i);
                        WriteAtomSphere(i, pos, colStr, color, transmit,
                            GetBallRadius(atom.AtomicNumber));
                        break;
                    case 3:
                        WriteCovalentBonds(i);
                        WriteAtomEllipsoid(i, pos, colStr, color, transmit);
                        break;
                    case 4:
                        WriteCovalentBonds(i);
                        WriteAtomSphere(i, pos, colStr, color, transmit,
                            GetBallRadius(atom.AtomicNumber));
                        break;
                    default:
                        WriteAtomSphere(i, pos, colStr, color, transmit,
                            GetBallRadius(atom.AtomicNumber));
                        break;
                }
            }

            _sb.AppendLine();
        }

        private void WriteAtomSphere(int index, Vector3 pos, string colStr, Vector3 color,
                                       float transmit, float radius)
        {
            float povRadius = radius * BALL_MODEL_BASE_RADIUS;
            if (povRadius <= 1e-4f) povRadius = 0.01f;
            if (!IsFiniteVector(pos)) return;

            _sb.AppendLine($"    // Atom {index}: {_molecule.atom[index].name}");
            _sb.AppendLine("    sphere {");
            _sb.AppendLine($"        {V3(pos)}, {F(povRadius)}");
            _sb.AppendLine("        pigment {");
            _sb.AppendLine($"            color rgbt <{colStr}, {F(transmit)}>");
            _sb.AppendLine("        }");
            if (transmit > 0.01f)
            {
                _sb.AppendLine("        hollow");
                _sb.AppendLine("        interior { ior 1.0 }");
            }
            WriteAtomFinish(color);
            _sb.AppendLine("    }");
        }

        private void WriteAtomEllipsoid(int index, Vector3 pos, string colStr, Vector3 color,
                                          float transmit)
        {
            ref var atom = ref _molecule.atom[index];

            bool isHydrogen = atom.AtomicNumber == 1;
            bool showHydrogenAsSphere = isHydrogen && !Flags.Instance.ShowHydrogenIsoSpheres;

            if (showHydrogenAsSphere)
            {
                float baseRadius = IsMetal(atom.AtomicNumber)
                    ? Flags.Instance.BallRadiusMetal
                    : Flags.Instance.BallRadiusNonMetal;
                float ballRadius = baseRadius * Flags.Instance.HydrogenBallScale;
                WriteAtomSphere(index, pos, colStr, color, transmit, ballRadius);
                return;
            }

            if (atom.Un == Matrix.Identity)
            {
                WriteAtomSphere(index, pos, colStr, color, transmit, GetBallRadius(atom.AtomicNumber));
                return;
            }

            float probability = Flags.Instance.ATP_Probability;

            Matrix atomMatrixXna = Matrix.Identity;
            atomMatrixXna *= atom.Transformation;
            atomMatrixXna *= atom.Un;
            atomMatrixXna *= Matrix.CreateScale(probability, probability, probability);
            atomMatrixXna *= Matrix.CreateTranslation(pos);

            float rModel = BALL_MODEL_BASE_RADIUS;

            _sb.AppendLine($"    // Atom {index}: {atom.name} (ellipsoid ADP, prob={F(probability)})");
            _sb.AppendLine("    sphere {");
            _sb.AppendLine("        <0, 0, 0>, 1");
            WriteMatrix(atomMatrixXna, "        ", rModel);
            _sb.AppendLine("        pigment {");
            _sb.AppendLine($"            color rgbt <{colStr}, {F(transmit)}>");
            _sb.AppendLine("        }");
            if (transmit > 0.01f)
            {
                _sb.AppendLine("        hollow");
                _sb.AppendLine("        interior { ior 1.0 }");
            }
            WriteAtomFinish(color);
            _sb.AppendLine("    }");

            if (_disksEnabled && !isHydrogen)
            {
                WriteEllipsoidDisks(index, pos, probability, atom.Transformation, atom.Un);
            }
        }

        private void WriteEllipsoidDisks(int index, Vector3 pos, float probability,
                                          Matrix transformation, Matrix un)
        {
            float diskThickness = _diskThickness;
            float baseRadius = _diskBaseRadius;

            Matrix shapeMatrix = transformation;
            shapeMatrix *= un;
            shapeMatrix *= Matrix.CreateScale(probability, probability, probability);

            Vector3 axisX = new Vector3(shapeMatrix.M11, shapeMatrix.M12, shapeMatrix.M13);
            Vector3 axisY = new Vector3(shapeMatrix.M21, shapeMatrix.M22, shapeMatrix.M23);
            Vector3 axisZ = new Vector3(shapeMatrix.M31, shapeMatrix.M32, shapeMatrix.M33);

            float lenX = axisX.Length();
            float lenY = axisY.Length();
            float lenZ = axisZ.Length();

            float rModel = BALL_MODEL_BASE_RADIUS;

            for (int elips = 0; elips < 3; elips++)
            {
                float sx, sy, sz;

                if (elips == 0)
                {
                    sx = (lenX > 1e-6f) ? diskThickness / (lenX * rModel) : baseRadius;
                    sy = baseRadius;
                    sz = baseRadius;
                }
                else if (elips == 1)
                {
                    sx = baseRadius;
                    sy = (lenY > 1e-6f) ? diskThickness / (lenY * rModel) : baseRadius;
                    sz = baseRadius;
                }
                else
                {
                    sx = baseRadius;
                    sy = baseRadius;
                    sz = (lenZ > 1e-6f) ? diskThickness / (lenZ * rModel) : baseRadius;
                }

                Matrix diskScale = Matrix.CreateScale(sx, sy, sz);
                Matrix diskMatrix = diskScale * shapeMatrix;

                diskMatrix.M11 *= rModel; diskMatrix.M12 *= rModel; diskMatrix.M13 *= rModel;
                diskMatrix.M21 *= rModel; diskMatrix.M22 *= rModel; diskMatrix.M23 *= rModel;
                diskMatrix.M31 *= rModel; diskMatrix.M32 *= rModel; diskMatrix.M33 *= rModel;

                diskMatrix.M41 = pos.X;
                diskMatrix.M42 = pos.Y;
                diskMatrix.M43 = pos.Z;

                _sb.AppendLine($"    // Atom {index} disk {elips} " +
                               $"(thickness={F(diskThickness)} Å, radius={F(baseRadius)})");
                _sb.AppendLine("    sphere {");
                _sb.AppendLine("        <0, 0, 0>, 1");
                _sb.AppendLine("        matrix <");
                _sb.AppendLine($"            {F(diskMatrix.M11)}, {F(diskMatrix.M12)}, {F(diskMatrix.M13)},");
                _sb.AppendLine($"            {F(diskMatrix.M21)}, {F(diskMatrix.M22)}, {F(diskMatrix.M23)},");
                _sb.AppendLine($"            {F(diskMatrix.M31)}, {F(diskMatrix.M32)}, {F(diskMatrix.M33)},");
                _sb.AppendLine($"            {F(diskMatrix.M41)}, {F(diskMatrix.M42)}, {F(diskMatrix.M43)}");
                _sb.AppendLine("        >");
                _sb.AppendLine("        pigment { color rgbt <0, 0, 0, 0> }");
                _sb.AppendLine("        finish { ambient 0 diffuse 0 phong 0 }");
                _sb.AppendLine("    }");
            }
        }

        /// <summary>
        /// Bonds of an atom, each half in the colour of its atom. As on the screen, a bond has the lower occupancy of its two
        /// atoms, and double and triple bonds are drawn as parallel sticks when they are shown.
        /// </summary>
        private void WriteCovalentBonds(int index)
        {
            ref var atom = ref _molecule.atom[index];
            if (atom.NrBondedAtoms == 0) return;

            Vector3 p1 = atom.Coordinate;

            float povStickRadius = Flags.Instance.StickRadius * ROD_BASE_RADIUS;
            if (povStickRadius <= 1e-5f) povStickRadius = 0.005f;

            for (int j = 0; j < atom.NrBondedAtoms; j++)
            {
                int otherIdx = atom.BondedAtom[j];
                if (otherIdx < 0 || otherIdx >= _molecule.NumberOfAtoms) continue;

                ref var other = ref _molecule.atom[otherIdx];
                if (!other.show || other.style == 10) continue;
                if (!Flags.Instance.ShowHydrogens && other.AtomicNumber == 1) continue;
                if (otherIdx < index) continue;

                Vector3 p2 = other.Coordinate;

                if (!IsValidSegment(p1, p2)) continue;

                Vector3 mid = (p1 + p2) * 0.5f;

                if (!IsValidSegment(p1, mid)) continue;
                if (!IsValidSegment(mid, p2)) continue;

                Vector3 colorA = GetAtomColorVec(index);
                Vector3 colorB = GetAtomColorVec(otherIdx);
                string colA = $"{F(colorA.X)}, {F(colorA.Y)}, {F(colorA.Z)}";
                string colB = $"{F(colorB.X)}, {F(colorB.Y)}, {F(colorB.Z)}";

                _sb.AppendLine($"    // Bond {index}({atom.name})-{otherIdx}({other.name})");

                float occupancy = Math.Clamp(Math.Min(atom.occupancy, other.occupancy), 0.05f, 1f);
                float transmit = 1f - occupancy;

                int order = Flags.Instance.ShowMultipleBonds && atom.BondOrder != null && j < atom.BondOrder.Length
                    ? atom.BondOrder[j] : 1;
                if (order != 2 && order != 3)
                {
                    WriteCylinderSegment(p1, mid, povStickRadius, colA, colorA, transmit);
                    WriteCylinderSegment(mid, p2, povStickRadius, colB, colorB, transmit);
                    continue;
                }

                // the same parallel sticks as in EnqueueMultipleBondSticks
                Vector3 dir = Vector3.Normalize(p2 - p1);
                Vector3 perp = Vector3.Cross(dir, Vector3.UnitY);
                if (perp.LengthSquared() < 0.01f) perp = Vector3.Cross(dir, Vector3.UnitX);
                perp.Normalize();
                float shift = povStickRadius * 1.3f;
                for (int side = -1; side <= 1; side++)
                {
                    if (side == 0 && order == 2) continue;
                    Vector3 off = perp * (shift * side);
                    WriteCylinderSegment(p1 + off, mid + off, povStickRadius, colA, colorA, transmit);
                    WriteCylinderSegment(mid + off, p2 + off, povStickRadius, colB, colorB, transmit);
                }
            }
        }

        private void WriteCylinderSegment(Vector3 a, Vector3 b, float radius,
                                            string colStr, Vector3 color, float transmit)
        {
            if (!IsValidSegment(a, b)) return;

            _sb.AppendLine("    cylinder {");
            _sb.AppendLine($"        {V3(a)}, {V3(b)}, {F(radius)}");
            _sb.AppendLine("        pigment {");
            _sb.AppendLine($"            color rgbt <{colStr}, {F(transmit)}>");
            _sb.AppendLine("        }");
            if (transmit > 0.01f)
            {
                _sb.AppendLine("        hollow");
                _sb.AppendLine("        interior { ior 1.0 }");
            }
            WriteAtomFinish(color);
            _sb.AppendLine("    }");
        }

        #endregion

        #region Hydrogen bonds

        private void WriteHydrogenBonds()
        {
            var mol = _molecule;
            if (mol == null) return;

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Hydrogen bonds");
            _sb.AppendLine("// ------------------------------------------------------------");

            float hbRadius = Flags.Instance.HBondThickness * ROD_BASE_RADIUS;
            if (hbRadius <= 1e-5f) hbRadius = 0.005f;

            float dashLen = Math.Max(Flags.Instance.HBondDashLength, 0.01f);
            float gapLen = Math.Max(Flags.Instance.HBondGapLength, 0.01f);
            bool dashed = Flags.Instance.HBondDashed;

            for (int i = 0; i < mol.NumberOfAtoms; i++)
            {
                ref var atom = ref mol.atom[i];
                if (!atom.show || !atom.UseForHBonds) continue;
                if (atom.H_NrBondedAtoms == 0) continue;
                if (!IsFiniteVector(atom.Coordinate)) continue;

                Vector3 donorPos = atom.Coordinate;

                for (int j = 0; j < atom.H_NrBondedAtoms; j++)
                {
                    int acceptorIdx = atom.H_BondedAtom[j];
                    if (acceptorIdx < 0 || acceptorIdx >= mol.NumberOfAtoms) continue;
                    if (!mol.atom[acceptorIdx].show || !mol.atom[acceptorIdx].UseForHBonds) continue;
                    if (acceptorIdx < i) continue;

                    Vector3 acceptorPos = mol.atom[acceptorIdx].Coordinate;

                    if (!IsValidSegment(donorPos, acceptorPos)) continue;

                    Vector3 greenCol = Flags.Instance.HBondColor;
                    string col = $"{F(greenCol.X)}, {F(greenCol.Y)}, {F(greenCol.Z)}";

                    if (dashed)
                        WriteDashedCylinder(donorPos, acceptorPos, hbRadius, dashLen, gapLen, col, greenCol);
                    else
                        WriteSolidCylinderGreen(donorPos, acceptorPos, hbRadius, col, greenCol);
                }
            }

            _sb.AppendLine();
        }

        private void WriteSolidCylinderGreen(Vector3 a, Vector3 b, float radius,
                                                string colStr, Vector3 color)
        {
            if (!IsValidSegment(a, b)) return;

            _sb.AppendLine("    cylinder {");
            _sb.AppendLine($"        {V3(a)}, {V3(b)}, {F(radius)}");
            _sb.AppendLine($"        pigment {{ color rgb <{colStr}> }}");
            WriteLineFinish(color);
            _sb.AppendLine("    }");
        }

        private void WriteDashedCylinder(Vector3 a, Vector3 b, float radius,
                                          float dashLen, float gapLen, string colStr, Vector3 color)
        {
            Vector3 dir = b - a;
            float len = dir.Length();

            if (len < 1e-3f) return;
            dir /= len;

            dashLen = Math.Max(dashLen, 0.01f);
            gapLen = Math.Max(gapLen, 0.01f);

            float pattern = dashLen + gapLen;
            if (pattern <= 1e-4f) pattern = 0.1f;

            int segments = (int)(len / pattern);
            float remaining = len - segments * pattern;

            for (int k = 0; k < segments; k++)
            {
                float t0 = (k * pattern) / len;
                float t1 = (k * pattern + dashLen) / len;
                Vector3 p0 = a + dir * (t0 * len);
                Vector3 p1 = a + dir * (t1 * len);

                if (!IsValidSegment(p0, p1)) continue;

                WriteSolidCylinderGreen(p0, p1, radius, colStr, color);
            }

            if (remaining > 1e-3f)
            {
                float t0 = (segments * pattern) / len;
                float t1 = Math.Min(1.0f, (segments * pattern + dashLen) / len);
                if (t1 > t0 + 1e-4f)
                {
                    Vector3 p0 = a + dir * (t0 * len);
                    Vector3 p1 = a + dir * (t1 * len);

                    if (IsValidSegment(p0, p1))
                        WriteSolidCylinderGreen(p0, p1, radius, colStr, color);
                }
            }
        }

        #endregion

        #region Unit cell

        private void WriteUnitCell()
        {
            var mol = _molecule;
            if (mol.UnitCellFrame == null || mol.UnitCellFrame.Count == 0) return;

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Unit cell");
            _sb.AppendLine("// ------------------------------------------------------------");

            float cellRadius = Flags.Instance.StickRadius * 0.8f * ROD_BASE_RADIUS;
            if (cellRadius <= 1e-5f) cellRadius = 0.005f;

            for (int i = 0; i < mol.UnitCellFrame.Count; i++)
            {
                var edge = mol.UnitCellFrame[i];

                if (edge.distance < 1e-3f) continue;

                float cz = MathF.Cos(edge.AngleZ);
                float sz = MathF.Sin(edge.AngleZ);
                float cxy = MathF.Cos(edge.AngleXY);
                float sxy = MathF.Sin(edge.AngleXY);

                Vector3 dirXna = new Vector3(cz * cxy, cz * sxy, -sz);

                Vector3 startXna = edge.position;
                Vector3 endXna = edge.position + dirXna * edge.distance;

                if (!IsFiniteVector(startXna) || !IsFiniteVector(endXna)) continue;
                if (!IsValidSegment(startXna, endXna)) continue;

                Vector3 edgeColor = Saturate(edge.color, _saturationBoost);
                string colStr = $"{F(edgeColor.X)}, {F(edgeColor.Y)}, {F(edgeColor.Z)}";

                _sb.AppendLine("    cylinder {");
                _sb.AppendLine($"        {V3(startXna)}, {V3(endXna)}, {F(cellRadius)}");
                _sb.AppendLine($"        pigment {{ color rgb <{colStr}> }}");
                WriteLineFinish(edgeColor);
                _sb.AppendLine("    }");
            }

            _sb.AppendLine();
        }

        /// <summary>
        /// Labels a, b, c at the ends of the cell edges from the origin, as on the screen (Unit Cell Frame window:
        /// same colours, same default offsets or the positions set with Move Labels). POV-Ray has no billboards:
        /// each label is a text object placed outside the transformed union, at the transformed corner, in the
        /// plane of the screen (x along the screen right, y along the screen up), with a height that is a fixed
        /// fraction of the image height, so that it looks as in TAL. Font: timrom.ttf (POV-Ray standard).
        /// </summary>
        private void WriteCellAxisLabels()
        {
            var mol = _molecule;
            if (mol.UnitCellFrame == null || mol.UnitCellFrame.Count < 9) return;
            mol.EnsureAxisLabelOffsets();

            // camera as written by WriteCamera / WriteViewCamera
            Vector3 camPos, target; float halfVRad; bool ortho = false; float orthoHalfH = 1f;
            if (_view != null)
            {
                camPos = _view.CameraPos; target = _view.Target;
                ortho = _view.Orthographic; orthoHalfH = _view.OrthoHalfHeight;
                halfVRad = MathHelper.ToRadians(Math.Max(0.1f, _view.FovVerticalDeg)) * 0.5f;
            }
            else
            {
                var camera = MainForm.Instance?.GetActiveCamera();
                camPos = camera?.g_cameraPos ?? new Vector3(0, 0, 80);
                target = camera?.g_targetPos ?? Vector3.Zero;
                halfVRad = MathHelper.ToRadians(Math.Max(0.1f, camera?.PerspectiveAngle ?? 45f)) * 0.5f;
            }
            Vector3 d = SafeNormalize(target - camPos, new Vector3(0, 0, -1));
            Vector3 right = Vector3.Cross(d, Vector3.Up);
            if (right.LengthSquared() < 1e-8f) right = Vector3.Cross(d, Vector3.Backward);
            right = Vector3.Normalize(right);
            Vector3 up = Vector3.Normalize(Vector3.Cross(right, d));
            float aspect = GetAspectRatio();

            string[] names = { "a", "b", "c" };
            Vector3[] colors = { new Vector3(1f, 0f, 0f), new Vector3(50f, 205f, 50f) / 255f, new Vector3(100f, 149f, 237f) / 255f };
            int[] endEdgeIndex = { 3, 6, 8 };
            float[] defOx = { 0.014f, -0.010f, 0.006f };   // same defaults as Draw.Labels (fractions of the half screen)
            float[] defOy = { -0.006f, -0.012f, -0.022f };
            float sizeFrac = 0.045f * Math.Max(0.35f, Flags.Instance.AxisLabelScale);   // label height / image height

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Unit cell axis labels (text in the plane of the screen)");
            _sb.AppendLine("// ------------------------------------------------------------");
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = Vector3.Transform(mol.UnitCellFrame[endEdgeIndex[i]].position, _worldMatrix);
                if (!IsFiniteVector(p)) continue;
                float dist = Math.Max(1e-3f, Vector3.Dot(p - camPos, d));
                float halfH = ortho ? orthoHalfH : dist * MathF.Tan(halfVRad);   // half of the screen height at the label
                float halfW = halfH * aspect;
                var off = mol.AxisLabelOffsets[i];
                float ox = off.IsCustom ? off.OffsetX : defOx[i];
                float oy = off.IsCustom ? off.OffsetY : defOy[i];
                Vector3 pos = p + right * (ox * halfW) - up * (oy * halfH);   // screen y grows downwards
                float h = sizeFrac * 2f * halfH;

                Vector3 c = Saturate(colors[i], _saturationBoost);
                _sb.AppendLine($"#declare TalAxisLabel_{names[i]} = text {{ ttf \"timrom.ttf\" \"{names[i]}\" 0.15, 0 }}");
                _sb.AppendLine($"object {{ TalAxisLabel_{names[i]}");
                _sb.AppendLine($"    translate -(min_extent(TalAxisLabel_{names[i]}) + max_extent(TalAxisLabel_{names[i]})) / 2");
                _sb.AppendLine($"    scale {F(h)}");
                _sb.AppendLine($"    pigment {{ color rgb <{F(c.X)}, {F(c.Y)}, {F(c.Z)}> }}");
                _sb.AppendLine("    finish { ambient 0.6 diffuse 0.4 }");
                _sb.AppendLine("    no_shadow");
                _sb.AppendLine("    matrix <");
                _sb.AppendLine($"        {F(right.X)}, {F(right.Y)}, {F(right.Z)},");
                _sb.AppendLine($"        {F(up.X)}, {F(up.Y)}, {F(up.Z)},");
                _sb.AppendLine($"        {F(d.X)}, {F(d.Y)}, {F(d.Z)},");
                _sb.AppendLine($"        {F(pos.X)}, {F(pos.Y)}, {F(pos.Z)}");
                _sb.AppendLine("    >");
                _sb.AppendLine("}");
            }
            _sb.AppendLine();
        }

        /// <summary>
        /// Colour scale of the property colouring (atoms coloured by charge or hydrophobicity, or cavities coloured
        /// by a property), as the scale in the lower right corner of the TAL view: title, gradient bar with the
        /// colours of ColorManager (same range and contrast, saturated as the exported colours) and the min / mid / max
        /// labels, on a dark translucent panel. It is placed in the plane of the screen just in front of the camera,
        /// in the corner of the rendered image (sizes in units of the half image height, so independent of +W/+H).
        /// </summary>
        private void WriteColorLegend()
        {
            int mode = Flags.Instance.ColorMode;
            ColorManager.PropertyType type = ColorManager.PropertyType.None;
            string title = ""; float contrast = 1f;
            if (mode == 5) { type = ColorManager.PropertyType.Charge; title = "Charge"; contrast = Flags.Instance.AtomColorContrast; }
            else if (mode == 6) { type = ColorManager.PropertyType.Hydrophobicity; title = "Hydrophobicity"; contrast = Flags.Instance.AtomColorContrast; }
            else if (_writingCavities && _cavityDrawMode == (int)CavityRenderer.DrawMode.CavityColorMap)
            {
                switch (Flags.Instance.CavityPropertyType)
                {
                    case 0: type = ColorManager.PropertyType.Charge; title = "Cavity Charge"; break;
                    case 1: type = ColorManager.PropertyType.Hydrophobicity; title = "Cavity Hydrophobicity"; break;
                    case 2: type = ColorManager.PropertyType.AtomicNumber; title = "Cavity Atomic Number"; break;
                    case 3: type = ColorManager.PropertyType.VdWRadius; title = "Cavity VdW Radius"; break;
                    case 4: type = ColorManager.PropertyType.Occupancy; title = "Cavity Occupancy"; break;
                }
                contrast = ColorManager.CavityContrast(type);
            }
            if (type == ColorManager.PropertyType.None) return;

            // camera frame (as for the axis labels)
            Vector3 camPos, target;
            if (_view != null) { camPos = _view.CameraPos; target = _view.Target; }
            else
            {
                var camera = MainForm.Instance?.GetActiveCamera();
                camPos = camera?.g_cameraPos ?? new Vector3(0, 0, 80);
                target = camera?.g_targetPos ?? Vector3.Zero;
            }
            Vector3 d = SafeNormalize(target - camPos, new Vector3(0, 0, -1));
            Vector3 right = Vector3.Cross(d, Vector3.Up);
            if (right.LengthSquared() < 1e-8f) right = Vector3.Cross(d, Vector3.Backward);
            right = Vector3.Normalize(right);
            Vector3 up = Vector3.Normalize(Vector3.Cross(right, d));
            float ld = 0.02f * Math.Max(1f, (target - camPos).Length());   // just in front of the camera, before the scene
            Vector3 o = camPos + d * ld;

            var range = ColorManager.GetScaleRange(type, contrast);
            var labels = ColorManager.GetScaleLabels(type, contrast);
            string Esc(string t) => (t ?? "").Replace("\\", "/").Replace("\"", "'");
            string minL = Esc(labels.min), midL = Esc(labels.mid), maxL = Esc(labels.max);

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine($"//  Colour scale: {title}, range {F(range.min)} … {F(range.max)}");
            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("#declare TalAR = image_width/image_height;");
            _sb.AppendLine(_view != null && _view.Orthographic
                ? "#declare TalHH = TalOrthoHH;   // half image height in the plane of the scale"
                : $"#declare TalHH = {F(ld)} * tan(radians(TalCamAngle/2)) / TalAR;   // half image height at the scale");
            _sb.AppendLine("#declare TalHW = TalHH * TalAR;");
            // bar: width 0.42, height 0.045 (units of TalHH); right margin 0.08; bar bottom 0.70 below the centre
            _sb.AppendLine("#declare TalBw = 0.42 * TalHH; #declare TalBh = 0.045 * TalHH;");
            _sb.AppendLine("#declare TalBx0 = TalHW - 0.08 * TalHH - TalBw; #declare TalBy0 = -0.70 * TalHH;");
            _sb.AppendLine("#declare TalTh = 0.050 * TalHH;   // label height");
            _sb.AppendLine("#macro TalLegendText(S, X, Y, H)");
            _sb.AppendLine("    #local T = text { ttf \"timrom.ttf\" S 0.01, 0 }");
            _sb.AppendLine("    object { T translate -<(min_extent(T).x + max_extent(T).x) / 2, 0, 0> scale H translate <X, Y, -0.002 * TalHH>");
            _sb.AppendLine("        pigment { color rgb <1, 1, 1> } finish { ambient 0 diffuse 0 emission 1 } }");
            _sb.AppendLine("#end");
            _sb.AppendLine("union {");
            // background panel
            _sb.AppendLine("    box { <TalBx0 - 0.06 * TalHH, TalBy0 - 1.9 * TalTh, 0.001 * TalHH>, <TalBx0 + TalBw + 0.06 * TalHH, TalBy0 + TalBh + 1.9 * TalTh, 0.002 * TalHH>");
            _sb.AppendLine("        pigment { color rgbt <0, 0, 0, 0.45> } finish { ambient 0 diffuse 0 emission 0 } }");
            // gradient bar
            _sb.AppendLine("    box { <0, 0, 0>, <0.99999, 1, 0.0005>");
            _sb.AppendLine("        pigment { gradient x color_map {");
            const int N = 40;
            for (int i = 0; i <= N; i++)
            {
                float t = i / (float)N;
                Vector4 c4 = ColorManager.ValueToVector4(range.min + t * (range.max - range.min), type, contrast);
                Vector3 c = Saturate(new Vector3(c4.X, c4.Y, c4.Z), _saturationBoost);
                _sb.AppendLine($"            [{F(t)} color rgb <{F(c.X)}, {F(c.Y)}, {F(c.Z)}>]");
            }
            _sb.AppendLine("        } }");
            _sb.AppendLine("        finish { ambient 0 diffuse 0 emission 1 }");
            _sb.AppendLine("        scale <TalBw, TalBh, TalHH> translate <TalBx0, TalBy0, 0> }");
            // labels: min / mid / max below the bar, title above
            _sb.AppendLine($"    TalLegendText(\"{minL}\", TalBx0, TalBy0 - 1.3 * TalTh, TalTh)");
            if (!string.IsNullOrEmpty(midL))
                _sb.AppendLine($"    TalLegendText(\"{midL}\", TalBx0 + TalBw / 2, TalBy0 - 1.3 * TalTh, TalTh)");
            _sb.AppendLine($"    TalLegendText(\"{maxL}\", TalBx0 + TalBw, TalBy0 - 1.3 * TalTh, TalTh)");
            _sb.AppendLine($"    TalLegendText(\"{Esc(title)}\", TalBx0 + TalBw / 2, TalBy0 + TalBh + 0.45 * TalTh, 1.1 * TalTh)");
            _sb.AppendLine("    no_shadow");
            _sb.AppendLine("    matrix <");
            _sb.AppendLine($"        {F(right.X)}, {F(right.Y)}, {F(right.Z)},");
            _sb.AppendLine($"        {F(up.X)}, {F(up.Y)}, {F(up.Z)},");
            _sb.AppendLine($"        {F(d.X)}, {F(d.Y)}, {F(d.Z)},");
            _sb.AppendLine($"        {F(o.X)}, {F(o.Y)}, {F(o.Z)}");
            _sb.AppendLine("    >");
            _sb.AppendLine("}");
            _sb.AppendLine();
        }

        #endregion

        #region Crystal Planes

        private void WriteCrystalPlanes()
        {
            var planes = _molecule.Planes;
            if (planes == null || planes.Count == 0) return;

            var visible = new List<CrystalPlane>();
            foreach (var p in planes)
            {
                if (p == null || !p.Visible) continue;
                if (p.Corners == null || p.Corners.Length < 4) continue;
                visible.Add(p);
            }

            if (visible.Count == 0) return;

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine($"//  Crystal planes ({visible.Count})");
            _sb.AppendLine("// ------------------------------------------------------------");

            Vector3 negShift = -_molecule.MoleculeShift;

            foreach (var plane in visible)
            {
                Vector3 c0 = plane.Corners[0] + negShift;
                Vector3 c1 = plane.Corners[1] + negShift;
                Vector3 c2 = plane.Corners[2] + negShift;
                Vector3 c3 = plane.Corners[3] + negShift;

                if (!IsFiniteVector(c0) || !IsFiniteVector(c1) ||
                    !IsFiniteVector(c2) || !IsFiniteVector(c3))
                    continue;

                Vector3 rawCol = new Vector3(
                    plane.Color.R / 255f,
                    plane.Color.G / 255f,
                    plane.Color.B / 255f);
                Vector3 col = Saturate(rawCol, _saturationBoost);
                string colStr = $"{F(col.X)}, {F(col.Y)}, {F(col.Z)}";

                float alpha = plane.Transparent ? 0.35f : 0.85f;
                float transmit = 1.0f - alpha;

                _sb.AppendLine($"    // Plane: {plane.Name} ({plane.GetDescription()})");

                _sb.AppendLine("    mesh2 {");
                _sb.AppendLine("        vertex_vectors {");
                _sb.AppendLine("            4,");
                _sb.AppendLine($"            {V3(c0)},");
                _sb.AppendLine($"            {V3(c1)},");
                _sb.AppendLine($"            {V3(c2)},");
                _sb.AppendLine($"            {V3(c3)}");
                _sb.AppendLine("        }");
                _sb.AppendLine("        face_indices {");
                _sb.AppendLine("            2,");
                _sb.AppendLine("            <0, 1, 2>,");
                _sb.AppendLine("            <0, 2, 3>");
                _sb.AppendLine("        }");
                _sb.AppendLine("        inside_vector <0, 0, 1>");
                _sb.AppendLine("        pigment {");
                _sb.AppendLine($"            color rgbt <{colStr}, {F(transmit)}>");
                _sb.AppendLine("        }");
                WriteCrystalPlaneFinish(col);
                _sb.AppendLine("    }");

                Vector3 edgeRaw = rawCol * 0.7f;
                Vector3 edgeCol = Saturate(edgeRaw, _saturationBoost);
                string edgeColStr = $"{F(edgeCol.X)}, {F(edgeCol.Y)}, {F(edgeCol.Z)}";

                const float edgeRadius = 0.025f;

                WritePlaneEdge(c0, c1, edgeRadius, edgeColStr, edgeCol);
                WritePlaneEdge(c1, c2, edgeRadius, edgeColStr, edgeCol);
                WritePlaneEdge(c2, c3, edgeRadius, edgeColStr, edgeCol);
                WritePlaneEdge(c3, c0, edgeRadius, edgeColStr, edgeCol);
            }

            _sb.AppendLine();
        }

        private void WritePlaneEdge(Vector3 a, Vector3 b, float radius,
                                     string colStr, Vector3 color)
        {
            if (!IsValidSegment(a, b)) return;

            _sb.AppendLine("    cylinder {");
            _sb.AppendLine($"        {V3(a)}, {V3(b)}, {F(radius)}");
            _sb.AppendLine($"        pigment {{ color rgb <{colStr}> }}");
            WriteLineFinish(color);
            _sb.AppendLine("    }");
        }

        #endregion

        #region Symmetry elements, contacts, aromatic rings, forces

        private static string Rgb(Vector3 c) => $"<{F(c.X)}, {F(c.Y)}, {F(c.Z)}>";

        private void WriteSolidFinish()
        {
            _sb.AppendLine($"        finish {{ ambient {F(Math.Max(0.25f, GetAmbient()))} diffuse {F(GetDiffuse())} " +
                           $"phong {F(GetPhong() * 0.4f)} phong_size {F(Math.Max(1f, GetPhongSize()))} }}");
        }

        private void WriteRod(Vector3 a, Vector3 b, float radius, Vector3 color)
        {
            if (radius <= 0f || !IsFiniteVector(a) || !IsFiniteVector(b) || !IsValidSegment(a, b)) return;
            _sb.AppendLine("    cylinder {");
            _sb.AppendLine($"        {V3(a)}, {V3(b)}, {F(radius)}");
            _sb.AppendLine($"        pigment {{ color rgb {Rgb(color)} }}");
            WriteSolidFinish();
            _sb.AppendLine("    }");
        }

        private void WriteDashedRod(Vector3 a, Vector3 b, float radius, float dash, float gap, Vector3 color)
        {
            float total = Vector3.Distance(a, b);
            if (total < 1e-4f) return;
            dash = Math.Max(0.01f, dash);
            gap = Math.Max(0.01f, gap);
            Vector3 dir = (b - a) / total;
            for (float t = 0f; t < total; t += dash + gap)
                WriteRod(a + dir * t, a + dir * Math.Min(total, t + dash), radius, color);
        }

        private void WriteArrowHead(Vector3 basePos, Vector3 tip, float radius, Vector3 color)
        {
            if (radius <= 0f || !IsFiniteVector(basePos) || !IsFiniteVector(tip) || !IsValidSegment(basePos, tip)) return;
            _sb.AppendLine("    cone {");
            _sb.AppendLine($"        {V3(basePos)}, {F(radius)}, {V3(tip)}, 0");
            _sb.AppendLine($"        pigment {{ color rgb {Rgb(color)} }}");
            WriteSolidFinish();
            _sb.AppendLine("    }");
        }

        /// <summary>Flat symbol of the order of an axis (triangle, square, hexagon), as DrawAxisMarker on the screen.</summary>
        private void WriteAxisMarker(Vector3 pos, Vector3 dir, int order, Vector3 color)
        {
            if (order < 3) return;
            float size = Flags.Instance.SymmetryMarkerSize;
            Vector3 up = Math.Abs(Vector3.Dot(dir, Vector3.UnitY)) < 0.9f ? Vector3.UnitY : Vector3.UnitX;
            Vector3 s1 = Vector3.Normalize(Vector3.Cross(dir, up));
            Vector3 s2 = Vector3.Normalize(Vector3.Cross(dir, s1));
            float rot = order == 4 ? MathHelper.PiOver4 : -MathHelper.PiOver2;
            Vector3 Corner(int i)
            {
                float a = rot + i * MathHelper.TwoPi / order;
                return pos + (MathF.Cos(a) * s1 + MathF.Sin(a) * s2) * size;
            }
            _sb.AppendLine("    mesh {");
            for (int i = 0; i < order; i++)
                _sb.AppendLine($"        triangle {{ {V3(pos)}, {V3(Corner(i))}, {V3(Corner((i + 1) % order))} }}");
            WriteFlatSymbolEnd(color);
            if (order == 6) WriteRing(pos, dir, size * 0.45f, color);
        }

        private void WriteRing(Vector3 center, Vector3 axis, float radius, Vector3 color)
        {
            if (radius <= 0f || axis.LengthSquared() < 1e-9f) return;
            _sb.AppendLine("    disc {");
            _sb.AppendLine($"        {V3(center)}, {V3(Vector3.Normalize(axis))}, {F(radius)}, {F(radius * 0.75f)}");
            WriteFlatSymbolEnd(color);
        }

        /// <summary>Plain colour without shading or shadow, as the symbols are drawn on the screen; closes the object.</summary>
        private void WriteFlatSymbolEnd(Vector3 color)
        {
            _sb.AppendLine($"        pigment {{ color rgb {Rgb(color)} }}");
            _sb.AppendLine("        finish { ambient 0 diffuse 0 emission 1 }");
            _sb.AppendLine("        no_shadow");
            _sb.AppendLine("    }");
        }

        /// <summary>
        /// Symmetry elements with the same geometry and colours as in the view: axes with arrowheads and symbols (screw axes
        /// dashed), planes with their opacity, edges and glide arrows, inversion centres.
        /// </summary>
        private void WriteSymmetryElements()
        {
            var doc = _exportDoc ?? MainForm.Instance?.GetActiveDocument();
            var renderer = doc?.GetSymmetryElementsRenderer();
            if (renderer == null || renderer.Elements == null || renderer.Elements.Count == 0) return;

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Symmetry elements");
            _sb.AppendLine("// ------------------------------------------------------------");

            var f = Flags.Instance;
            float axisRadius = Math.Max(0.002f, f.SymmetryAxisThickness);

            foreach (var el in renderer.Elements)
            {
                if (!CellSymmetryRenderer.ShouldDraw(el)) continue;

                var col = CellSymmetryRenderer.GetColorForElement(el.Kind, el.Order, el.ScrewSubscript);
                Vector3 color = new Vector3(col.R / 255f, col.G / 255f, col.B / 255f);

                switch (el.Kind)
                {
                    case CellSymElementKind.RotationAxis:
                    case CellSymElementKind.ScrewAxis:
                    case CellSymElementKind.RotoinversionAxis:
                        WriteSymmetryAxis(el, axisRadius, color);
                        break;

                    case CellSymElementKind.MirrorPlane:
                    case CellSymElementKind.GlidePlane:
                        WriteSymmetryPlane(el, axisRadius, color, el.Kind == CellSymElementKind.GlidePlane);
                        break;

                    case CellSymElementKind.InversionCenter:
                        float r = Math.Max(0.01f, f.SymmetryCenterRadius);
                        _sb.AppendLine("    sphere {");
                        _sb.AppendLine($"        {V3(el.Point)}, {F(r)}");
                        _sb.AppendLine($"        pigment {{ color rgb {Rgb(color)} }}");
                        WriteSolidFinish();
                        _sb.AppendLine("    }");
                        foreach (var axis in new[] { Vector3.UnitX, Vector3.UnitY, Vector3.UnitZ })
                            WriteRod(el.Point - axis * (r * 1.6f), el.Point + axis * (r * 1.6f), axisRadius * 0.6f, color);
                        break;
                }
            }
            _sb.AppendLine();
        }

        private void WriteSymmetryAxis(CellSymElement el, float radius, Vector3 color)
        {
            Vector3 dir = el.Direction.LengthSquared() > 1e-9f ? Vector3.Normalize(el.Direction) : Vector3.UnitZ;
            float length = Vector3.Distance(el.SegmentStart, el.SegmentEnd);
            // only rotoinversion axes may come without a segment (the centre alone)
            bool hasSegment = el.HasSegment || el.Kind != CellSymElementKind.RotoinversionAxis;
            if (hasSegment && length > 1e-4f)
            {
                CellSymmetryRenderer.ArrowHeadSize(length, out float headLen, out float headRad);
                Vector3 lineEnd = el.SegmentEnd - dir * headLen;
                if (el.Kind == CellSymElementKind.ScrewAxis)
                {
                    float dash = CellSymmetryRenderer.GetScrewDashLength(el.Order, el.ScrewSubscript);
                    WriteDashedRod(el.SegmentStart, lineEnd, radius, dash, dash * 0.6f, color);
                }
                else WriteRod(el.SegmentStart, lineEnd, radius, color);
                WriteArrowHead(lineEnd, el.SegmentEnd, headRad, color);
                WriteAxisMarker(el.SegmentEnd - dir * (headLen + CellSymmetryRenderer.MARKER_GAP + Flags.Instance.SymmetryMarkerSize * 0.8f),
                    dir, el.Order, color);
            }
            if (el.Kind == CellSymElementKind.RotoinversionAxis && el.HasCenter)
                WriteRing(el.CenterPoint, dir, Flags.Instance.SymmetryMarkerSize * 0.55f, color);
        }

        private void WriteSymmetryPlane(CellSymElement el, float radius, Vector3 color, bool glide)
        {
            var poly = el.Polygon;
            if (poly == null || poly.Length < 3) return;
            float alpha = Math.Clamp(glide ? Flags.Instance.SymmetryGlideAlpha : Flags.Instance.SymmetryMirrorAlpha, 0f, 1f);

            _sb.AppendLine("    mesh {");
            for (int i = 1; i < poly.Length - 1; i++)
                _sb.AppendLine($"        triangle {{ {V3(poly[0])}, {V3(poly[i])}, {V3(poly[i + 1])} }}");
            _sb.AppendLine($"        pigment {{ color rgbt <{F(color.X)}, {F(color.Y)}, {F(color.Z)}, {F(1f - alpha)}> }}");
            _sb.AppendLine("        finish { ambient 0 diffuse 0 emission 1 }");
            _sb.AppendLine("        no_shadow");
            _sb.AppendLine("    }");

            for (int i = 0; i < poly.Length; i++)
                WriteRod(poly[i], poly[(i + 1) % poly.Length], radius * 0.8f, color);

            if (!glide || el.Direction.LengthSquared() < 1e-8f) return;
            Vector3 dir = Vector3.Normalize(el.Direction);
            float len = CellSymmetryRenderer.GLIDE_ARROW_LEN;
            Vector3 tail = el.Point - dir * (len * 0.5f), tip = el.Point + dir * (len * 0.5f);
            CellSymmetryRenderer.ArrowHeadSize(len * 1.2f, out float headLen, out float headRad);
            Vector3 lineEnd = tip - dir * (headLen * 0.8f);
            WriteRod(tail, lineEnd, radius * 0.7f, color);
            WriteArrowHead(lineEnd, tip, headRad * 0.8f, color);
        }

        /// <summary>Short contacts as red dashed lines (DrawContacts), every contact once.</summary>
        private void WriteShortContacts()
        {
            var mol = _molecule;
            if (mol == null) return;
            var f = Flags.Instance;
            var written = new HashSet<(int, int)>();
            for (int i = 0; i < mol.NumberOfAtoms; i++)
            {
                ref var atom = ref mol.atom[i];
                if (atom.ContactCount == 0 || !atom.show || !atom.UseForShortContacts || atom.ContactAtom == null) continue;
                for (int j = 0; j < atom.ContactCount && j < atom.ContactAtom.Length; j++)
                {
                    int other = atom.ContactAtom[j];
                    if (other < 0 || other >= mol.NumberOfAtoms) continue;
                    if (!mol.atom[other].show || !mol.atom[other].UseForShortContacts) continue;
                    if (!written.Add((Math.Min(i, other), Math.Max(i, other)))) continue;
                    WriteDashedRod(atom.Coordinate, mol.atom[other].Coordinate, f.ExpandContactsLineThickness,
                        f.ExpandContactsDashLength, f.ExpandContactsGapLength, new Vector3(1f, 0f, 0f));
                }
            }
        }

        /// <summary>Dashed circles in the aromatic rings (DrawAromaticRings).</summary>
        private void WriteAromaticRings()
        {
            if (!Flags.Instance.ShowAromaticRings || _molecule?.AromaticRings == null) return;
            const int Segments = 24;
            float radius = Flags.Instance.StickRadius * 0.6f;
            var gray = new Vector3(0.55f, 0.55f, 0.55f);
            foreach (var ring in _molecule.AromaticRings)
            {
                if (ring.AtomIndices == null || ring.AtomIndices.Count < 5 || ring.Normal.LengthSquared() < 1e-8f) continue;
                Vector3 n = Vector3.Normalize(ring.Normal);
                Vector3 u = Vector3.Cross(n, Vector3.UnitY);
                if (u.LengthSquared() < 0.01f) u = Vector3.Cross(n, Vector3.UnitX);
                u.Normalize();
                Vector3 v = Vector3.Normalize(Vector3.Cross(n, u));
                float r = ring.Radius < 0.2f ? 0.8f : ring.Radius;
                for (int s = 0; s < Segments; s += 2)
                {
                    float a1 = s * MathHelper.TwoPi / Segments, a2 = (s + 1) * MathHelper.TwoPi / Segments;
                    WriteRod(ring.Center + (u * MathF.Cos(a1) + v * MathF.Sin(a1)) * r,
                             ring.Center + (u * MathF.Cos(a2) + v * MathF.Sin(a2)) * r, radius, gray);
                }
            }
        }

        /// <summary>Force arrows of the atoms and between the molecules, with the lengths and colours of DrawForceArrows.</summary>
        private void WriteForceArrows()
        {
            var f = Flags.Instance;
            if (_molecule?.atom == null || (!f.ShowForces && !f.ShowIntermolecular)) return;
            float headScale = f.ForceConePositionScale < 0.05f ? 50f / 30f : f.ForceConePositionScale;

            void Arrow(Vector3 origin, Vector3 dir, float shaft, float radius, Vector3 color)
            {
                Vector3 end = origin + dir * shaft;
                WriteRod(origin, end, radius, color);
                WriteArrowHead(end, end + dir * (0.5f * headScale), radius * headScale, color);
            }

            if (f.ShowForces)
            {
                void Force(Vector3 origin, Vector3 force, bool enabled, Vector3 color)
                {
                    float mag = force.Length();
                    if (!enabled || mag < 1e-5f) return;
                    Arrow(origin, force / mag, Math.Clamp(mag * f.ForceArrowScale * 4f, 0.15f, 100f), f.StickRadius, color);
                }
                for (int i = 0; i < _molecule.NumberOfAtoms; i++)
                {
                    var a = _molecule.atom[i];
                    if (!a.HasForce || !a.show) continue;
                    Force(a.Coordinate, a.Force, f.ShowForceTotal, new Vector3(0.85f, 0.12f, 0.12f));
                    Force(a.Coordinate, a.ForceElectro, f.ShowForceElectro, new Vector3(0.95f, 0.55f, 0.05f));
                    Force(a.Coordinate, a.ForceDispersion, f.ShowForceDispersion, new Vector3(0.15f, 0.65f, 0.25f));
                    Force(a.Coordinate, a.ForceRepulsion, f.ShowForceRepulsion, new Vector3(0.25f, 0.40f, 0.95f));
                }
            }

            if (f.ShowIntermolecular && Tal.Calculate.ForceDecomposition.Intermolecular != null)
            {
                void Inter(Vector3 from, Vector3 to, Vector3 force, bool enabled, Vector3 color, float offset)
                {
                    Vector3 along = to - from;
                    if (!enabled || along.LengthSquared() < 1e-12f) return;
                    float mag = force.Length();
                    if (mag < 1e-8f) { force = Vector3.Normalize(along) * 1e-4f; mag = force.Length(); }
                    Vector3 side = Vector3.Cross(along, Vector3.UnitZ);
                    if (side.LengthSquared() < 1e-6f) side = Vector3.Cross(along, Vector3.UnitY);
                    side.Normalize();
                    Arrow(from + side * offset, force / mag, Math.Clamp(mag * f.ForceArrowScale * 40f, 0.3f, 80f), f.StickRadius * 2.2f, color);
                }
                foreach (var p in Tal.Calculate.ForceDecomposition.Intermolecular)
                {
                    Inter(p.From, p.To, p.Total, f.ShowForceTotal, new Vector3(0.75f, 0.08f, 0.08f), 0f);
                    Inter(p.From, p.To, p.Electro, f.ShowForceElectro, new Vector3(0.95f, 0.5f, 0.05f), 0.35f);
                    Inter(p.From, p.To, p.Dispersion, f.ShowForceDispersion, new Vector3(0.1f, 0.7f, 0.3f), 0.7f);
                    Inter(p.From, p.To, p.Repulsion, f.ShowForceRepulsion, new Vector3(0.2f, 0.35f, 0.95f), 1.05f);
                }
            }
        }

        #endregion

        #region Polyhedrals

        private void WritePolyhedrals()
        {
            var polyhedrals = Polihedrals.VertexesList;
            if (polyhedrals == null || polyhedrals.Count == 0)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[PovRay.Polyhedrals] No polyhedra in VertexesList — skipping");
                return;
            }

            _sb.AppendLine("// ------------------------------------------------------------");
            _sb.AppendLine("//  Coordination polyhedra (transparent)");
            _sb.AppendLine($"//  Count: {polyhedrals.Count}");
            _sb.AppendLine("// ------------------------------------------------------------");

            float polyTransmit = Math.Clamp(1.0f - Flags.Instance.PolyhedronAlpha, 0f, 1f);

            for (int p = 0; p < polyhedrals.Count; p++)
            {
                var vs = polyhedrals[p];

                if (vs.vertices_n == null || vs.vertices_n.Length == 0)
                    continue;

                Vector3 color = vs.color;

                string typeName = vs.Type.ToString();
                int ligandCount = vs.LigandCount;

                WritePolyhedronMesh(vs.vertices_n,
                                    vs.position,
                                    color, polyTransmit,
                                    p, "front", typeName, ligandCount);

                if (vs.vertices_s != null && vs.vertices_s.Length > 0)
                {
                    WritePolyhedronMesh(vs.vertices_s,
                                        vs.position,
                                        color * 0.7f, polyTransmit,
                                        p, "back", typeName, ligandCount);
                }
            }

            _sb.AppendLine();
        }

        private void WritePolyhedronMesh(
            VertexPositionNormalTexture[] vertices,
            Vector3 center,
            Vector3 color,
            float transmit,
            int polyIndex,
            string faceName,
            string typeName,
            int ligandCount)
        {
            int vertexCount = vertices.Length;
            int triangleCount = vertexCount / 3;

            if (triangleCount == 0) return;

            Vector3 satColor = Saturate(color, _saturationBoost);
            string colStr = $"{F(satColor.X)}, {F(satColor.Y)}, {F(satColor.Z)}";

            _sb.AppendLine($"    // Polyhedron #{polyIndex} ({typeName}, {ligandCount} ligands) — {faceName}");
            _sb.AppendLine("    mesh2 {");

            _sb.AppendLine("        vertex_vectors {");
            _sb.AppendLine($"            {vertexCount},");
            for (int i = 0; i < vertexCount; i++)
            {
                Vector3 pos = vertices[i].Position + center;
                string sep = (i == vertexCount - 1) ? "" : ",";
                _sb.AppendLine($"            <{F(pos.X)}, {F(pos.Y)}, {F(pos.Z)}>{sep}");
            }
            _sb.AppendLine("        }");

            _sb.AppendLine("        normal_vectors {");
            _sb.AppendLine($"            {vertexCount},");
            for (int i = 0; i < vertexCount; i++)
            {
                Vector3 n = vertices[i].Normal;
                string sep = (i == vertexCount - 1) ? "" : ",";
                _sb.AppendLine($"            <{F(n.X)}, {F(n.Y)}, {F(n.Z)}>{sep}");
            }
            _sb.AppendLine("        }");

            _sb.AppendLine("        face_indices {");
            _sb.AppendLine($"            {triangleCount},");
            for (int t = 0; t < triangleCount; t++)
            {
                int i0 = t * 3;
                int i1 = t * 3 + 1;
                int i2 = t * 3 + 2;
                string sep = (t == triangleCount - 1) ? "" : ",";
                _sb.AppendLine($"            <{i0}, {i1}, {i2}>{sep}");
            }
            _sb.AppendLine("        }");

            _sb.AppendLine("        inside_vector <0, 1, 0>");

            _sb.AppendLine("        pigment {");
            _sb.AppendLine($"            color rgbt <{colStr}, {F(transmit)}>");
            _sb.AppendLine("        }");

            WritePolyhedronFinish(satColor);

            _sb.AppendLine("    }");
            _sb.AppendLine();
        }

        #endregion

        #region Cavities

        private void WriteCavities()
        {
            var doc = _exportDoc ?? MainForm.Instance?.GetActiveDocument();
            if (doc == null) return;

            var renderer = doc.GetCavityRenderer();
            if (renderer == null) return;

            var mode = renderer.CurrentDrawMode;
            if (mode == CavityRenderer.DrawMode.Hidden)
            {
                _sb.AppendLine("    // cavities: display is Hidden");
                return;
            }

            // The mode of the exported window decides, exactly as in CavityRenderer.DrawCavitiesInternal. The Cavity Settings
            // window is common to all structures, so its radio button may belong to another one.
            bool channelsOnly = mode == CavityRenderer.DrawMode.ChannelPathsOnly;
            bool channelMode = channelsOnly || mode == CavityRenderer.DrawMode.ChannelPathsOverlay;
            bool crystal = channelMode && renderer.HasCrystalChannels;
            bool drawSurface = !channelsOnly && (!crystal || Flags.Instance.ChannelShowCavitySurface);

            if (drawSurface && mode != CavityRenderer.DrawMode.SphereFitsOnly)
                WriteCavitySurfaces(renderer);

            if (channelMode && renderer.HasCavities)
                WriteChannels(renderer, crystal);
        }

        private void WriteCavitySurfaces(CavityRenderer renderer)
        {
            // Match on-screen visibility:
            // - Clear Cavities → HasCavities == false
            // Previously POV always dumped mesh2 whenever meshes still lived in
            // the renderer, even after the user turned cavities off.
            if (!renderer.HasCavities)
            {
                System.Diagnostics.Debug.WriteLine("[PovRay.Cav] Skip — no cavities on renderer");
                return;
            }

            // Same set as on-screen: Visible on Cavity + RenderCavity (checkboxes)
            var renderCavities = renderer.GetVisibleRenderCavitiesForExport();
            if (renderCavities == null || renderCavities.Count == 0)
            {
                System.Diagnostics.Debug.WriteLine("[PovRay.Cav] Skip — no visible cavities for export");
                return;
            }

            var candidates = new List<CavityRenderer.RenderCavity>();

            foreach (var rc in renderCavities)
            {
                bool hasMesh = rc.MarchingCubesGenerated
                    && rc.MarchingCubesMesh != null
                    && rc.MarchingCubesMesh.IsValid
                    && rc.MarchingCubesMesh.TriangleCount > 0;

                if (!hasMesh
                    && rc.BaseMarchingCubesMesh != null
                    && rc.BaseMarchingCubesMesh.IsValid
                    && rc.BaseMarchingCubesMesh.TriangleCount > 0)
                {
                    hasMesh = true;
                }

                if (hasMesh)
                    candidates.Add(rc);
            }

            if (candidates.Count == 0)
            {
                System.Diagnostics.Debug.WriteLine(
                    $"[PovRay.Cav] Skip — 0 meshes among {renderCavities.Count} visible cavities");
                return;
            }

            System.Diagnostics.Debug.WriteLine(
                $"[PovRay.Cav] Exporting {candidates.Count} visible cavities " +
                $"(ids: {string.Join(",", candidates.Select(c => c.CavityId))}), drawMode={_cavityDrawMode}");

            _sb.AppendLine("    // ------------------------------------------------------------");
            _sb.AppendLine("    //  Cavities (mesh2)");
            _sb.AppendLine("    // ------------------------------------------------------------");

            foreach (var rc in candidates)
            {
                WriteSingleCavity(rc);
            }

            _sb.AppendLine();
        }

        /// <summary>
        /// Crystal channels (volume + ribbon) or, if those were not computed, the older axis paths.
        /// Independent of the cavity mesh: either, both, or channels alone.
        /// </summary>
        private void WriteChannels(CavityRenderer renderer, bool crystal)
        {
            var flags = Flags.Instance;
            bool[] show = { flags.ChannelShowA, flags.ChannelShowB, flags.ChannelShowC };
            if (!show[0] && !show[1] && !show[2]) return;

            if (crystal)
            {
                renderer.CopyChannelsForPov(out var channels, out var volumes, out var offsets);
                if (offsets == null || offsets.Count == 0)
                    offsets = new List<Vector3> { Vector3.Zero };

                bool byWidth = flags.ChannelColorByWidth;
                float yellow = Math.Max(0.1f, flags.ChannelYellowDiameter);
                float transmit = 1f - Math.Clamp(flags.ChannelOpacity, 0.1f, 1f);

                if (flags.ChannelShowVolume)
                {
                    foreach (var vol in volumes)
                    {
                        if (vol == null || !show[Math.Clamp(vol.Axis, 0, 2)]) continue;
                        WriteChannelVolume(vol, offsets, byWidth, yellow, transmit);
                    }
                }

                if (flags.ChannelShowRibbon)
                {
                    foreach (var ch in channels)
                    {
                        if (ch == null || !show[Math.Clamp(ch.Axis, 0, 2)]) continue;
                        WriteChannelRibbon(ch, offsets, byWidth, yellow);
                    }
                }
                return;
            }

            // No crystal-channel search yet: the view still draws the older per-cavity paths.
            var renderCavities = renderer.GetVisibleRenderCavitiesForExport();
            if (renderCavities == null) return;

            _sb.AppendLine("    // ------------------------------------------------------------");
            _sb.AppendLine("    //  Channel paths");
            _sb.AppendLine("    // ------------------------------------------------------------");

            foreach (var rc in renderCavities)
            {
                if (rc.CrystalChannelBothPaths == null) continue;
                foreach (var kvp in rc.CrystalChannelBothPaths)
                {
                    int axis = kvp.Key switch { "XX" => 0, "YY" => 1, "ZZ" => 2, _ => -1 };
                    if (axis < 0 || !show[axis]) continue;
                    var (minPath, maxPath) = kvp.Value;
                    Vector3 axisCol = ChannelAxisColor(axis);
                    if (minPath != null && minPath.Count > 1)
                        WriteChannelTube(minPath, null, axisCol * 0.5f, 0.06f, Vector3.Zero);
                    if (maxPath != null && maxPath.Count > 1)
                        WriteChannelTube(maxPath, null, axisCol, 0.075f, Vector3.Zero);
                }
            }
            _sb.AppendLine();
        }

        private static Vector3 ChannelAxisColor(int axis)
        {
            return axis switch
            {
                0 => new Vector3(0.90f, 0.10f, 0.10f),
                1 => new Vector3(0.10f, 0.75f, 0.15f),
                _ => new Vector3(0.15f, 0.35f, 0.95f)
            };
        }

        private static Vector3 ChannelVolumeTint(int axis)
        {
            Vector3 c = ChannelAxisColor(axis);
            return new Vector3(
                c.X + (1f - c.X) * 0.25f,
                c.Y + (1f - c.Y) * 0.25f,
                c.Z + (1f - c.Z) * 0.25f);
        }

        private void WriteChannelVolume(ChannelVolume vol, List<Vector3> offsets,
                                        bool byWidth, float yellow, float transmit)
        {
            var verts = vol.Vertices;
            var inds = vol.Indices;
            if (verts == null || inds == null || verts.Length < 3 || inds.Length < 3) return;

            bool normalsOk = vol.Normals != null && vol.Normals.Length == verts.Length;
            bool widthOk = byWidth && vol.FreeDiameter != null && vol.FreeDiameter.Length == verts.Length;
            Vector3 tint = Saturate(ChannelVolumeTint(vol.Axis), _saturationBoost);
            int triCount = inds.Length / 3;

            // Colours by width: one texture per distinct colour (256 levels per channel, as on the screen), not per
            // vertex, otherwise the file grows by a whole texture block for every vertex of every shown cell.
            const int Levels = 256;
            var texColors = new List<Vector3>();
            int[] texOfVertex = Array.Empty<int>();
            if (widthOk)
            {
                texOfVertex = new int[verts.Length];
                var keyToTex = new Dictionary<int, int>();
                for (int i = 0; i < verts.Length; i++)
                {
                    var wc = CavityRenderer.ChannelWidthColor(vol.FreeDiameter[i], yellow);
                    int r = (int)MathF.Round(Math.Clamp(wc.X, 0f, 1f) * (Levels - 1));
                    int g = (int)MathF.Round(Math.Clamp(wc.Y, 0f, 1f) * (Levels - 1));
                    int b = (int)MathF.Round(Math.Clamp(wc.Z, 0f, 1f) * (Levels - 1));
                    int key = (r * Levels + g) * Levels + b;
                    if (!keyToTex.TryGetValue(key, out int tex))
                    {
                        tex = texColors.Count;
                        keyToTex[key] = tex;
                        texColors.Add(new Vector3(r, g, b) / (Levels - 1));
                    }
                    texOfVertex[i] = tex;
                }
            }

            foreach (var off in offsets)
            {
                _sb.AppendLine($"    // Channel volume axis {vol.Axis}");
                _sb.AppendLine("    mesh2 {");
                _sb.AppendLine("        vertex_vectors {");
                _sb.AppendLine($"            {verts.Length},");
                for (int i = 0; i < verts.Length; i++)
                {
                    var v = verts[i] + off;
                    string sep = (i == verts.Length - 1) ? "" : ",";
                    _sb.AppendLine($"            <{F(v.X)}, {F(v.Y)}, {F(v.Z)}>{sep}");
                }
                _sb.AppendLine("        }");

                if (normalsOk)
                {
                    _sb.AppendLine("        normal_vectors {");
                    _sb.AppendLine($"            {verts.Length},");
                    for (int i = 0; i < verts.Length; i++)
                    {
                        var n = vol.Normals[i];
                        string sep = (i == verts.Length - 1) ? "" : ",";
                        _sb.AppendLine($"            <{F(n.X)}, {F(n.Y)}, {F(n.Z)}>{sep}");
                    }
                    _sb.AppendLine("        }");
                }

                if (widthOk)
                {
                    _sb.AppendLine("        texture_list {");
                    _sb.AppendLine($"            {texColors.Count},");
                    for (int t = 0; t < texColors.Count; t++)
                    {
                        Vector3 cv = Saturate(texColors[t], _saturationBoost);
                        string sep = (t == texColors.Count - 1) ? "" : ",";
                        _sb.AppendLine("            texture {");
                        _sb.AppendLine($"                pigment {{ color rgbt <{F(cv.X)}, {F(cv.Y)}, {F(cv.Z)}, {F(transmit)}> }}");
                        WriteCavityFinish(cv);
                        _sb.AppendLine("            }" + sep);
                    }
                    _sb.AppendLine("        }");
                }

                _sb.AppendLine("        face_indices {");
                _sb.AppendLine($"            {triCount},");
                for (int t = 0; t < triCount; t++)
                {
                    int i0 = inds[t * 3];
                    int i1 = inds[t * 3 + 1];
                    int i2 = inds[t * 3 + 2];
                    string sep = (t == triCount - 1) ? "" : ",";
                    if (widthOk)
                        _sb.AppendLine($"            <{i0}, {i1}, {i2}>, {texOfVertex[i0]}, {texOfVertex[i1]}, {texOfVertex[i2]}{sep}");
                    else
                        _sb.AppendLine($"            <{i0}, {i1}, {i2}>{sep}");
                }
                _sb.AppendLine("        }");

                if (!widthOk)
                {
                    _sb.AppendLine("        pigment {");
                    _sb.AppendLine($"            color rgbt <{F(tint.X)}, {F(tint.Y)}, {F(tint.Z)}, {F(transmit)}>");
                    _sb.AppendLine("        }");
                    WriteCavityFinish(tint);
                }
                WriteOpenSurfaceModifiers();
                _sb.AppendLine("    }");
            }
        }

        private void WriteChannelRibbon(CrystalChannel ch, List<Vector3> offsets, bool byWidth, float yellow)
        {
            float radius = ch.IsBranch ? 0.055f : 0.075f;
            Vector3 axisCol = Saturate(ChannelAxisColor(ch.Axis), _saturationBoost);
            var pieces = ch.Pieces != null && ch.Pieces.Count > 0
                ? ch.Pieces
                : new List<ChannelPiece> { new ChannelPiece { Points = ch.Path, Radius = ch.Radius } };

            foreach (var piece in pieces)
            {
                if (piece.Points == null || piece.Points.Count < 2) continue;
                Vector3[] colors = null;
                if (byWidth && piece.Radius != null && piece.Radius.Length > 0)
                {
                    colors = new Vector3[piece.Points.Count];
                    for (int i = 0; i < colors.Length; i++)
                    {
                        float d = i < piece.Radius.Length ? 2f * piece.Radius[i] : 2f * piece.Radius[^1];
                        var wc = CavityRenderer.ChannelWidthColor(d, yellow);
                        colors[i] = Saturate(new Vector3(wc.X, wc.Y, wc.Z), _saturationBoost);
                    }
                }
                foreach (var off in offsets)
                    WriteChannelTube(piece.Points, colors, axisCol, radius, off);
            }
        }

        private void WriteChannelTube(IList<Vector3> points, Vector3[] colors, Vector3 flatColor,
                                      float radius, Vector3 offset)
        {
            if (points == null || points.Count < 2 || radius <= 1e-4f) return;

            bool vary = colors != null && colors.Length > 0;
            if (!vary)
            {
                _sb.AppendLine("    sphere_sweep {");
                _sb.AppendLine("        linear_spline");
                _sb.AppendLine($"        {points.Count},");
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i] + offset;
                    string sep = (i == points.Count - 1) ? "" : ",";
                    _sb.AppendLine($"        <{F(p.X)}, {F(p.Y)}, {F(p.Z)}>, {F(radius)}{sep}");
                }
                _sb.AppendLine("        tolerance 0.01");
                _sb.AppendLine("        pigment {");
                _sb.AppendLine($"            color rgb <{F(flatColor.X)}, {F(flatColor.Y)}, {F(flatColor.Z)}>");
                _sb.AppendLine("        }");
                WriteCavityFinish(flatColor);
                _sb.AppendLine("        double_illuminate");
                _sb.AppendLine("    }");
                return;
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                Vector3 a = points[i] + offset;
                Vector3 b = points[i + 1] + offset;
                if (!IsValidSegment(a, b)) continue;
                Vector3 ca = colors[Math.Min(i, colors.Length - 1)];
                Vector3 cb = colors[Math.Min(i + 1, colors.Length - 1)];
                Vector3 col = Saturate((ca + cb) * 0.5f, 1f);
                _sb.AppendLine("    cylinder {");
                _sb.AppendLine($"        {V3(a)}, {V3(b)}, {F(radius)}");
                _sb.AppendLine($"        pigment {{ color rgb <{F(col.X)}, {F(col.Y)}, {F(col.Z)}> }}");
                WriteCavityFinish(col);
                _sb.AppendLine("    }");
            }
            // joints, so that a bent ribbon has no gaps between its cylinders
            for (int i = 0; i < points.Count; i++)
            {
                Vector3 col = colors[Math.Min(i, colors.Length - 1)];
                _sb.AppendLine("    sphere {");
                _sb.AppendLine($"        {V3(points[i] + offset)}, {F(radius)}");
                _sb.AppendLine($"        pigment {{ color rgb {Rgb(col)} }}");
                WriteCavityFinish(col);
                _sb.AppendLine("    }");
            }
        }

        private Vector3[] GetCavityNormals(CavityRenderer.RenderCavity rc)
        {
            var mesh = rc.MarchingCubesMesh;
            if (mesh == null || !mesh.IsValid) return Array.Empty<Vector3>();

            int vCount = mesh.Vertices.Count;

            if (rc.CachedNormals != null && rc.CachedNormals.Length == vCount)
            {
                var copy = new Vector3[vCount];
                for (int i = 0; i < vCount; i++)
                    copy[i] = -rc.CachedNormals[i];
                return copy;
            }

            var verts = mesh.Vertices;
            var inds = mesh.Indices;
            var normals = new Vector3[vCount];

            for (int i = 0; i < inds.Count; i += 3)
            {
                int i0 = inds[i];
                int i1 = inds[i + 1];
                int i2 = inds[i + 2];

                if (i0 >= vCount || i1 >= vCount || i2 >= vCount) continue;

                Vector3 v0 = verts[i0];
                Vector3 v1 = verts[i1];
                Vector3 v2 = verts[i2];

                Vector3 n = Vector3.Cross(v1 - v0, v2 - v0);
                float lenSq = n.LengthSquared();
                if (lenSq > 1e-6f)
                {
                    n /= MathF.Sqrt(lenSq);
                    normals[i0] += n;
                    normals[i1] += n;
                    normals[i2] += n;
                }
            }

            for (int i = 0; i < vCount; i++)
            {
                float lenSq = normals[i].LengthSquared();
                normals[i] = lenSq > 1e-6f
                    ? Vector3.Normalize(normals[i])
                    : Vector3.Up;
            }

            return normals;
        }

        private void WriteSingleCavity(CavityRenderer.RenderCavity rc)
        {
            var mesh = rc.MarchingCubesMesh;
            if (mesh == null || !mesh.IsValid || mesh.TriangleCount == 0)
                mesh = rc.BaseMarchingCubesMesh;
            if (mesh == null || !mesh.IsValid || mesh.TriangleCount == 0) return;

            var verts = mesh.Vertices;
            var inds = mesh.Indices;

            int vCount = verts.Count;
            int triCount = inds.Count / 3;

            var normals = GetCavityNormals(rc);
            bool useNormals = normals != null && normals.Length == vCount;

            bool useColorMap = _cavityDrawMode == (int)CavityRenderer.DrawMode.CavityColorMap
                            || _cavityDrawMode == (int)CavityRenderer.DrawMode.MarchingCubesMeshPerVertex;

            bool hasVertexColors = useColorMap
                                    && rc.HasVertexColors
                                    && rc.VertexColors4 != null
                                    && rc.VertexColors4.Length == vCount;

            Vector4 baseCol = _cavityDrawMode == (int)CavityRenderer.DrawMode.TopologyColorMap
                ? CavityRenderer.GetTopologyColor4(rc.WallConnections)
                : rc.BaseColor4;
            Vector3 cavCol = new Vector3(baseCol.X, baseCol.Y, baseCol.Z);
            cavCol = Saturate(cavCol, _saturationBoost);
            baseCol = new Vector4(cavCol.X, cavCol.Y, cavCol.Z, baseCol.W);
            string colStr = $"{F(baseCol.X)}, {F(baseCol.Y)}, {F(baseCol.Z)}";

            _sb.AppendLine($"    // Cavity #{rc.CavityId}: V={vCount}, T={triCount}, " +
                           $"drawMode={_cavityDrawMode}, vertexColors={hasVertexColors}");

            _sb.AppendLine("    mesh2 {");

            _sb.AppendLine("        vertex_vectors {");
            _sb.AppendLine($"            {vCount},");
            for (int i = 0; i < vCount; i++)
            {
                var v = verts[i];
                string sep = (i == vCount - 1) ? "" : ",";
                _sb.AppendLine($"            <{F(v.X)}, {F(v.Y)}, {F(v.Z)}>{sep}");
            }
            _sb.AppendLine("        }");

            if (useNormals)
            {
                _sb.AppendLine("        normal_vectors {");
                _sb.AppendLine($"            {vCount},");
                for (int i = 0; i < vCount; i++)
                {
                    var n = normals[i];
                    string sep = (i == vCount - 1) ? "" : ",";
                    _sb.AppendLine($"            <{F(n.X)}, {F(n.Y)}, {F(n.Z)}>{sep}");
                }
                _sb.AppendLine("        }");
            }

            if (hasVertexColors)
            {
                _sb.AppendLine("        texture_list {");
                _sb.AppendLine($"            {vCount},");
                for (int i = 0; i < vCount; i++)
                {
                    var vc = rc.VertexColors4[i];
                    Vector3 cv = new Vector3(vc.X, vc.Y, vc.Z);
                    cv = Saturate(cv, _saturationBoost);

                    string sep = (i == vCount - 1) ? "" : ",";
                    _sb.AppendLine($"            texture {{");
                    _sb.AppendLine($"                pigment {{ color rgbt <{F(cv.X)}, {F(cv.Y)}, {F(cv.Z)}, {F(_globalTransmit)}> }}");
                    _sb.AppendLine($"                finish {{");
                    _sb.AppendLine($"                    ambient {F(GetSurfaceAmbient())}");
                    _sb.AppendLine($"                    diffuse {F(GetDiffuse() * 0.9f)}");
                    _sb.AppendLine($"                    phong {F(GetPhong() * 0.7f)}");
                    _sb.AppendLine($"                    phong_size {F(Math.Max(1f, GetPhongSize()))}");
                    _sb.AppendLine("                    brilliance 0.6");
                    _sb.AppendLine($"                    emission rgb {V3(cv * _emissionStrength * 0.6f)}");
                    _sb.AppendLine($"                }}");
                    _sb.AppendLine($"            }}{sep}");
                }
                _sb.AppendLine("        }");
            }

            _sb.AppendLine("        face_indices {");
            _sb.AppendLine($"            {triCount},");
            for (int t = 0; t < triCount; t++)
            {
                int i0 = inds[t * 3];
                int i1 = inds[t * 3 + 1];
                int i2 = inds[t * 3 + 2];
                string sep = (t == triCount - 1) ? "" : ",";

                if (hasVertexColors)
                {
                    _sb.AppendLine($"            <{i0}, {i1}, {i2}>, {i0}, {i1}, {i2}{sep}");
                }
                else
                {
                    _sb.AppendLine($"            <{i0}, {i1}, {i2}>{sep}");
                }
            }
            _sb.AppendLine("        }");

            _sb.AppendLine("        inside_vector <0, 0, 1>");

            if (!hasVertexColors)
            {
                _sb.AppendLine("        pigment {");
                _sb.AppendLine($"            color rgbt <{colStr}, {F(_globalTransmit)}>");
                _sb.AppendLine("        }");

                WriteCavityFinish(cavCol);
            }
            WriteOpenSurfaceModifiers();

            _sb.AppendLine("    }");
            _sb.AppendLine();
        }

        #endregion

        #region Helpers

        private static Vector3 ColorToVector3(Microsoft.Xna.Framework.Color c)
        {
            return new Vector3(c.R / 255f, c.G / 255f, c.B / 255f);
        }

        private static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            float lenSq = v.LengthSquared();
            if (lenSq < 1e-8f) return fallback;
            return v / MathF.Sqrt(lenSq);
        }

        private float GetVdwRadiusForPov(int atomicNumber)
        {
            return _molecule.GetVdwRadius(atomicNumber);
        }

        private float GetBallRadius(int atomicNumber)
        {
            bool metal = IsMetal(atomicNumber);
            float r = metal ? Flags.Instance.BallRadiusMetal : Flags.Instance.BallRadiusNonMetal;

            if (atomicNumber == 1)
                r *= Flags.Instance.HydrogenBallScale;

            return r;
        }

        private static bool IsMetal(int atomicNumber)
        {
            return (atomicNumber >= 3 && atomicNumber <= 4) ||
                   (atomicNumber >= 11 && atomicNumber <= 12) ||
                   (atomicNumber >= 19 && atomicNumber <= 31) ||
                   (atomicNumber >= 37 && atomicNumber <= 50) ||
                   (atomicNumber >= 55 && atomicNumber <= 83) ||
                   (atomicNumber >= 87 && atomicNumber <= 112);
        }

        private Vector3 GetAtomColorVec(int atomIndex)
        {
            ref var atom = ref _molecule.atom[atomIndex];
            int mode = Flags.Instance.ColorMode;

            Vector3 raw;

            if (mode == 4)
            {
                if (atom.CustomColor.X >= 0 && atom.CustomColor.Y >= 0 && atom.CustomColor.Z >= 0)
                    raw = atom.CustomColor;
                else
                    raw = GetVdwColor(atom.AtomicNumber);
            }
            else
            {
                switch (mode)
                {
                    case 0: raw = GetVdwColor(atom.AtomicNumber); break;
                    case 1: raw = GetSymmetryColor(atom.SymmetryEquivalentNumberInCell); break;
                    case 2: raw = GetMoleculeColor(atom.IndividualMoleculeInCell); break;
                    case 3:
                        raw = GetSymmetryMoleculeColor(
                                atom.SymmetryEquivalentNumberInCell * 100 + atom.IndividualMoleculeInCell); break;
                    case 5:
                        try
                        {
                            var c = ColorManager.ValueToVector3(atom.charge, ColorManager.PropertyType.Charge, Flags.Instance.AtomColorContrast);
                            raw = (float.IsNaN(c.X) || float.IsNaN(c.Y) || float.IsNaN(c.Z))
                                ? new Vector3(0.5f) : c;
                        }
                        catch { raw = new Vector3(0.5f); }
                        break;
                    case 6:
                        try
                        {
                            var c = ColorManager.ValueToVector3(atom.Hydrophobicity, ColorManager.PropertyType.Hydrophobicity, Flags.Instance.AtomColorContrast);
                            raw = (float.IsNaN(c.X) || float.IsNaN(c.Y) || float.IsNaN(c.Z))
                                ? new Vector3(0.5f) : c;
                        }
                        catch { raw = new Vector3(0.5f); }
                        break;
                    default: raw = GetVdwColor(atom.AtomicNumber); break;
                }
            }

            return Saturate(raw, _saturationBoost);
        }

        private static Vector3 GetVdwColor(int atomicNumber)
        {
            if (VdwParameters.color != null &&
                atomicNumber >= 0 &&
                atomicNumber < VdwParameters.color.Length)
            {
                var c = VdwParameters.color[atomicNumber];
                if (c.X < 0.001f && c.Y < 0.001f && c.Z < 0.001f)
                    return new Vector3(0.6f);
                return c;
            }
            return new Vector3(0.6f);
        }

        private static Vector3 GetSymmetryColor(int symNum)
        {
            Vector3[] colors = {
                new Vector3(1f, 0.2f, 0.2f), new Vector3(0.2f, 1f, 0.2f),
                new Vector3(0.2f, 0.2f, 1f), new Vector3(1f, 1f, 0.2f),
                new Vector3(1f, 0.2f, 1f),   new Vector3(0.2f, 1f, 1f),
                new Vector3(1f, 0.6f, 0.2f), new Vector3(0.6f, 0.2f, 1f),
                new Vector3(0.2f, 0.8f, 0.4f), new Vector3(0.8f, 0.2f, 0.4f),
                new Vector3(0.4f, 0.8f, 0.8f), new Vector3(0.8f, 0.6f, 0.2f),
                new Vector3(0.2f, 0.4f, 0.8f), new Vector3(0.8f, 0.4f, 0.8f),
                new Vector3(0.4f, 0.8f, 0.2f), new Vector3(0.2f, 0.6f, 0.6f),
            };
            return colors[Math.Abs(symNum) % colors.Length];
        }

        private static Vector3 GetMoleculeColor(int molNum)
        {
            Vector3[] colors = {
                new Vector3(1f, 0.4f, 0.4f), new Vector3(0.4f, 1f, 0.4f),
                new Vector3(0.4f, 0.4f, 1f), new Vector3(1f, 1f, 0.4f),
                new Vector3(1f, 0.4f, 1f),   new Vector3(0.4f, 1f, 1f),
                new Vector3(1f, 0.6f, 0.2f), new Vector3(0.6f, 0.2f, 1f),
                new Vector3(0.2f, 0.8f, 0.4f), new Vector3(0.8f, 0.2f, 0.4f),
            };
            return colors[Math.Abs(molNum) % colors.Length];
        }

        private static Vector3 GetSymmetryMoleculeColor(int key)
        {
            var rand = new Random(key);
            return new Vector3(
                (float)(rand.NextDouble() * 0.8 + 0.2),
                (float)(rand.NextDouble() * 0.8 + 0.2),
                (float)(rand.NextDouble() * 0.8 + 0.2));
        }

        #endregion
    }
}