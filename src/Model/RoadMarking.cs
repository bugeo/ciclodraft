using CicloDraft.Geometry;
using NetTopologySuite.Geometries;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;

namespace CicloDraft.Model;

/// <summary>Segnaletica orizzontale che si posa con un clic: linea di arresto con STOP e frecce direzionali.</summary>
public enum MarkingKind { Stop, Dritto, Destra, DrittoDestra, Pedonale }

/// <summary>
/// Segnale dipinto sulla strada. Pos è il punto di posa (per le frecce la base dello stelo, per lo STOP il centro della
/// linea di arresto), Angle la direzione di marcia (radianti, 0 = Est, antiorario), Width la larghezza della corsia
/// (lunghezza della linea di arresto). Le misure seguono quelle d'uso in ambito urbano (frecce lunghe 4,5 m,
/// linea di arresto da 50 cm, lettere dello STOP alte 1,6 m, strisce pedonali da 50 cm ogni metro, profonde 2,5 m):
/// sono indicative. Per le strisce pedonali Pos è il centro dell'attraversamento e Width la larghezza della strada.
/// </summary>
public class RoadMarking
{
    public int Id { get; set; }
    public MarkingKind Kind { get; set; }
    public V2 Pos { get; set; }
    public double Angle { get; set; }
    public double Width { get; set; } = 3.0;

    public static string Label(MarkingKind k) => k switch
    {
        MarkingKind.Stop => "Stop",
        MarkingKind.Dritto => "Freccia dritto",
        MarkingKind.Destra => "Freccia a destra",
        MarkingKind.DrittoDestra => "Freccia dritto e a destra",
        MarkingKind.Pedonale => "Strisce pedonali",
        _ => k.ToString()
    };

    static readonly GeometryFactory Gf = new();
    List<Polygon>? _cache; (MarkingKind, V2, double, double) _key;

    /// <summary>Le figure da dipingere (poligoni, con i buchi delle lettere), in coordinate del progetto.</summary>
    public List<Polygon> Shapes()
    {
        var key = (Kind, Pos, Angle, Width);
        if (_cache != null && _key == key) return _cache;
        _key = key;
        var local = LocalShapes(Kind, Width);
        double c = Math.Cos(Angle), s = Math.Sin(Angle);
        // locale: x avanti (verso di marcia), y a sinistra
        var res = new List<Polygon>();
        foreach (var p in local)
        {
            var t = (Polygon)p.Copy();
            t.Apply(new Xform(c, s, Pos));
            t.GeometryChanged();
            res.Add(t);
        }
        return _cache = res;
    }

    /// <summary>Rettangolo che contiene il segnale, in coordinate locali (per il clic sulla mappa).</summary>
    public bool Hit(V2 w, double tol)
    {
        double c = Math.Cos(Angle), s = Math.Sin(Angle);
        var d = w - Pos;
        double x = d.X * c + d.Y * s, y = -d.X * s + d.Y * c;
        var (x0, x1, y0, y1) = Kind switch
        {
            MarkingKind.Stop => (-2.9, 0.3, -Width / 2, Width / 2),
            MarkingKind.Pedonale => (-CrossDepth / 2, CrossDepth / 2, -Width / 2, Width / 2),
            _ => (-0.1, 4.6, -1.9, 0.6)
        };
        return x >= x0 - tol && x <= x1 + tol && y >= y0 - tol && y <= y1 + tol;
    }

    sealed class Xform(double c, double s, V2 o) : ICoordinateSequenceFilter
    {
        public void Filter(CoordinateSequence seq, int i)
        {
            double x = seq.GetX(i), y = seq.GetY(i);
            seq.SetX(i, o.X + x * c - y * s); seq.SetY(i, o.Y + x * s + y * c);
        }
        public bool Done => false;
        public bool GeometryChanged => true;
    }

    static Polygon Rect(double x0, double y0, double x1, double y1) => Gf.CreatePolygon(new[]
        { new Coordinate(x0, y0), new Coordinate(x1, y0), new Coordinate(x1, y1), new Coordinate(x0, y1), new Coordinate(x0, y0) });

    /// <summary>Freccia lungo una linea: stelo largo 15 cm e punta triangolare in fondo.</summary>
    static NtsGeometry Arrow(List<V2> line, double headLen = 1.35, double headW = 0.72, double shaftW = 0.18)
    {
        var tip = line[^1]; var dir = (line[^1] - line[^2]).Norm();
        var baseP = tip - dir * headLen;
        var shaftLine = new List<V2>(line.Take(line.Count - 1)) { baseP + dir * 0.05 };
        var bp = new NetTopologySuite.Operation.Buffer.BufferParameters { EndCapStyle = NetTopologySuite.Operation.Buffer.EndCapStyle.Flat, JoinStyle = NetTopologySuite.Operation.Buffer.JoinStyle.Round, QuadrantSegments = 6 };
        var shaft = Gf.CreateLineString(shaftLine.Select(p => new Coordinate(p.X, p.Y)).ToArray()).Buffer(shaftW / 2, bp);
        var n = dir.LeftNormal;
        var a = baseP + n * (headW / 2); var b = baseP - n * (headW / 2);
        var head = Gf.CreatePolygon(new[] { new Coordinate(a.X, a.Y), new Coordinate(tip.X, tip.Y), new Coordinate(b.X, b.Y), new Coordinate(a.X, a.Y) });
        return shaft.Union(head);
    }

