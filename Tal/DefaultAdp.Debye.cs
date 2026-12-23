// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// DefaultAdp, part without graphics types (linked into Tal.Tests): Debye model of the isotropic U for
// atoms whose file gives no displacement parameters. See DefaultAdp.cs.

namespace Tal
{
    public static partial class DefaultAdp
    {
        /// <summary>Debye temperature used for atoms without displacement parameters (K).</summary>
        public const double DebyeTemperature = 266.0;
        /// <summary>Effective atomic mass of the Debye model (u); carbon.</summary>
        public const double EffectiveMass = 12.011;
        /// <summary>Temperature assumed when the file gives none (K).</summary>
        public const double RoomTemperature = 293.0;
        /// <summary>Riding factor for hydrogen atoms (SHELX convention); 1.5 for O–H.</summary>
        public const double RidingFactor = 1.2;
        public const double RidingFactorOH = 1.5;
        /// <summary>Largest X–H distance accepted when looking for the parent atom (Å).</summary>
        public const double ParentSearchRadius = 1.3;
        /// <summary>Smallest U accepted from a file (Å²).</summary>
        public const float MinimumU = 1e-4f;

        /// <summary>ħ² / (1 u · k_B) in Å²·K.</summary>
        private const double HbarSqOverUkB = 48.50873;

        /// <summary>Codes stored in AtomSimple.UDefault.</summary>
        public const byte FromFile = 0, FromDebye = 1, FromRiding = 2;

        /// <summary>Isotropic U (Å²) of the Debye model at temperature T (K).</summary>
        public static double DebyeU(double temperature, double thetaD = DebyeTemperature, double massU = EffectiveMass)
        {
            double t = temperature > 0 ? temperature : RoomTemperature;
            double x = thetaD / t;
            return 3.0 * HbarSqOverUkB / (massU * thetaD) * (DebyePhi(x) / x + 0.25);
        }

        public static float ForTemperature(float temperature) => (float)DebyeU(temperature);

        /// <summary>Φ(x) = (1/x) ∫₀ˣ y / (eʸ − 1) dy (Simpson rule, 400 intervals).</summary>
        public static double DebyePhi(double x)
        {
            if (x < 1e-6) return 1.0;
            const int n = 400;
            double h = x / n;
            double sum = F(0) + F(x);
            for (int i = 1; i < n; i++)
                sum += (i % 2 == 1 ? 4.0 : 2.0) * F(i * h);
            return sum * h / 3.0 / x;

            // y / (e^y − 1); for small y the series 1 − y/2 + y²/12 avoids the cancellation in e^y − 1.
            static double F(double y) => y < 1e-4 ? 1.0 - y / 2.0 + y * y / 12.0 : y / (Math.Exp(y) - 1.0);
        }
    }
}
