using CicloCAD.Geometry;
using NetTopologySuite.Geometries;

namespace CicloCAD.Model;

/// <summary>Indefinito: poligono appena disegnato, il tipo si sceglie dopo (sempre ultimo nell'elenco).</summary>
public enum ElementType { Marciapiede, Ciclabile, Carreggiata, Corsia, Parcheggio, Aiuola, Separatore, CorsiaCiclabile, CorsiaDoppia, Ciclopedonale, SostaBus, Albero, FilareAlberi, Rotatoria, ParcheggioPettine, ParcheggioLisca, Intersezione, Arbusto, CiclabileMono, Indefinito }

/// <summary>Offset = larghezza impostata; Fill = riempie lo spazio fino a un secondo bordo.</summary>
/// <summary>Offset/Fill = elementi «a tracciato» (bordo o interasse / riempimento); Polygon = poligono chiuso disegnato a mano.</summary>
public enum ElementMode { Offset, Fill, Polygon }

/// <summary>Road = bordo strada tracciato; Outer/Inner = bordi di un elemento.</summary>
public enum EdgeKind { Road, Outer, Inner }

public readonly record struct EdgeRef(EdgeKind Kind, int Id);

/// <summary>Tipo delle strisce di mezzeria.</summary>
public enum DividerStyle { Tratteggiata, Continua, DoppiaContinua }

/// <summary>Colore delle linee degli stalli: blu (sosta a pagamento, predefinito), bianco (libera), giallo (riservata).</summary>
public enum StallColor { Blu, Bianco, Giallo }

public class RoadEdge
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public List<V2> Points { get; set; } = new();
    /// <summary>
    /// Punti cliccati, con l'eventuale aggancio al bordo esterno di un elemento: se l'elemento cambia (larghezza, tratto),
    /// il bordo si ricalcola e lo segue. Null per i bordi tracciati solo su muri e punti liberi.
    /// </summary>
    public List<EdgeAnchor>? Anchors { get; set; }
    /// <summary>
    /// Elemento a cui appartiene la linea (il bordo o l'interasse disegnato per quell'elemento); -1 = bordo strada
    /// dei progetti precedenti; -2 = linea appena disegnata, elemento non ancora confermato.
    /// </summary>
    public int Owner { get; set; } = -1;
    public bool IsLinked => Anchors?.Any(a => a.El >= 0) == true;
}

/// <summary>Punto di un bordo: libero (X, Y) o agganciato al bordo esterno dell'elemento El alla progressiva S della sua linea guida.</summary>
public class EdgeAnchor
{
    public double X { get; set; }
    public double Y { get; set; }
    public int El { get; set; } = -1;
    public double S { get; set; }
    /// <summary>Fino al punto successivo il bordo segue il contorno dell'elemento.</summary>
    public bool Follow { get; set; }
    /// <summary>Calamita su una linea dello sfondo (muro, marciapiede…): vertici della linea tra questo nodo di bordo e il successivo (x, y, x, y…).</summary>
    public List<double>? Bg { get; set; }
    /// <summary>Su quale contorno dell'elemento sta il punto: 1 = bordo esterno (Outer), -1 = l'altro lato (Inner).</summary>
    public int Sd { get; set; } = 1;
    /// <summary>Vertice aggiunto da «segui il contorno» (lungo un muro): non è un punto chiave, si ricalcola.</summary>
    public bool Auto { get; set; }
    /// <summary>Capo di un cambio di lato: Id·2 = inizio del raccordo, Id·2+1 = fine (0 = nessuno). Spostando il punto si sposta il raccordo.</summary>
    public int Sw { get; set; }
    /// <summary>Punto in curva (Bézier): i lati che vi arrivano si curvano secondo la maniglia (Hx, Hy), simmetrica.</summary>
    public bool Curve { get; set; }
    /// <summary>Maniglia della curva: verso il punto successivo è P + H, verso il precedente P − H (metri).</summary>
    public double Hx { get; set; }
    public double Hy { get; set; }
    /// <summary>
    /// Interasse: quale nodo della «vertebra» del punto è agganciato all'elemento El (0 = il punto dell'interasse,
    /// 1 = il nodo sul bordo sinistro, −1 = quello sul bordo destro). Con un nodo di bordo agganciato il punto dell'interasse
    /// sta a metà larghezza da lui.
    /// </summary>
    public int Vs { get; set; }
    /// <summary>Nodo di bordo agganciato a un punto fisso della mappa (Vs ≠ 0 e nessun elemento): dove sta (metri).</summary>
    public double Fx { get; set; }
    public double Fy { get; set; }
    /// <summary>Il tratto da questo punto al successivo è una curva dolce (a S) tangente al tratto prima e a quello dopo.</summary>
    public bool SmoothNext { get; set; }
}

/// <summary>
/// Testata di una corsia collegata a un'intersezione: l'elemento, quale capo (0 inizio, 1 fine della sua linea;
/// −1 = lato di un poligono, quello più vicino al punto X, Y) e il punto cliccato (coordinate del progetto).
/// </summary>
public class JunctionLeg
{
    public int El { get; set; }
    public int End { get; set; } = -1;
    public double X { get; set; }
    public double Y { get; set; }
}

public class WidthPoint
{
    public double T { get; set; }   // progressiva locale dall'inizio dell'elemento (m)
    public double W { get; set; }   // larghezza in quel punto (m)
}

/// <summary>
/// Variatore di sezione: tra le progressive T1 e T2 (sulla linea guida) la larghezza passa gradualmente a quella di prima
/// più Delta, e resta così oltre T2. Se T2 &lt; T1 il cambio vale verso l'inizio della linea.
/// </summary>
public class SectionVariator
{
    public double T1 { get; set; }
    public double T2 { get; set; }
    public double Delta { get; set; }
    /// <summary>Linee di mezzeria in più (+) o in meno (−) da qui in avanti.</summary>
    public int DivDelta { get; set; }
    /// <summary>Quanto del cambio è applicato in t (0 prima del tratto, 1 dopo).</summary>
    public double Ramp(double t)
    {
        double d = T2 - T1;
        if (Math.Abs(d) < 1e-9) return (T2 >= T1 ? t >= T2 : t <= T2) ? 1 : 0;
        return Math.Clamp((t - T1) / d, 0, 1);
    }
}

/// <summary>Cambio di lato lungo la linea: tra From e To l'elemento passa gradualmente dall'altra parte della linea
/// (la linea che seguiva il bordo destro della strada passa a seguire il sinistro, o viceversa).</summary>
public class SideSwitch
{
    public int Id { get; set; }
    public double From { get; set; }
    public double To { get; set; }
}

/// <summary>Fotoinserimento del progetto: la foto (punti, fotocamera e maschera stanno nei file accanto alla foto).</summary>
public class PhotoInsertRef
{
    public string Path { get; set; } = "";
    public string Name { get; set; } = "";
    // dalla fotocamera calcolata (coordinate locali), per l'icona sulla mappa
    public V2? Cam;
    /// <summary>Direzione di vista in pianta (gradi, 0 = Est, 90 = Nord).</summary>
    public double Yaw;
    public double HFov = 60;
    public int Pairs;
    public bool Missing;
}

public class Metrics
{
    public double Length, Area, WMin, WMax, WMean;
}

/// <summary>Blocco di elementi: per dividere un progetto grande o tenere più versioni di una parte (si mostrano o si nascondono).</summary>
public class ElementGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool Visible { get; set; } = true;
    /// <summary>Colore del blocco: il bordo dei suoi elementi sulla mappa.</summary>
    public string Color { get; set; } = "#E6194B";

    public static readonly string[] Palette =
        { "#E6194B", "#3C8DFF", "#F58231", "#2BB673", "#B04FD8", "#00B8C4", "#F032B4", "#9BC53D", "#8C5A3C", "#FFC20E" };
}

public class Element
{
    public int Id { get; set; }
    /// <summary>Blocco dell'elemento (0 = nessun blocco).</summary>
    public int Group { get; set; }
    public string Name { get; set; } = "";
    public ElementType Type { get; set; }
    public ElementMode Mode { get; set; }
    public EdgeRef Base { get; set; }
    public double Start { get; set; }
    public double End { get; set; }
    /// <summary>Il tratto arriva fino alla fine del bordo di aggancio, anche se questo si allunga.</summary>
    public bool ToEnd { get; set; }
    public int Side { get; set; } = 1;
    /// <summary>La linea disegnata è l'interasse: l'elemento si estende per metà larghezza da ciascun lato.</summary>
    public bool Centered { get; set; }
    /// <summary>
    /// Interasse disegnato da un bordo: da che parte sta il bordo di riferimento (1 sinistro, −1 destro, 0 nessuno).
    /// Fa da «marciapiede» per gli stalli, la sosta bus e la segnaletica che hanno un lato verso la strada.
    /// </summary>
    public int RefSide { get; set; }
    bool AxisRef => Centered && RefSide != 0 && Inner.Count >= 2 && Outer.Count >= 2;
    /// <summary>Linea di riferimento per stalli e segnaletica: la guida, o con l'interasse disegnato da un bordo quel bordo.</summary>
    public List<V2> RefLine => AxisRef ? (RefSide > 0 ? Inner : Outer) : Guide;
    /// <summary>Lato dell'elemento rispetto alla linea di riferimento (come «Side» per un bordo).</summary>
    public int RefSign => AxisRef ? -RefSide : Side;
    /// <summary>Interasse senza bordo di riferimento (metà per parte).</summary>
    public bool CenteredPlain => Centered && !AxisRef;
    /// <summary>Larghezza alla progressiva s della linea di riferimento.</summary>
    public double RefWidthAt(double s)
    {
        if (!AxisRef) return WidthAt(s);
        double lr = PL.Length(RefLine), lg = PL.Length(Guide);
        return WidthAt(lr > 1e-6 ? Math.Clamp(s * lg / lr, 0, lg) : s);
    }
    /// <summary>Numero di strisce di mezzeria (dividono l'elemento in parti uguali); -1 = automatico secondo tipo e larghezza.</summary>
    public int Dividers { get; set; } = -1;
    /// <summary>Parcheggio: linee bianche degli stalli di sosta.</summary>
    public bool StallLines { get; set; } = true;
    /// <summary>Parcheggio: lunghezza di ogni stallo lungo la linea (m).</summary>
    public double StallLength { get; set; } = 5.0;
    /// <summary>Parcheggio: colore delle linee degli stalli (blu se non indicato).</summary>
    public StallColor StallColor { get; set; } = StallColor.Blu;
    /// <summary>Marciapiede e aiuola: altezza sopra la strada (m).</summary>
    public double Height { get; set; } = 0.15;
    public bool HasHeight => Type is ElementType.Marciapiede or ElementType.Aiuola or ElementType.Ciclopedonale;
    /// <summary>Ciclopedonale: bici e pedoni separati da una striscia continua (false = percorso misto).</summary>
    public bool Separated { get; set; }
    /// <summary>L'elemento percorre la sua linea di aggancio al contrario (inizio e fine scambiati, linea non sua).</summary>
    public bool Reverse { get; set; }
    /// <summary>Carreggiata o corsia a senso unico: si percorre dall'inizio alla fine della linea.</summary>
    public bool OneWay { get; set; }
    public bool SupportsOneWay => Type is ElementType.Carreggiata or ElementType.Corsia && Mode != ElementMode.Polygon;
    public bool IsOneWay => OneWay && SupportsOneWay;

