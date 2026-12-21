// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: StructureFactorCalculator (adapter Molecule → StructureFactorModel).

namespace Tal.Core.PowderDiffraction
{
    /// <summary>
    /// Structure factor of a <see cref="Molecule"/>. Reads the asymmetric unit, the cell and ALL space-group
    /// operations (independent of the symmetry toggles of the 3D view) and passes them to
    /// <see cref="StructureFactorModel"/>, which does the calculation.
    /// </summary>
    public class StructureFactorCalculator
    {
        private readonly StructureFactorModel _model;

        public StructureFactorCalculator(Molecule molecule)
        {
            if (molecule == null) throw new ArgumentNullException(nameof(molecule));
            _model = BuildModel(molecule);
        }

        /// <summary>Radiation of the calculation (default X-ray).</summary>
        public RadiationType Radiation
        {
            get => _model.Radiation;
            set => _model.Radiation = value;
        }

        /// <summary>Relativistic factor γ of the electrons.</summary>
        public double ElectronGamma
        {
            get => _model.ElectronGamma;
            set => _model.ElectronGamma = value;
        }

        /// <summary>Anisotropic Uij from the file instead of Uiso / Ueq.</summary>
        public bool AnisotropicAdp
        {
            get => _model.AnisotropicAdp;
            set => _model.AnisotropicAdp = value;
        }

        /// <summary>Number of atoms in the complete unit cell used for F(hkl) (valid after PrepareCell).</summary>
        public int CellAtomCount => _model.CellAtomCount;

        public IReadOnlyList<string> GetUnsupportedElements() => _model.GetUnsupportedElements();

        public AdpUsage GetAdpUsage(bool useAtomicU) => _model.GetAdpUsage(useAtomicU);

        /// <exception cref="UnsupportedElementException">An element has no tabulated scattering factor.</exception>
        public void PrepareCell() => _model.PrepareCell();

        /// <summary>|F(hkl)| at the Bragg angle θ (degrees) of the wavelength (Å).</summary>
        public double Calculate(int h, int k, int l, double theta, double wavelength, double debyeWallerB,
                                bool useAtomicU = false, double displacementScale = 1.0)
        {
            double s = Math.Sin(theta * Math.PI / 180.0) / wavelength;
            return _model.CalculateAtS(h, k, l, s, debyeWallerB, useAtomicU, displacementScale);
        }

        /// <summary>|F(hkl)| for s = sin(θ)/λ = d*/2 (1/Å), without a wavelength (reciprocal-lattice viewer).</summary>
        public double CalculateAtS(int h, int k, int l, double s, double debyeWallerB,
                                   bool useAtomicU = false, double displacementScale = 1.0)
            => _model.CalculateAtS(h, k, l, s, debyeWallerB, useAtomicU, displacementScale);

        private static StructureFactorModel BuildModel(Molecule molecule)
        {
            var atoms = new List<ScatteringAtom>(molecule.AsymmetricPart.Count);
            foreach (var atom in molecule.AsymmetricPart)
            {
                bool hasAniso = atom.isAnisotropic &&
                                (atom.U11 != 0f || atom.U22 != 0f || atom.U33 != 0f);
                atoms.Add(new ScatteringAtom
                {
                    AtomicNumber = atom.AtomicNumber,
                    Deuterium = atom.AtomicNumber == 1 && IsDeuteriumLabel(atom.name),
                    X = atom.x,
                    Y = atom.y,
                    Z = atom.z,
                    Occupancy = atom.occupancy,
                    Uiso = atom.iso > 0f ? atom.iso : 0.0,
                    HasAniso = hasAniso,
                    U11 = atom.U11,
                    U22 = atom.U22,
                    U33 = atom.U33,
                    U12 = atom.U12,
                    U13 = atom.U13,
                    U23 = atom.U23
                });
            }

            var ops = new List<FractionalOperation>();
            if (molecule.SymmetryOperations != null)
            {
                foreach (var op in molecule.SymmetryOperations)
                {
                    // x'_a = shift_a + Σ sign·x_pos, written exactly like Molecule.CalculateSymmetryEquivalents
                    int[] r = new int[9];
                    double[] t = new double[3];
                    for (int axis = 0; axis < 3; axis++)
                    {
                        t[axis] = op.shift[axis];
                        int p1 = op.pos1[axis], s1 = op.sign1[axis];
                        if (s1 != 0 && p1 >= 0 && p1 < 3) r[axis * 3 + p1] += s1;
                        int p2 = op.pos2[axis], s2 = op.sign2[axis];
                        if (s2 != 0 && p2 >= 0 && p2 < 3) r[axis * 3 + p2] += s2;
                    }
                    ops.Add(new FractionalOperation(r, t));
                }
            }

            return new StructureFactorModel(molecule.a, molecule.b, molecule.c,
                                            molecule.alpha, molecule.beta, molecule.gamma, atoms, ops);
        }

        /// <summary>"D", "D1", "D12A" … (a label that starts with D followed by a digit or nothing).</summary>
        internal static bool IsDeuteriumLabel(string name)
        {
            if (string.IsNullOrEmpty(name) || name[0] != 'D') return false;
            return name.Length == 1 || char.IsDigit(name[1]);
        }
    }
}
