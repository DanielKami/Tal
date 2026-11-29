// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Crystal planes module: PlaneIntersection.

using Microsoft.Xna.Framework;

namespace Tal.Planes
{
    /// <summary>
    /// Intersection line of two planes in 3D space.
    /// </summary>
    public struct PlaneIntersection
    {
        /// <summary>A point on the line (any).</summary>
        public Vector3 Point;

        /// <summary>Znormalizowany kierunek linii.</summary>
        public Vector3 Direction;

        /// <summary>Segment half-length for drawing (from point in both directions).</summary>
        public float HalfLength;

        /// <summary>
        /// Returns true if the line is valid (the planes are not parallel).
        /// </summary>
        public bool IsValid => Direction.LengthSquared() > 1e-9f;
    }
}
