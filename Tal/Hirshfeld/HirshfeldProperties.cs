// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Hirshfeld surface module: HirshfeldProperties.

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Tal.Hirshfeld
{
    public static class HirshfeldProperties
    {
        /// <summary>
        /// ⭐ FIX #1: Minimum squared distance below which an atom is ignored.
        /// Reduced from 1e-6f (1e-3 Å) to 1e-10f (1e-5 Å).
        ///
        /// The mesh vertex is NOT an atom, so "self-distance" does not exist.
        /// The old 1e-3 Å threshold was rejecting legitimate nearby atoms.
        /// </summary>
        private const float MIN_DIST_SQ = 1e-10f;

        /// <summary>
        /// Computes d_e, d_i and d_norm for all mesh vertices.
        ///
        /// ⭐ v3: d_norm always accumulates both terms. Missing atoms use
        /// a safe fallback (r_vdW * 2) instead of being skipped.
        /// </summary>
        /// <summary>
        /// Computes d_e, d_i and d_norm for all mesh vertices.
        ///
        /// ⭐ v4: d_norm uses soft-min over K nearest atoms (no Voronoi jumps).
        /// d_e / d_i remain pure nearest-neighbor (for fingerprint).
        /// </summary>
        /// <summary>
        /// Computes d_e, d_i, d_norm, charge and hydrophobicity for all mesh vertices.
        ///
        /// ⭐ v4: d_norm uses soft-min over K nearest atoms (no Voronoi jumps).
        /// d_e / d_i remain pure nearest-neighbor (for fingerprint).
        ///
        /// ⭐ v5: Added charge + hydrophobicity via weighted gaussian average.
        /// Charge: from SceneAtom.Charge (from Molecule.Atom.charge).
        /// Hydrophobicity: from SceneAtom.Hydrophobicity.
        /// </summary>
        public static void Compute(
            HirshfeldSurface surface,
            IReadOnlyList<SceneAtom> targetAtoms,
            IReadOnlyList<SceneAtom> outerAtoms,
            Molecule molecule,
            Action<string, float> progress = null,
            System.Threading.CancellationToken ct = default)
        {
            int n = surface.VertexCount;
            if (n == 0) return;

            if (surface.Vertices == null || surface.Vertices.Count != n)
            {
                progress?.Invoke("HirshfeldProperties: invalid surface", 1.0f);
                return;
            }

            int targetCount = targetAtoms?.Count ?? 0;
            int outerCount = outerAtoms?.Count ?? 0;

            if (targetCount == 0 || outerCount == 0)
            {
                progress?.Invoke(
                    $"HirshfeldProperties: target={targetCount}, outer={outerCount} " +
                    "(need both > 0)", 1.0f);

                surface.DE = new float[n];
                surface.DI = new float[n];
                surface.DNorm = new float[n];
                surface.NearestOuterAtom = new int[n];
                surface.NearestInnerAtom = new int[n];
                surface.NearestOuterAtomName = new string[n];
                surface.NearestInnerAtomName = new string[n];
                surface.Charge = new float[n];
                surface.Hydrophobicity = new float[n];
                surface.Esp = new float[n];
                return;
            }

            // ═══════════════════════════════════════════════════════════════
            // Prepare flat arrays of positions + VdW radii + names
            // ═══════════════════════════════════════════════════════════════
            var targetPos = new (Vector3 pos, float rvdw, string name)[targetCount];
            var outerPos = new (Vector3 pos, float rvdw, string name)[outerCount];

            for (int i = 0; i < targetCount; i++)
            {
                var sa = targetAtoms[i];
                float rvdw = molecule.GetVdwRadius(sa.AtomicNumber);
                targetPos[i] = (sa.CartPosition, rvdw, sa.Name ?? "?");
            }

            for (int i = 0; i < outerCount; i++)
            {
                var sa = outerAtoms[i];
                float rvdw = molecule.GetVdwRadius(sa.AtomicNumber);
                outerPos[i] = (sa.CartPosition, rvdw, sa.Name ?? "?");
            }

            // ═══════════════════════════════════════════════════════════════
            // Allocate the result arrays
            // ═══════════════════════════════════════════════════════════════
            surface.DE = new float[n];
            surface.DI = new float[n];
            surface.DNorm = new float[n];
            surface.DNormSoftMin = new float[n];
            surface.DNormNearest = new float[n];
            surface.NearestOuterAtom = new int[n];
            surface.NearestInnerAtom = new int[n];
            surface.NearestOuterAtomName = new string[n];
            surface.NearestInnerAtomName = new string[n];

            progress?.Invoke(
                $"Mapping d_e/d_i ({n} verts, {targetCount} target, {outerCount} outer)...",
                0.92f);

            // ═══════════════════════════════════════════════════════════════
            // Soft-min parameters for d_norm
            // ═══════════════════════════════════════════════════════════════
            const float MIN_DIST_SQ = 1e-10f;
            const float SOFTMIN_BETA = 8.0f;   // 6–12: higher = closer to hard nearest
            // CrystalExplorer d_norm: the nearest atom, blended with the next one only within ≈ ±0.07 Å of the
            // border where the nearest atom changes (weight ratio e^(−30·Δd)), since 3.7.8
            const float NEAREST_BETA = 30.0f;
            const int K_NEAREST = 8;

            int maxParallel = Math.Max(1, Environment.ProcessorCount - 1);
            var options = new System.Threading.Tasks.ParallelOptions
            {
                MaxDegreeOfParallelism = maxParallel,
                CancellationToken = ct
            };

            // ═══════════════════════════════════════════════════════════════
            // MAIN LOOP — d_e / d_i / d_norm per-vertex
            // ═══════════════════════════════════════════════════════════════
            System.Threading.Tasks.Parallel.For(0, n, options, vi =>
            {
                ct.ThrowIfCancellationRequested();

                Vector3 p = surface.Vertices[vi];

                // ── Nearest OUTER (for d_e + names) + K nearest for soft-min ──
                float bestOuterSq = float.MaxValue;
                int bestOuterIdx = -1;
                float bestOuterR = 1.7f;
                string bestOuterName = "?";

                Span<(float d2, float r)> outerNear = stackalloc (float, float)[K_NEAREST];
                int outerNearCount = 0;

                for (int j = 0; j < outerCount; j++)
                {
                    var (apos, rvdw, aname) = outerPos[j];
                    float d2 = (p - apos).LengthSquared();
                    if (d2 < MIN_DIST_SQ) continue;

                    if (d2 < bestOuterSq)
                    {
                        bestOuterSq = d2;
                        bestOuterIdx = j;
                        bestOuterR = rvdw;
                        bestOuterName = aname;
                    }

                    if (outerNearCount < K_NEAREST)
                    {
                        outerNear[outerNearCount++] = (d2, rvdw);
                        for (int k = outerNearCount - 1; k > 0; k--)
                        {
                            if (outerNear[k].d2 >= outerNear[k - 1].d2) break;
                            var tmp = outerNear[k];
                            outerNear[k] = outerNear[k - 1];
                            outerNear[k - 1] = tmp;
                        }
                    }
                    else if (d2 < outerNear[K_NEAREST - 1].d2)
                    {
                        outerNear[K_NEAREST - 1] = (d2, rvdw);
                        for (int k = K_NEAREST - 1; k > 0; k--)
                        {
                            if (outerNear[k].d2 >= outerNear[k - 1].d2) break;
                            var tmp = outerNear[k];
                            outerNear[k] = outerNear[k - 1];
                            outerNear[k - 1] = tmp;
                        }
                    }
                }

                // ── Nearest INNER (for d_i + names) + K nearest for soft-min ──
                float bestInnerSq = float.MaxValue;
                int bestInnerIdx = -1;
                float bestInnerR = 1.7f;
                string bestInnerName = "?";

                Span<(float d2, float r)> innerNear = stackalloc (float, float)[K_NEAREST];
                int innerNearCount = 0;

                for (int j = 0; j < targetCount; j++)
                {
                    var (apos, rvdw, aname) = targetPos[j];
                    float d2 = (p - apos).LengthSquared();
                    if (d2 < MIN_DIST_SQ) continue;

                    if (d2 < bestInnerSq)
                    {
                        bestInnerSq = d2;
                        bestInnerIdx = j;
                        bestInnerR = rvdw;
                        bestInnerName = aname;
                    }

                    if (innerNearCount < K_NEAREST)
                    {
                        innerNear[innerNearCount++] = (d2, rvdw);
                        for (int k = innerNearCount - 1; k > 0; k--)
                        {
                            if (innerNear[k].d2 >= innerNear[k - 1].d2) break;
                            var tmp = innerNear[k];
                            innerNear[k] = innerNear[k - 1];
                            innerNear[k - 1] = tmp;
                        }
                    }
                    else if (d2 < innerNear[K_NEAREST - 1].d2)
                    {
                        innerNear[K_NEAREST - 1] = (d2, rvdw);
                        for (int k = K_NEAREST - 1; k > 0; k--)
                        {
                            if (innerNear[k].d2 >= innerNear[k - 1].d2) break;
                            var tmp = innerNear[k];
                            innerNear[k] = innerNear[k - 1];
                            innerNear[k - 1] = tmp;
                        }
                    }
                }

                // ── Pure nearest-neighbor distances (fingerprint) ──
                float de = bestOuterSq < float.MaxValue ? MathF.Sqrt(bestOuterSq) : 0f;
                float di = bestInnerSq < float.MaxValue ? MathF.Sqrt(bestInnerSq) : 0f;

                surface.DE[vi] = de;
                surface.DI[vi] = di;
                surface.NearestOuterAtom[vi] = bestOuterIdx;
                surface.NearestInnerAtom[vi] = bestInnerIdx;
                surface.NearestOuterAtomName[vi] = bestOuterName;
                surface.NearestInnerAtomName[vi] = bestInnerName;

                // ── Soft-min d_norm (no Voronoi discontinuities) ──
                // Weights relative to the nearest atom (the list is sorted), so that exp() cannot underflow
                // to zero for large β or far atoms; the normalised result is the same.
                float SoftNormTerm(Span<(float d2, float r)> near, int count, float beta)
                {
                    if (count == 0) return 0f;
                    float d0 = MathF.Sqrt(near[0].d2);
                    float sumW = 0f, sumTerm = 0f;
                    for (int k = 0; k < count; k++)
                    {
                        float d = MathF.Sqrt(near[k].d2);
                        float r = near[k].r;
                        if (r < 1e-4f) continue;
                        float w = MathF.Exp(-beta * (d - d0));
                        sumW += w;
                        sumTerm += w * ((d - r) / r);
                    }
                    return sumW > 1e-12f ? sumTerm / sumW : 0f;
                }

                float dnorm = SoftNormTerm(outerNear, outerNearCount, SOFTMIN_BETA)
                            + SoftNormTerm(innerNear, innerNearCount, SOFTMIN_BETA);

                if (dnorm < -3f) dnorm = -3f;
                if (dnorm > 3f) dnorm = 3f;

                surface.DNormSoftMin[vi] = dnorm;

                // ── CrystalExplorer d_norm: nearest inner and outer atom ──
                // (d_i − r_i)/r_i + (d_e − r_e)/r_e with the vdW radii of those two atoms. The value steps
                // where the nearest atom changes between atoms of different radii (e.g. H 1.09 Å / C 1.70 Å:
                // a jump of ≈ 0.5 at d ≈ 1.5 Å), which drew stepped seams along the triangles until 3.7.8.
                // Now the nearest atoms are blended over a narrow band (β = 30 Å⁻¹, ≈ ±0.07 Å) and the
                // result gets 2 mesh-averaging passes below; elsewhere the value is the nearest-atom one.
                float dnormNearest = SoftNormTerm(outerNear, outerNearCount, NEAREST_BETA)
                                   + SoftNormTerm(innerNear, innerNearCount, NEAREST_BETA);

                if (dnormNearest < -3f) dnormNearest = -3f;
                if (dnormNearest > 3f) dnormNearest = 3f;

                surface.DNormNearest[vi] = dnormNearest;
            });

            // CrystalExplorer d_norm: 2 light mesh passes remove what is left of the seams (the band above
            // can be narrower than a triangle for a coarse voxel size)
            ct.ThrowIfCancellationRequested();
            int[][] meshNeighbours = BuildMeshNeighbours(surface);
            SmoothOnMesh(surface.DNormNearest, meshNeighbours, 2);

            // d_norm shown and used: the definition chosen in the Hirshfeld window (default soft-min)
            surface.DNorm = (float[])(Flags.Instance.HirshfeldDNormMode == 1
                ? surface.DNormNearest
                : surface.DNormSoftMin).Clone();

            // ═══════════════════════════════════════════════════════════════
            // Originals before colour smoothing (not used, but kept)
            // ═══════════════════════════════════════════════════════════════
            surface.DNormOriginal = (float[])surface.DNorm.Clone();
            surface.DEOriginal = (float[])surface.DE.Clone();
            surface.DIOriginal = (float[])surface.DI.Clone();

            // ═══════════════════════════════════════════════════════════════
            // ⭐ Charge + Hydrophobicity of the TARGET molecule (since 3.7.8)
            //
            // value(v) = Σ w_i p_i / Σ w_i over the target atoms, w_i = exp(−d_i² / 2σ²), σ = 1.0 Å,
            // then a light averaging over the mesh neighbours (3 passes, half weight).
            //
            // Until 3.7.8: σ = 0.6 Å and the outer atoms were averaged in too (× 0.7). On the surface the
            // nearest inner and outer atoms are at similar distances, so the value jumped between the
            // target's and the neighbour's atoms: patches with stepped borders along the triangles.
            // Only the target is used now (as the other mapped properties of the molecule), with a wider
            // kernel, so the map is a smooth picture of the molecule's own charge / hydrophobicity.
            // ═══════════════════════════════════════════════════════════════
            surface.Charge = new float[n];
            surface.Hydrophobicity = new float[n];

            var targetCharge = new float[targetCount];
            var targetHydro = new float[targetCount];

            for (int i = 0; i < targetCount; i++)
            {
                var sa = targetAtoms[i];
                targetCharge[i] = sa.Charge;
                targetHydro[i] = sa.Hydrophobicity;
            }

            const float PROPERTY_SIGMA = 1.0f;
            float invTwoSigmaSq = 1.0f / (2f * PROPERTY_SIGMA * PROPERTY_SIGMA);

            progress?.Invoke("Mapping charge / hydrophobicity...", 0.96f);

            System.Threading.Tasks.Parallel.For(0, n, options, vi =>
            {
                ct.ThrowIfCancellationRequested();

                Vector3 p = surface.Vertices[vi];

                float sumW = 0f;
                float sumQ = 0f;
                float sumH = 0f;

                for (int j = 0; j < targetCount; j++)
                {
                    var (apos, _, _) = targetPos[j];
                    float d2 = (p - apos).LengthSquared();
                    float w = MathF.Exp(-d2 * invTwoSigmaSq);
                    sumW += w;
                    sumQ += w * targetCharge[j];
                    sumH += w * targetHydro[j];
                }

                float invSumW = sumW > 1e-12f ? 1f / sumW : 0f;
                surface.Charge[vi] = sumQ * invSumW;
                surface.Hydrophobicity[vi] = sumH * invSumW;
            });

            ct.ThrowIfCancellationRequested();
            SmoothOnMesh(surface.Charge, meshNeighbours, 3);
            SmoothOnMesh(surface.Hydrophobicity, meshNeighbours, 3);

            float globalChargeMin = float.MaxValue;
            float globalChargeMax = float.MinValue;
            float globalHydroMin = float.MaxValue;
            float globalHydroMax = float.MinValue;
            for (int vi = 0; vi < n; vi++)
            {
                float qv = surface.Charge[vi], hv = surface.Hydrophobicity[vi];
                if (qv < globalChargeMin) globalChargeMin = qv;
                if (qv > globalChargeMax) globalChargeMax = qv;
                if (hv < globalHydroMin) globalHydroMin = hv;
                if (hv > globalHydroMax) globalHydroMax = hv;
            }

            surface.ChargeMin = globalChargeMin < float.MaxValue ? globalChargeMin : -0.5f;
            surface.ChargeMax = globalChargeMax > float.MinValue ? globalChargeMax : +0.5f;
            surface.HydrophobicityMin = globalHydroMin < float.MaxValue ? globalHydroMin : -0.5f;
            surface.HydrophobicityMax = globalHydroMax > float.MinValue ? globalHydroMax : +0.5f;

            ComputeEsp(surface, targetPos, targetAtoms, options, progress, ct);

            // ═══════════════════════════════════════════════════════════════
            // Diagnostyka
            // ═══════════════════════════════════════════════════════════════
            int dnormNegCount = 0, dnormPosCount = 0;
            int zeroDE = 0, zeroDI = 0, zeroDNorm = 0;
            float dnormMin = 0f, dnormMax = 0f;

            for (int i = 0; i < n; i++)
            {
                float d = surface.DNorm[i];
                if (d < dnormMin) dnormMin = d;
                if (d > dnormMax) dnormMax = d;
                if (d < -0.1f) dnormNegCount++;
                else if (d > 0.1f) dnormPosCount++;
                if (surface.DE[i] < 1e-6f) zeroDE++;
                if (surface.DI[i] < 1e-6f) zeroDI++;
                if (MathF.Abs(d) < 1e-6f) zeroDNorm++;
            }

            // ⭐ Check whether atoms have non-zero charge / hydrophobicity at all
            bool allZeroCharge = true;
            bool allZeroHydro = true;

            for (int i = 0; i < targetCount; i++)
            {
                if (MathF.Abs(targetCharge[i]) > 1e-6f) { allZeroCharge = false; }
                if (MathF.Abs(targetHydro[i]) > 1e-6f) { allZeroHydro = false; }
                if (!allZeroCharge && !allZeroHydro) break;
            }

            progress?.Invoke(
                $"d_norm range: [{dnormMin:F2}, {dnormMax:F2}], " +
                $"charge range: [{surface.ChargeMin:F3}, {surface.ChargeMax:F3}], " +
                $"hydro range: [{surface.HydrophobicityMin:F3}, {surface.HydrophobicityMax:F3}]",
                0.99f);

            System.Diagnostics.Debug.WriteLine(
                $"[HirshfeldProperties] Diagnostic: " +
                $"zeroDE={zeroDE}/{n} ({100f * zeroDE / n:F2}%), " +
                $"zeroDI={zeroDI}/{n} ({100f * zeroDI / n:F2}%), " +
                $"zeroDNorm={zeroDNorm}/{n} ({100f * zeroDNorm / n:F2}%), " +
                $"chargeRange=[{surface.ChargeMin:F3}, {surface.ChargeMax:F3}], " +
                $"hydroRange=[{surface.HydrophobicityMin:F3}, {surface.HydrophobicityMax:F3}]");

            if (allZeroCharge)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[HirshfeldProperties] ⚠️ ALL ATOM CHARGES ARE ZERO — " +
                    "check Molecule.Atom.charge / AtomSimple.charge");
            }

            if (allZeroHydro)
            {
                System.Diagnostics.Debug.WriteLine(
                    "[HirshfeldProperties] ⚠️ ALL ATOM HYDROPHOBICITIES ARE ZERO — " +
                    "check Molecule.Atom.Hydrophobicity / AtomSimple.Hydrophobicity");
            }
        }

        /// <summary>Neighbouring vertices of every vertex (shared triangle edges).</summary>
        private static int[][] BuildMeshNeighbours(HirshfeldSurface surface)
        {
            int n = surface.VertexCount;
            var sets = new HashSet<int>[n];
            for (int i = 0; i < n; i++) sets[i] = new HashSet<int>();
            var inds = surface.Indices;
            for (int t = 0; t + 2 < inds.Count; t += 3)
            {
                int a = inds[t], b = inds[t + 1], c = inds[t + 2];
                if (a < 0 || b < 0 || c < 0 || a >= n || b >= n || c >= n) continue;
                sets[a].Add(b); sets[a].Add(c);
                sets[b].Add(a); sets[b].Add(c);
                sets[c].Add(a); sets[c].Add(b);
            }
            var result = new int[n][];
            for (int i = 0; i < n; i++)
            {
                result[i] = new int[sets[i].Count];
                sets[i].CopyTo(result[i]);
            }
            return result;
        }

        /// <summary>
        /// Light averaging of a per-vertex value over the mesh: in each pass every vertex moves half-way
        /// to the mean of its neighbours (Jacobi, from the values of the previous pass).
        /// </summary>
        private static void SmoothOnMesh(float[] values, int[][] neighbours, int passes)
        {
            if (values == null || neighbours == null || values.Length != neighbours.Length) return;
            var next = new float[values.Length];
            for (int pass = 0; pass < passes; pass++)
            {
                for (int i = 0; i < values.Length; i++)
                {
                    var nb = neighbours[i];
                    if (nb.Length == 0) { next[i] = values[i]; continue; }
                    float sum = 0f;
                    foreach (int j in nb) sum += values[j];
                    next[i] = 0.5f * values[i] + 0.5f * sum / nb.Length;
                }
                Array.Copy(next, values, values.Length);
            }
        }

        /// <summary>Bohr radius (Å): V[au] = Σ q / (r[Å] / a0).</summary>
        private const double BohrAngstrom = 0.529177210903;

        /// <summary>1 au of electrostatic potential in kJ mol⁻¹ e⁻¹ (Hartree × N_A).</summary>
        public const double EspAuToKJPerMol = 2625.4996;

        /// <summary>
        /// Electrostatic potential of the target molecule on the surface (since 3.7.8):
        /// V(r) = Σ q_i·occ_i / |r − r_i| over the target atoms, point partial charges of the selected model
        /// (<see cref="Flags.ChargeModel"/>: SQE or Gasteiger), atomic units. Only the target contributes,
        /// as the molecular ESP mapped in CrystalExplorer, so the map shows where the molecule itself is
        /// electron-rich (negative, red) or electron-poor (positive, blue); facing regions of neighbouring
        /// surfaces show the electrostatic complementarity. The surface lies ≥ ~1 Å from the nuclei, so the
        /// 1/r terms stay finite; a distance below 0.1 Å is clamped.
        /// </summary>
        /// <summary>
        /// Recomputes only the charge map and the ESP of an existing surface, with the charges now stored in
        /// <paramref name="targetAtoms"/> (after the charge model was changed; 3.8.3). The same kernel, mesh
        /// passes and ESP as in <see cref="Compute"/>; d_norm, d_e, d_i and hydrophobicity are not touched.
        /// </summary>
        public static void RecomputeChargeMaps(HirshfeldSurface surface, IReadOnlyList<SceneAtom> targetAtoms, Molecule molecule)
        {
            int n = surface?.VertexCount ?? 0;
            int m = targetAtoms?.Count ?? 0;
            if (n == 0 || m == 0 || molecule == null) return;

            var options = new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount - 1) };
            var targetPos = new (Vector3 pos, float rvdw, string name)[m];
            var q = new float[m];
            for (int i = 0; i < m; i++)
            {
                targetPos[i] = (targetAtoms[i].CartPosition, molecule.GetVdwRadius(targetAtoms[i].AtomicNumber), targetAtoms[i].Name ?? "?");
                q[i] = targetAtoms[i].Charge;
            }

            const float PROPERTY_SIGMA = 1.0f;
            float invTwoSigmaSq = 1.0f / (2f * PROPERTY_SIGMA * PROPERTY_SIGMA);
            var charge = new float[n];
            System.Threading.Tasks.Parallel.For(0, n, options, vi =>
            {
                Vector3 p = surface.Vertices[vi];
                float sumW = 0f, sumQ = 0f;
                for (int j = 0; j < m; j++)
                {
                    float w = MathF.Exp(-(p - targetPos[j].pos).LengthSquared() * invTwoSigmaSq);
                    sumW += w;
                    sumQ += w * q[j];
                }
                charge[vi] = sumW > 1e-12f ? sumQ / sumW : 0f;
            });
            SmoothOnMesh(charge, BuildMeshNeighbours(surface), 3);

            float lo = float.MaxValue, hi = float.MinValue;
            foreach (float v in charge) { if (v < lo) lo = v; if (v > hi) hi = v; }
            surface.Charge = charge;
            surface.ChargeMin = lo < float.MaxValue ? lo : -0.5f;
            surface.ChargeMax = hi > float.MinValue ? hi : 0.5f;

            ComputeEsp(surface, targetPos, targetAtoms, options, null, default);
        }

        private static void ComputeEsp(
            HirshfeldSurface surface,
            (Vector3 pos, float rvdw, string name)[] targetPos,
            IReadOnlyList<SceneAtom> targetAtoms,
            System.Threading.Tasks.ParallelOptions options,
            Action<string, float> progress,
            System.Threading.CancellationToken ct)
        {
            int n = surface.VertexCount;
            int m = targetPos.Length;
            surface.Esp = new float[n];
            surface.EspMin = 0f;
            surface.EspMax = 0f;
            if (n == 0 || m == 0) return;

            // q·occ (occupancy outside (0, 1] treated as 1); total charge for the log
            var px = new double[m];
            var py = new double[m];
            var pz = new double[m];
            var q = new double[m];
            double total = 0;
            for (int j = 0; j < m; j++)
            {
                var sa = targetAtoms[j];
                float occ = sa.Occupancy > 0f && sa.Occupancy <= 1f ? sa.Occupancy : 1f;
                q[j] = sa.Charge * occ;
                total += q[j];
                px[j] = targetPos[j].pos.X;
                py[j] = targetPos[j].pos.Y;
                pz[j] = targetPos[j].pos.Z;
            }

            progress?.Invoke("Mapping electrostatic potential...", 0.97f);

            System.Threading.Tasks.Parallel.For(0, n, options, vi =>
            {
                ct.ThrowIfCancellationRequested();
                Vector3 p = surface.Vertices[vi];
                double v = 0;
                for (int j = 0; j < m; j++)
                {
                    double dx = p.X - px[j], dy = p.Y - py[j], dz = p.Z - pz[j];
                    double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    v += q[j] / Math.Max(r, 0.1);
                }
                surface.Esp[vi] = (float)(v * BohrAngstrom);
            });

            float min = float.MaxValue, max = float.MinValue;
            foreach (float v in surface.Esp)
            {
                if (v < min) min = v;
                if (v > max) max = v;
            }
            surface.EspMin = min;
            surface.EspMax = max;

            Tal.Utils.ProgressReporter.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "[Hirshfeld] ESP ({0} charges, approximation from point charges): {1:0.0000} … {2:0.0000} au " +
                "({3:0.#} … {4:0.#} kJ/mol/e), target charge Σq = {5:0.###} e",
                Molecule.SelectedChargeMethod == Molecule.ChargeMethod.SQE ? "SQE" : "Gasteiger",
                min, max, min * EspAuToKJPerMol, max * EspAuToKJPerMol, total));
        }
    }
}