    /// <summary>Arco a destra: dal punto p (direzione +x) gira di 90° verso −y con raggio r.</summary>
    static List<V2> TurnRight(V2 p, double r, double after)
    {
        var res = new List<V2> { p };
        var c = new V2(p.X, p.Y - r);
        for (int k = 1; k <= 8; k++)
        {
            double t = Math.PI / 2 - k * Math.PI / 16;
            res.Add(new V2(c.X + r * Math.Cos(t), c.Y + r * Math.Sin(t)));
        }
        var end = res[^1];
        res.Add(new V2(end.X, end.Y - after));
        return res;
    }

    /// <summary>Strisce pedonali: profondità dell'attraversamento (lunghezza delle strisce, nel verso della strada).</summary>
    public const double CrossDepth = 2.5;

    static List<Polygon> LocalShapes(MarkingKind k, double width)
    {
        NtsGeometry g;
        switch (k)
        {
            case MarkingKind.Pedonale:
            {
                // strisce bianche da 50 cm, distanti 50 cm, parallele al verso di marcia, per tutta la larghezza della strada
                double w = Math.Max(1, width);
                int n = Math.Max(1, (int)Math.Floor((w + 0.5) / 1.0));
                double used = n * 0.5 + (n - 1) * 0.5, y0 = -used / 2;
                var stripes = new List<Polygon>();
                for (int i = 0; i < n; i++) stripes.Add(Rect(-CrossDepth / 2, y0 + i, CrossDepth / 2, y0 + i + 0.5));
                return stripes;
            }
            case MarkingKind.Stop:
            {
                double w = Math.Max(1, width);
                // linea di arresto (50 cm) e, prima, la scritta STOP letta da chi arriva
                g = Rect(-0.5, -w / 2, 0, w / 2);
                const double H = 1.6, LW = 0.5, Gap = 0.16, x0 = -0.5 - 0.9 - H;   // lettere alte 1,6 m, a 90 cm dalla linea
                string word = "STOP";
                double total = word.Length * LW + (word.Length - 1) * Gap;
                for (int i = 0; i < word.Length; i++)
                {
                    // sinistra→destra per chi guida: y da +total/2 verso −total/2
                    double yl = total / 2 - i * (LW + Gap);
                    foreach (var (u0, v0, u1, v1) in Letter(word[i]))
                        g = g.Union(Rect(x0 + v0 * H, yl - u1 * LW, x0 + v1 * H, yl - u0 * LW));
                }
                break;
            }
            case MarkingKind.Dritto:
                g = Arrow(new List<V2> { new(0, 0), new(4.5, 0) });
                break;
            case MarkingKind.Destra:
                g = Arrow(new List<V2> { new(0, 0.35), new(2.2, 0.35) }.Concat(TurnRight(new V2(2.2, 0.35), 0.75, 1.1).Skip(1)).ToList());
                break;
            default:
                g = Arrow(new List<V2> { new(0, 0.35), new(4.5, 0.35) })
                    .Union(Arrow(new List<V2> { new(1.4, 0.35) }.Concat(TurnRight(new V2(1.4, 0.35), 0.75, 1.1).Skip(1)).ToList()));
                break;
        }
        var res = new List<Polygon>();
        for (int i = 0; i < g.NumGeometries; i++) if (g.GetGeometryN(i) is Polygon p && p.Area > 1e-4) res.Add(p);
        return res;
    }

    /// <summary>Lettere a tratti (u = larghezza 0–1 da sinistra, v = altezza 0–1 dal basso).</summary>
    static (double, double, double, double)[] Letter(char c) => c switch
    {
        'S' => new[] { (0.0, 0.82, 1.0, 1.0), (0.0, 0.41, 1.0, 0.59), (0.0, 0.0, 1.0, 0.18), (0.0, 0.5, 0.26, 1.0), (0.74, 0.0, 1.0, 0.5) },
        'T' => new[] { (0.0, 0.82, 1.0, 1.0), (0.37, 0.0, 0.63, 1.0) },
        'O' => new[] { (0.0, 0.0, 0.26, 1.0), (0.74, 0.0, 1.0, 1.0), (0.0, 0.82, 1.0, 1.0), (0.0, 0.0, 1.0, 0.18) },
        'P' => new[] { (0.0, 0.0, 0.26, 1.0), (0.0, 0.82, 1.0, 1.0), (0.0, 0.4, 1.0, 0.58), (0.74, 0.4, 1.0, 1.0) },
        _ => Array.Empty<(double, double, double, double)>()
    };
}
