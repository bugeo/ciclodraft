using System.Globalization;
using System.Text.RegularExpressions;
using CicloDraft.Geometry;

namespace CicloDraft.IO;

/// <summary>
/// Da coordinate del progetto a latitudine e longitudine WGS84 (per aprire Street View nel punto). Copre i sistemi
/// proiettati in uso in Italia (UTM WGS84/ETRS89/RDN2008, Gauss-Boaga Monte Mario, ED50 UTM, Web Mercator), le
/// coordinate geografiche e, per gli altri, la proiezione di Gauss (trasversa di Mercatore) letta dalla definizione WKT.
/// Precisione: qualche metro (basta per Street View).
/// </summary>
public static class Wgs84
{
    record Ell(double A, double InvF);
    record Tm(Ell E, double Lat0, double Lon0, double K0, double Fe, double Fn, double[]? ToWgs);

    static readonly Ell Wgs = new(6378137, 298.257223563), Grs80 = new(6378137, 298.257222101), Intl = new(6378388, 297);
    static readonly double[] MonteMario = { -104.1, -49.1, -9.9, 0.971, -2.917, 0.714, -11.68 };
    static readonly double[] Ed50 = { -87, -98, -121, 0, 0, 0, 0 };

    /// <summary>Latitudine e longitudine (gradi) del punto locale, o null se il sistema di riferimento non è gestito.</summary>
    public static (double lat, double lon)? FromLocal(GpkgData d, V2 local)
    {
        var p = local + d.Origin;
        if (d.Geographic)
        {
            if (d.GeoKx == 0 || d.GeoKy == 0) return null;
            return (d.GeoLat0 + p.Y / d.GeoKy, d.GeoLon0 + p.X / d.GeoKx);
        }
        int code = d.SrsCode;
        if (code == 3857 || code == 900913)
        {
            double lon = p.X / 6378137 * 180 / Math.PI;
            double lat = (2 * Math.Atan(Math.Exp(p.Y / 6378137)) - Math.PI / 2) * 180 / Math.PI;
            return (lat, lon);
        }
        var tm = Known(code) ?? FromWkt(d.SrsDefinition);
        if (tm == null) return null;
        var (la, lo) = InverseTm(tm, p.X, p.Y);
        if (tm.ToWgs != null) (la, lo) = Helmert(tm.E, la, lo, tm.ToWgs);
        if (double.IsNaN(la) || Math.Abs(la) > 90) return null;
        return (la, lo);
    }

    static Tm? Known(int c)
    {
        if (c is >= 32601 and <= 32660) return Utm(Wgs, c - 32600, false);
        if (c is >= 32701 and <= 32760) return Utm(Wgs, c - 32700, true);
        if (c is >= 25828 and <= 25838) return Utm(Grs80, c - 25800, false);         // ETRS89 / UTM
        if (c is >= 3044 and <= 3051) return Utm(Grs80, c - 3044 + 28, false);        // ETRS89 / TM28…35
        if (c is 6707 or 6708 or 6709) return Utm(Grs80, 32 + c - 6707, false);       // RDN2008 / UTM 32–34 (N-E)
        if (c is 7791 or 7792 or 7793) return Utm(Grs80, 32 + c - 7791, false);       // RDN2008 / UTM 32–34
        if (c is >= 23028 and <= 23038) return Utm(Intl, c - 23000, false) with { ToWgs = Ed50 };
        if (c is 3003 or 102091) return new Tm(Intl, 0, 9, 0.9996, 1500000, 0, MonteMario);   // Gauss-Boaga fuso Ovest
        if (c is 3004 or 102092) return new Tm(Intl, 0, 15, 0.9996, 2520000, 0, MonteMario);  // fuso Est
        if (c is 6875 or 7794) return new Tm(Grs80, 0, 12, 0.9985, 7000000, 0, null);          // RDN2008 / Italy zone
        if (c is 6876 or 7795) return new Tm(Grs80, 0, 12, 0.9985, 3000000, 0, null);          // RDN2008 / Zone 12
        return null;
    }

    static Tm Utm(Ell e, int zone, bool south) => new(e, 0, -183 + 6 * zone, 0.9996, 500000, south ? 10000000 : 0, null);

