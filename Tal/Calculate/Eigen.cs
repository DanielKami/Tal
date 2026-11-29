// Author: Daniel M. Kaminski
// Year: 2026
// Location: Lublin
// Project: TAL
// License: see license.txt (Academic / Non-Commercial)
//
// Calculation module: Eigen.

using Microsoft.Xna.Framework;

namespace Tal.Calculate
{
    /// <summary>
    /// Provides eigenvalue and eigenvector decomposition for matrices.
    /// Symmetric 3x3 case only (Householder tridiagonalisation + QL with implicit shifts);
    /// the unused general (non-symmetric) path was removed in 3.7.6.
    /// </summary>
    public static class Eigen
    {
        #region Public Methods

        /// <summary>
        /// Computes the eigenvalues and eigenvectors of a 3x3 symmetric matrix.
        /// </summary>
        /// <param name="A">The input matrix (modified in place to contain eigenvectors).</param>
        /// <returns>A transformed matrix containing the eigenvectors.</returns>
        public static Matrix main(ref Matrix A)
        {
            double[] u = new double[3];
            double[,] a = new double[5, 5];

            // Copy matrix data
            a[0, 0] = A.M11;
            a[0, 1] = A.M12;
            a[0, 2] = A.M13;

            a[1, 0] = A.M21;
            a[1, 1] = A.M22;
            a[1, 2] = A.M23;

            a[2, 0] = A.M31;
            a[2, 1] = A.M32;
            a[2, 2] = A.M33;

            // Compute eigenvalues and eigenvectors (symmetric case)
            n_eigen_symm(ref a, 3, ref u);

            // Copy eigenvectors back
            A.M11 = (float)a[0, 0];
            A.M12 = (float)a[0, 1];
            A.M13 = (float)a[0, 2];

            A.M21 = (float)a[1, 0];
            A.M22 = (float)a[1, 1];
            A.M23 = (float)a[1, 2];

            A.M31 = (float)a[2, 0];
            A.M32 = (float)a[2, 1];
            A.M33 = (float)a[2, 2];

            // Create diagonal matrix from eigenvalues
            Matrix B = Matrix.Identity;
            B.M11 = (float)Math.Sqrt(Math.Abs(u[0]));
            B.M22 = (float)Math.Sqrt(Math.Abs(u[1]));
            B.M33 = (float)Math.Sqrt(Math.Abs(u[2]));

            A = Matrix.Transpose(A * B);
            return -A;
        }

        #endregion

        #region Symmetric Eigenvalue Algorithms

        /// <summary>
        /// Computes eigenvalues of a symmetric matrix using Householder reduction and QL algorithm.
        /// </summary>
        /// <param name="a">The symmetric matrix (modified in place).</param>
        /// <param name="n">The dimension of the matrix.</param>
        /// <param name="eval">Array to store eigenvalues.</param>
        /// <returns>0 on success.</returns>
        private static int n_eigen_symm(ref double[,] a, int n, ref double[] eval)
        {
            double[] e = new double[n];
            tred2(ref a, n, ref eval, ref e);
            tqli(ref eval, ref e, n, ref a);
            return 0;
        }

        /// <summary>
        /// Reduces a symmetric matrix to tridiagonal form using Householder transformations.
        /// </summary>
        /// <param name="a">The symmetric matrix (modified in place).</param>
        /// <param name="n">The dimension of the matrix.</param>
        /// <param name="d">Array to store diagonal elements.</param>
        /// <param name="e">Array to store off-diagonal elements.</param>
        private static void tred2(ref double[,] a, int n, ref double[] d, ref double[] e)
        {
            int l, k, j, i;
            double scale, hh, h, g, f;

            for (i = n - 1; i > 0; i--)
            {
                l = i - 1;
                h = scale = 0.0;

                if (l > 0)
                {
                    // Compute scale factor
                    for (k = 0; k < l + 1; k++)
                        scale += Math.Abs(a[i, k]);

                    if (scale == 0.0)
                        e[i] = a[i, l];
                    else
                    {
                        for (k = 0; k < l + 1; k++)
                        {
                            a[i, k] /= scale;
                            h += a[i, k] * a[i, k];
                        }

                        f = a[i, l];
                        g = f >= 0.0 ? -Math.Sqrt(h) : Math.Sqrt(h);
                        e[i] = scale * g;
                        h -= f * g;
                        a[i, l] = f - g;
                        f = 0.0;

                        // Apply Householder transformation
                        for (j = 0; j < l + 1; j++)
                        {
                            a[j, i] = a[i, j] / h;
                            g = 0.0;
                            for (k = 0; k < j + 1; k++)
                                g += a[j, k] * a[i, k];
                            for (k = j + 1; k < l + 1; k++)
                                g += a[k, j] * a[i, k];
                            e[j] = g / h;
                            f += e[j] * a[i, j];
                        }

                        hh = f / (h + h);
                        for (j = 0; j < l + 1; j++)
                        {
                            f = a[i, j];
                            e[j] = g = e[j] - hh * f;
                            for (k = 0; k < j + 1; k++)
                                a[j, k] -= f * e[k] + g * a[i, k];
                        }
                    }
                }
                else
                    e[i] = a[i, l];

                d[i] = h;
            }

            d[0] = 0.0;
            e[0] = 0.0;

            // Accumulate transformations
            for (i = 0; i < n; i++)
            {
                l = i;
                if (d[i] != 0.0)
                {
                    for (j = 0; j < l; j++)
                    {
                        g = 0.0;
                        for (k = 0; k < l; k++)
                            g += a[i, k] * a[k, j];
                        for (k = 0; k < l; k++)
                            a[k, j] -= g * a[k, i];
                    }
                }
                d[i] = a[i, i];
                a[i, i] = 1.0;
                for (j = 0; j < l; j++)
                    a[j, i] = a[i, j] = 0.0;
            }
        }

