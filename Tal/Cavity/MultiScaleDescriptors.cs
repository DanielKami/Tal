// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Multi-scale cavity descriptors exactly as defined in the article (pl5058, Acta Cryst. A):
//   Eq. 10  Z̄_eff   — mean over surface points of the Shepard-weighted Z_eff(p)
//   the f_collapse definition (SI)  f_collapse — smallest f with V(f)/V(1.0) ≤ τ_V
//   Eq. 12  I_frag   — (max_f N_void(f) − N_void(1.0)) / (V(1.0)/V_ref)
//   Eq. 13  Ω_Q      — (1/M) Σ_s σ_Q(f_s)
//   Eq. 11  Ψ_H      — (1/M) Σ_s σ_H(f_s)
//   Eq. 14  α_polar  — max_f |d‖μ(f)‖/df|  (finite differences between consecutive steps)
//
// The file has no WinForms / MonoGame / Molecule dependency so it can be linked into
// Tal.Tests and tested on synthetic series. All numbers are double; the caller fills
// one ScaleSample per scan step.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Tal.Cavity
{
    /// <summary>Everything the descriptors need from one step f of the scale scan.</summary>
    public sealed class ScaleSample
    {
        /// <summary>Scale factor f (multiplier of the vdW radii).</summary>
        public double F;

        /// <summary>V(f): total volume (Å³) of the voids with V ≥ MinVoidVolume.</summary>
        public double Volume;
        /// <summary>Total volume (Å³) of all detected components (no MinVoidVolume threshold).</summary>
        public double VolumeAll;

        /// <summary>N_void(f): number of voids with V ≥ MinVoidVolume.</summary>
        public int NVoid;
        /// <summary>Number of all detected components (no MinVoidVolume threshold).</summary>
        public int NVoidAll;

        /// <summary>S(f): Marching-Cubes area (Å², raw mesh) of the voids with V ≥ MinVoidVolume.</summary>
        public double Surface;
        /// <summary>Area of the smoothed display mesh (Å²); NaN when no smoothing was applied.</summary>
        public double SurfaceSmoothed = double.NaN;

        /// <summary>Number of surface points m with at least one neighbouring atom (used for σ², Z̄_eff, μ).</summary>
        public int SurfacePoints;
        /// <summary>Surface points without any atom inside the search radius (excluded).</summary>
        public int SurfacePointsNoNeighbour;

        /// <summary>σ_Q²(f): population variance of the mapped charge over the surface points (e²).</summary>
        public double SigmaQ2 = double.NaN;
        /// <summary>σ_H²(f): population variance of the mapped hydrophobicity over the surface points.</summary>
        public double SigmaH2 = double.NaN;
        /// <summary>Mean of Z_eff(p) over the surface points (dimensionless).</summary>
        public double MeanZEff = double.NaN;
        /// <summary>Mean mapped charge over the surface points (e).</summary>
        public double MeanQ = double.NaN;
        /// <summary>Mean mapped hydrophobicity over the surface points.</summary>
        public double MeanH = double.NaN;

        /// <summary>μ̄(f) = (1/N_pts) Σ_m q_m (p_m − r_centroid), e·Å (mean over the surface points).</summary>
        public double MuX, MuY, MuZ;

        /// <summary>‖μ(f)‖, e·Å.</summary>
        public double MuNorm => Math.Sqrt(MuX * MuX + MuY * MuY + MuZ * MuZ);

        /// <summary>True when surface-point statistics exist for this step.</summary>
        public bool HasSurfaceData => SurfacePoints > 0 && !double.IsNaN(SigmaQ2);
    }

    /// <summary>Result of <see cref="MultiScaleDescriptors.Compute"/>.</summary>
    public sealed class MultiScaleDescriptorSet
    {
        // parameters actually used
        public double TauV;
        public double VRef;
        public double MinVoidVolume;
        public double FMin, FMax;
        public int Steps;

        /// <summary>Scale of the reference step (should be exactly 1.00).</summary>
        public double FReference = double.NaN;
        /// <summary>V(1.0), voids ≥ MinVoidVolume (Å³).</summary>
        public double V1 = double.NaN;
        /// <summary>V(1.0), all components (Å³).</summary>
        public double V1All = double.NaN;

        // the f_collapse definition (SI)
        public double FCollapse = double.NaN;
        public bool FCollapseReached;

        // Eq. 12
        public double IFrag = double.NaN;
        public int NMax, N1;
        public double FAtNMax = double.NaN;
        public double IFragAll = double.NaN;
        public int NMaxAll, N1All;

        // Eqs. 11, 13
        public double OmegaQ = double.NaN;
        public int MOmega;
        public double PsiH = double.NaN;
        public int MPsi;

        // Eq. 14
        public double AlphaPolar = double.NaN;
        public double AlphaPolarFrom = double.NaN, AlphaPolarTo = double.NaN;
        public int AlphaPolarPairs;

        // Eq. 10 (at f = 1.0)
        public double ZEffMean = double.NaN;
        public int ZEffPoints;

        public List<string> Notes = new List<string>();
    }

    public static class MultiScaleDescriptors
    {
        #region Defaults (the parameters of the article)

        /// <summary>τ_V of the f_collapse definition (SI).</summary>
        public const double DefaultTauV = 0.05;
        /// <summary>V_ref of Eq. 12 (Å³).</summary>
        public const double DefaultVRef = 100.0;
        /// <summary>Voids smaller than this (Å³) are not counted in N_void, V(f), S(f), I_frag.</summary>
        public const double DefaultMinVoidVolume = 1.0;
        /// <summary>Scan range and step.</summary>
        public const double DefaultFMin = 1.00, DefaultFMax = 2.00, DefaultFStep = 0.05;

        /// <summary>Two scales closer than this are treated as the same step.</summary>
        public const double ScaleTolerance = 1e-4;

        #endregion

        #region Scan

        /// <summary>Scan values f_min, f_min + Δf, …, f_max (ascending, rounded to 1e-6).</summary>
        public static double[] BuildScan(double fMin = DefaultFMin, double fMax = DefaultFMax, double step = DefaultFStep)
        {
            if (step <= 0 || fMax < fMin) throw new ArgumentException("invalid scan range");
            int n = (int)Math.Round((fMax - fMin) / step) + 1;
            var s = new double[n];
            for (int i = 0; i < n; i++) s[i] = Math.Round(fMin + i * step, 6);
            return s;
        }

        #endregion

        #region All descriptors

        public static MultiScaleDescriptorSet Compute(
            IReadOnlyList<ScaleSample> samples,
            double tauV = DefaultTauV,
            double vRef = DefaultVRef,
            double minVoidVolume = DefaultMinVoidVolume)
        {
            var d = new MultiScaleDescriptorSet { TauV = tauV, VRef = vRef, MinVoidVolume = minVoidVolume };
            var s = Sorted(samples);
            d.Steps = s.Count;
            if (s.Count == 0)
            {
                d.Notes.Add("no scale steps");
                return d;
            }
            d.FMin = s[0].F;
            d.FMax = s[s.Count - 1].F;

            var reference = Reference(s, out bool exact);
            d.FReference = reference.F;
            d.V1 = reference.Volume;
            d.V1All = reference.VolumeAll;
            if (!exact)
                d.Notes.Add($"no step at f = 1.00; reference step f = {Fmt(reference.F, "F2")} used");

            d.FCollapse = CollapseScale(s, tauV, out d.FCollapseReached);
            if (!d.FCollapseReached)
                d.Notes.Add(d.V1 > 0
                    ? $"f_collapse: threshold not reached (V(f)/V(1.0) > {Fmt(tauV, "F2")} up to f_max)"
                    : "f_collapse: V(1.0) = 0, descriptor undefined");

            d.IFrag = FragmentationIndex(s, vRef, false, out d.NMax, out d.N1, out d.FAtNMax);
            d.IFragAll = FragmentationIndex(s, vRef, true, out d.NMaxAll, out d.N1All, out _);

            d.OmegaQ = MeanSigma(s, x => x.SigmaQ2, out d.MOmega);
            d.PsiH = MeanSigma(s, x => x.SigmaH2, out d.MPsi);

            d.AlphaPolar = AlphaPolar(s, out d.AlphaPolarFrom, out d.AlphaPolarTo, out d.AlphaPolarPairs);

            if (reference.SurfacePoints > 0 && !double.IsNaN(reference.MeanZEff))
            {
                d.ZEffMean = reference.MeanZEff;
                d.ZEffPoints = reference.SurfacePoints;
            }
            return d;
        }

        #endregion

        #region the f_collapse definition (SI)

        /// <summary>
        /// f_collapse = min { f : V(f)/V(1.0) ≤ τ_V }. If the threshold is never reached
        /// the result is f_max and <paramref name="reached"/> is false. V is the volume of
        /// the voids with V ≥ MinVoidVolume (ScaleSample.Volume).
        /// </summary>
        public static double CollapseScale(IReadOnlyList<ScaleSample> samples, double tauV, out bool reached)
        {
            reached = false;
            var s = Sorted(samples);
            if (s.Count == 0) return double.NaN;
            double fMax = s[s.Count - 1].F;
            var reference = Reference(s, out _);
            double v1 = reference.Volume;
            if (!(v1 > 0)) return fMax;

            foreach (var x in s)
            {
                if (x.F < reference.F - ScaleTolerance) continue;
                if (x.Volume / v1 <= tauV)
                {
                    reached = true;
                    return x.F;
                }
            }
            return fMax;
        }

        #endregion

        #region Eq. 12

        /// <summary>
        /// I_frag = (max_f N_void(f) − N_void(1.0)) / (V(1.0)/V_ref).
        /// <paramref name="allComponents"/> = false uses voids with V ≥ MinVoidVolume (default of the article),
        /// true uses every detected component.
        /// </summary>
        public static double FragmentationIndex(IReadOnlyList<ScaleSample> samples, double vRef, bool allComponents,
                                                out int nMax, out int n1, out double fAtNMax)
        {
            nMax = 0; n1 = 0; fAtNMax = double.NaN;
            var s = Sorted(samples);
            if (s.Count == 0) return double.NaN;
            var reference = Reference(s, out _);
            n1 = allComponents ? reference.NVoidAll : reference.NVoid;
            double v1 = allComponents ? reference.VolumeAll : reference.Volume;

            nMax = int.MinValue;
            foreach (var x in s)
            {
                int n = allComponents ? x.NVoidAll : x.NVoid;
                if (n > nMax) { nMax = n; fAtNMax = x.F; }
            }
            if (!(v1 > 0) || !(vRef > 0)) return double.NaN;
            return (nMax - n1) / (v1 / vRef);
        }

        #endregion

        #region Eqs. 11, 13

        /// <summary>
        /// (1/M) Σ_s sqrt(σ²(f_s)) over the steps with V(f) > 0 and defined σ²;
        /// <paramref name="m"/> is the number of steps used.
        /// </summary>
        public static double MeanSigma(IReadOnlyList<ScaleSample> samples, Func<ScaleSample, double> variance, out int m)
        {
            m = 0;
            double sum = 0;
            foreach (var x in Sorted(samples))
            {
                if (!(x.Volume > 0)) continue;
                double v = variance(x);
                if (double.IsNaN(v) || v < 0) continue;
                sum += Math.Sqrt(v);
                m++;
            }
            return m > 0 ? sum / m : double.NaN;
        }

        #endregion

        #region Eq. 14

        /// <summary>
        /// α_polar = max over consecutive steps of |‖μ(f_{i+1})‖ − ‖μ(f_i)‖| / (f_{i+1} − f_i).
        /// Only pairs where both steps have surface data (V(f) > 0) are used; μ is undefined without a surface.
        /// </summary>
        public static double AlphaPolar(IReadOnlyList<ScaleSample> samples, out double fFrom, out double fTo, out int pairs)
        {
            fFrom = fTo = double.NaN;
            pairs = 0;
            var s = Sorted(samples);
            double best = double.NaN;
            for (int i = 0; i + 1 < s.Count; i++)
            {
                var a = s[i];
                var b = s[i + 1];
                if (!a.HasSurfaceData || !b.HasSurfaceData) continue;
                double df = b.F - a.F;
                if (df <= ScaleTolerance) continue;
                double g = Math.Abs(b.MuNorm - a.MuNorm) / df;
                pairs++;
                if (double.IsNaN(best) || g > best)
                {
                    best = g;
                    fFrom = a.F;
                    fTo = b.F;
                }
            }
            return best;
        }

        #endregion

        #region Surface-point statistics (input of Eqs. 10, 11, 13, 14)

        /// <summary>
        /// Fills σ_Q², σ_H², mean Z_eff and μ of <paramref name="sample"/> from the surface points
        /// p_m with mapped values q_m, H_m, Z_eff,m. Points with valid[m] = false (no atom in the
        /// search radius) are excluded. σ² is the population variance (1/N).
        /// μ̄ = (1/N) Σ_m q_m (p_m − r_centroid), r_centroid = mean of the used points (e·Å).
        /// </summary>
        public static void FillSurfaceStatistics(
            ScaleSample sample,
            IReadOnlyList<double> px, IReadOnlyList<double> py, IReadOnlyList<double> pz,
            IReadOnlyList<double> q, IReadOnlyList<double> h, IReadOnlyList<double> zEff,
            IReadOnlyList<bool> valid)
        {
            int n = px.Count;
            int used = 0;
            double cx = 0, cy = 0, cz = 0, sq = 0, sh = 0, sz = 0;
            for (int i = 0; i < n; i++)
            {
                if (valid != null && !valid[i]) continue;
                used++;
                cx += px[i]; cy += py[i]; cz += pz[i];
                sq += q[i]; sh += h[i]; sz += zEff[i];
            }
            sample.SurfacePoints = used;
            sample.SurfacePointsNoNeighbour = n - used;
            if (used == 0)
            {
                sample.SigmaQ2 = sample.SigmaH2 = sample.MeanZEff = sample.MeanQ = sample.MeanH = double.NaN;
                sample.MuX = sample.MuY = sample.MuZ = 0;
                return;
            }

            cx /= used; cy /= used; cz /= used;
            double mq = sq / used, mh = sh / used;
            double vq = 0, vh = 0, mx = 0, my = 0, mz = 0;
            for (int i = 0; i < n; i++)
            {
                if (valid != null && !valid[i]) continue;
                double dq = q[i] - mq, dh = h[i] - mh;
                vq += dq * dq;
                vh += dh * dh;
                mx += q[i] * (px[i] - cx);
                my += q[i] * (py[i] - cy);
                mz += q[i] * (pz[i] - cz);
            }
            sample.SigmaQ2 = vq / used;
            sample.SigmaH2 = vh / used;
            sample.MeanQ = mq;
            sample.MeanH = mh;
            sample.MeanZEff = sz / used;
            // Mean over the surface points (e·Å): the sum grew with the number of points (≈ S/h²), so the
            // former μ = Σ q_m (p_m − r_c) depended on the grid step. μ̄ is the first moment of the mapped
            // surface charge, not a molecular dipole moment; α_polar is not a polarizability.
            sample.MuX = mx / used; sample.MuY = my / used; sample.MuZ = mz / used;
        }

        /// <summary>
        /// Shepard average of Eq. 9a / 17: Σ w_i v_i / Σ w_i with w_i = 1/(d_i² + ε).
        /// Returns NaN when there are no neighbours.
        /// </summary>
        public static double ShepardAverage(IReadOnlyList<double> distances, IReadOnlyList<double> values, double epsilon = 1e-6)
        {
            double sw = 0, swv = 0;
            for (int i = 0; i < distances.Count; i++)
            {
                double w = 1.0 / (distances[i] * distances[i] + epsilon);
                sw += w;
                swv += w * values[i];
            }
            return sw > 0 ? swv / sw : double.NaN;
        }

        #endregion

        #region Helpers

        private static List<ScaleSample> Sorted(IReadOnlyList<ScaleSample> samples)
        {
            var list = new List<ScaleSample>();
            if (samples == null) return list;
            foreach (var x in samples) if (x != null) list.Add(x);
            list.Sort((a, b) => a.F.CompareTo(b.F));
            return list;
        }

        /// <summary>Step at f = 1.0 (or the closest step; <paramref name="exact"/> tells which).</summary>
        private static ScaleSample Reference(List<ScaleSample> sorted, out bool exact)
        {
            ScaleSample best = sorted[0];
            foreach (var x in sorted)
                if (Math.Abs(x.F - 1.0) < Math.Abs(best.F - 1.0)) best = x;
            exact = Math.Abs(best.F - 1.0) < ScaleTolerance;
            return best;
        }

        private static string Fmt(double v, string f) => v.ToString(f, CultureInfo.InvariantCulture);

        #endregion
    }
}
