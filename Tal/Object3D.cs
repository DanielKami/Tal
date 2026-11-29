// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Base 3D object helpers.

using Microsoft.Xna.Framework;

namespace Tal
{
    /// <summary>
    /// Represents a 3D segment (unit-cell edge) — position, orientation and length.
    /// Used in <see cref="Molecule.UnitCellFrame"/> to draw the cell frame.
    /// </summary>
    public class object3d
    {
        /// <summary>Start point of the segment (Cartesian coordinates).</summary>
        public Vector3 position = new Vector3();

        /// <summary>Rotation angle around the Z axis (radians).</summary>
        public float AngleZ;

        /// <summary>Rotation angle in the XY plane (radians).</summary>
        public float AngleXY;

        /// <summary>Segment length in Å.</summary>
        public float distance;

        /// <summary>Segment colour (RGB 0-1).</summary>
        public Vector3 color;
    }
}