        /// <summary>
        /// Computes eigenvalues and eigenvectors of a tridiagonal matrix using the QL algorithm.
        /// </summary>
        /// <param name="d">Array containing diagonal elements (modified in place).</param>
        /// <param name="e">Array containing off-diagonal elements (modified in place).</param>
        /// <param name="n">The dimension of the matrix.</param>
        /// <param name="z">Matrix containing eigenvectors (modified in place).</param>
        /// <returns>A string indicating success or failure.</returns>
        private static string tqli(ref double[] d, ref double[] e, int n, ref double[,] z)
        {
            string str = "ok";
            int m, l, iter, i, k;
            double s, r, p, g, f, dd, c, b;

            // Shift e array
            for (i = 1; i < n; i++)
                e[i - 1] = e[i];
            e[n - 1] = 0.0;

            for (l = 0; l < n; l++)
            {
                iter = 0;
                do
                {
                    // Find subdiagonal element to split
                    for (m = l; m < n - 1; m++)
                    {
                        dd = Math.Abs(d[m]) + Math.Abs(d[m + 1]);
                        if (Math.Abs(e[m]) + dd == dd)
                            break;
                    }

                    if (m != l)
                    {
                        if (iter++ == 30)
                        {
                            str = "[tqli] Too many iterations in tqli.\n";
                            break;
                        }

                        // Form shift
                        g = (d[l + 1] - d[l]) / (2.0 * e[l]);
                        r = pythag(g, 1.0);
                        g = d[m] - d[l] + e[l] / (g + SIGN(r, g));
                        s = c = 1.0;
                        p = 0.0;

                        // QL transformation
                        for (i = m - 1; i >= l; i--)
                        {
                            f = s * e[i];
                            b = c * e[i];
                            e[i + 1] = r = pythag(f, g);

                            if (r == 0.0)
                            {
                                d[i + 1] -= p;
                                e[m] = 0.0;
                                break;
                            }

                            s = f / r;
                            c = g / r;
                            g = d[i + 1] - p;
                            r = (d[i] - g) * s + 2.0 * c * b;
                            d[i + 1] = g + (p = s * r);
                            g = c * r - b;

                            // Apply transformation to eigenvectors
                            for (k = 0; k < n; k++)
                            {
                                f = z[k, i + 1];
                                z[k, i + 1] = s * z[k, i] + c * f;
                                z[k, i] = c * z[k, i] - s * f;
                            }
                        }

                        if (r == 0.0 && i >= l)
                            continue;

                        d[l] -= p;
                        e[l] = g;
                        e[m] = 0.0;
                    }
                } while (m != l);
            }

            return str;
        }

        #endregion

        #region Utility Methods

        /// <summary>
        /// Returns the sign of a with the sign of b.
        /// </summary>
        /// <param name="a">The value to sign.</param>
        /// <param name="b">The sign reference.</param>
        /// <returns>|a| if b >= 0, otherwise -|a|.</returns>
        private static double SIGN(double a, double b)
        {
            if (b >= 0.0)
                return Math.Abs(a);
            else
                return -Math.Abs(a);
        }

        /// <summary>
        /// Computes the square of a number.
        /// </summary>
        private static double SQR(double a) { return a * a; }

        /// <summary>
        /// Computes sqrt(a^2 + b^2) without destructive underflow/overflow.
        /// </summary>
        private static double pythag(double a, double b)
        {
            double absa = Math.Abs(a);
            double absb = Math.Abs(b);

            if (absa > absb)
                return absa * Math.Sqrt(1.0 + SQR(absb / absa));
            else
                return absb == 0.0 ? 0.0 : absb * Math.Sqrt(1.0 + SQR(absa / absb));
        }

        #endregion
    }
}