    public bool HasStalls => IsParking && Mode == ElementMode.Offset && StallLines && Error == null && Guide.Count >= 2;

    // ── parcheggi: in filare (stalli lungo la strada), a pettine (perpendicolari), a lisca (inclinati) ──
    public static bool IsParkingType(ElementType t) => t is ElementType.Parcheggio or ElementType.ParcheggioPettine or ElementType.ParcheggioLisca;
    public bool IsParking => IsParkingType(Type);
    /// <summary>Pettine e lisca: larghezza dello stallo (misurata di traverso all'auto).</summary>
    public double StallWidth { get; set; } = 2.5;
    /// <summary>Lisca: angolo degli stalli rispetto alla strada (gradi).</summary>
    public double StallAngle { get; set; } = 45;
    /// <summary>Distanza tra due linee degli stalli, lungo la linea del parcheggio.</summary>
    public double StallStep => Type switch
    {
        ElementType.ParcheggioPettine => Math.Max(1.5, StallWidth),
        ElementType.ParcheggioLisca => Math.Max(1.5, StallWidth) / Math.Sin(Math.Clamp(StallAngle, 20, 90) * Math.PI / 180),
        _ => Math.Max(0.5, StallLength)
    };
    /// <summary>Lisca: di quanto la linea dello stallo avanza dal bordo verso la strada al bordo verso il marciapiede.</summary>
    double StallSkew(double s) => Type == ElementType.ParcheggioLisca ? RefWidthAt(s) / Math.Tan(Math.Clamp(StallAngle, 20, 90) * Math.PI / 180) : 0;
    /// <summary>Pettine e lisca: progressive delle linee trasversali (stalli interi tra una linea e la successiva).</summary>
    List<double> StallLineStations()
    {
        var res = new List<double>();
        if (RefLine.Count < 2) return res;
        double L = PL.Length(RefLine), step = StallStep;
        for (double s = 0; s + StallSkew(s) <= L + 1e-6; s += step) res.Add(s);
        return res;
    }

    /// <summary>Linee bianche del parcheggio: le linee trasversali tra gli stalli e la linea lungo il lato verso la strada.</summary>
    /// <summary>Lunghezza occupata dagli stalli interi (dall'inizio della linea): oltre resta uno spezzone più corto di uno stallo.</summary>
    public double FullStallsLength
    {
        get
        {
            if (RefLine.Count < 2) return 0;
            double L = PL.Length(RefLine), step = StallStep;
            if (Type != ElementType.Parcheggio)
            {
                var st = StallLineStations();
                return st.Count >= 2 ? Math.Min(L, st[^1] + StallSkew(st[^1])) : 0;
            }
            return Math.Min(L, Math.Floor((L + 0.25) / step) * step);
        }
    }

    List<V2>? _stallArea; object? _stallAreaKey;
    /// <summary>Area degli stalli interi (da colorare): tra la prima e l'ultima linea trasversale, o nel filare dall'inizio
    /// fino all'ultimo stallo intero. Lo spezzone che resta fuori non è un posto auto.</summary>
    public List<V2>? FullStallsArea()
    {
        if (!HasStalls) return null;
        if (_stallArea != null && ReferenceEquals(_stallAreaKey, Polygon)) return _stallArea;
        double L = PL.Length(RefLine);
        double a = 0, b;
        if (Type == ElementType.Parcheggio) b = FullStallsLength;
        else { var st = StallLineStations(); if (st.Count < 2) return null; a = st[0]; b = st[^1]; }
        if (b - a < 0.3) return null;
        V2 Edge(double s, double d) { s = Math.Clamp(s, 0, L); var P = PL.PointAt(RefLine, s); var n = PL.TangentAt(RefLine, Math.Min(s, L - 0.01)).LeftNormal; return CenteredPlain ? P + n * (RefWidthAt(s) / 2 - d) : P + n * (RefSign * d); }
        var far = new List<V2>(); var near = new List<V2>();
        int k = Math.Max(2, (int)Math.Ceiling((b - a) / 0.5));
        for (int i = 0; i <= k; i++)
        {
            double s = a + (b - a) * i / k;
            far.Add(Edge(s, RefWidthAt(s)));
            near.Add(Edge(s + StallSkew(s), 0));
        }
        near.Reverse();
        _stallArea = PL.Dedup(far.Concat(near).ToList()); _stallAreaKey = Polygon;
        return _stallArea;
    }

    /// <param name="fullOnly">Solo gli stalli interi (fotoinserimento): niente spezzone finale, con la linea di chiusura dell'ultimo stallo.</param>
    public List<List<V2>> StallMarkings(bool fullOnly = false)
    {
        var res = new List<List<V2>>();
        if (!HasStalls) return res;
        double L = PL.Length(RefLine), step = StallStep;
        var guide = RefLine;
        if (Type != ElementType.Parcheggio)
        {
            // pettine e lisca: una linea all'inizio e una alla fine di ogni stallo; con la lisca la linea è inclinata
            // (dal bordo verso la strada avanza verso il marciapiede nel verso della linea)
            V2 Edge(double s, double d) { s = Math.Clamp(s, 0, L); var P = PL.PointAt(RefLine, s); var n = PL.TangentAt(RefLine, Math.Min(s, L - 0.01)).LeftNormal; return CenteredPlain ? P + n * (RefWidthAt(s) / 2 - d) : P + n * (RefSign * d); }
            foreach (var s in StallLineStations())
            {
                double sk = StallSkew(s), w = RefWidthAt(s);
                res.Add(CenteredPlain ? new List<V2> { Edge(s, w), Edge(s + sk, 0) } : new List<V2> { Edge(s, w), Edge(s + sk, 0.05) });
            }
            double Lf = FullStallsLength;
            var g2 = fullOnly && Lf > 0.5 && Lf < L - 1e-6 ? PL.Sub(RefLine, 0, Lf) : RefLine;
            if (!CenteredPlain) res.Add(PL.OffsetProfile(g2, _ => 0.06, RefSign, WidthBreaks, 5));   // fondo degli stalli, verso il marciapiede
            else res.Add(PL.OffsetProfile(g2, _ => 0.06, 0, WidthBreaks, 5));
            return res;
        }
        if (fullOnly)
        {
            double Lf = FullStallsLength;
            if (Lf < step - 1e-6) return res;
            if (Lf < L - 1e-6) guide = PL.Sub(RefLine, 0, Lf);
            L = Lf;
        }
        for (double s = step; fullOnly ? s <= L + 1e-6 : s < L - 0.5; s += step)
        {
            double sc = Math.Min(s, L);
            var P = PL.PointAt(RefLine, sc); var n = PL.TangentAt(RefLine, Math.Min(sc, L - 0.01)).LeftNormal; double w = RefWidthAt(sc);
            res.Add(CenteredPlain ? new List<V2> { P + n * (w / 2), P - n * (w / 2) } : new List<V2> { P + n * (RefSign * 0.05), P + n * (RefSign * w) });
        }
        // linee continue lungo i due lati lunghi, appena dentro ai bordi
        if (!CenteredPlain)
        {
            res.Add(PL.OffsetProfile(guide, t => Math.Max(0.1, RefWidthAt(t) - 0.06), RefSign, WidthBreaks, 5));   // verso la carreggiata
            res.Add(PL.OffsetProfile(guide, _ => 0.06, RefSign, WidthBreaks, 5));                               // verso il marciapiede
        }
        else
        {
            res.Add(PL.OffsetProfile(guide, t => Math.Max(0.05, RefWidthAt(t) / 2 - 0.06), 1, WidthBreaks, 5));
            res.Add(PL.OffsetProfile(guide, t => Math.Max(0.05, RefWidthAt(t) / 2 - 0.06), -1, WidthBreaks, 5));
        }
        return res;
    }
    // ── alberi e rotatoria ──
    /// <summary>Albero e rotatoria si mettono con un punto (il centro); il loro contorno è un cerchio.</summary>
    public bool IsPoint => Type is ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria;
    public bool IsTree => Type is ElementType.Albero or ElementType.Arbusto or ElementType.FilareAlberi;
    /// <summary>Altezza massima di un arbusto (m).</summary>
    public const double ShrubMaxHeight = 1.2;
    /// <summary>Intersezione: le testate delle corsie che unisce (il contorno si ricalcola da loro).</summary>
    public List<JunctionLeg> Legs { get; set; } = new();
    public bool IsJunction => Legs.Count > 0;

    /// <summary>Copia dell'elemento con un altro identificativo (liste copiate, geometria da ricalcolare).</summary>
    public Element CloneAs(int id)
    {
        var c = (Element)MemberwiseClone();
        c.Id = id;
        c.Profile = Profile.Select(p => new WidthPoint { T = p.T, W = p.W }).ToList();
        c.Variators = Variators.Select(v => new SectionVariator { T1 = v.T1, T2 = v.T2, Delta = v.Delta, DivDelta = v.DivDelta }).ToList();
        c.SideSwitches = SideSwitches.Select(w => new SideSwitch { Id = w.Id, From = w.From, To = w.To }).ToList();
        c.LeftBounds = new(LeftBounds); c.RightBounds = new(RightBounds);
        c.Legs = Legs.Select(l => new JunctionLeg { El = l.El, End = l.End, X = l.X, Y = l.Y }).ToList();
        c.Inner = new(); c.Guide = new(); c.Outer = new(); c.Polygon = new(); c.Metrics = new();
        c.LabelCache = null; c.LabelKey = null; c._divCache = null;
        return c;
    }
    /// <summary>Aiuola: gli alberi dei livelli di base che ci cadono dentro restano (sì, se non indicato).</summary>
    public bool KeepTrees { get; set; } = true;
    /// <summary>Altezza degli alberi (m).</summary>
    public double TreeHeight { get; set; } = 8;
    /// <summary>Filare: distanza tra un albero e l'altro (m).</summary>
    public double TreeSpacing { get; set; } = 8;
    /// <summary>Rotatoria: raggio dell'isola centrale (m); il raggio esterno è la «larghezza».</summary>
    public double InnerRadius { get; set; } = 7;
    /// <summary>Centro (albero, rotatoria), calcolato con il contorno.</summary>
    public V2 Center;
    /// <summary>Raggio della chioma (alberi) o raggio esterno (rotatoria).</summary>
    public double Radius => IsTree ? Width / 2 : Width;
    public double IslandRadius => Math.Clamp(InnerRadius, 0, Math.Max(0, Width - 2.5));

