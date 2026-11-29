// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Molecule overlay module: OverlayMoleculeData.

// OverlayMoleculeData.cs
using Microsoft.Xna.Framework;
using System.Collections.Generic;
using Tal;

namespace Tal.Overlay
{
    /// <summary>
    /// Holds the data of a single molecule added to the overlay.
    /// </summary>
    public class OverlayMoleculeData
    {
        /// <summary>
        /// Unique ID within the overlay.
        /// </summary>
        public int Id { get; set; }

        /// <summary>
        /// Molecule name (e.g. "Molecule 1", "Structure 2").
        /// </summary>
        public string Name { get; set; }

        /// <summary>
        /// Source name (e.g. the name of the window it comes from).
        /// </summary>
        public string SourceName { get; set; }

        /// <summary>
        /// Molecule number in the source structure (IndividualMoleculeInCell).
        /// </summary>
        public int SourceMoleculeNumber { get; set; }

        /// <summary>
        /// Symmetry operation number in the source structure.
        /// </summary>
        public int SourceSymmetryIndex { get; set; }

        // ============================================================
        // ⭐ DATA — ORIGINALS AND WORKING COPIES
        // ============================================================

        /// <summary>
        /// Original data (never modified — the source of truth).
        /// </summary>
        public List<Molecule.Atom> OriginalAtoms { get; set; } = new List<Molecule.Atom>();

        /// <summary>
        /// Current working data (after transformations and fitting).
        /// </summary>
        public List<Molecule.Atom> WorkingAtoms { get; set; } = new List<Molecule.Atom>();

        /// <summary>
        /// Original reference points (unmodified).
        /// </summary>
        public Vector3[] OriginalReferencePoints { get; set; }

        /// <summary>
        /// Current reference points (after transformations and fitting).
        /// </summary>
        public Vector3[] WorkingReferencePoints { get; set; }

        /// <summary>
        /// Names of the reference atoms.
        /// </summary>
        public string[] ReferencePointNames { get; set; }

        /// <summary>
        /// Indices of the reference atoms in the source molecule.
        /// </summary>
        public int[] ReferencePointIndices { get; set; }

        /// <summary>All ring atoms (5 or 6) used for the averaged pivot.</summary>
        public Vector3[] OriginalRingPoints { get; set; }
        public Vector3[] WorkingRingPoints { get; set; }

        /// <summary>
        /// Whether the molecule has reference points set.
        /// </summary>
        public bool HasReferencePoints => OriginalReferencePoints != null && OriginalReferencePoints.Length == 3;

        // ============================================================
        // ⭐ METADATA
        // ============================================================

        /// <summary>
        /// Current transformation applied to this molecule.
        /// </summary>
        public TransformationMode CurrentTransformation { get; set; } = TransformationMode.None;

        /// <summary>
        /// Transformation matrix (computed from CurrentTransformation).
        /// </summary>
        public Matrix TransformationMatrix { get; set; } = Matrix.Identity;

        /// <summary>
        /// Molecule colour (for display).
        /// </summary>
        public Vector3 Color { get; set; } = new Vector3(0.8f, 0.8f, 0.8f);

        /// <summary>
        /// Whether the molecule is visible.
        /// </summary>
        public bool IsVisible { get; set; } = true;

        /// <summary>
        /// Whether the molecule comes from the whole structure (or only from one molecule).
        /// </summary>
        public bool IsStructure { get; set; } = false;

        /// <summary>
        /// Whether the molecule comes from an atom selection (rather than a whole molecule).
        /// </summary>
        public bool IsSelection { get; set; } = false;

        // ============================================================
        // ⭐ ORIGINAL MATRICES (for ellipsoids)
        // ============================================================

        /// <summary>
        /// Stores the original matrices before the transformation.
        /// </summary>
        public struct OriginalMatrixData
        {
            public Matrix Un;
            public Matrix Ue;
            public Matrix Transformation;
        }

        /// <summary>
        /// List of the original matrices for each atom.
        /// </summary>
        public List<OriginalMatrixData> OriginalMatrices { get; set; } = new List<OriginalMatrixData>();

        // ============================================================
        // ⭐ DATA MANAGEMENT
        // ============================================================

        /// <summary>
        /// Saves the original matrices (Un, Ue, Transformation).
        /// </summary>
        public void StoreOriginalMatrices()
        {
            OriginalMatrices.Clear();
            foreach (var atom in OriginalAtoms)
            {
                OriginalMatrices.Add(new OriginalMatrixData
                {
                    Un = atom.Un,
                    Ue = atom.Ue,
                    Transformation = atom.Transformation
                });
            }
        }

