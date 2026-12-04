// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Colour legend of the molecular surface shown in the structure view (since 3.7.8).

using XnaVector4 = Microsoft.Xna.Framework.Vector4;

namespace Tal.Cavity
{
    /// <summary>
    /// Continuous colour scale of the molecular surface (Calculate → Molecular Surface): title, the texts at
    /// both ends and in the middle, and the colour at a position u = 0 … 1 along the bar.
    /// </summary>
    public sealed class SurfaceLegendInfo
    {
        public string Title = "";
        public string MinText = "";
        public string MidText = "";
        public string MaxText = "";
        public Func<float, XnaVector4> ColorAt = _ => XnaVector4.One;
    }
}
