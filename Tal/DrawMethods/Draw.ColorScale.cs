// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// 3D drawing / rendering module: Draw.ColorScale.

using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Tal.Cavity;
using XnaColor = Microsoft.Xna.Framework.Color;

namespace Tal.DrawMethods
{
    public partial class Draw
    {
        #region DrawColorScale — dispatcher

        /// <summary>
        /// Determines which color scale (if any) should be shown, and
        /// draws it in the bottom-right corner.
        ///
        /// Priority:
        /// 1. Atom color mode 5 (charge) or 6 (hydrophobicity)
        /// 2. Cavity draw mode == CavityColorMap + valid CavityPropertyType
        /// 3. Nothing (return without drawing)
        ///
        /// Position:
        /// x = viewportWidth - scaleWidth - margin
        /// y = viewportHeight - scaleHeight - margin - 100×rts
        ///
        /// The 100×rts extra offset lifts the scale above the bottom
        /// of the viewport, leaving room for measurement labels.
        /// </summary>
        private void DrawColorScale()
        {
            _colorScaleShown = false;
            SpriteFont font = GetLabelFont();
            if (_spriteBatch == null || font == null || _camera == null) return;

            int mode = Flags.Instance.ColorMode;

            bool showScale = false;
            ColorManager.PropertyType propertyType = ColorManager.PropertyType.None;
            string title = "";

            // ═══ Priority 1: atom color mode 5 / 6 ═══
            if (mode == 5)
            {
                showScale = true;
                propertyType = ColorManager.PropertyType.Charge;
                title = "Charge";
            }
            else if (mode == 6)
            {
                showScale = true;
                propertyType = ColorManager.PropertyType.Hydrophobicity;
                title = "Hydrophobicity";
            }

            // ═══ Priority 2: cavity color map ═══
            if (!showScale && _cavityRenderer != null)
            {
                try
                {
                    if (_cavityRenderer.HasCavities &&
                        _cavityRenderer.CurrentDrawMode == CavityRenderer.DrawMode.CavityColorMap)
                    {
                        int cavityProperty = Flags.Instance.CavityPropertyType;

                        switch (cavityProperty)
                        {
                            case 0:
                                showScale = true;
                                propertyType = ColorManager.PropertyType.Charge;
                                title = "Cavity Charge";
                                break;
                            case 1:
                                showScale = true;
                                propertyType = ColorManager.PropertyType.Hydrophobicity;
                                title = "Cavity Hydrophobicity";
                                break;
                            case 2:
                                showScale = true;
                                propertyType = ColorManager.PropertyType.AtomicNumber;
                                title = "Cavity Atomic Number";
                                break;
                            case 3:
                                showScale = true;
                                propertyType = ColorManager.PropertyType.VdWRadius;
                                title = "Cavity VdW Radius";
                                break;
                            case 4:
                                showScale = true;
                                propertyType = ColorManager.PropertyType.Occupancy;
                                title = "Cavity Occupancy";
                                break;
                            default:
                                showScale = false;
                                break;
                        }
                    }
                }
                catch { /* cavity renderer query failed — skip scale */ }
            }

            if (!showScale) return;

            // ═══ Compute position (bottom-right corner) ═══
            float rts = Flags.Instance.RenderTargetScale;

            int viewportWidth = _graphicsDevice.Viewport.Width;
            int viewportHeight = _graphicsDevice.Viewport.Height;

            float scaleWidth = 200 * rts;
            float scaleHeight = 20 * rts;
            float margin = 30 * rts;
            float x = viewportWidth - scaleWidth - margin;
            float y = viewportHeight - scaleHeight - margin - 100 * rts;

            // the bar uses the contrast of what it describes: the atoms (mode 5 / 6) or the cavity map
            float barContrast = (mode == 5 || mode == 6) ? Flags.Instance.AtomColorContrast
                                                         : ColorManager.CavityContrast(propertyType);
            DrawColorScaleInternal(x, y, scaleWidth, scaleHeight, propertyType, title, barContrast);
            _colorScaleShown = true;
        }

        /// <summary>True when <see cref="DrawColorScale"/> drew a scale in this frame.</summary>
        private bool _colorScaleShown;