        /// <summary>
        /// Restores the original matrices (Un, Ue, Transformation).
        /// </summary>
        public void RestoreOriginalMatrices()
        {
            if (OriginalMatrices.Count != OriginalAtoms.Count) return;
            for (int i = 0; i < OriginalAtoms.Count && i < OriginalMatrices.Count; i++)
            {
                var atom = OriginalAtoms[i];
                atom.Un = OriginalMatrices[i].Un;
                atom.Ue = OriginalMatrices[i].Ue;
                atom.Transformation = OriginalMatrices[i].Transformation;
                OriginalAtoms[i] = atom;
            }
        }

        /// <summary>
        /// Initialises the working data — copies the originals to the working copies.
        /// </summary>
        public void InitializeWorkingData()
        {
            // ⭐ COPY ATOMS
            WorkingAtoms.Clear();
            foreach (var atom in OriginalAtoms)
            {
                WorkingAtoms.Add(atom);
            }

            // ⭐ COPY THE REFERENCE POINTS
            if (OriginalReferencePoints != null && OriginalReferencePoints.Length == 3)
            {
                WorkingReferencePoints = new Vector3[3];
                for (int i = 0; i < 3; i++)
                {
                    WorkingReferencePoints[i] = OriginalReferencePoints[i];
                }
            }
            if (OriginalRingPoints != null)
            {
                WorkingRingPoints = new Vector3[OriginalRingPoints.Length];
                for (int i = 0; i < OriginalRingPoints.Length; i++)
                    WorkingRingPoints[i] = OriginalRingPoints[i];
            }

            // ⭐ COPY MATRICES
            StoreOriginalMatrices();
        }

        /// <summary>
        /// Restores the working data to the original state.
        /// </summary>
        // OverlayMoleculeData.cs - ResetToOriginal

        // OverlayMoleculeData.cs - ResetToOriginal

        public void ResetToOriginal()
        {
            // ⭐ SAVE THE CURRENT COLOUR AND STYLE
            Vector3 currentColor = Color;
            int currentStyle = WorkingAtoms.Count > 0 ? WorkingAtoms[0].style : 2;

            // ⭐ RESTORE ATOMS
            WorkingAtoms.Clear();
            foreach (var atom in OriginalAtoms)
            {
                var newAtom = atom;
                // ⭐ RESTORE COLOUR AND STYLE
                newAtom.CustomColor = currentColor;
                newAtom.style = currentStyle;
                WorkingAtoms.Add(newAtom);
            }

            // ⭐ RESTORE THE REFERENCE POINTS
            if (OriginalReferencePoints != null && OriginalReferencePoints.Length == 3)
            {
                WorkingReferencePoints = new Vector3[3];
                for (int i = 0; i < 3; i++)
                {
                    WorkingReferencePoints[i] = OriginalReferencePoints[i];
                }
            }
            if (OriginalRingPoints != null)
            {
                WorkingRingPoints = new Vector3[OriginalRingPoints.Length];
                for (int i = 0; i < OriginalRingPoints.Length; i++)
                    WorkingRingPoints[i] = OriginalRingPoints[i];
            }

            // ⭐ RESTORE MATRICES
            RestoreOriginalMatrices();

            // ⭐ RESTORE THE COLOUR IN THE MOLECULE
            Color = currentColor;
        }

        // ============================================================
        // ⭐ DISPLAY METHODS
        // ============================================================

        public override string ToString()
        {
            string type = IsStructure ? "📂" : (IsSelection ? "✏️" : "🧪");
            string visibility = IsVisible ? "👁️" : "🙈";
            string trans = CurrentTransformation != TransformationMode.None ? $" [{CurrentTransformation}]" : "";
            string selectionInfo = IsSelection ? $" (selection: {WorkingAtoms?.Count ?? 0} atoms)" : "";
            string atomInfo = $" (atoms: {WorkingAtoms?.Count ?? 0})";
            return $"{visibility} {type} {Name}{atomInfo}{trans}{selectionInfo}";
        }

        /// <summary>
        /// Returns a short description for display in the list.
        /// </summary>
        public string GetDisplayString()
        {
            string trans = CurrentTransformation != TransformationMode.None ? $" [{CurrentTransformation}]" : "";
            return $"{Name} (src: {SourceName}, mol: {SourceMoleculeNumber}){trans}";
        }
    }
}