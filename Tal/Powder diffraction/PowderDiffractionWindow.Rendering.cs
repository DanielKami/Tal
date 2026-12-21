// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: PowderDiffractionWindow.Rendering.

using Tal.Core.PowderDiffraction;
using GdiBitmap = System.Drawing.Bitmap;
using GdiColor = System.Drawing.Color;
using GdiDashStyle = System.Drawing.Drawing2D.DashStyle;
using GdiFont = System.Drawing.Font;
using GdiGraphics = System.Drawing.Graphics;
using GdiPen = System.Drawing.Pen;
using GdiPointF = System.Drawing.PointF;
using GdiRectangle = System.Drawing.Rectangle;
using GdiSizeF = System.Drawing.SizeF;
using GdiSmoothingMode = System.Drawing.Drawing2D.SmoothingMode;
using GdiSolidBrush = System.Drawing.SolidBrush;
using GdiTextRenderingHint = System.Drawing.Text.TextRenderingHint;

namespace Tal.Forms
{
    /// <summary>
    /// Rendering layer for <see cref="PowderDiffractionWindow"/> — drawing of the
    /// background, grid, axes, the diffraction pattern and the mouse tooltip.
    /// </summary>
    public partial class PowderDiffractionWindow
    {
        #region Painting

        private void PanelPlot_Paint(object sender, PaintEventArgs e)
        {
            if (_needsRedraw || _plotBitmap == null || _plotBitmap.Size != panelPlot.Size)
            {
                RenderPlot();
                _needsRedraw = false;
            }

            if (_plotBitmap != null)
            {
                e.Graphics.DrawImage(_plotBitmap, 0, 0);

                if (_isZooming && _zoomRect.Width > 0 && _zoomRect.Height > 0)
                {
                    using (var pen = new GdiPen(ZoomRectColor, 2))
                    {
                        pen.DashStyle = GdiDashStyle.Dash;
                        e.Graphics.DrawRectangle(pen, _zoomRect);
                    }
                    using var brush = new GdiSolidBrush(GdiColor.FromArgb(30, 0, 120, 255));
                    e.Graphics.FillRectangle(brush, _zoomRect);
                }
            }
        }

        private void RenderPlot()
        {
            if (panelPlot.Width <= 0 || panelPlot.Height <= 0)
                return;

            if (_plotBitmap == null || _plotBitmap.Size != panelPlot.Size)
            {
                _plotBitmap?.Dispose();
                _plotBitmap = new GdiBitmap(panelPlot.Width, panelPlot.Height);
            }

            using var g = GdiGraphics.FromImage(_plotBitmap);
            g.SmoothingMode = GdiSmoothingMode.AntiAlias;
            g.TextRenderingHint = GdiTextRenderingHint.AntiAlias;
            g.Clear(PlotBackground);

            var rect = GetPlotRectangle();
            DrawGrid(g, rect);
            DrawPattern(g, rect);
            DrawAxes(g, rect);
            DrawCaption(g);
        }

        /// <summary>
        /// First header line of the plot: radiation, wavelength / energy and the displacement model
        /// (the hover read-out sits on the second line, right side).
        /// </summary>
        private void DrawCaption(GdiGraphics g)
        {
            if (string.IsNullOrEmpty(_calculationCaption)) return;
            using var font = new GdiFont("Segoe UI", 8.5f);
            using var brush = new GdiSolidBrush(AxisColor);
            var area = new System.Drawing.RectangleF(8, 4, Math.Max(10, panelPlot.Width - 16), 20);
            using var format = new System.Drawing.StringFormat
            {
                Trimming = System.Drawing.StringTrimming.EllipsisCharacter,
                FormatFlags = System.Drawing.StringFormatFlags.NoWrap
            };
            g.DrawString(_calculationCaption, font, brush, area, format);
        }

        private GdiRectangle GetPlotRectangle()
        {
            int margin = 50;
            int topMargin = chkShowDScale.Checked ? 75 : 50;
            int bottomMargin = 45;
            return new GdiRectangle(
                margin,
                topMargin,
                Math.Max(1, panelPlot.Width - 2 * margin),
                Math.Max(1, panelPlot.Height - margin - bottomMargin - topMargin)
            );
        }

