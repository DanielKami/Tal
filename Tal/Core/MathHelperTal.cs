// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Shared math helpers (angles, matrices, projections).

namespace Tal
{
    /// <summary>
    /// Math helper — degree ↔ radian conversions and count formatting for file output.
    /// Used in Camera, Measure, Lasso, Molecule and others.
    /// </summary>
    public static class MathHelperTal
    {
        /// <summary>π (float).</summary>
        public const float Pi = (float)Math.PI;

        /// <summary>π/2 (float).</summary>
        public const float PiOver2 = Pi / 2.0f;

        /// <summary>Converts degrees to radians.</summary>
        public static float ToRadians(float degrees)
            => degrees * (float)(Math.PI / 180.0);

        /// <summary>Converts radians to degrees.</summary>
        public static float ToDegrees(float radians)
            => radians * (float)(180.0 / Math.PI);

        /// <summary>
        /// Count-like number for file output (InvariantCulture): an integer when within 0.005 of one,
        /// otherwise up to two decimals (e.g. 4 → "4", 3.5 → "3.5"). Used for Z and SHELX UNIT.
        /// </summary>
        public static string FormatCount(double value)
        {
            double r = Math.Round(value);
            return Math.Abs(value - r) < 0.005
                ? r.ToString("0", System.Globalization.CultureInfo.InvariantCulture)
                : value.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}