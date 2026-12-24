// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Hirshfeld surface module: the charge and ESP maps follow the charge model (since 3.8.3).

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Tal.Hirshfeld
{
    public partial class HirshfeldDocument
    {
        /// <summary>Target atoms of the surface on screen (positions, asymmetric index, charges), kept to remap the charges.</summary>
        private List<SceneAtom> _surfaceTargetAtoms;

        private bool _remappingCharges;

        /// <summary>
        /// Called after the charge model was changed (SQE / Gasteiger, in any window) and the charges of the molecule
        /// were recalculated. Until 3.8.2 the list entry, the legend and the maps kept the model of the last
        /// Generate; now the charges of the target atoms are taken again from the asymmetric unit and only the
        /// charge map and the ESP are recomputed (the surface itself does not depend on the charges).
        /// </summary>
        private async void OnChargeModelSwitched(int model)
        {
            if (IsDisposed) return;

            if (_surface == null || !_surface.IsValid || _surfaceTargetAtoms == null || _molecule?.AsymmetricPart == null)
            {
                UpdatePropertyModeLabels();
                return;
            }
            if (_remappingCharges) return;
            _remappingCharges = true;

            try
            {
                var asym = _molecule.AsymmetricPart;
                var atoms = new List<SceneAtom>(_surfaceTargetAtoms.Count);
                foreach (var sa in _surfaceTargetAtoms)
                {
                    var a = sa;
                    if (a.SourceAsymIndex >= 0 && a.SourceAsymIndex < asym.Count)
                        a.Charge = asym[a.SourceAsymIndex].charge;
                    atoms.Add(a);
                }
                _surfaceTargetAtoms = atoms;

                var surface = _surface;
                var molecule = _molecule;
                _lblStatus.Text = "Remapping charges / ESP...";
                await Task.Run(() => HirshfeldProperties.RecomputeChargeMaps(surface, atoms, molecule));
                if (IsDisposed || !ReferenceEquals(surface, _surface)) return;

                UpdatePropertyModeLabels();   // list entry and legend now name the new model
                _dirtyVertexColors = true;
                _lblStatus.Text = $"Charges / ESP remapped ({(model == 1 ? "Gasteiger" : "SQE")}).";
                Flags.Instance.VisualRevision++;
            }
            catch (Exception ex)
            {
                LogWarn($"[Hirshfeld] Remapping the charges failed: {ex.Message}");
                UpdatePropertyModeLabels();
            }
            finally
            {
                _remappingCharges = false;
            }
        }
    }
}