        /// <summary>
        /// Colour legends of the molecular surface (Calculate → Molecular Surface) and of the channels coloured by
        /// width (Cavity Settings → Channel Paths), since 3.7.8: drawn like the colour scale above, in the lower right
        /// corner, stacked above that scale and above each other.
        /// </summary>
        private void DrawMolecularSurfaceLegend()
        {
            if (_cavityRenderer == null) return;
            var legends = new List<SurfaceLegendInfo>();
            var surfaceLegend = _cavityRenderer.MolecularSurfaceLegend;
            if (surfaceLegend != null && _cavityRenderer.IsMolecularSurfacesShown()) legends.Add(surfaceLegend);
            var channelLegend = _cavityRenderer.GetChannelLegend();
            if (channelLegend != null) legends.Add(channelLegend);
            if (legends.Count == 0) return;
            SpriteFont font = GetLabelFont();
            if (_spriteBatch == null || font == null || _camera == null) return;

            float rts = Flags.Instance.RenderTargetScale;
            float scaleWidth = 200 * rts;
            float scaleHeight = 20 * rts;
            float margin = 30 * rts;
            float x = _graphicsDevice.Viewport.Width - scaleWidth - margin;
            float y = _graphicsDevice.Viewport.Height - scaleHeight - margin - 100 * rts;
            if (_colorScaleShown) y -= 95 * rts;

            foreach (var legend in legends)
            {
                DrawCustomColorScale(x, y, scaleWidth, scaleHeight, legend);
                y -= 95 * rts;
            }
        }

        /// <summary>Same layout as <see cref="DrawColorScaleInternal"/>, with the colours and texts of a legend.</summary>
        private void DrawCustomColorScale(float x, float y, float width, float height, SurfaceLegendInfo legend)
        {
            SpriteFont font = GetLabelFont();
            if (_spriteBatch == null || font == null) return;
            float rts = Flags.Instance.RenderTargetScale;

            using (var scaleEffect = new BasicEffect(_graphicsDevice)
            {
                VertexColorEnabled = true,
                LightingEnabled = false,
                TextureEnabled = false,
                View = Matrix.Identity,
                World = Matrix.Identity,
                Projection = Matrix.CreateOrthographicOffCenter(
                    0, _graphicsDevice.Viewport.Width,
                    _graphicsDevice.Viewport.Height, 0,
                    0, 1000)
            })
            {
                float padX = width * 0.12f;
                float padY = height * 0.08f;
                float titleAreaHeight = Math.Max(height * 0.15f, 10f * rts)
                                        + (font.MeasureString(SafeLabel(font, legend.Title)) * (0.45f * rts)).Y;
                float labelAreaHeight = 30f * rts;
                float labelAreaExtraPad = 15f * rts;
                Vector4 bgColor = new Vector4(0, 0, 0, 0.45f);
                float bgTop = y - padY - titleAreaHeight;
                float bgHeight = height + padY + titleAreaHeight + padY + labelAreaHeight + labelAreaExtraPad;

                GraphiscHelper.FiledRectangle(new Vector2(x - padX, bgTop), width + 2 * padX, bgHeight, 0,
                    bgColor, bgColor, scaleEffect.Projection, _graphicsDevice, scaleEffect);

                int segWidthPx = Math.Max(1, (int)(4 * rts));
                int segments = Math.Max(1, (int)(width / segWidthPx));
                float segWidth = width / segments;
                for (int i = 0; i < segments; i++)
                {
                    Vector4 c = legend.ColorAt((i + 0.5f) / segments);
                    float segX = x + i * segWidth;
                    float segW = i == segments - 1 ? width - i * segWidth : segWidth;
                    GraphiscHelper.FiledRectangle(new Vector2(segX, y), segW, height, 0,
                        c, c, scaleEffect.Projection, _graphicsDevice, scaleEffect);
                }
            }

            _spriteBatch.Begin(SpriteSortMode.BackToFront, BlendState.AlphaBlend, SamplerState.LinearClamp,
                DepthStencilState.None, RasterizerState.CullNone);
            float labelScale = 0.40f * rts;
            float titleScale = 0.45f * rts;
            float textYOffset = 2f * rts;
            float labelsY = y + height + 2 * rts + textYOffset;

            void Put(string text, float cx, float py, float sc, float align)
            {
                text = SafeLabel(font, text);
                if (string.IsNullOrEmpty(text)) return;
                Vector2 size = font.MeasureString(text) * sc;
                _spriteBatch.DrawString(font, text, new Vector2(cx - size.X * align, py),
                    XnaColor.White, 0, Vector2.Zero, sc, SpriteEffects.None, 0.95f);
            }

            Put(legend.MinText, x, labelsY, labelScale, 0.5f);
            Put(legend.MidText, x + width / 2, labelsY, labelScale, 0.5f);
            Put(legend.MaxText, x + width, labelsY, labelScale, 0.5f);
            Vector2 titleSize = font.MeasureString(SafeLabel(font, legend.Title)) * titleScale;
            Put(legend.Title, x + width / 2, y - titleSize.Y - 2 * rts + textYOffset, titleScale, 0.5f);
            _spriteBatch.End();
        }