        private void DrawGrid(GdiGraphics g, GdiRectangle rect)
        {
            using var pen = new GdiPen(GridColor, 1);

            for (int i = 0; i <= 20; i++)
            {
                double fraction = i / 20.0;
                double twoTheta = _settings.MinTwoTheta + fraction * (_settings.MaxTwoTheta - _settings.MinTwoTheta);
                int x = MapTwoThetaToX(twoTheta, rect);
                if (x >= rect.Left && x <= rect.Right)
                    g.DrawLine(pen, x, rect.Top, x, rect.Bottom);
            }

            for (int i = 0; i <= 10; i++)
            {
                float y = rect.Bottom - (i / 10f) * rect.Height;
                g.DrawLine(pen, rect.Left, y, rect.Right, y);
            }
        }

        private void DrawAxes(GdiGraphics g, GdiRectangle rect)
        {
            using var pen = new GdiPen(AxisColor, 2);
            using var font = new GdiFont("Segoe UI", 9f, System.Drawing.FontStyle.Bold);
            using var brush = new GdiSolidBrush(GdiColor.FromArgb(80, 60, 60, 70));

            // X axis (bottom)
            g.DrawLine(pen, rect.Left, rect.Bottom, rect.Right, rect.Bottom);
            // Y axis
            g.DrawLine(pen, rect.Left, rect.Top, rect.Left, rect.Bottom);

            // ---- BOTTOM SCALE: 2θ ----
            using var fontAxis = new GdiFont("Segoe UI", 8.5f);
            using var brushAxis = new GdiSolidBrush(AxisColor);

            for (int i = 0; i <= 20; i++)
            {
                double fraction = i / 20.0;
                double twoTheta = _settings.MinTwoTheta + fraction * (_settings.MaxTwoTheta - _settings.MinTwoTheta);

                int x = MapTwoThetaToX(twoTheta, rect);
                if (x < rect.Left - 10 || x > rect.Right + 10) continue;

                string label = twoTheta.ToString("F1");

                if (i % 2 == 0)
                {
                    GdiSizeF size = g.MeasureString(label, fontAxis);
                    g.DrawString(label, fontAxis, brushAxis, x - size.Width / 2, rect.Bottom + 5);
                }

                g.DrawLine(pen, x, rect.Bottom, x, rect.Bottom + (i % 2 == 0 ? 6 : 3));
            }

            // Bottom axis label
            g.DrawString("2θ (°)", fontAxis, brushAxis, rect.Right - 50, rect.Bottom + 22);

            // ---- TOP SCALE: d (Å) — if enabled ----
            if (chkShowDScale.Checked)
            {
                using var bgBrush = new GdiSolidBrush(GdiColor.FromArgb(20, 0, 120, 212));
                g.FillRectangle(bgBrush, rect.Left, rect.Top - 25, rect.Width, 25);

                using var penTop = new GdiPen(DScaleColor, 1);
                g.DrawLine(penTop, rect.Left, rect.Top - 2, rect.Right, rect.Top - 2);

                for (int i = 0; i <= 20; i++)
                {
                    double fraction = i / 20.0;
                    double twoTheta = _settings.MinTwoTheta + fraction * (_settings.MaxTwoTheta - _settings.MinTwoTheta);
                    double d = GetDSpacing(twoTheta);

                    int x = MapTwoThetaToX(twoTheta, rect);
                    if (x < rect.Left - 10 || x > rect.Right + 10) continue;

                    if (i % 2 == 0 && d < 100 && d > 0.1)
                    {
                        string label = d.ToString("F2");
                        GdiSizeF size = g.MeasureString(label, fontAxis);
                        g.DrawString(label, fontAxis, brushAxis, x - size.Width / 2, rect.Top - 22);
                    }

                    g.DrawLine(penTop, x, rect.Top - 2, x, rect.Top - 2 - (i % 2 == 0 ? 6 : 3));
                }

                g.DrawString("d (Å)", fontAxis, brushAxis, rect.Left + 5, rect.Top - 22);
            }

            // ---- LEFT SCALE: Intensity — rotated by 90° ----
            using var fontY = new GdiFont("Segoe UI", 9f, System.Drawing.FontStyle.Bold);
            using var brushY = new GdiSolidBrush(GdiColor.FromArgb(80, 60, 60, 70));

            var state = g.Save();
            float xPos = rect.Left - 38;
            float yPos = (rect.Top + rect.Bottom) / 2;

            g.TranslateTransform(xPos, yPos);
            g.RotateTransform(-90);

            GdiSizeF textSize = g.MeasureString("Intensity", fontY);
            g.DrawString("Intensity", fontY, brushY, -textSize.Width / 2, 0);

            g.Restore(state);
        }

