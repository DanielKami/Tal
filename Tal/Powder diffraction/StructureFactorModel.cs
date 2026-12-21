// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Powder diffraction module: structure factor of the full unit cell for X-rays, neutrons and electrons,
// with isotropic or anisotropic displacement parameters.
// No dependency on Molecule or WinForms, so it can be unit-tested on its own.

namespace Tal.Core.PowderDiffraction
{
    /// <summary>
    /// Thrown when the structure contains atoms for which no scattering factor of the chosen radiation is
    /// tabulated. Such atoms would otherwise contribute nothing to F(hkl) and silently falsify the pattern.
    /// </summary>
    public class UnsupportedElementException : Exception
    {
        public IReadOnlyList<string> Elements { get; }
        public RadiationType Radiation { get; }

        public UnsupportedElementException(IReadOnlyList<string> elements, RadiationType radiation = RadiationType.XRay)
            : base(BuildMessage(elements, radiation))
        {
            Elements = elements;
            Radiation = radiation;
        }

        private static string BuildMessage(IReadOnlyList<string> elements, RadiationType radiation)
        {
            string what = radiation == RadiationType.Neutron
                ? "neutron scattering lengths"
                : radiation == RadiationType.Electron
                    ? "electron scattering factors (Mott-Bethe from the X-ray factors)"
                    : "X-ray scattering factors";
            string range = radiation == RadiationType.Neutron
                ? "natural elements with a measured coherent scattering length"
                : "H to Cf, Z = 1-" + CromerMannTable.MaxSupportedZ;

            return "No " + what + " are tabulated for: " + string.Join(", ", elements) +
                   ". The powder pattern was not calculated, because these atoms would contribute " +
                   "nothing to F(hkl) and the intensities would be wrong (tabulated: " + range + ").";
        }
    }

    /// <summary>One refined atom of the asymmetric unit (fractional coordinates, U in Å²).</summary>
    public sealed class ScatteringAtom
    {
        public int AtomicNumber;
        /// <summary>Hydrogen labelled as deuterium (neutron scattering length of D).</summary>
        public bool Deuterium;
        public double X, Y, Z;
        public double Occupancy = 1.0;
        /// <summary>Uiso or Ueq (Å²) from the file; 0 = not given.</summary>
        public double Uiso;
        /// <summary>True when U11..U23 (CIF convention, Å²) are given.</summary>
        public bool HasAniso;
        public double U11, U22, U33, U12, U13, U23;
    }

    /// <summary>Space-group operation x' = R·x + t in fractional coordinates (R row-major).</summary>
    public sealed class FractionalOperation
    {
        public readonly int[] R;
        public readonly double[] T;

        public FractionalOperation(int[] r, double[] t)
        {
            R = r;
            T = t;
        }

