using CicloDraft.Geometry;

namespace CicloDraft.IO;

/// <summary>
/// Da longitudine e latitudine WGS84 a UTM (fuso 32 o 33 per l'Italia): serve per i dati in gradi (GeoJSON, KML,
/// OpenStreetMap), che CicloDraft vuole in metri. Formule di Snyder (Map Projections, USGS 1987), errore sotto il mm.
/// </summary>
public static class Utm
{
    const double A = 6378137.0, F = 1 / 298.257223563, K0 = 0.9996;
    static readonly double E2 = F * (2 - F), Ep2 = E2 / (1 - E2);

    /// <summary>Fuso UTM per una longitudine (in Italia: 32 a ovest di 12° E, 33 a est).</summary>
    public static int Zone(double lon) => Math.Clamp((int)Math.Floor((lon + 180) / 6) + 1, 1, 60);

    public static V2 Forward(double lon, double lat, int zone)
    {
        double phi = lat * Math.PI / 180, lam = lon * Math.PI / 180, lam0 = (zone * 6 - 183) * Math.PI / 180;
        double s = Math.Sin(phi), c = Math.Cos(phi), t = Math.Tan(phi);
        double N = A / Math.Sqrt(1 - E2 * s * s), T = t * t, C = Ep2 * c * c, Aa = (lam - lam0) * c;
        double e4 = E2 * E2, e6 = e4 * E2;
        double M = A * ((1 - E2 / 4 - 3 * e4 / 64 - 5 * e6 / 256) * phi - (3 * E2 / 8 + 3 * e4 / 32 + 45 * e6 / 1024) * Math.Sin(2 * phi)
                        + (15 * e4 / 256 + 45 * e6 / 1024) * Math.Sin(4 * phi) - 35 * e6 / 3072 * Math.Sin(6 * phi));
        double x = K0 * N * (Aa + (1 - T + C) * Math.Pow(Aa, 3) / 6 + (5 - 18 * T + T * T + 72 * C - 58 * Ep2) * Math.Pow(Aa, 5) / 120) + 500000;
        double y = K0 * (M + N * t * (Aa * Aa / 2 + (5 - T + 9 * C + 4 * C * C) * Math.Pow(Aa, 4) / 24
                                      + (61 - 58 * T + T * T + 600 * C - 330 * Ep2) * Math.Pow(Aa, 6) / 720));
        return new V2(x, y);
    }

    /// <summary>Sistema di riferimento «WGS 84 / UTM fuso N» (EPSG 32600 + N) con la sua definizione WKT.</summary>
    public static SrsInfo Srs(int zone)
    {
        int code = 32600 + zone;
        string wkt = $"PROJCS[\"WGS 84 / UTM zone {zone}N\",GEOGCS[\"WGS 84\",DATUM[\"WGS_1984\",SPHEROID[\"WGS 84\",6378137,298.257223563,AUTHORITY[\"EPSG\",\"7030\"]],AUTHORITY[\"EPSG\",\"6326\"]],"
                     + "PRIMEM[\"Greenwich\",0,AUTHORITY[\"EPSG\",\"8901\"]],UNIT[\"degree\",0.0174532925199433,AUTHORITY[\"EPSG\",\"9122\"]],AUTHORITY[\"EPSG\",\"4326\"]],"
                     + $"PROJECTION[\"Transverse_Mercator\"],PARAMETER[\"latitude_of_origin\",0],PARAMETER[\"central_meridian\",{zone * 6 - 183}],PARAMETER[\"scale_factor\",0.9996],"
                     + $"PARAMETER[\"false_easting\",500000],PARAMETER[\"false_northing\",0],UNIT[\"metre\",1,AUTHORITY[\"EPSG\",\"9001\"]],AXIS[\"Easting\",EAST],AXIS[\"Northing\",NORTH],AUTHORITY[\"EPSG\",\"{code}\"]]";
        return new SrsInfo(code, $"WGS 84 / UTM zone {zone}N", "EPSG", code, wkt);
    }

    /// <summary>Nomi dei sistemi di riferimento più usati in Italia (per i file che dichiarano solo il codice EPSG).</summary>
    public static string EpsgName(int code) => code switch
    {
        3003 => "Monte Mario / Italy zone 1 (Gauss-Boaga Ovest)",
        3004 => "Monte Mario / Italy zone 2 (Gauss-Boaga Est)",
        6707 => "RDN2008 / UTM zone 32N (N-E)", 6708 => "RDN2008 / UTM zone 33N (N-E)",
        7791 => "RDN2008 / UTM zone 32N", 7792 => "RDN2008 / UTM zone 33N", 6876 => "RDN2008 / TM33",
        25832 => "ETRS89 / UTM zone 32N", 25833 => "ETRS89 / UTM zone 33N",
        32632 => "WGS 84 / UTM zone 32N", 32633 => "WGS 84 / UTM zone 33N",
        23032 => "ED50 / UTM zone 32N", 23033 => "ED50 / UTM zone 33N",
        3857 => "WGS 84 / Pseudo-Mercator", 4326 => "WGS 84",
        _ => $"EPSG:{code}"
    };
}