    /// <summary>Posizioni degli alberi: il centro, oppure lungo la linea del filare, a distanze uguali (circa TreeSpacing), estremi compresi.</summary>
    public List<V2> TreePositions()
    {
        var res = new List<V2>();
        if (!IsTree || Error != null) return res;
        if (Type is ElementType.Albero or ElementType.Arbusto) { res.Add(Center); return res; }
        if (Guide.Count < 2) return res;
        double L = PL.Length(Guide);
        int n = Math.Max(1, (int)Math.Round(L / Math.Max(1, TreeSpacing)));
        for (int i = 0; i <= n; i++) res.Add(PL.PointAt(Guide, L * i / n));
        return res;
    }

    public bool HasBusMarkings => Type == ElementType.SostaBus && Mode == ElementMode.Offset && Error == null && RefLine.Count >= 2 && PL.Length(RefLine) >= 2;

    /// <summary>
    /// Sosta bus: segnaletica gialla (poligoni da dipingere): striscia continua verso la carreggiata e sulle due testate,
    /// zig-zag lungo il lato verso la carreggiata e la scritta BUS a metà, letta da chi arriva dall'inizio della linea.
    /// </summary>
    public List<NetTopologySuite.Geometries.Polygon> BusMarkings()
    {
        var res = new List<NetTopologySuite.Geometries.Polygon>();
        if (!HasBusMarkings) return res;
        var gf = new NetTopologySuite.Geometries.GeometryFactory();
        const double W = 0.12;
        double L = PL.Length(RefLine);
        // posizione trasversale: distanza d dalla linea verso l'elemento (0 = linea, w = bordo esterno)
        V2 At(double s, double d)
        {
            var P = PL.PointAt(RefLine, s); var n = PL.TangentAt(RefLine, s).LeftNormal; double w = RefWidthAt(s);
            return CenteredPlain ? P + n * (w / 2 - d) : P + n * (RefSign * d);
        }
        void Band(IReadOnlyList<V2> line)
        {
            if (line.Count < 2) return;
            var g = gf.CreateLineString(line.Select(q => new NetTopologySuite.Geometries.Coordinate(q.X, q.Y)).ToArray())
                      .Buffer(W / 2, new NetTopologySuite.Operation.Buffer.BufferParameters { EndCapStyle = NetTopologySuite.Operation.Buffer.EndCapStyle.Flat, JoinStyle = NetTopologySuite.Operation.Buffer.JoinStyle.Mitre });
            for (int i = 0; i < g.NumGeometries; i++) if (g.GetGeometryN(i) is NetTopologySuite.Geometries.Polygon p && p.Area > 1e-4) res.Add(p);
        }
        double Wd(double s) => CenteredPlain ? RefWidthAt(s) : RefWidthAt(s);
        // striscia continua verso la carreggiata (bordo esterno; con l'interasse il lato destro)
        var edge = new List<V2>();
        for (double s = 0; ; s = Math.Min(L, s + 0.5)) { edge.Add(At(s, Wd(s) - W / 2)); if (s >= L) break; }
        Band(edge);
        // testate
        Band(new List<V2> { At(W / 2, 0.05), At(W / 2, Wd(0) - W / 2) });
        Band(new List<V2> { At(L - W / 2, 0.05), At(L - W / 2, Wd(L) - W / 2) });
        // zig-zag: fascia larga 1 m (al massimo metà dell'elemento) lungo il lato verso la carreggiata, un dente ogni metro
        var zz = new List<V2>();
        bool hi = false;
        for (double s = W; ; s = Math.Min(L - W, s + 1.0))
        {
            double w = Wd(s), band = Math.Min(1.0, w * 0.45);
            zz.Add(At(s, hi ? w - band : w - W));
            hi = !hi;
            if (s >= L - W) break;
        }
        Band(zz);
        // scritta BUS al centro, nella parte verso il marciapiede; lettere alte fino a 1,6 m
        double wm = Wd(L / 2), free = wm - Math.Min(1.0, wm * 0.45) - 0.3;
        double H = Math.Min(1.6, L * 0.4), LW = 0.5, Gap = 0.16, total = 3 * LW + 2 * Gap;
        if (free > 0.6 && H > 0.5)
        {
            double k = Math.Min(1, free / total); LW *= k; Gap *= k; total *= k;
            double dc = 0.15 + free / 2;                       // centro della scritta, distanza dalla linea
            var C = At(L / 2, dc); var t = PL.TangentAt(RefLine, L / 2); var nl = t.LeftNormal;
            double x0 = -H / 2;
            NetTopologySuite.Geometries.Geometry? g = null;
            const string word = "BUS";
            for (int i = 0; i < word.Length; i++)
            {
                double yl = total / 2 - i * (LW + Gap);
                foreach (var (u0, v0, u1, v1) in RoadMarking.Letter(word[i]))
                {
                    var q = new[] { (x0 + v0 * H, yl - u1 * LW), (x0 + v1 * H, yl - u1 * LW), (x0 + v1 * H, yl - u0 * LW), (x0 + v0 * H, yl - u0 * LW), (x0 + v0 * H, yl - u1 * LW) }
                        .Select(a => { var w = C + t * a.Item1 + nl * a.Item2; return new NetTopologySuite.Geometries.Coordinate(w.X, w.Y); }).ToArray();
                    var r = gf.CreatePolygon(q);
                    g = g == null ? r : g.Union(r);
                }
            }
            if (g != null) for (int i = 0; i < g.NumGeometries; i++) if (g.GetGeometryN(i) is NetTopologySuite.Geometries.Polygon p && p.Area > 1e-4) res.Add(p);
        }
        return res;
    }

    /// <summary>
    /// Posti auto del parcheggio: gli stalli interi lungo la linea (lunghezza dello stallo, 5 m se non indicata);
    /// per un parcheggio disegnato come poligono, la superficie divisa per quella di uno stallo in linea (2,0 × lunghezza).
    /// </summary>
    public int StallCount
    {
        get
        {
            if (!IsParking || Error != null || Polygon.Count < 3) return 0;
            if (Type != ElementType.Parcheggio)
            {
                if (Mode != ElementMode.Polygon && Guide.Count >= 2) return Math.Max(0, StallLineStations().Count - 1);
                return (int)Math.Floor(Metrics.Area / (Math.Max(1.5, StallWidth) * 5.0));
            }
            double step = Math.Max(0.5, StallLength);
            var line = Guide.Count >= 2 ? Guide : Inner;
            if (Mode != ElementMode.Polygon && line.Count >= 2) return (int)Math.Floor((PL.Length(line) + 0.25) / step);
            return (int)Math.Floor(Metrics.Area / (2.0 * step));
        }
    }

    public DividerStyle DividerStyle { get; set; } = DividerStyle.Tratteggiata;

    /// <summary>Tipi che possono avere strisce di mezzeria.</summary>
    public static bool HasDividers(ElementType t) => t is ElementType.Carreggiata or ElementType.Corsia or ElementType.CorsiaDoppia
        or ElementType.Ciclabile or ElementType.CorsiaCiclabile;

    public bool SupportsDividers => HasDividers(Type) && Mode != ElementMode.Polygon;

    /// <summary>Strisce automatiche: mezzeria della carreggiata larga, della corsia doppia, della pista bidirezionale.</summary>
    public int AutoDividers => Type switch
    {
        ElementType.Carreggiata => Metrics.WMean >= 5.5 ? 1 : 0,
        ElementType.CorsiaDoppia => 1,
        ElementType.Ciclabile => 1,
        _ => 0
    };

    /// <summary>Pista ciclabile (bidirezionale o monodirezionale): frecce gialle per il verso di marcia.</summary>
    public bool IsBikeLane => Type is ElementType.Ciclabile or ElementType.CiclabileMono;
    public int EffectiveDividers => Type == ElementType.Ciclopedonale ? (Separated && Mode != ElementMode.Polygon ? 1 : 0)
        : Type == ElementType.Ciclabile ? (SupportsDividers ? 1 : 0)   // bidirezionale: sempre la mezzeria
        : !SupportsDividers ? 0 : Dividers >= 0 ? Dividers : AutoDividers;

    /// <summary>Le strisce di mezzeria: linee a k/(n+1) della larghezza, tra i due lati dell'elemento.</summary>
    // le strisce si ricalcolano solo se cambia la geometria (nuove liste Inner/Outer) o il numero
    List<List<V2>>? _divCache; int _divN = -1; object? _divIn, _divOut;
    /// <summary>Punto per l'etichetta sulla mappa, ricalcolato solo quando cambia il poligono.</summary>
    public V2? LabelCache; public object? LabelKey;

    public List<List<V2>> DividerLines()
    {
        int n = EffectiveDividers;
        if (_divCache != null && _divN == n && ReferenceEquals(_divIn, Inner) && ReferenceEquals(_divOut, Outer)) return _divCache;
        var res = new List<List<V2>>();
        _divCache = res; _divN = n; _divIn = Inner; _divOut = Outer;
        bool varDiv = Variators.Any(v => v.DivDelta != 0);
        if ((n <= 0 && !varDiv) || Error != null || Inner.Count < 2 || Outer.Count < 2) return res;
        double L = PL.Length(Inner);
        if (varDiv)
        {
            // il numero di linee cambia con i variatori: nel tratto del variatore le linee che restano si spostano per gradi;
            // quelle in più nascono alla fine del tratto, quelle in meno finiscono all'inizio
            double Lg = Guide.Count >= 2 ? PL.Length(Guide) : L;
            var vs = Variators.OrderBy(v => Math.Min(v.T1, v.T2)).ToList();
            double NEff(double t) => Math.Max(0, n + vs.Sum(v => v.DivDelta * v.Ramp(t)));
            int NLow(double t) => Math.Max(0, n + vs.Sum(v => v.Ramp(t) >= 1 - 1e-9 ? v.DivDelta : v.DivDelta < 0 && t >= Math.Min(v.T1, v.T2) ? v.DivDelta : 0));
            int maxN = Math.Max(n, Enumerable.Range(0, vs.Count + 1).Max(k => n + vs.Take(k).Sum(v => v.DivDelta)));
            var smp = new List<(V2 a, V2 b, double t)>();
            var stations = new SortedSet<double>();
            for (double s = 0; s < L; s += 1.0) stations.Add(s);
            stations.Add(L);
            foreach (var v in vs) for (int k = 0; k <= 8; k++) stations.Add(Math.Clamp((v.T1 + (v.T2 - v.T1) * k / 8.0) / Math.Max(1e-6, Lg) * L, 0, L));
            foreach (var s in stations) { var a = PL.PointAt(Inner, s); smp.Add((a, PL.Project(Outer, a).Point, s / Math.Max(1e-6, L) * Lg)); }
            for (int k = 1; k <= maxN; k++)
            {
                var run = new List<V2>();
                foreach (var (a, b, t) in smp)
                {
                    if (k <= NLow(t)) run.Add(a + (b - a) * (k / (NEff(t) + 1)));
                    else if (run.Count > 0) { if (run.Count >= 2) res.Add(PL.Simplify(PL.Dedup(run), 0.02)); run = new List<V2>(); }
                }
                if (run.Count >= 2) res.Add(PL.Simplify(PL.Dedup(run), 0.02));
            }
            return res;
        }
        var samples = new List<(V2 a, V2 b)>();
        for (double s = 0; ; s += 1.0)
        {
            bool last = s >= L; if (last) s = L;
            var a = PL.PointAt(Inner, s);
            samples.Add((a, PL.Project(Outer, a).Point));
            if (last) break;
        }
        for (int k = 1; k <= n; k++)
        {
            double f = k / (double)(n + 1);
            res.Add(PL.Simplify(PL.Dedup(samples.Select(x => x.a + (x.b - x.a) * f).ToList()), 0.02));
        }
        return res;
    }
    public double Width { get; set; } = 1.5;
    /// <summary>Rientranze e sporgenze del bordo di aggancio più piccole di questo valore (m) non vengono riportate sul bordo esterno.</summary>
    public double Smooth { get; set; } = 0;
    public List<WidthPoint> Profile { get; set; } = new();
    public EdgeRef? Other { get; set; }
    /// <summary>
    /// Riempimento dall'interasse: bordi a cui si allinea l'elemento a sinistra e a destra della linea. Ogni lato si allarga
    /// fino al bordo più vicino tra quelli scelti (dove non ne trova, metà larghezza).
    /// </summary>
    public List<EdgeRef> LeftBounds { get; set; } = new();
    public List<EdgeRef> RightBounds { get; set; } = new();
    /// <summary>«Due bordi»: l'elemento sta tra due linee disegnate per lui (Base = linea a destra, Other = linea a sinistra).</summary>
    public bool TwoLines { get; set; }
    public bool IsBounded => Mode == ElementMode.Offset && Centered && (LeftBounds.Count > 0 || RightBounds.Count > 0);

