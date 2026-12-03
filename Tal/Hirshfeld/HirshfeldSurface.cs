// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Hirshfeld surface module: HirshfeldSurface.

using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Tal.Hirshfeld
{
    /// <summary>
    /// Hirshfeld surface extraction result — mesh + per-vertex properties.
    /// </summary>
    public class HirshfeldSurface
    {
        // ── Mesh ──
        public List<Vector3> Vertices = new List<Vector3>();
        public List<int> Indices = new List<int>();
        public List<Vector3> Normals = new List<Vector3>();

        // ⭐ Copy of the original vertices (before mesh smoothing)
        public List<Vector3> VerticesOriginal { get; set; } = new List<Vector3>();

        // ── Per-vertex properties ──

        /// <summary>Distance to the nearest OUTER (outside target) atom.</summary>
        public float[] DE;

        /// <summary>Distance to the nearest INNER (target) atom.</summary>
        public float[] DI;

        /// <summary>Znormalizowana distance: (d_e - r_vdW)/r_vdW + (d_i - r_vdW)/r_vdW.</summary>
        public float[] DNorm;

        /// <summary>Index of the nearest external atom in the outerAtoms list.</summary>
        public int[] NearestOuterAtom;

        /// <summary>Index of the nearest internal atom in the targetAtoms list.</summary>
        public int[] NearestInnerAtom;

        /// <summary>Name of the nearest external atom (e.g. "H12").</summary>
        public string[] NearestOuterAtomName;

        /// <summary>Name of the nearest internal atom (e.g. "O1").</summary>
        public string[] NearestInnerAtomName;

        // ⭐═══════════════════════════════════════════════════════════════
        // ⭐ Charge & Hydrophobicity per-vertex (weighted average)
        // ═══════════════════════════════════════════════════════════════

        /// <summary>
        /// Partial charge at the vertex (weighted average over atoms).
        /// Jednostka: e (electron charge). Typically [-0.5, +0.5].
        /// </summary>
        public float[] Charge;

        /// <summary>
        /// Hydrophobicity at the vertex (weighted average over atoms).
        /// Typically [-0.5, +0.5].
        /// </summary>
        public float[] Hydrophobicity;

        /// <summary>
        /// Charge range on this surface (min, max) — for colour auto-scaling.
        /// </summary>
        public float ChargeMin = -0.5f;
        public float ChargeMax = +0.5f;

        /// <summary>
        /// Hydrophobicity range on this surface (min, max).
        /// </summary>
        public float HydrophobicityMin = -0.5f;
        public float HydrophobicityMax = +0.5f;

        /// <summary>
        /// Electrostatic potential of the target molecule at the vertex, V(r) = Σ q_i·occ_i / |r − r_i|
        /// over the target atoms, from the point partial charges of the selected model (SQE or Gasteiger),
        /// in atomic units (Hartree/e; 1 au = 2625.5 kJ mol⁻¹ e⁻¹ = 27.211 V). An approximation: point
        /// charges, no penetration of the electron density and no polarization (not a wavefunction ESP).
        /// </summary>
        public float[] Esp;

        /// <summary>ESP range on this surface (au).</summary>
        public float EspMin, EspMax;

        // ── Metadata ──
        public int TargetMoleculeId;
        public int TargetAtomCount;
        public int OuterAtomCount;

        /// <summary>Geometric centre of the target (Cartesian, same frame as Vertices).</summary>
        public Vector3 Center;

        /// <summary>Radius of the sphere enclosing the surface (from Center).</summary>
        public float BoundingRadius;

        /// <summary>Iso level used in MC (typically 0.5).</summary>
        public float IsoLevel = 0.5f;

        /// <summary>Was ADP anisotropy used?</summary>
        public bool UsedAnisotropic;

        // ⭐═══════════════════════════════════════════════════════════════
        // ⭐ SHIFT COMPENSATION
        // ═══════════════════════════════════════════════════════════════
        /// <summary>MoleculeShift at the time the surface was generated.</summary>
        public Vector3 ShiftAtGeneration = Vector3.Zero;

        public int VertexCount => Vertices.Count;
        public int TriangleCount => Indices.Count / 3;

        public bool IsValid => Vertices.Count > 0 && Indices.Count > 0;

        // ⭐ Original values (before colour smoothing) — for the deterministic slider
        public float[] DNormOriginal;

        /// <summary>d_norm as a soft-min over the 8 nearest atoms on each side (smooth; default).</summary>
        public float[] DNormSoftMin;

        /// <summary>d_norm from the nearest inner and outer atom only (CrystalExplorer definition).</summary>
        public float[] DNormNearest;

        /// <summary>
        /// Makes <see cref="DNorm"/> (and <see cref="DNormOriginal"/>) the d_norm of the given definition
        /// (<see cref="Flags.HirshfeldDNormMode"/>: 0 = soft-min, 1 = nearest atoms). False when the
        /// surface holds no values for it (e.g. not computed yet).
        /// </summary>
        public bool SelectDNorm(int mode)
        {
            float[] src = mode == 1 ? DNormNearest : DNormSoftMin;
            if (src == null || src.Length != VertexCount) return false;
            DNorm = (float[])src.Clone();
            DNormOriginal = (float[])src.Clone();
            return true;
        }
        public float[] DEOriginal;
        public float[] DIOriginal;

        /// <summary>
        /// Calculates BoundingRadius from Center.
        /// </summary>
        public void ComputeBoundingRadius()
        {
            float r2 = 0f;
            for (int i = 0; i < Vertices.Count; i++)
            {
                float d2 = (Vertices[i] - Center).LengthSquared();
                if (d2 > r2) r2 = d2;
            }
            BoundingRadius = MathF.Sqrt(r2);
            if (BoundingRadius < 0.01f) BoundingRadius = 1.0f;
        }

        /// <summary>
        /// Info debug.
        /// </summary>
        public string GetInfo()
        {
            return $"Surface: {VertexCount} verts, {TriangleCount} tris, " +
                   $"target=#{TargetMoleculeId} ({TargetAtomCount} atoms), " +
                   $"outer={OuterAtomCount} atoms, R={BoundingRadius:F2} Å, " +
                   $"charge=[{ChargeMin:F2},{ChargeMax:F2}], " +
                   $"hydro=[{HydrophobicityMin:F2},{HydrophobicityMax:F2}], " +
                   $"shiftAtGen=({ShiftAtGeneration.X:F2}," +
                   $"{ShiftAtGeneration.Y:F2},{ShiftAtGeneration.Z:F2})";
        }
    }
}