        /// <summary>Replaces characters that the label font does not have (e.g. Å, −, …).</summary>
        private static string SafeLabel(SpriteFont font, string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new System.Text.StringBuilder(text.Length);
            foreach (char ch in text)
            {
                if (font.Characters.Contains(ch)) sb.Append(ch);
                else sb.Append(ch switch { 'Å' => 'A', '−' => '-', '–' => '-', '…' => '.', _ => '?' });
            }
            return sb.ToString();
        }

        #endregion

        #region DrawColorScaleInternal — actual drawing

        /// <summary>
        /// Draws the color scale widget at the given position.
        ///
        /// Layers (bottom to top):
        /// 1. Semi-transparent black background (rounded look via padding)
        /// 2. Horizontal gradient bar (segments via GraphiscHelper)
        /// 3. min / mid / max numeric labels
        /// 4. Title (top center)
        ///
        /// ⚠️ BUG FIX: scaleEffect is now in `using`. The original code
        /// could leak the BasicEffect if an exception was thrown
        /// between creation and dispose.
        ///
        /// ⚠️ The background size is computed from:
        /// padX = 12% of width
        /// padY = 8% of height
        /// titleH = max(15% of height, 10×rts) + measured title height
        /// labelH = 30×rts
        /// labelPad = 15×rts
        /// These paddings ensure the background encloses the title above,
        /// the bar, and the labels below without cutting them off.
        /// </summary>
        private void DrawColorScaleInternal(
            float x, float y, float width, float height,
            ColorManager.PropertyType propertyType, string title, float contrast = 1.0f)
        {
            SpriteFont font = GetLabelFont();
            if (_spriteBatch == null || font == null || _camera == null) return;

            float rts = Flags.Instance.RenderTargetScale;

            // ═══ Read range from ColorManager ═══
            // v3.74: range of THIS property type (not the last range set by anyone) -
            // otherwise Charge/Hydrophobicity updates corrupt the Atomic Number scale.
            // with contrast c > 1 the colours reach the end colours at 1/c of the range: the bar covers that
            // interval, so its labels give the values at which the colours saturate (since 3.8.3)
            var range = ColorManager.GetScaleRange(propertyType, contrast);
            float min = range.min;
            float max = range.max;

            // ═══ Create effect for 2D quads (background + segments) ═══
            // ⚠️ BUG FIX: now in `using` — see docstring.
            using (var scaleEffect = new BasicEffect(_graphicsDevice)
            {
                VertexColorEnabled = true,
                LightingEnabled = false,
                TextureEnabled = false,
                View = Matrix.Identity,
                World = Matrix.Identity,
                Projection = Matrix.CreateOrthographicOffCenter(
                    0, _graphicsDevice.Viewport.Width,
                    _graphicsDevice.Viewport.Height, 0,
                    0, 1000)
            })
            {
                // ═══ Compute background dimensions ═══
                float padX = width * 0.12f;
                float padY = height * 0.08f;
                float titleAreaHeight = Math.Max(height * 0.15f, 10f * rts);

                Vector2 titleSizeBg = font.MeasureString(title ?? "") * (0.45f * rts);
                titleAreaHeight += titleSizeBg.Y;

                float labelAreaHeight = 30f * rts;
                float labelAreaExtraPad = 15f * rts;

                // ═══ Background color ═══
                Vector4 bgColor = new Vector4(0, 0, 0, 0.45f);

                float bgTop = y - padY - titleAreaHeight;
                float bgHeight = height + padY + titleAreaHeight + padY
                                 + labelAreaHeight + labelAreaExtraPad;

                // ═══ Layer 1: background panel ═══
                GraphiscHelper.FiledRectangle(
                    new Vector2(x - padX, bgTop),
                    width + 2 * padX,
                    bgHeight,
                    0,
                    bgColor, bgColor,
                    scaleEffect.Projection,
                    _graphicsDevice,
                    scaleEffect);

                // ═══ Layer 2: gradient bar (segments) ═══
                // Each segment is 4×rts pixels wide; count depends on
                // total width so the bar covers the full area.
                int segWidthPx = Math.Max(1, (int)(4 * rts));
                int segments = (int)(width / segWidthPx);
                if (segments < 1) segments = 1;
                float segWidth = width / segments;

                for (int i = 0; i < segments; i++)
                {
                    float t = i / (float)segments;
                    float value = min + t * (max - min);
                    Vector4 colorVec = ColorManager.ValueToVector4(value, propertyType, contrast);

                    float segX = x + i * segWidth;
                    // Last segment extends to the exact right edge — fixes
                    // a sub-pixel gap due to floating-point rounding.
                    float segW = i == segments - 1 ? width - i * segWidth : segWidth;

                    GraphiscHelper.FiledRectangle(
                        new Vector2(segX, y),
                        segW, height, 0,
                        colorVec, colorVec,
                        scaleEffect.Projection,
                        _graphicsDevice,
                        scaleEffect);
                }
            }

            // ═══ Begin SpriteBatch for text labels ═══
            _spriteBatch.Begin(
                SpriteSortMode.BackToFront,
                BlendState.AlphaBlend,
                SamplerState.LinearClamp,
                DepthStencilState.None,
                RasterizerState.CullNone);

            float labelScale = 0.40f * rts;
            float titleScale = 0.45f * rts;
            float textYOffset = 2f * rts;

            var labels = ColorManager.GetScaleLabels(propertyType, contrast);
            string minText = labels.min;
            string midText = labels.mid;
            string maxText = labels.max;
            string titleText = title;

            Vector2 minSize = font.MeasureString(minText) * labelScale;
            Vector2 midSize = font.MeasureString(midText) * labelScale;
            Vector2 maxSize = font.MeasureString(maxText) * labelScale;
            Vector2 titleSize = font.MeasureString(titleText) * titleScale;

            // ═══ Layer 3: min / mid / max labels below the bar ═══
            float labelsY = y + height + 2 * rts + textYOffset;

            _spriteBatch.DrawString(font, minText,
                new Vector2(x - minSize.X / 2, labelsY),
                XnaColor.White, 0, Vector2.Zero, labelScale, SpriteEffects.None, 0.95f);

            if (!string.IsNullOrEmpty(midText))
            {
                _spriteBatch.DrawString(font, midText,
                    new Vector2(x + width / 2 - midSize.X / 2, labelsY),
                    XnaColor.White, 0, Vector2.Zero, labelScale, SpriteEffects.None, 0.95f);
            }

            _spriteBatch.DrawString(font, maxText,
                new Vector2(x + width - maxSize.X / 2, labelsY),
                XnaColor.White, 0, Vector2.Zero, labelScale, SpriteEffects.None, 0.95f);

            // ═══ Layer 4: title above the bar ═══
            _spriteBatch.DrawString(font, titleText,
                new Vector2(x + width / 2 - titleSize.X / 2, y - titleSize.Y - 2 * rts + textYOffset),
                XnaColor.White, 0, Vector2.Zero, titleScale, SpriteEffects.None, 0.95f);

            _spriteBatch.End();
        }

        #endregion
    }
}