    // Geometria calcolata
    public List<V2> Inner = new();
    /// <summary>Linea guida regolarizzata su cui si calcola l'offset (le progressive del profilo si misurano qui).</summary>
    public List<V2> Guide = new();
    public List<V2> Outer = new();
    public List<V2> Polygon = new();
    public Metrics Metrics = new();
    public string? Error;

    /// <summary>Variatori di sezione lungo la linea (larghezza che cambia gradualmente tra due punti).</summary>
    public List<SectionVariator> Variators { get; set; } = new();

    /// <summary>Progressive in cui la larghezza cambia andamento (punti del profilo e capi dei variatori).</summary>
    public IEnumerable<double> WidthBreaks => Profile.Select(x => x.T).Concat(Variators.SelectMany(v => new[] { v.T1, v.T2 }));

    /// <summary>Cambi di lato lungo la linea (solo corsie e carreggiate a tracciato su un bordo).</summary>
    public List<SideSwitch> SideSwitches { get; set; } = new();
    public bool CanSwitchSide => Mode == ElementMode.Offset && !Centered && Type is ElementType.Corsia or ElementType.Carreggiata or ElementType.CorsiaDoppia;
    public bool HasSideSwitches => CanSwitchSide && SideSwitches.Count > 0;

    /// <summary>Lato dell'elemento alla progressiva t: +1 a sinistra della linea, −1 a destra; nei raccordi passa per gradi dall'uno all'altro.</summary>
    public double SideAt(double t)
    {
        double v = Side;
        if (!HasSideSwitches) return v;
        foreach (var w in SideSwitches.OrderBy(x => Math.Min(x.From, x.To)))
        {
            double a = Math.Min(w.From, w.To), b = Math.Max(Math.Max(w.From, w.To), a + 0.01);
            if (t <= a) return v;
            if (t < b) return v * (1 - 2 * (t - a) / (b - a));
            v = -v;
        }
        return v;
    }
    /// <summary>Distanze (con segno, + a sinistra della linea) dei due lati dell'elemento alla progressiva t.</summary>
    public double LoAt(double t, double? w = null) => (SideAt(t) - 1) / 2 * (w ?? WidthAt(t));
    public double HiAt(double t, double? w = null) => (SideAt(t) + 1) / 2 * (w ?? WidthAt(t));
    /// <summary>Lato «Outer» (bordo esterno) e lato «Inner» (sulla linea) alla progressiva t, come distanze con segno dalla guida.</summary>
    public double OuterOffset(double t, double? w = null) => Centered ? WidthAt(t) / 2 : Side > 0 ? HiAt(t, w) : LoAt(t, w);
    public double InnerOffset(double t, double? w = null) => Centered ? -WidthAt(t) / 2 : Side > 0 ? LoAt(t, w) : HiAt(t, w);
    /// <summary>Lato che sta sulla linea alla progressiva t (0 dove l'elemento le è appoggiato) e lato opposto.</summary>
    public (double anchor, double far) BandAt(double t, double? w = null)
    {
        double v = SideAt(t), lo = LoAt(t, w), hi = HiAt(t, w);
        return v >= 0 ? (lo, hi) : (hi, lo);
    }

    /// <summary>Interasse: progressiva sulla guida del punto p, direzione della vertebra (bisettrice delle normali) e allungamento sullo spigolo.</summary>
    public (double t, V2 m, double k) Miter(V2 p)
    {
        double L = PL.Length(Guide), t = PL.Project(Guide, p).Station;
        var n1 = PL.TangentAt(Guide, Math.Max(0, t - 0.02)).LeftNormal;
        var n2 = PL.TangentAt(Guide, Math.Min(L, t + 0.02)).LeftNormal;
        var m = n1 + n2; m = m.Len < 1e-6 ? n1 : m * (1 / m.Len);
        double c = V2.Dot(m, n1);
        return (t, m, c < 0.34 ? 3 : 1 / c);
    }

    public double WidthAt(double t)
    {
        double w = BaseWidthAt(t);
        foreach (var v in Variators) w += v.Delta * v.Ramp(t);
        return Math.Max(0.05, w);
    }

    public double BaseWidthAt(double t)
    {
        if (Profile.Count == 0) return Width;
        if (t <= Profile[0].T) return Profile[0].W;
        for (int i = 1; i < Profile.Count; i++)
        {
            var a = Profile[i - 1]; var b = Profile[i];
            if (t <= b.T)
            {
                double d = b.T - a.T;
                return d < 1e-9 ? b.W : a.W + (b.W - a.W) * (t - a.T) / d;
            }
        }
        return Profile[^1].W;
    }

    /// <summary>Linea di mezzo dell'elemento (per la striscia tra le due corsie della corsia doppia).</summary>
    public List<V2> MidLine()
    {
        if (Mode == ElementMode.Fill)
        {
            if (Inner.Count < 2 || Outer.Count < 2) return new();
            double L = PL.Length(Inner);
            var res = new List<V2>();
            for (double s = 0; ; s += 1.0)
            {
                bool last = s >= L; if (last) s = L;
                var p = PL.PointAt(Inner, s);
                res.Add((p + PL.Project(Outer, p).Point) * 0.5);
                if (last) break;
            }
            return PL.Simplify(PL.Dedup(res), 0.03);
        }
        if (Mode == ElementMode.Polygon || Guide.Count < 2) return new();
        if (Centered) return new List<V2>(Guide);
        if (HasSideSwitches && Inner.Count >= 2 && Outer.Count >= 2)
        {
            double Li = PL.Length(Inner);
            var mid = new List<V2>();
            for (double t = 0; ; t += 1.0)
            {
                bool last = t >= Li; if (last) t = Li;
                var p = PL.PointAt(Inner, t);
                mid.Add((p + PL.Project(Outer, p).Point) * 0.5);
                if (last) break;
            }
            return PL.Simplify(PL.Dedup(mid), 0.03);
        }
        return PL.OffsetProfile(Guide, t => WidthAt(t) / 2, Side, WidthBreaks, 5);
    }

    public double MaxProfileWidth => (Profile.Count == 0 ? Width : Math.Max(Width, Profile.Max(p => p.W))) + Variators.Sum(v => Math.Max(0, v.Delta));

    /// <summary>Tipi che si possono scegliere, in ordine alfabetico (la corsia doppia non c'è più: è una carreggiata con una mezzeria).</summary>
    public static readonly ElementType[] Choosable = Enum.GetValues<ElementType>()
        .Where(t => t is not (ElementType.CorsiaDoppia or ElementType.Indefinito))
        .OrderBy(TypeLabel, StringComparer.Create(new System.Globalization.CultureInfo("it-IT"), true)).ToArray();

    /// <summary>Larghezza minima suggerita (m), dalle norme italiane (DM 557/1999 per le piste ciclabili, DM 5/11/2001 per
    /// le corsie, DM 236/1989 per i marciapiedi accessibili); null dove non ha senso.</summary>
    public static double? MinWidth(ElementType t) => t switch
    {
        ElementType.Ciclabile => 2.50,
        ElementType.CiclabileMono => 1.50,
        ElementType.CorsiaCiclabile => 1.50,
        ElementType.Ciclopedonale => 2.50,
        ElementType.Marciapiede => 1.50,
        ElementType.Corsia => 2.75,
        ElementType.Carreggiata => 5.50,
        ElementType.Parcheggio => 2.00,
        ElementType.ParcheggioPettine => 5.00,
        ElementType.ParcheggioLisca => 4.80,
        ElementType.SostaBus => 3.00,
        _ => null
    };

    public static string TypeLabel(ElementType t) => t switch
    {
        ElementType.Marciapiede => "Marciapiede",
        ElementType.Ciclabile => "Pista ciclabile bidirezionale",
        ElementType.CiclabileMono => "Pista ciclabile monodirezionale",
        ElementType.Carreggiata => "Carreggiata",
        ElementType.Corsia => "Corsia",
        ElementType.Parcheggio => "Parcheggio filare",
        ElementType.ParcheggioPettine => "Parcheggio a pettine",
        ElementType.ParcheggioLisca => "Parcheggio a lisca",
        ElementType.Aiuola => "Aiuola / verde",
        ElementType.Ciclopedonale => "Ciclopedonale",
        ElementType.Separatore => "Striscia gialla",
        ElementType.CorsiaCiclabile => "Corsia ciclabile",
        ElementType.CorsiaDoppia => "Corsia doppia",
        ElementType.SostaBus => "Sosta bus",
        ElementType.Albero => "Albero",
        ElementType.Arbusto => "Arbusto",
        ElementType.FilareAlberi => "Filare di alberi",
        ElementType.Rotatoria => "Rotatoria",
        ElementType.Intersezione => "Intersezione",
        ElementType.Indefinito => "Indefinito",
        _ => t.ToString()
    };

    public static double DefaultWidth(ElementType t) => t switch
    {
        ElementType.Marciapiede => 1.50,
        ElementType.Ciclabile => 2.50,        // larghezza minima della pista bidirezionale (DM 557/1999)
        ElementType.CiclabileMono => 1.50,    // larghezza minima della pista monodirezionale
        ElementType.Carreggiata => 6.00,
        ElementType.Corsia => 3.00,
        ElementType.Parcheggio => 2.00,
        ElementType.ParcheggioPettine => 5.00,
        ElementType.ParcheggioLisca => 5.30,
        ElementType.Aiuola => 1.00,
        ElementType.Ciclopedonale => 3.00,
        ElementType.Separatore => 0.50,
        ElementType.CorsiaCiclabile => 1.50,
        ElementType.CorsiaDoppia => 6.00,
        ElementType.SostaBus => 3.00,
        ElementType.Albero or ElementType.FilareAlberi => 6.00,   // diametro della chioma
        ElementType.Arbusto => 1.50,
        ElementType.Rotatoria => 14.00,                           // raggio esterno
        _ => 1.5
    };
}

