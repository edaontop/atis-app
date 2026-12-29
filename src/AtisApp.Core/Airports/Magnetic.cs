using System.Globalization;

namespace AtisApp.Core.Airports;

/// <summary>Difference between true and magnetic north by the World Magnetic Model 2025 (NOAA and BGS, public domain), valid until 2030.</summary>
public static class Magnetic
{
    const int Degree = 12;
    static readonly (double[,] G, double[,] H, double[,] GPerYear, double[,] HPerYear) Model = Load();

    /// <returns>Degrees, positive when magnetic north lies east of true north. Magnetic = true - declination.</returns>
    public static double Declination(double latitude, double longitude, DateTime date, double altitudeKm = 0)
    {
        double years = Math.Clamp((date - new DateTime(2025, 1, 1)).TotalDays / 365.25, 0, 5);
        latitude = Math.Clamp(latitude, -89.9, 89.9);
        double phi = latitude * Math.PI / 180, lambda = longitude * Math.PI / 180;

        // Geodetic to geocentric latitude on the WGS 84 ellipsoid
        const double A = 6378.137, B = 6356.7523142, Reference = 6371.2;
        double e2 = 1 - B * B / (A * A), n0 = A / Math.Sqrt(1 - e2 * Math.Pow(Math.Sin(phi), 2));
        double x0 = (n0 + altitudeKm) * Math.Cos(phi), z0 = (n0 * (1 - e2) + altitudeKm) * Math.Sin(phi);
        double r = Math.Sqrt(x0 * x0 + z0 * z0), sphere = Math.Asin(z0 / r);
        double sin = Math.Sin(sphere), cos = Math.Cos(sphere);

        // Schmidt semi-normalized Legendre functions
        var p = new double[Degree + 2, Degree + 2];
        p[0, 0] = 1;
        for (int n = 1; n <= Degree + 1; n++)
            for (int m = 0; m <= n; m++)
            {
                if (m == n)
                {
                    p[n, m] = cos * p[n - 1, n - 1] * (n == 1 ? 1 : Math.Sqrt(1 - 1.0 / (2 * n)));
                    continue;
                }
                double previous = m <= n - 2 ? Math.Sqrt((n - 1) * (n - 1) - m * m) * p[n - 2, m] : 0;
                p[n, m] = ((2 * n - 1) * sin * p[n - 1, m] - previous) / Math.Sqrt(n * n - m * m);
            }

        double north = 0, east = 0, down = 0;
        for (int n = 1; n <= Degree; n++)
        {
            double scale = Math.Pow(Reference / r, n + 2);
            for (int m = 0; m <= n; m++)
            {
                double g = Model.G[n, m] + years * Model.GPerYear[n, m], h = Model.H[n, m] + years * Model.HPerYear[n, m];
                double c = Math.Cos(m * lambda), s = Math.Sin(m * lambda);
                double slope = (n + 1) * sin / cos * p[n, m] - Math.Sqrt((n + 1) * (n + 1) - m * m) / cos * p[n + 1, m];
                north -= scale * (g * c + h * s) * slope;
                east += scale * m * (g * s - h * c) * p[n, m] / cos;
                down -= scale * (n + 1) * (g * c + h * s) * p[n, m];
            }
        }
        return Math.Atan2(east, north * Math.Cos(sphere - phi) - down * Math.Sin(sphere - phi)) * 180 / Math.PI;
    }

    static (double[,], double[,], double[,], double[,]) Load()
    {
        const int Size = Degree + 1;
        double[,] g = new double[Size, Size], h = new double[Size, Size], gt = new double[Size, Size], ht = new double[Size, Size];
        using var reader = new StreamReader(typeof(Magnetic).Assembly.GetManifestResourceStream("wmm2025.cof")!);
        while (reader.ReadLine() is { } line)
        {
            var w = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (w.Length != 6 || !int.TryParse(w[0], out int n) || !int.TryParse(w[1], out int m)) continue;
            double N(int i) => double.Parse(w[i], CultureInfo.InvariantCulture);
            (g[n, m], h[n, m], gt[n, m], ht[n, m]) = (N(2), N(3), N(4), N(5));
        }
        return (g, h, gt, ht);
    }
}