    static double Num(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Trasversa di Mercatore letta dal WKT (PROJECTION, PARAMETER, SPHEROID, TOWGS84).</summary>
    static Tm? FromWkt(string wkt)
    {
        if (string.IsNullOrWhiteSpace(wkt) || !Regex.IsMatch(wkt, "Transverse_Mercator|Transverse Mercator|Gauss", RegexOptions.IgnoreCase)) return null;
        double P(params string[] names)
        {
            foreach (var n in names)
            {
                var m = Regex.Match(wkt, "PARAMETER\\[\"" + n + "\",\\s*([-0-9.eE+]+)", RegexOptions.IgnoreCase);
                if (m.Success) return Num(m.Groups[1].Value);
            }
            return double.NaN;
        }
        var sph = Regex.Match(wkt, "(?:SPHEROID|ELLIPSOID)\\[\"[^\"]*\",\\s*([-0-9.eE+]+),\\s*([-0-9.eE+]+)", RegexOptions.IgnoreCase);
        var e = sph.Success ? new Ell(Num(sph.Groups[1].Value), Num(sph.Groups[2].Value)) : Wgs;
        if (e.InvF == 0) e = e with { InvF = 1e12 };
        double lon0 = P("central_meridian", "Longitude of natural origin"), k0 = P("scale_factor", "Scale factor at natural origin");
        double lat0 = P("latitude_of_origin", "Latitude of natural origin"), fe = P("false_easting", "False easting"), fn = P("false_northing", "False northing");
        if (double.IsNaN(lon0)) return null;
        double[]? tw = null;
        var t = Regex.Match(wkt, "TOWGS84\\[([^\\]]+)\\]", RegexOptions.IgnoreCase);
        if (t.Success)
        {
            var v = t.Groups[1].Value.Split(',').Select(x => Num(x.Trim())).ToArray();
            if (v.Length >= 3 && v.Any(x => x != 0)) tw = v.Length >= 7 ? v[..7] : new[] { v[0], v[1], v[2], 0, 0, 0, 0 };
        }
        return new Tm(e, double.IsNaN(lat0) ? 0 : lat0, lon0, double.IsNaN(k0) ? 1 : k0, double.IsNaN(fe) ? 0 : fe, double.IsNaN(fn) ? 0 : fn, tw);
    }

    /// <summary>Trasversa di Mercatore inversa sull'ellissoide (Snyder, «Map Projections – A Working Manual», 8-18…).</summary>
    static (double lat, double lon) InverseTm(Tm t, double x, double y)
    {
        double a = t.E.A, f = 1 / t.E.InvF, e2 = f * (2 - f), ep2 = e2 / (1 - e2);
        double M0 = MeridianArc(a, e2, t.Lat0 * Math.PI / 180);
        double M = M0 + (y - t.Fn) / t.K0;
        double mu = M / (a * (1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256));
        double e1 = (1 - Math.Sqrt(1 - e2)) / (1 + Math.Sqrt(1 - e2));
        double p1 = mu + (3 * e1 / 2 - 27 * Math.Pow(e1, 3) / 32) * Math.Sin(2 * mu) + (21 * e1 * e1 / 16 - 55 * Math.Pow(e1, 4) / 32) * Math.Sin(4 * mu)
                    + 151 * Math.Pow(e1, 3) / 96 * Math.Sin(6 * mu) + 1097 * Math.Pow(e1, 4) / 512 * Math.Sin(8 * mu);
        double s = Math.Sin(p1), c = Math.Cos(p1), tn = Math.Tan(p1);
        double C1 = ep2 * c * c, T1 = tn * tn, N1 = a / Math.Sqrt(1 - e2 * s * s), R1 = a * (1 - e2) / Math.Pow(1 - e2 * s * s, 1.5);
        double D = (x - t.Fe) / (N1 * t.K0);
        double lat = p1 - N1 * tn / R1 * (D * D / 2 - (5 + 3 * T1 + 10 * C1 - 4 * C1 * C1 - 9 * ep2) * Math.Pow(D, 4) / 24
                     + (61 + 90 * T1 + 298 * C1 + 45 * T1 * T1 - 252 * ep2 - 3 * C1 * C1) * Math.Pow(D, 6) / 720);
        double lon = (D - (1 + 2 * T1 + C1) * Math.Pow(D, 3) / 6 + (5 - 2 * C1 + 28 * T1 - 3 * C1 * C1 + 8 * ep2 + 24 * T1 * T1) * Math.Pow(D, 5) / 120) / c;
        return (lat * 180 / Math.PI, t.Lon0 + lon * 180 / Math.PI);
    }

    static double MeridianArc(double a, double e2, double phi) =>
        a * ((1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256) * phi - (3 * e2 / 8 + 3 * e2 * e2 / 32 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(2 * phi)
             + (15 * e2 * e2 / 256 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(4 * phi) - 35 * e2 * e2 * e2 / 3072 * Math.Sin(6 * phi));

    /// <summary>Cambio di datum a 7 parametri (convenzione «position vector», come TOWGS84 di PROJ), quota zero.</summary>
    static (double lat, double lon) Helmert(Ell src, double latDeg, double lonDeg, double[] p)
    {
        double ToR(double d) => d * Math.PI / 180;
        double a = src.A, f = 1 / src.InvF, e2 = f * (2 - f);
        double la = ToR(latDeg), lo = ToR(lonDeg), N = a / Math.Sqrt(1 - e2 * Math.Sin(la) * Math.Sin(la));
        double X = N * Math.Cos(la) * Math.Cos(lo), Y = N * Math.Cos(la) * Math.Sin(lo), Z = N * (1 - e2) * Math.Sin(la);
        double sec = Math.PI / 180 / 3600, rx = p[3] * sec, ry = p[4] * sec, rz = p[5] * sec, k = 1 + p[6] * 1e-6;
        double X2 = p[0] + k * (X - rz * Y + ry * Z), Y2 = p[1] + k * (rz * X + Y - rx * Z), Z2 = p[2] + k * (-ry * X + rx * Y + Z);
        // da cartesiane a geografiche su WGS84 (iterazione)
        double A = Wgs.A, F = 1 / Wgs.InvF, E2 = F * (2 - F);
        double pp = Math.Sqrt(X2 * X2 + Y2 * Y2), lon2 = Math.Atan2(Y2, X2), lat2 = Math.Atan2(Z2, pp * (1 - E2));
        for (int i = 0; i < 6; i++)
        {
            double Nn = A / Math.Sqrt(1 - E2 * Math.Sin(lat2) * Math.Sin(lat2));
            double h = pp / Math.Cos(lat2) - Nn;
            lat2 = Math.Atan2(Z2, pp * (1 - E2 * Nn / (Nn + h)));
        }
        return (lat2 * 180 / Math.PI, lon2 * 180 / Math.PI);
    }

    /// <summary>Indirizzo di Google Maps che apre Street View nel punto, guardando nella direzione «heading» (gradi da nord).</summary>
    public static string StreetViewUrl(double lat, double lon, double heading) =>
        string.Format(CultureInfo.InvariantCulture,
            "https://www.google.com/maps/@?api=1&map_action=pano&viewpoint={0:0.0000000},{1:0.0000000}&heading={2:0}&pitch=0&fov=90",
            lat, lon, (heading % 360 + 360) % 360);
}