/// <summary>Nota sulla mappa: un tratto a mano libera (penna) o un testo. Spessore e dimensione del testo in pixel sullo schermo.</summary>
public class Annotation
{
    public bool IsText { get; set; }
    public List<V2> Pts { get; set; } = new();
    public string Color { get; set; } = "#E53935";
    public double Size { get; set; } = 3;
    public string Text { get; set; } = "";
}

public class Project
{
    /// <summary>Disegni a mano libera e note di testo sulla mappa.</summary>
    public List<Annotation> Annotations { get; } = new();
    /// <summary>Linee di riferimento: quelle disegnate per ogni elemento (bordo o interasse) e i bordi strada dei progetti precedenti.</summary>
    public List<RoadEdge> Edges { get; } = new();

    /// <summary>I due bordi strada del vecchio flusso (prove automatiche e progetti precedenti).</summary>
    public void EnsureLegacyEdges()
    {
        if (FindEdge(0) == null) Edges.Add(new RoadEdge { Id = 0, Name = "Bordo sinistro" });
        if (FindEdge(1) == null) Edges.Add(new RoadEdge { Id = 1, Name = "Bordo destro" });
    }
    public List<Element> Elements { get; } = new();
    public int NextId { get; set; } = 1;
    /// <summary>Rotazione della vista sulla mappa (gradi, antioraria): si salva nel progetto.</summary>
    public double ViewRotation { get; set; }
    /// <summary>Fotoinserimenti del progetto.</summary>
    public List<PhotoInsertRef> Photos { get; } = new();
    /// <summary>Sezioni stradali disegnate sulla mappa.</summary>
    public List<CrossSection> Sections { get; } = new();
    /// <summary>Segnaletica orizzontale posata sulla mappa (stop e frecce).</summary>
    public List<RoadMarking> Markings { get; } = new();
    /// <summary>Passi carrai con la loro area di manovra.</summary>
    public List<Driveway> Driveways { get; } = new();
    /// <summary>Manovre di un mezzo lungo un tracciato, con il loro ingombro.</summary>
    public List<Maneuver> Maneuvers { get; } = new();
    /// <summary>Blocchi di elementi.</summary>
    public List<ElementGroup> Groups { get; } = new();

    /// <summary>L'elemento è visibile (fuori da ogni blocco o in un blocco visibile). Gli elementi nascosti restano nel
    /// progetto (gli altri possono appoggiarsi a loro) ma non si vedono, non si selezionano e non vanno nelle esportazioni.</summary>
    /// <summary>Solo per le esportazioni (PDF): si vede soltanto questo gruppo (0 = solo gli elementi senza gruppo).</summary>
    public int? OnlyGroup;
    /// <summary>Con OnlyGroup: si vedono anche gli elementi senza gruppo (la base comune, per i fotoinserimenti).</summary>
    public bool OnlyGroupWithBase;
    /// <summary>Tipi spenti con «Filtra elementi» (solo per la sessione, non si salvano).</summary>
    public HashSet<ElementType> HiddenTypes { get; } = new();
    public bool IsShown(Element e) => !HiddenTypes.Contains(e.Type) && IsShownByGroup(e);
    bool IsShownByGroup(Element e) => OnlyGroup is { } og ? e.Group == og || OnlyGroupWithBase && e.Group == 0 : e.Group == 0 || Groups.FirstOrDefault(g => g.Id == e.Group) is not { Visible: false };
    public IEnumerable<Element> Shown => Elements.Where(IsShown);
    /// <summary>La linea è visibile (non appartiene a un elemento nascosto).</summary>
    public bool IsShown(RoadEdge ed) => ed.Owner < 0 || Find(ed.Owner) is not { } o || IsShown(o);
    public string NewGroupName()
    {
        int n = Groups.Count + 1;
        while (Groups.Any(g => g.Name == $"Gruppo {n}")) n++;
        return $"Gruppo {n}";
    }

    static readonly GeometryFactory Gf = new();

    public Element? Find(int id) => Elements.FirstOrDefault(e => e.Id == id);

    public RoadEdge? FindEdge(int id) => Edges.FirstOrDefault(e => e.Id == id);

    /// <summary>Nuovo bordo strada (oltre a sinistro e destro: spartitraffico, isole, rientranze, altra via…).</summary>
    public RoadEdge AddEdge(string? name = null)
    {
        int id = Edges.Count == 0 ? 0 : Edges.Max(e => e.Id) + 1;
        int n = Edges.Count + 1;
        while (Edges.Any(e => e.Name == $"Bordo {n}")) n++;
        var e = new RoadEdge { Id = id, Name = string.IsNullOrWhiteSpace(name) ? $"Bordo {n}" : name.Trim() };
        Edges.Add(e);
        return e;
    }

    /// <summary>Elementi agganciati direttamente a un bordo strada.</summary>
    public List<Element> UsersOfEdge(int id) => Elements.Where(e =>
        (e.Base.Kind == EdgeKind.Road && e.Base.Id == id) || (e.Other is { Kind: EdgeKind.Road } o && o.Id == id)
        || e.LeftBounds.Concat(e.RightBounds).Any(b => b.Kind == EdgeKind.Road && b.Id == id)).ToList();

    public List<V2>? GetEdge(EdgeRef r)
    {
        switch (r.Kind)
        {
            case EdgeKind.Road:
                var e = Edges.FirstOrDefault(x => x.Id == r.Id);
                return e is { Points.Count: >= 2 } ? e.Points : null;
            case EdgeKind.Outer:
                var o = Find(r.Id);
                return o is { Error: null, Outer.Count: >= 2 } ? o.Outer : null;
            case EdgeKind.Inner:
                var i = Find(r.Id);
                return i is { Error: null, Inner.Count: >= 2 } ? i.Inner : null;
        }
        return null;
    }

    public string EdgeName(EdgeRef r) => r.Kind switch
    {
        EdgeKind.Road => Edges.FirstOrDefault(x => x.Id == r.Id)?.Name ?? "?",
        EdgeKind.Outer => "bordo esterno di " + (Find(r.Id)?.Name ?? "?"),
        EdgeKind.Inner => "bordo interno di " + (Find(r.Id)?.Name ?? "?"),
        _ => "?"
    };

    public bool DependsOn(Element e, int id) =>
        (e.Base.Kind != EdgeKind.Road && e.Base.Id == id) ||
        (e.Other is { } o && o.Kind != EdgeKind.Road && o.Id == id) ||
        e.LeftBounds.Concat(e.RightBounds).Any(b => b.Kind != EdgeKind.Road && b.Id == id);

    public string NewName(ElementType t)
    {
        int n = Elements.Count(e => e.Type == t) + 1;
        string name;
        do { name = $"{Element.TypeLabel(t)} {n++}"; } while (Elements.Any(e => e.Name == name));
        return name;
    }

    /// <summary>Ricalcola tutti gli elementi nell'ordine di creazione (gli agganci puntano sempre a elementi precedenti).</summary>
    public void Regenerate()
    {
        // i bordi agganciati agli elementi seguono le loro modifiche, e gli elementi agganciati a quei bordi si ricalcolano
        for (int pass = 0; pass < 4; pass++)
        {
            // le intersezioni dopo gli altri: leggono le testate delle corsie già ricalcolate
            foreach (var e in Elements) if (!e.IsJunction) Build(e);
            foreach (var e in Elements) if (e.IsJunction) Build(e);
            if (!UpdateLinkedEdges()) break;
        }
        // filare: la superficie è quella delle chiome
        foreach (var e in Elements.Where(x => x.Type == ElementType.FilareAlberi && x.Error == null))
            e.Metrics.Area = e.TreePositions().Count * Math.PI * e.Radius * e.Radius;
        ComputeOverlaps();
    }

    /// <summary>Parti in cui un elemento sconfina dentro un altro (in rosso sulla mappa). Non contano la carreggiata, la rotatoria,
    /// l'intersezione (contengono corsie e parcheggi) e gli alberi; i bordi che si toccano appena non sono sconfinamenti.</summary>
    public List<List<V2>> Overlaps { get; } = new();
    /// <summary>Le coppie di elementi che si sovrappongono (per l'elenco e i test).</summary>
    public List<(Element A, Element B, double Area)> OverlapPairs { get; } = new();

    void ComputeOverlaps()
    {
        Overlaps.Clear(); OverlapPairs.Clear();
        var gf = NetTopologySuite.NtsGeometryServices.Instance.CreateGeometryFactory();
        var items = new List<(Element e, NetTopologySuite.Geometries.Geometry g)>();
        foreach (var e in Elements)
        {
            if (e.Error != null || e.Polygon.Count < 3 || e.IsTree || !IsShown(e)
                || e.Type is ElementType.Carreggiata or ElementType.Rotatoria or ElementType.Intersezione) continue;
            try
            {
                var cs = e.Polygon.Select(v => new Coordinate(v.X, v.Y)).ToList();
                if (!cs[0].Equals2D(cs[^1])) cs.Add(cs[0]);
                if (cs.Count < 4) continue;
                NetTopologySuite.Geometries.Geometry g = gf.CreatePolygon(cs.ToArray());
                if (!g.IsValid) g = g.Buffer(0);
                if (!g.IsEmpty) items.Add((e, g));
            }
            catch { }
        }
        for (int i = 0; i < items.Count; i++)
            for (int j = i + 1; j < items.Count; j++)
            {
                var (a, b) = (items[i].g, items[j].g);
                if (!a.EnvelopeInternal.Intersects(b.EnvelopeInternal)) continue;
                try
                {
                    var x = a.Intersection(b);
                    if (x.IsEmpty || x.Area < 0.05) continue;
                    // un velo largo pochi centimetri lungo un bordo comune non è uno sconfinamento: conta se da qualche parte supera i 20 cm
                    bool any = false;
                    for (int k = 0; k < x.NumGeometries; k++)
                        if (x.GetGeometryN(k) is NetTopologySuite.Geometries.Polygon pg && pg.Area >= 0.05 && !pg.Buffer(-0.1).IsEmpty)
                        {
                            Overlaps.Add(pg.ExteriorRing.Coordinates.Select(c => new V2(c.X, c.Y)).ToList());
                            any = true;
                        }
                    if (any) OverlapPairs.Add((items[i].e, items[j].e, x.Area));
                }
                catch { }
            }
    }

    /// <summary>L'elemento dipende (direttamente o tramite altri elementi) dal bordo strada edgeId?</summary>
    public bool ElementDependsOnEdge(Element e, int edgeId, int depth = 0)
    {
        if (depth > 50) return true;
        foreach (var r in new[] { (EdgeRef?)e.Base, e.Other }.Concat(e.LeftBounds.Select(x => (EdgeRef?)x)).Concat(e.RightBounds.Select(x => (EdgeRef?)x)))
        {
            if (r is not { } rr) continue;
            if (rr.Kind == EdgeKind.Road)
            {
                if (rr.Id == edgeId) return true;
                if (FindEdge(rr.Id) is { Anchors: { } an } && an.Any(a => a.El >= 0 && Find(a.El) is { } src && ElementDependsOnEdge(src, edgeId, depth + 1))) return true;
            }
            else if (Find(rr.Id) is { } src2 && ElementDependsOnEdge(src2, edgeId, depth + 1)) return true;
        }
        return false;
    }