        private void DrawPattern(GdiGraphics g, GdiRectangle rect)
        {
            if (_peaks == null || _peaks.Count == 0) return;

            double maxIntensity = _peaks.Max(p => p.Intensity);
            if (maxIntensity <= 0) return;

            double scale = _settings.NormalizeIntensities ? 1.0 / maxIntensity : 1.0;
            int resolution = Math.Max(1, _settings.ProfileResolution);
            int points = Math.Max(2, rect.Width * resolution);
            double[] twoThetaValues = new double[points];
            double[] yValues = new double[points];

            double fwhm = Math.Max(_settings.FWHM, 1e-6);
            double eta = Math.Clamp(_settings.PseudoVoigtEta, 0.0, 1.0);

            // Peaks are sorted by 2θ. A peak is summed only where it is not yet negligible:
            // Gaussian: exp(-4 ln2 x²) < 3e-7 beyond 2.3 FWHM -> 3 FWHM;
            // Lorentzian tails fall as 1/(4x²): 25 FWHM leaves < 4e-4 of the peak height.
            // (Pure Gaussian profiles use the short window, everything with a Lorentzian part the long one.)
            bool gaussianOnly = _settings.ProfileType == PeakBroadening.ProfileType.Gaussian ||
                                (_settings.ProfileType == PeakBroadening.ProfileType.PseudoVoigt && eta >= 1.0);
            double halfWindow = (gaussianOnly ? 3.0 : 25.0) * fwhm;

            int nPeaks = _peaks.Count;
            double[] centers = new double[nPeaks];
            double[] heights = new double[nPeaks];
            for (int p = 0; p < nPeaks; p++)
            {
                centers[p] = _peaks[p].TwoTheta;
                heights[p] = _peaks[p].Intensity * scale;
            }

            for (int i = 0; i < points; i++)
            {
                double fraction = i / (double)(points - 1);
                double twoTheta = _settings.MinTwoTheta + fraction * (_settings.MaxTwoTheta - _settings.MinTwoTheta);
                twoThetaValues[i] = twoTheta;

                // first peak with centre >= twoTheta - halfWindow (binary search)
                int idx = Array.BinarySearch(centers, twoTheta - halfWindow - 1e-9);
                if (idx < 0) idx = ~idx;

                double y = 0;
                for (int p = idx; p < nPeaks && centers[p] <= twoTheta + halfWindow; p++)
                {
                    y += heights[p] *
                        PeakBroadening.ProfileFunction(twoTheta, centers[p], fwhm, _settings.ProfileType, eta);
                }
                yValues[i] = y;
            }

            double maxY = yValues.Max();
            if (maxY <= 0) return;

            using (var pen = new GdiPen(PatternColor, 2))
            {
                GdiPointF[] pointsArray = new GdiPointF[points];
                for (int i = 0; i < points; i++)
                {
                    int x = MapTwoThetaToX(twoThetaValues[i], rect);
                    float y = rect.Bottom - (float)((yValues[i] / maxY) * rect.Height);
                    pointsArray[i] = new GdiPointF(x, y);
                }
                g.DrawLines(pen, pointsArray);
            }

            if (chkShowBackground.Checked)
            {
                using var brush = new GdiSolidBrush(GdiColor.FromArgb(40, PatternColor));
                GdiPointF[] fillPoints = new GdiPointF[points + 2];
                fillPoints[0] = new GdiPointF(rect.Left, rect.Bottom);
                for (int i = 0; i < points; i++)
                {
                    int x = MapTwoThetaToX(twoThetaValues[i], rect);
                    float y = rect.Bottom - (float)((yValues[i] / maxY) * rect.Height);
                    fillPoints[i + 1] = new GdiPointF(x, y);
                }
                fillPoints[points + 1] = new GdiPointF(rect.Right, rect.Bottom);
                g.FillPolygon(brush, fillPoints);
            }
        }

