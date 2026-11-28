using System;

namespace GeoAPP.Services;

/// <summary>Prosty solver gęstych układów (Cholesky / Gauss) na potrzeby MNW.</summary>
internal static class DenseLinearAlgebra
{
    public static double[] SolveSymmetricPositiveDefinite(double[,] a, double[] b)
    {
        int n = b.Length;
        if (a.GetLength(0) != n || a.GetLength(1) != n)
            throw new ArgumentException("Wymiary macierzy i wektora nie są zgodne.");

        var l = new double[n, n];
        for (int i = 0; i < n; i++)
        {
            for (int j = 0; j <= i; j++)
            {
                double sum = a[i, j];
                for (int k = 0; k < j; k++)
                    sum -= l[i, k] * l[j, k];

                if (i == j)
                {
                    if (sum <= 1e-18)
                        throw new InvalidOperationException(
                            "Układ równań normalnych jest osobliwy (brak unikalnego rozwiązania). Sprawdź punkty stałe i obserwacje.");
                    l[i, j] = Math.Sqrt(sum);
                }
                else
                {
                    l[i, j] = sum / l[j, j];
                }
            }
        }

        var y = new double[n];
        for (int i = 0; i < n; i++)
        {
            double sum = b[i];
            for (int k = 0; k < i; k++)
                sum -= l[i, k] * y[k];
            y[i] = sum / l[i, i];
        }

        var x = new double[n];
        for (int i = n - 1; i >= 0; i--)
        {
            double sum = y[i];
            for (int k = i + 1; k < n; k++)
                sum -= l[k, i] * x[k];
            x[i] = sum / l[i, i];
        }

        return x;
    }

    /// <summary>Odwraca macierz SPD przez rozwiązanie N·X = I kolumnami.</summary>
    public static double[,] InvertSymmetricPositiveDefinite(double[,] a)
    {
        int n = a.GetLength(0);
        if (a.GetLength(1) != n)
            throw new ArgumentException("Macierz musi być kwadratowa.");

        var inverse = new double[n, n];
        for (int col = 0; col < n; col++)
        {
            var e = new double[n];
            e[col] = 1.0;
            double[] sol = SolveSymmetricPositiveDefinite(Clone(a), e);
            for (int row = 0; row < n; row++)
                inverse[row, col] = sol[row];
        }

        return inverse;
    }

    private static double[,] Clone(double[,] a)
    {
        int n = a.GetLength(0);
        int m = a.GetLength(1);
        var copy = new double[n, m];
        Array.Copy(a, copy, a.Length);
        return copy;
    }
}