    /// <summary>Posizione attuale di un punto agganciato: sul bordo esterno, alla progressiva S della linea guida.</summary>
    /// <summary>Contorno dell'elemento su cui stanno i punti agganciati: 1 = Outer, -1 = Inner.</summary>
    public static List<V2> SideLine(Element e, int sd) => sd < 0 ? e.Inner : e.Outer;

    /// <summary>Distanza (con segno, verso la normale sinistra della guida) del contorno sd dalla guida.</summary>
    static double SideOffset(Element e, int sd, double s) =>
        e.Centered ? (sd > 0 ? -1 : 1) * e.WidthAt(s) / 2 : (sd > 0 ? e.OuterOffset(s) : e.InnerOffset(s));

    public static V2? AnchorPoint(Element e, double s, int sd = 1)
    {
        var line = SideLine(e, sd);
        if (e.Error != null || e.Mode != ElementMode.Offset || e.Guide.Count < 2 || line.Count < 2) return null;
        var g = e.Guide;
        s = Math.Clamp(s, 0, PL.Length(g));
        double w = SideOffset(e, sd, s);
        // su uno spigolo della linea guida il punto agganciato è lo spigolo del bordo esterno (lungo la bisettrice);
        // se la linea è chiusa anche il punto di chiusura è uno spigolo
        bool closed = g.Count >= 4 && V2.Dist(g[0], g[^1]) < 1e-6;
        double L = PL.Length(g);
        if (closed && (s < 0.02 || s > L - 0.02)) s = 0;
        double acc = 0;
        for (int i = closed ? 0 : 1; i + 1 < g.Count; i++)
        {
            if (i > 0) acc += V2.Dist(g[i - 1], g[i]);
            if (Math.Abs(acc - s) > 0.02) continue;
            var prevA = i > 0 ? g[i - 1] : g[^2];
            var n1 = (g[i] - prevA).Norm().LeftNormal; var n2 = (g[i + 1] - g[i]).Norm().LeftNormal;
            var bis = n1 + n2; double bl = Math.Sqrt(V2.Dot(bis, bis));
            if (bl < 1e-6) break;
            bis = bis * (1 / bl);
            double c = Math.Max(0.2, V2.Dot(bis, n1));
            return PL.Project(line, g[i] + bis * (w / c)).Point;
        }
        var target = PL.PointAt(g, s) + PL.TangentAt(g, s).LeftNormal * w;
        return PL.Project(line, target).Point;
    }

    /// <summary>Tratto del bordo esterno tra due punti (il più breve, se il bordo è chiuso), senza gli estremi.</summary>
    static List<V2> OuterPath(Element e, V2 a, V2 b, int sd = 1)
    {
        var o = SideLine(e, sd); double L = PL.Length(o);
        double sa = PL.Project(o, a).Station, sb = PL.Project(o, b).Station;
        bool closed = V2.Dist(o[0], o[^1]) < 0.05;
        List<V2> path;
        if (!closed || Math.Abs(sb - sa) <= L / 2) path = PL.Sub(o, Math.Min(sa, sb), Math.Max(sa, sb));
        else
        {
            // passa per il punto di chiusura
            double lo = Math.Min(sa, sb), hi = Math.Max(sa, sb);
            var p1 = PL.Sub(o, hi, L); var p2 = PL.Sub(o, 0, lo);
            path = p1.Concat(p2.Skip(1)).ToList();
            if (sa < sb) path.Reverse();
            return path.Count > 2 ? path.Skip(1).Take(path.Count - 2).ToList() : new();
        }
        if (sa > sb) path.Reverse();
        return path.Count > 2 ? path.Skip(1).Take(path.Count - 2).ToList() : new();
    }

    /// <summary>
    /// Punti del bordo esterno di e da aggiungere dopo p perché il tratto dritto p→q non attraversi l'elemento:
    /// si avanza lungo il contorno (nel verso più corto) finché da lì q si vede senza passare dentro.
    /// </summary>
    List<V2> WrapAround(Element? e, V2 p, V2 q, int sd = 1)
    {
        var res = new List<V2>();
        if (e is not { Error: null, Mode: ElementMode.Offset } || SideLine(e, sd).Count < 2) return res;
        var poly = ToNts(e.Polygon);
        if (poly == null || !poly.IsValid) return res;
        var inside = poly.Buffer(-0.02);
        bool Cuts(V2 a, V2 b) => V2.Dist(a, b) > 0.05 && inside.Intersects(Gf.CreateLineString(new[] { new Coordinate(a.X, a.Y), new Coordinate(b.X, b.Y) }));
        if (!Cuts(p, q)) return res;
        var o = SideLine(e, sd); bool closed = V2.Dist(o[0], o[^1]) < 0.05;
        var pr = PL.Project(o, p);
        var cum = PL.Cumulative(o); double L = cum[^1];
        foreach (int dir in new[] { 1, -1 })
        {
            var path = new List<V2>();
            double s = pr.Station;
            // vertici del contorno in quel verso, al massimo mezzo giro
            var order = Enumerable.Range(0, o.Count - (closed ? 1 : 0))
                .Select(i => (i, d: dir > 0 ? (cum[i] - s + (closed ? L : 0)) % (closed ? L : double.MaxValue) : (s - cum[i] + (closed ? L : 0)) % (closed ? L : double.MaxValue)))
                .Where(x => x.d > 1e-6 && x.d < (closed ? L / 2 : L)).OrderBy(x => x.d).Select(x => o[x.i]);
            foreach (var v in order)
            {
                path.Add(v);
                if (!Cuts(v, q)) return path;
                if (path.Count > 12) break;
            }
        }
        return res;
    }

    /// <summary>
    /// Tratto curvo dolce dal punto i−1 al punto i: parte nella direzione del tratto precedente e arriva in quella del
    /// tratto successivo (così la giunzione delle due vertebre non ha spigoli); i tratti prima e dopo restano come sono.
    /// Senza punti punti prima o dopo, da quella parte la direzione è quella della corda.
    /// </summary>
    static IEnumerable<V2> SmoothSeg(List<EdgeAnchor> an, int i, V2 p0, V2 p3)
    {
        var chord = p3 - p0; double d = chord.Len;
        if (d < 1e-6) yield break;
        var c = chord * (1 / d);
        V2 t0 = c, t1 = c;
        if (i >= 2) { var v = p0 - new V2(an[i - 2].X, an[i - 2].Y); if (v.Len > 1e-6) t0 = v * (1 / v.Len); }
        if (i + 1 < an.Count) { var v = new V2(an[i + 1].X, an[i + 1].Y) - p3; if (v.Len > 1e-6) t1 = v * (1 / v.Len); }
        double h = d * 0.38;
        var p1 = p0 + t0 * h; var p2 = p3 - t1 * h;
        const int K = 24;
        for (int k = 1; k < K; k++)
        {
            double t = k / (double)K, u = 1 - t;
            yield return p0 * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + p3 * (t * t * t);
        }
    }

    /// <summary>Tratto di Bézier cubica da a a b (senza il punto di partenza; con quello d'arrivo se addEnd).</summary>
    static IEnumerable<V2> BezierSeg(EdgeAnchor a, EdgeAnchor b, bool addEnd)
    {
        var p0 = new V2(a.X, a.Y); var p3 = new V2(b.X, b.Y);
        var p1 = a.Curve ? p0 + new V2(a.Hx, a.Hy) : p0;
        var p2 = b.Curve ? p3 - new V2(b.Hx, b.Hy) : p3;
        const int K = 24;
        for (int k = 1; k <= (addEnd ? K : K - 1); k++)
        {
            double t = k / (double)K, u = 1 - t;
            yield return p0 * (u * u * u) + p1 * (3 * u * u * t) + p2 * (3 * u * t * t) + p3 * (t * t * t);
        }
    }