        #endregion

        #region Coordinate Mapping

        private int MapTwoThetaToX(double twoTheta, GdiRectangle rect)
        {
            double minTheta = _settings.MinTwoTheta;
            double maxTheta = _settings.MaxTwoTheta;
            double range = maxTheta - minTheta;
            if (range <= 0.001) return rect.Left;

            double fraction = (twoTheta - minTheta) / range;
            return rect.Left + (int)(fraction * rect.Width);
        }

        private double GetDSpacing(double twoTheta)
        {
            if (twoTheta <= 0.001) return 1000;
            double thetaRad = (twoTheta / 2) * Math.PI / 180;
            double sinTheta = Math.Sin(thetaRad);
            if (sinTheta < 1e-10) return 1000;
            return _settings.Wavelength / (2 * sinTheta);
        }

        #endregion

        #region Mouse Info Tooltip

        private void UpdateMouseInfo(System.Drawing.Point mousePos)
        {
            if (_peaks == null || _peaks.Count == 0) return;
            if (panelPlot.Width <= 0 || panelPlot.Height <= 0) return;

            var rect = GetPlotRectangle();
            if (rect.Width <= 0 || rect.Height <= 0) return;

            if (mousePos.X < rect.Left || mousePos.X > rect.Right ||
                mousePos.Y < rect.Top || mousePos.Y > rect.Bottom)
            {
                labelHoverInfo.Text = "2θ: -";
                labelHoverDetail.Text = "d: - | hkl: -";
                return;
            }

            double fraction = (double)(mousePos.X - rect.Left) / rect.Width;
            double currentTwoTheta = _settings.MinTwoTheta + fraction * (_settings.MaxTwoTheta - _settings.MinTwoTheta);
            double currentD = GetDSpacing(currentTwoTheta);

            DiffractionPeak closestPeak = null;
            double minDist = double.MaxValue;

            foreach (var peak in _peaks)
            {
                double dist = Math.Abs(peak.TwoTheta - currentTwoTheta);
                if (dist < minDist)
                {
                    minDist = dist;
                    closestPeak = peak;
                }
            }

            double range = _settings.MaxTwoTheta - _settings.MinTwoTheta;
            double tolerance = range * 0.02;

            if (chkShowDScale.Checked)
            {
                labelHoverInfo.Text = $"d: {currentD:F3} Å";
            }
            else
            {
                labelHoverInfo.Text = $"2θ: {currentTwoTheta:F2}°";
            }

            if (closestPeak != null && minDist < tolerance)
            {
                // distinct reflections can overlap in 2θ: list them all (strongest first), the
                // profile already shows their sum
                var overlapping = _peaks
                    .Where(p => Math.Abs(p.TwoTheta - closestPeak.TwoTheta) < 0.005)
                    .OrderByDescending(p => p.Intensity)
                    .ToList();

                string hklText = string.Join(", ", overlapping.Take(3).Select(p => $"{p.HKL}×{p.Multiplicity}"));
                if (overlapping.Count > 3) hklText += $" +{overlapping.Count - 3}";
                double totalIntensity = overlapping.Sum(p => p.Intensity);

                labelHoverDetail.Text = $"2θ: {closestPeak.TwoTheta:F2}° | d: {closestPeak.DSpacing:F3} Å | hkl×m: {hklText} | I: {totalIntensity:F0}";
            }
            else
            {
                labelHoverDetail.Text = $"d: {currentD:F3} Å | hkl: -";
            }
        }

        #endregion
    }
}