        public static readonly FractionalOperation Identity =
            new FractionalOperation(new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }, new[] { 0.0, 0.0, 0.0 });
    }

    /// <summary>How the displacement of each atom entered F(hkl) in the last calculation.</summary>
    public readonly struct AdpUsage
    {
        public readonly int Anisotropic;
        public readonly int Isotropic;
        public readonly int Reference;

        public AdpUsage(int anisotropic, int isotropic, int reference)
        {
            Anisotropic = anisotropic;
            Isotropic = isotropic;
            Reference = reference;
        }
    }

    /// <summary>
    /// F(hkl) = Σ_j c_j(s) · occ_j · T_j(h) · exp(2πi h·x_j), summed over the complete unit cell.
    ///   c_j  scattering factor of the chosen radiation (see <see cref="Radiation"/>);
    ///   T_j  isotropic:   exp(−8π² U s² · scale), U = Uiso (or Ueq computed from Uij when Uiso is missing);
    ///        anisotropic: exp(−2π² hᵀ U*_j h · scale), U*_ij = U^ij a*_i a*_j rotated for every symmetry
    ///                     image as U*' = R U* Rᵀ (x' = R x + t);
    ///        atoms without any U use the reference B: exp(−B s² · scale).
    /// </summary>
    public sealed class StructureFactorModel
    {
        private struct CellAtom
        {
            public int Scatterer;              // index into _scattererZ / _factor
            public double X, Y, Z;             // fractional, folded into [0,1)
            public double Occupancy;
            public double U;                   // isotropic U used (Å²), 0 = reference B
            public bool Aniso;                 // use Beta instead of U
            public double B11, B22, B33, B12, B13, B23;   // 2π² U*' (dimensionless per h²)
        }

        private readonly double _a, _b, _c, _alpha, _beta, _gamma;
        private readonly IReadOnlyList<ScatteringAtom> _atoms;
        private readonly IReadOnlyList<FractionalOperation> _ops;

        private CellAtom[] _cell;
        private int[] _scattererZ = Array.Empty<int>();
        private bool[] _scattererD = Array.Empty<bool>();
        private double[] _factor = Array.Empty<double>();
        private bool _preparedAniso;

        /// <summary>Radiation of the calculation (default X-ray).</summary>
        public RadiationType Radiation { get; set; } = RadiationType.XRay;

        /// <summary>Relativistic factor γ of the electrons (only for <see cref="RadiationType.Electron"/>).</summary>
        public double ElectronGamma { get; set; } = 1.0;

        /// <summary>Use the anisotropic Uij of the file instead of Uiso / Ueq (atoms without Uij stay isotropic).</summary>
        public bool AnisotropicAdp { get; set; }

        /// <summary>Number of atoms in the complete unit cell (valid after <see cref="PrepareCell"/>).</summary>
        public int CellAtomCount => _cell?.Length ?? 0;

        /// <param name="alpha">Cell angles in radians.</param>
        public StructureFactorModel(double a, double b, double c, double alpha, double beta, double gamma,
                                    IReadOnlyList<ScatteringAtom> atoms, IReadOnlyList<FractionalOperation> ops)
        {
            _a = a; _b = b; _c = c;
            _alpha = alpha; _beta = beta; _gamma = gamma;
            _atoms = atoms ?? Array.Empty<ScatteringAtom>();
            _ops = ops ?? Array.Empty<FractionalOperation>();
        }

        /// <summary>
        /// Distinct elements without a scattering factor for the current radiation
        /// (Z ≤ 0 = unknown / dummy atoms). Empty list = the pattern can be calculated.
        /// </summary>
        public IReadOnlyList<string> GetUnsupportedElements()
        {
            var result = new List<string>();
            var seen = new HashSet<int>();

            foreach (var atom in _atoms)
            {
                int z = atom.AtomicNumber;
                if (!seen.Add(z)) continue;
                if (!PowderDiffraction.Radiation.Has(Radiation, z))
                    result.Add(z <= 0 ? "unknown element (Z=" + z + ")" : CromerMannTable.Symbol(z));
            }
            return result;
        }

        /// <summary>
        /// How many atoms of the asymmetric unit enter with anisotropic Uij, with an isotropic U
        /// (Uiso, or Ueq from Uij), and with the reference B, for the given options.
        /// </summary>
        public AdpUsage GetAdpUsage(bool useAtomicU)
        {
            int aniso = 0, iso = 0, reference = 0;
            double[,] g = DirectMetric();
            double[] rl = ReciprocalLengths();

            foreach (var atom in _atoms)
            {
                if (!useAtomicU) { reference++; continue; }
                if (AnisotropicAdp && atom.HasAniso) { aniso++; continue; }
                if (IsotropicU(atom, g, rl) > 0.0) iso++;
                else reference++;
            }
            return new AdpUsage(aniso, iso, reference);
        }

        /// <summary>
        /// Builds the complete unit cell from the asymmetric unit and ALL space-group operations.
        /// Symmetry images of one atom that coincide (special positions) are counted once.
        /// </summary>
        /// <exception cref="UnsupportedElementException">An element has no tabulated scattering factor.</exception>
        public void PrepareCell()
        {
            var unsupported = GetUnsupportedElements();
            if (unsupported.Count > 0)
                throw new UnsupportedElementException(unsupported, Radiation);

            double[,] g = DirectMetric();
            double[] rl = ReciprocalLengths();
            const double mergeDistance = 0.1;               // Å; images closer than this are one atom
            double mergeDistance2 = mergeDistance * mergeDistance;
            const double twoPiSq = 2.0 * Math.PI * Math.PI;

            var ops = _ops.Count > 0 ? _ops : new[] { FractionalOperation.Identity };

            var scattererIndex = new Dictionary<(int, bool), int>();
            var cell = new List<CellAtom>();

            foreach (var atom in _atoms)
            {
                bool isD = atom.Deuterium && atom.AtomicNumber == 1;
                var key = (atom.AtomicNumber, isD);
                if (!scattererIndex.TryGetValue(key, out int si))
                {
                    si = scattererIndex.Count;
                    scattererIndex[key] = si;
                }

                double uIso = IsotropicU(atom, g, rl);
                bool aniso = AnisotropicAdp && atom.HasAniso;

                // U* (fractional displacement covariance) of the refined atom: U*_ij = U^ij a*_i a*_j
                double[,] uStar = null;
                if (aniso)
                {
                    double[,] u =
                    {
                        { atom.U11, atom.U12, atom.U13 },
                        { atom.U12, atom.U22, atom.U23 },
                        { atom.U13, atom.U23, atom.U33 }
                    };
                    uStar = new double[3, 3];
                    for (int i = 0; i < 3; i++)
                        for (int j = 0; j < 3; j++)
                            uStar[i, j] = u[i, j] * rl[i] * rl[j];
                }

                double[] pos = { atom.X, atom.Y, atom.Z };
                var images = new List<double[]>();

                foreach (var op in ops)
                {
                    double[] f = Fold(Apply(op, pos));

                    bool duplicate = false;
                    foreach (var other in images)
                    {
                        if (PeriodicDistance2(f, other, g) < mergeDistance2)
                        {
                            duplicate = true;
                            break;
                        }
                    }
                    if (duplicate) continue;
                    images.Add(f);

                    var ca = new CellAtom
                    {
                        Scatterer = si,
                        X = f[0],
                        Y = f[1],
                        Z = f[2],
                        Occupancy = atom.Occupancy,
                        U = uIso,
                        Aniso = aniso
                    };

                    if (aniso)
                    {
                        double[,] r = ToMatrix(op.R);
                        double[,] rot = Multiply(Multiply(r, uStar), Transpose(r));   // U*' = R U* Rᵀ
                        ca.B11 = twoPiSq * rot[0, 0];
                        ca.B22 = twoPiSq * rot[1, 1];
                        ca.B33 = twoPiSq * rot[2, 2];
                        ca.B12 = twoPiSq * rot[0, 1];
                        ca.B13 = twoPiSq * rot[0, 2];
                        ca.B23 = twoPiSq * rot[1, 2];
                    }

                    cell.Add(ca);
                }
            }

            _cell = cell.ToArray();
            _scattererZ = new int[scattererIndex.Count];
            _scattererD = new bool[scattererIndex.Count];
            foreach (var kv in scattererIndex)
            {
                _scattererZ[kv.Value] = kv.Key.Item1;
                _scattererD[kv.Value] = kv.Key.Item2;
            }
            _factor = new double[_scattererZ.Length];
            _preparedAniso = AnisotropicAdp;
        }

        /// <summary>
        /// |F(hkl)| for s = sinθ/λ = d*/2 (1/Å). debyeWallerB = reference B (Å²) of atoms without U;
        /// useAtomicU = take each atom's own U (Uiso/Ueq, or Uij when <see cref="AnisotropicAdp"/> is set);
        /// displacementScale multiplies every displacement parameter (1 = as given, 0 = none).
        /// </summary>
        public double CalculateAtS(int h, int k, int l, double s, double debyeWallerB,
                                   bool useAtomicU = false, double displacementScale = 1.0)
        {
            if (_cell == null || _preparedAniso != AnisotropicAdp) PrepareCell();

            double s2 = s * s;
            double dwGlobal = Math.Exp(-debyeWallerB * displacementScale * s2);
            const double eightPiSq = 8.0 * Math.PI * Math.PI;

            for (int e = 0; e < _scattererZ.Length; e++)
                _factor[e] = PowderDiffraction.Radiation.Factor(Radiation, _scattererZ[e], s2, ElectronGamma, _scattererD[e]);

            double re = 0.0, im = 0.0;
            const double twoPi = 2.0 * Math.PI;

            for (int i = 0; i < _cell.Length; i++)
            {
                var a = _cell[i];
                double dw;
                if (!useAtomicU)
                    dw = dwGlobal;
                else if (a.Aniso)
                {
                    double q = a.B11 * h * h + a.B22 * k * k + a.B33 * l * l
                             + 2.0 * (a.B12 * h * k + a.B13 * h * l + a.B23 * k * l);
                    dw = Math.Exp(-q * displacementScale);
                }
                else if (a.U > 0.0)
                    dw = Math.Exp(-eightPiSq * a.U * displacementScale * s2);
                else
                    dw = dwGlobal;

                double w = _factor[a.Scatterer] * dw * a.Occupancy;
                double phase = twoPi * (h * a.X + k * a.Y + l * a.Z);
                var (sinP, cosP) = Math.SinCos(phase);
                re += w * cosP;
                im += w * sinP;
            }

            return Math.Sqrt(re * re + im * im);
        }

        #region Helpers

        /// <summary>
        /// Isotropic U of an atom: Uiso / Ueq from the file, otherwise Ueq = ⅓ Σ_ij U^ij a*_i a*_j (a_i·a_j)
        /// from its Uij; 0 when neither is given.
        /// </summary>
        private static double IsotropicU(ScatteringAtom atom, double[,] g, double[] rl)
        {
            if (atom.Uiso > 0.0) return atom.Uiso;
            if (!atom.HasAniso) return 0.0;

            double[,] u =
            {
                { atom.U11, atom.U12, atom.U13 },
                { atom.U12, atom.U22, atom.U23 },
                { atom.U13, atom.U23, atom.U33 }
            };
            double sum = 0.0;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    sum += u[i, j] * rl[i] * rl[j] * g[i, j];
            double ueq = sum / 3.0;
            return ueq > 0.0 ? ueq : 0.0;
        }

        private static double[] Apply(FractionalOperation op, double[] pos)
        {
            var r = op.R;
            return new[]
            {
                r[0] * pos[0] + r[1] * pos[1] + r[2] * pos[2] + op.T[0],
                r[3] * pos[0] + r[4] * pos[1] + r[5] * pos[2] + op.T[1],
                r[6] * pos[0] + r[7] * pos[1] + r[8] * pos[2] + op.T[2]
            };
        }

        private static double[] Fold(double[] f)
        {
            double[] r = new double[3];
            for (int a = 0; a < 3; a++)
            {
                double v = f[a] - Math.Floor(f[a]);
                if (v >= 1.0) v -= 1.0;
                if (v < 0.0) v += 1.0;
                r[a] = v;
            }
            return r;
        }

        /// <summary>Squared distance (Å²) between two fractional points, minimum-image convention.</summary>
        private static double PeriodicDistance2(double[] f1, double[] f2, double[,] g)
        {
            double[] d = new double[3];
            for (int a = 0; a < 3; a++)
            {
                double v = f1[a] - f2[a];
                v -= Math.Round(v);
                d[a] = v;
            }

            double s = 0.0;
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    s += d[i] * g[i, j] * d[j];
            return s;
        }

        /// <summary>Direct metric tensor G (Å²).</summary>
        private double[,] DirectMetric()
        {
            double ca = Math.Cos(_alpha), cb = Math.Cos(_beta), cg = Math.Cos(_gamma);
            return new double[,]
            {
                { _a * _a,       _a * _b * cg, _a * _c * cb },
                { _a * _b * cg,  _b * _b,      _b * _c * ca },
                { _a * _c * cb,  _b * _c * ca, _c * _c      }
            };
        }

        /// <summary>a*, b*, c* (1/Å) = sqrt of the diagonal of Q = G⁻¹.</summary>
        private double[] ReciprocalLengths()
        {
            if (!ReflectionGeometry.TryBuildReciprocalMetric(_a, _b, _c, _alpha, _beta, _gamma, out double[,] q))
                return new[] { 0.0, 0.0, 0.0 };
            return new[] { Math.Sqrt(q[0, 0]), Math.Sqrt(q[1, 1]), Math.Sqrt(q[2, 2]) };
        }

        private static double[,] ToMatrix(int[] r) => new double[,]
        {
            { r[0], r[1], r[2] },
            { r[3], r[4], r[5] },
            { r[6], r[7], r[8] }
        };

        private static double[,] Transpose(double[,] m)
        {
            var t = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    t[i, j] = m[j, i];
            return t;
        }

        private static double[,] Multiply(double[,] x, double[,] y)
        {
            var p = new double[3, 3];
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                {
                    double s = 0.0;
                    for (int k = 0; k < 3; k++) s += x[i, k] * y[k, j];
                    p[i, j] = s;
                }
            return p;
        }

        #endregion
    }
}