    /// <summary>Ricalcola i bordi agganciati; true se almeno uno è cambiato.</summary>
    public bool UpdateLinkedEdges()
    {
        bool changed = false;
        foreach (var edge in Edges)
        {
            if (edge.Anchors is not { Count: >= 2 } an) continue;
            var pts = new List<V2>();
            V2? prev = null; V2? prevSide = null;
            var ownC = edge.Owner >= 0 && Find(edge.Owner) is { Mode: ElementMode.Offset, Centered: true } oc && oc.Guide.Count >= 2 ? oc : null;
            for (int i = 0; i < an.Count; i++)
            {
                var a = an[i];
                var el = a.El >= 0 ? Find(a.El) : null;
                var p = el != null && AnchorPoint(el, a.S, a.Sd) is { } q ? q : new V2(a.X, a.Y);
                V2? side = a.Vs != 0 ? (el == null ? new V2(a.Fx, a.Fy) : p) : null;
                // vertebra agganciata con un nodo di bordo: il punto dell'interasse sta a metà larghezza dal nodo
                if (a.Vs != 0 && edge.Owner >= 0 && Find(edge.Owner) is { Mode: ElementMode.Offset, Centered: true } own && own.Guide.Count >= 2)
                {
                    if (el == null) p = new V2(a.Fx, a.Fy);   // agganciato alla mappa: il nodo resta lì
                    var (vt, vm, vk) = own.Miter(new V2(a.X, a.Y));
                    p -= vm * (a.Vs * own.WidthAt(vt) / 2 * vk);
                }
                a.X = p.X; a.Y = p.Y;
                if (i > 0 && (an[i - 1].Curve || a.Curve) && !an[i - 1].Follow)
                {
                    // tratto curvo (Bézier) verso un punto in curva o da un punto in curva
                    pts.AddRange(BezierSeg(an[i - 1], a, false));
                }
                else if (i > 0 && an[i - 1].SmoothNext && prev is { } sp0)
                    pts.AddRange(SmoothSeg(an, i, sp0, p));
                else if (i > 0 && ownC != null && an[i - 1] is { Follow: true } fa && fa.Vs != 0 && fa.Vs == a.Vs && fa.El == a.El && fa.Sd == a.Sd
                         && el is { Error: null } && prevSide is { } q0 && side is { } q1)
                {
                    // «segui»: tra due nodi di bordo agganciati allo stesso bordo, il bordo dell'elemento segue quello dell'altro
                    // (spigoli e curve compresi); l'interasse sta a metà larghezza, verso l'interno
                    var path = new List<V2> { q0 }; path.AddRange(OuterPath(el, q0, q1, a.Sd)); path.Add(q1);
                    path = PL.Dedup(path);
                    if (path.Count > 2)
                    {
                        double w0 = ownC.WidthAt(ownC.Miter(new V2(an[i - 1].X, an[i - 1].Y)).t) / 2, w1 = ownC.WidthAt(ownC.Miter(new V2(a.X, a.Y)).t) / 2;
                        double Lp = PL.Length(path);
                        var ax = PL.OffsetProfile(path, s => w0 + (w1 - w0) * (Lp > 1e-9 ? s / Lp : 0), -a.Vs, Array.Empty<double>(), Math.Max(5, 4 * Math.Max(w0, w1)));
                        if (ax.Count > 2) pts.AddRange(ax.Skip(1).Take(ax.Count - 2));
                    }
                }
                else if (i > 0 && ownC != null && an[i - 1] is { Follow: true, El: < 0, Bg: { } bg } fb && fb.Vs != 0 && fb.Vs == a.Vs && a.El < 0
                         && prevSide is { } g0 && side is { } g1)
                {
                    // «segui» su una linea dello sfondo: il bordo passa per i suoi vertici tra i due nodi
                    var path = new List<V2> { g0 };
                    for (int k = 0; k + 1 < bg.Count; k += 2) path.Add(new V2(bg[k], bg[k + 1]));
                    path.Add(g1); path = PL.Dedup(path);
                    if (path.Count > 2)
                    {
                        double w0 = ownC.WidthAt(ownC.Miter(new V2(an[i - 1].X, an[i - 1].Y)).t) / 2, w1 = ownC.WidthAt(ownC.Miter(new V2(a.X, a.Y)).t) / 2;
                        double Lp = PL.Length(path);
                        var ax = PL.OffsetProfile(path, s => w0 + (w1 - w0) * (Lp > 1e-9 ? s / Lp : 0), -a.Vs, Array.Empty<double>(), Math.Max(5, 4 * Math.Max(w0, w1)));
                        if (ax.Count > 2) pts.AddRange(ax.Skip(1).Take(ax.Count - 2));
                    }
                }
                else if (i > 0 && an[i - 1] is { Follow: true, Vs: 0 } pa && pa.El == a.El && a.Vs == 0 && el is { Error: null } && prev is { } pp)
                    pts.AddRange(OuterPath(el, pp, p, a.Sd));
                else if (i > 0 && prev is { } pp2)
                {
                    // tratto dritto verso il punto successivo: se allargando l'elemento lo spigolo è cresciuto e il
                    // tratto lo taglierebbe, il bordo gira attorno allo spigolo seguendo il contorno
                    // (le vertebre agganciate con un nodo di bordo vanno dritte: il giro attorno vale per i punti dell'interasse)
                    bool vert = an[i - 1].Vs != 0 || a.Vs != 0;
                    var from = an[i - 1].El >= 0 && !vert ? Find(an[i - 1].El) : null;
                    var wrapA = WrapAround(from, pp2, p, an[i - 1].Sd);
                    var startB = wrapA.Count > 0 ? wrapA[^1] : pp2;
                    var wrapB = WrapAround(vert ? null : el, p, startB, a.Sd);
                    wrapB.Reverse();
                    pts.AddRange(wrapA); pts.AddRange(wrapB);
                }
                pts.Add(p); prev = p; prevSide = side;
            }
            // poligono: tratto di chiusura curvo
            if (an.Count >= 3 && (an[^1].Curve || an[0].Curve) && !an[^1].Follow && edge.Owner >= 0 && Find(edge.Owner) is { Mode: ElementMode.Polygon })
                pts.AddRange(BezierSeg(an[^1], an[0], false));
            pts = PL.Dedup(pts);
            if (pts.Count >= 2 && (pts.Count != edge.Points.Count || pts.Zip(edge.Points).Any(z => V2.Dist(z.First, z.Second) > 1e-4)))
            {
                edge.Points = pts; changed = true;
            }
        }
        return changed;
    }

    /// <summary>
    /// Interasse con le larghezze sulle vertebre: per ogni vertice della linea il nodo sinistro e quello destro sulla
    /// bisettrice (a metà larghezza, allungata sullo spigolo); tra un vertice e l'altro i bordi sono dritti. Nei punti del
    /// profilo e dei variatori che cadono dentro un tratto si aggiunge un vertice dei bordi (lì cambia la pendenza).
    /// </summary>
    static (List<V2> left, List<V2> right) VertebraSides(Element e, List<V2> guide)
    {
        double L = PL.Length(guide);
        var vs = new List<double>(); double acc = 0; vs.Add(0);
        for (int i = 1; i < guide.Count; i++) { acc += V2.Dist(guide[i - 1], guide[i]); vs.Add(acc); }
        var extra = e.Profile.Select(p => p.T).Concat(e.WidthBreaks).Where(t => t > 0.01 && t < L - 0.01 && vs.All(v => Math.Abs(v - t) > 0.01));
        var st = vs.Select(v => (t: v, vertex: true)).Concat(extra.Distinct().Select(t => (t, vertex: false))).OrderBy(x => x.t).ToList();
        var left = new List<V2>(); var right = new List<V2>();
        foreach (var (t, vertex) in st)
        {
            var g = PL.PointAt(guide, t);
            V2 m; double k = 1;
            if (vertex)
            {
                var n1 = PL.TangentAt(guide, Math.Max(0, t - 0.02)).LeftNormal;
                var n2 = PL.TangentAt(guide, Math.Min(L, t + 0.02)).LeftNormal;
                m = n1 + n2; m = m.Len < 1e-6 ? n1 : m * (1 / m.Len);
                double c = V2.Dot(m, n1); k = c < 0.34 ? 3 : 1 / c;
            }
            else m = PL.TangentAt(guide, t).LeftNormal;
            double hw = e.WidthAt(t) / 2 * k;
            left.Add(g + m * hw); right.Add(g - m * hw);
        }
        return (PL.Dedup(left), PL.Dedup(right));
    }

    public void Build(Element e)
    {
        e.Error = null; e.Inner = new(); e.Guide = new(); e.Outer = new(); e.Polygon = new(); e.Metrics = new();
        if (e.IsJunction)
        {
            // intersezione: le testate delle corsie unite da raccordi curvi
            var jr = Junction.Ring(this, e, out var jerr);
            if (jr == null) { e.Error = jerr; return; }
            var jc = new List<V2>(jr) { jr[0] };
            e.Inner = jc; e.Outer = jc; e.Guide = jc; e.Polygon = jr;
            var jm = new Metrics { Length = PL.Length(jc) };
            var jp = ToNts(jr);
            if (jp != null) { try { jm.Area = jp.IsValid ? jp.Area : jp.Buffer(0).Area; } catch { jm.Area = Math.Abs(PL.RingArea(jr)); } }
            e.Metrics = jm;
            return;
        }
        if (e.IsPoint && e.Mode == ElementMode.Polygon)
        {
            // albero e rotatoria: il primo punto della linea è il centro, il contorno è un cerchio
            if (e.Base.Kind != EdgeKind.Road || FindEdge(e.Base.Id) is not { Points.Count: >= 1 } pedge) { e.Error = "Il centro non esiste più"; return; }
            var c = pedge.Points[0]; e.Center = c;
            double R = Math.Max(0.2, e.Radius);
            int nseg = e.Type == ElementType.Rotatoria ? 72 : 24;
            var circ = new List<V2>();
            for (int i = 0; i < nseg; i++) { double a = 2 * Math.PI * i / nseg; circ.Add(c + new V2(Math.Cos(a), Math.Sin(a)) * R); }
            var cl = new List<V2>(circ) { circ[0] };
            e.Inner = cl; e.Outer = cl; e.Guide = cl; e.Polygon = circ;
            double ri = e.Type == ElementType.Rotatoria ? e.IslandRadius : 0;
            e.Metrics = new Metrics
            {
                Length = e.Type == ElementType.Rotatoria ? 2 * Math.PI * R : 0,
                Area = Math.PI * (R * R - ri * ri),
                WMin = e.Type == ElementType.Rotatoria ? R - ri : 2 * R, WMax = e.Type == ElementType.Rotatoria ? R - ri : 2 * R, WMean = e.Type == ElementType.Rotatoria ? R - ri : 2 * R
            };
            return;
        }
        var baseLine = GetEdge(e.Base);
        if (baseLine == null) { e.Error = e.Mode == ElementMode.Polygon ? "Il contorno del poligono non esiste più" : "Il bordo di aggancio non esiste più"; return; }
        if (e.Mode == ElementMode.Polygon)
        {
            // poligono: la linea disegnata è il contorno, chiuso sempre
            var ring = PL.Dedup(baseLine);
            if (ring.Count >= 2 && V2.Dist(ring[0], ring[^1]) < 1e-6) ring.RemoveAt(ring.Count - 1);
            if (ring.Count < 3) { e.Error = "Il poligono ha bisogno di almeno tre punti"; return; }
            var closedRing = new List<V2>(ring) { ring[0] };
            e.Inner = closedRing; e.Outer = closedRing; e.Guide = closedRing;
            e.Polygon = ring;
            var pm = new Metrics { Length = PL.Length(closedRing) };
            var pp = ToNts(ring);
            if (pp != null) { try { pm.Area = pp.IsValid ? pp.Area : pp.Buffer(0).Area; } catch { pm.Area = Math.Abs(PL.RingArea(ring)); } }
            e.Metrics = pm;
            return;
        }
        double L = PL.Length(baseLine);
        double s0 = Math.Clamp(Math.Min(e.Start, e.End), 0, L);
        double s1 = e.ToEnd ? L : Math.Clamp(Math.Max(e.Start, e.End), 0, L);
        if (s1 - s0 < 0.05) { e.Error = "Il tratto selezionato è troppo corto"; return; }
        var b = PL.Dedup(PL.Sub(baseLine, s0, s1));
        // linea condivisa percorsa al contrario (inizio e fine invertiti); per il riempimento si inverte più sotto
        if (e.Reverse && e.Mode == ElementMode.Offset) b.Reverse();

        if (e.Mode == ElementMode.Offset && e.Centered)
        {
            // interasse: metà larghezza da ciascun lato; Inner = lato sinistro, Outer = lato destro
            var guide = PL.Simplify(b, e.Smooth);
            if (e.IsBounded)
            {
                var (bl, br) = BoundedSides(e, guide);
                if (bl.Count < 2 || br.Count < 2) { e.Error = "Non trovo i bordi a cui allinearsi"; return; }
                e.Inner = bl; e.Guide = guide; e.Outer = br;
            }
            else
            {
            double maxLoop = Math.Max(5, 2 * e.MaxProfileWidth);
            if (e.Profile.Count > 0)
            {
                // larghezze sulle vertebre: i bordi passano esattamente per i nodi delle vertebre, con tratti dritti tra l'una e l'altra
                var (left, right) = VertebraSides(e, guide);
                e.Inner = left; e.Guide = guide; e.Outer = right;
            }
            else
            {
            var left = PL.OffsetProfile(guide, t => e.WidthAt(t) / 2, 1, e.WidthBreaks, maxLoop);
            var right = PL.OffsetProfile(guide, t => e.WidthAt(t) / 2, -1, e.WidthBreaks, maxLoop);
            e.Inner = left; e.Guide = guide; e.Outer = right;
            }
            }
        }
        else if (e.Mode == ElementMode.Offset && e.HasSideSwitches)
        {
            // cambio di lato: fuori dai raccordi i due lati sono paralleli alla linea (da una parte o dall'altra); nei raccordi
            // si collegano con tratti dritti, così il raccordo non si attorciglia anche se la linea fa angoli stretti
            var guide = PL.Simplify(b, e.Smooth);
            double Lg = PL.Length(guide), maxLoop = Math.Max(5, 4 * e.MaxProfileWidth);
            var cuts = e.SideSwitches.Select(w => (a: Math.Clamp(Math.Min(w.From, w.To), 0, Lg), b: Math.Clamp(Math.Max(w.From, w.To), 0, Lg)))
                .OrderBy(x => x.a).ToList();
            var lo = new List<V2>(); var hi = new List<V2>();
            double from = 0;
            foreach (var c in cuts.Append((a: Lg, b: Lg)))
            {
                double to = Math.Max(from, c.a);
                if (to - from >= 0.05)
                {
                    var part = PL.Dedup(PL.Sub(guide, from, to));
                    if (part.Count >= 2)
                    {
                        double f0 = from;
                        var brk = e.WidthBreaks.Where(t => t > f0 && t < to).Select(t => t - f0);
                        lo.AddRange(PL.OffsetProfile(part, t => e.LoAt(f0 + Math.Min(t, to - f0 - 1e-6) + 1e-6), 1, brk, maxLoop));
                        hi.AddRange(PL.OffsetProfile(part, t => e.HiAt(f0 + Math.Min(t, to - f0 - 1e-6) + 1e-6), 1, brk, maxLoop));
                    }
                }
                from = Math.Max(from, c.b);
            }
            lo = PL.Despike(PL.Dedup(lo)); hi = PL.Despike(PL.Dedup(hi));
            if (lo.Count < 2 || hi.Count < 2) { e.Error = "I cambi di lato coprono tutto l'elemento"; return; }
            e.Guide = guide;
            if (e.Side > 0) { e.Inner = lo; e.Outer = hi; } else { e.Inner = hi; e.Outer = lo; }
        }
        else if (e.Mode == ElementMode.Offset)
        {
            var guide = PL.Simplify(b, e.Smooth);
            var outer = PL.OffsetProfile(guide, e.WidthAt, e.Side, e.WidthBreaks,
                Math.Max(5, 4 * e.MaxProfileWidth));
            e.Inner = b; e.Guide = guide; e.Outer = outer;
        }
        else
        {
            var other = e.Other is { } oref ? GetEdge(oref) : null;
            if (other == null) { e.Error = "Il secondo bordo non esiste più"; return; }
            if (e.TwoLines)
            {
                // due linee disegnate: si usano intere, la seconda girata nello stesso verso della prima
                var o2 = PL.Dedup(other);
                if (o2.Count < 2) { e.Error = "La linea a sinistra è troppo corta"; return; }
                if (V2.Dist(b[0], o2[0]) + V2.Dist(b[^1], o2[^1]) > V2.Dist(b[0], o2[^1]) + V2.Dist(b[^1], o2[0])) o2.Reverse();
                if (e.Reverse) { b.Reverse(); o2.Reverse(); }
                e.Inner = b; e.Guide = b; e.Outer = o2;
                var tp = new List<V2>(b); for (int i = o2.Count - 1; i >= 0; i--) tp.Add(o2[i]);
                e.Polygon = PL.Dedup(tp);
                ComputeMetrics(e);
                return;
            }
            double pa0 = PL.Project(other, b[0]).Station;
            double pa1 = PL.Project(other, b[^1]).Station;
            var bsub = PL.Dedup(PL.Sub(other, pa0, pa1));
            if (bsub.Count < 2 || PL.Length(bsub) < 0.05) { e.Error = "I due bordi non si affacciano nel tratto scelto"; return; }
            if (e.Reverse) { b.Reverse(); bsub.Reverse(); }
            e.Inner = b; e.Guide = b; e.Outer = bsub;
        }

        var poly = new List<V2>(e.Inner);
        for (int i = e.Outer.Count - 1; i >= 0; i--) poly.Add(e.Outer[i]);
        e.Polygon = PL.Dedup(poly);
        ComputeMetrics(e);
    }

    /// <summary>
    /// Lati di un riempimento dall'interasse: lungo la linea, ogni 25 cm, si cerca in perpendicolare il bordo scelto più
    /// vicino a sinistra e a destra (entro 60 m). Dove non c'è, quel lato sta a metà larghezza; un salto improvviso
    /// (bordo che finisce) prende la misura dei punti vicini.
    /// </summary>
    (List<V2> left, List<V2> right) BoundedSides(Element e, List<V2> g)
    {
        var L = e.LeftBounds.Select(GetEdge).Where(x => x is { Count: >= 2 }).Cast<List<V2>>().ToList();
        var R = e.RightBounds.Select(GetEdge).Where(x => x is { Count: >= 2 }).Cast<List<V2>>().ToList();
        const double Max = 60, Step = 0.25;
        double half = Math.Max(0.1, e.Width / 2);
        double? Hit(List<List<V2>> lines, V2 p, V2 d)
        {
            double best = double.MaxValue;
            foreach (var line in lines)
                for (int i = 0; i + 1 < line.Count; i++)
                {
                    var a = line[i]; var b = line[i + 1]; var s = b - a;
                    double den = d.X * s.Y - d.Y * s.X;
                    if (Math.Abs(den) < 1e-12) continue;
                    var w = a - p;
                    double t = (w.X * s.Y - w.Y * s.X) / den, u = (w.X * d.Y - w.Y * d.X) / den;
                    if (t > 0.02 && t < Max && u >= -1e-9 && u <= 1 + 1e-9 && t < best) best = t;
                }
            return best < double.MaxValue ? best : null;
        }
        // campioni lungo la guida, con i vertici (normale = bisettrice)
        var samples = new List<(V2 p, V2 n)>();
        for (int i = 0; i + 1 < g.Count; i++)
        {
            var a = g[i]; var b = g[i + 1]; double len = V2.Dist(a, b);
            if (len < 1e-9) continue;
            var n = (b - a).Norm().LeftNormal;
            if (i > 0)
            {
                var n0 = (g[i] - g[i - 1]).Norm().LeftNormal; var bis = (n0 + n).Norm();
                samples.Add((a, bis.Len > 0.5 ? bis : n));
            }
            else samples.Add((a, n));
            int k = Math.Max(1, (int)Math.Ceiling(len / Step));
            for (int j = 1; j < k; j++) samples.Add((a + (b - a) * (j / (double)k), n));
        }
        samples.Add((g[^1], (g[^1] - g[^2]).Norm().LeftNormal));
        double[] dl = samples.Select(x => L.Count == 0 ? half : Hit(L, x.p, x.n) ?? double.NaN).ToArray();
        double[] dr = samples.Select(x => R.Count == 0 ? half : Hit(R, x.p, x.n * -1) ?? double.NaN).ToArray();
        void Fill(double[] d)
        {
            // dove non c'è il bordo: la misura dei campioni vicini (o metà larghezza se manca del tutto)
            int first = Array.FindIndex(d, x => !double.IsNaN(x));
            if (first < 0) { for (int i = 0; i < d.Length; i++) d[i] = half; return; }
            for (int i = 0; i < first; i++) d[i] = d[first];
            for (int i = first + 1; i < d.Length; i++) if (double.IsNaN(d[i])) d[i] = d[i - 1];
        }
        Fill(dl); Fill(dr);
        var left = new List<V2>(); var right = new List<V2>();
        for (int i = 0; i < samples.Count; i++)
        {
            left.Add(samples[i].p + samples[i].n * dl[i]);
            right.Add(samples[i].p - samples[i].n * dr[i]);
        }
        return (PL.Simplify(PL.Dedup(left), 0.01), PL.Simplify(PL.Dedup(right), 0.01));
    }

    public static Polygon? ToNts(List<V2> ring)
    {
        if (ring.Count < 3) return null;
        // elemento tutto attorno a un edificio: il contorno è «anello interno chiuso + anello esterno chiuso»;
        // diventa un poligono con il buco (l'edificio), così le operazioni geometriche sono corrette
        for (int k = 3; k < ring.Count - 3; k++)
        {
            if (V2.Dist(ring[k], ring[0]) > 1e-3) continue;
            var a = ring.Take(k + 1).ToList(); var b = ring.Skip(k + 1).ToList();
            if (b.Count < 4 || V2.Dist(b[0], b[^1]) > 1e-3) break;
            LinearRing R(List<V2> l)
            {
                var cs = l.Select(p => new Coordinate(p.X, p.Y)).ToList();
                cs[^1] = cs[0].Copy();   // chiusura esatta
                return Gf.CreateLinearRing(cs.ToArray());
            }
            try
            {
                var ra = R(a); var rb = R(b);
                double aa = Math.Abs(PL.RingArea(a)), ab = Math.Abs(PL.RingArea(b));
                var poly = aa >= ab ? Gf.CreatePolygon(ra, new[] { rb }) : Gf.CreatePolygon(rb, new[] { ra });
                if (poly.IsValid) return poly;
                if (Environment.GetEnvironmentVariable("CICLOCAD_DEBUG_NTS") == "1")
                    Console.WriteLine("      foro non valido: " + new NetTopologySuite.Operation.Valid.IsValidOp(poly).ValidationError);
            }
            catch { }
            break;
        }
        var c = ring.Select(p => new Coordinate(p.X, p.Y)).ToList();
        c.Add(c[0]);
        try { return Gf.CreatePolygon(c.ToArray()); } catch { return null; }
    }

    static void ComputeMetrics(Element e)
    {
        var m = new Metrics();
        double lin = PL.Length(e.Inner), lout = PL.Length(e.Outer);
        m.Length = e.Mode == ElementMode.Offset ? (e.Centered ? PL.Length(e.Guide) : lin) : (lin + lout) / 2;

        var poly = ToNts(e.Polygon);
        if (poly != null)
        {
            try { m.Area = poly.IsValid ? poly.Area : poly.Buffer(0).Area; }
            catch { m.Area = Math.Abs(PL.RingArea(e.Polygon)); }
        }

        double step = Math.Max(0.1, lin / 4000.0);
        double min = double.MaxValue, max = 0, sum = 0; int n = 0;
        for (double s = 0; ; s += step)
        {
            bool last = s >= lin;
            if (last) s = lin;
            var P = PL.PointAt(e.Inner, s);
            var pr = PL.Project(e.Outer, P);
            bool atEnd = pr.Station < 1e-6 || pr.Station > lout - 1e-6;
            bool atOwnEnd = s < 1e-6 || last;
            if (!(e.Mode == ElementMode.Fill && atEnd && !atOwnEnd))
            {
                min = Math.Min(min, pr.Distance); max = Math.Max(max, pr.Distance);
                sum += pr.Distance; n++;
            }
            if (last) break;
        }
        if (n > 0) { m.WMin = min; m.WMax = max; m.WMean = sum / n; }
        e.Metrics = m;
    }
}
