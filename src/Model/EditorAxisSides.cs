using CicloCAD.Geometry;

namespace CicloCAD.Model;

/// <summary>
/// Modifica della linea di un elemento a interasse: ogni punto chiave ha una «vertebra» con tre nodi, il punto
/// dell'interasse e due nodi sui bordi (sinistro e destro).
/// - Trascinando un nodo di bordo col tasto sinistro la vertebra si sposta tutta, con la sua larghezza. Se il nodo si
///   aggancia a un elemento diventa il nodo di aggancio della vertebra (uno solo dei tre lo è; all'inizio l'interasse).
/// - Con Ctrl (⌘) premuto si cambia la larghezza: quel bordo si sposta, l'altro resta fermo, l'interasse va a metà.
/// Spostando i punti le larghezze restano attaccate ai loro punti.
/// </summary>
public partial class Editor
{
    /// <summary>Elemento a interasse di cui si sta modificando la linea (con i nodi sui bordi), o null.</summary>
    public Element? AxisEditElement =>
        Mode == Mode.EditLine && EditEdgeId2 < 0 && EditEdge is { Owner: >= 0 } ed && Project.Find(ed.Owner) is
            { Mode: ElementMode.Offset, Centered: true, IsBounded: false, Error: null } e && e.Guide.Count >= 2 && e.SideSwitches.Count == 0 ? e : null;

    /// <summary>Per ogni punto chiave: i nodi sul bordo sinistro e su quello destro.</summary>
    public List<(int i, V2 left, V2 right)> AxisSideNodes() => AxisVertebrae().Select(v => (v.i, v.left, v.right)).ToList();

    /// <summary>Vertebre: punto chiave, nodi sui bordi e nodo di aggancio (0 interasse, ±1 bordo; agganciato = a un elemento).</summary>
    public List<(int i, V2 left, V2 right, int vs, bool attached)> AxisVertebrae()
    {
        var res = new List<(int, V2, V2, int, bool)>();
        if (AxisEditElement is not { } e || EditEdge?.Anchors is not { } an) return res;
        for (int i = 0; i < an.Count; i++)
        {
            if (an[i].Auto) continue;
            var (t, m, k) = e.Miter(new V2(an[i].X, an[i].Y));
            var g = PL.PointAt(e.Guide, t); double hw = e.WidthAt(t) / 2 * k;
            res.Add((i, g + m * hw, g - m * hw, an[i].Vs, an[i].El >= 0 || an[i].Vs != 0));
        }
        return res;
    }

    /// <summary>Nodo di bordo sotto il punto: indice del punto chiave e lato (+1 sinistro, −1 destro).</summary>
    public (int i, int sd)? HitAxisSide(V2 w, double tol)
    {
        (int, int)? best = null; double bd = tol;
        foreach (var (i, l, r) in AxisSideNodes())
        {
            double dl = V2.Dist(l, w), dr = V2.Dist(r, w);
            if (dl < bd) { bd = dl; best = (i, 1); }
            if (dr < bd) { bd = dr; best = (i, -1); }
        }
        return best;
    }

    /// <summary>Nodo di bordo trascinato: (punto chiave, lato).</summary>
    public (int i, int sd)? AxisSideSel;
    V2 _axisFixed; double _axisK = 1;
    /// <summary>Aggancio della vertebra all'inizio del trascinamento.</summary>
    (int El, double S, int Sd, int Vs, bool Fixed, double Fx, double Fy) _axisStartLink;
    /// <summary>Trascinamento con Ctrl: cambia la larghezza della vertebra (altrimenti la sposta tutta).</summary>
    public bool AxisWidthMode;

    public void StartAxisSide(int i, int sd, bool widthMode = false)
    {
        AxisWidthMode = widthMode;
        if (EditEdge?.Anchors is { } an0 && i >= 0 && i < an0.Count) _axisStartLink = (an0[i].El, an0[i].S, an0[i].Sd, an0[i].Vs, an0[i].Vs != 0 && an0[i].El < 0, an0[i].Fx, an0[i].Fy);
        if (AxisEditElement is not { } e || EditEdge?.Anchors is not { } an || i < 0 || i >= an.Count) return;
        var (t, m, k) = e.Miter(new V2(an[i].X, an[i].Y));
        _axisFixed = PL.PointAt(e.Guide, t) - m * (sd * e.WidthAt(t) / 2 * k);   // il bordo opposto resta fermo
        _axisK = k;
        AxisSideSel = (i, sd); EditSel = i;
        NotifyRedraw();
    }

    /// <summary>Progressive dei punti chiave sulla guida dell'elemento.</summary>
    List<double> KeyStations(Element e) =>
        EditEdge?.Anchors?.Where(a => !a.Auto).Select(a => PL.Project(e.Guide, new V2(a.X, a.Y)).Station).ToList() ?? new();

    /// <summary>
    /// Dopo lo spostamento dei punti chiave: i punti del profilo delle larghezze restano nella stessa posizione rispetto ai
    /// punti chiave vicini (le progressive si riportano in proporzione tra un punto chiave e l'altro).
    /// </summary>
    static void RemapProfile(Element e, List<double> o, List<double> n)
    {
        if (e.Profile.Count == 0 || o.Count != n.Count || o.Count < 2) return;
        for (int j = 1; j < o.Count; j++) if (o[j] < o[j - 1] - 1e-6 || n[j] < n[j - 1] - 1e-6) return;   // linea che torna indietro: si lascia com'è
        double Map(double T)
        {
            if (T <= o[0]) return Math.Max(0, n[0] - (o[0] - T));
            if (T >= o[^1]) return n[^1] + (T - o[^1]);
            for (int j = 1; j < o.Count; j++)
                if (T <= o[j])
                {
                    double d = o[j] - o[j - 1], f = d < 1e-9 ? 0 : (T - o[j - 1]) / d;
                    return n[j - 1] + f * (n[j] - n[j - 1]);
                }
            return T;
        }
        foreach (var p in e.Profile) p.T = Math.Round(Map(p.T), 4);
        e.Profile.Sort((a, b) => a.T.CompareTo(b.T));
    }

    public void MoveAxisSide(V2 w, double tol, bool final)
    {
        if (AxisSideSel is not { } sel || AxisEditElement is not { } e || EditEdge?.Anchors is not { } an || sel.i >= an.Count) return;
        var sn = FindSnap(w, tol);
        var b = sn?.P ?? w;
        if (!AxisWidthMode) { MoveVertebra(e, an, sel, b, sn != null, final); return; }
        var axis = (b + _axisFixed) * 0.5;
        double width = Math.Clamp(V2.Dist(b, _axisFixed) / _axisK, 0.1, 100);
        // larghezze attaccate ai punti chiave: la prima volta il profilo prende un punto per ogni punto chiave
        if (e.Profile.Count == 0)
            foreach (var t0 in KeyStations(e)) e.Profile.Add(new WidthPoint { T = t0, W = e.Width });
        var old = an[sel.i];
        int ki = an.Take(sel.i).Count(a => !a.Auto);
        // il punto dell'interasse e la larghezza si correggono qualche volta: spostando il punto cambia l'angolo dello spigolo
        for (int it = 0; it < 4; it++)
        {
            var kb = KeyStations(e);
            an[sel.i] = new EdgeAnchor { X = axis.X, Y = axis.Y, Curve = old.Curve, Hx = old.Hx, Hy = old.Hy, Sw = old.Sw, SmoothNext = old.SmoothNext, Follow = old.Follow };
            ApplyLineEdit();
            var ka = KeyStations(e);
            RemapProfile(e, kb, ka);
            double t = ka[ki];
            double baseW = Math.Max(0.05, width - (e.WidthAt(t) - e.BaseWidthAt(t)));   // i variatori restano in più
            int pi = e.Profile.FindIndex(p => Math.Abs(p.T - t) < 0.05);
            if (pi >= 0) { e.Profile[pi].T = t; e.Profile[pi].W = Math.Round(baseW, 3); }
            else { e.Profile.Add(new WidthPoint { T = t, W = Math.Round(baseW, 3) }); e.Profile.Sort((x, y) => x.T.CompareTo(y.T)); }
            Project.Regenerate();
            var (_, m, k) = e.Miter(axis);
            var g = PL.PointAt(e.Guide, t); double hw = e.WidthAt(t) / 2 * k;
            V2 moved = g + m * (sel.sd * hw), fixedNow = g - m * (sel.sd * hw);
            V2 eM = b - moved, eF = _axisFixed - fixedNow;
            // il bordo opposto resta esattamente fermo; quello trascinato segue il mouse lungo la perpendicolare alla linea
            if (eF.Len < 0.003 && Math.Abs(V2.Dot(eM, m)) < 0.003) break;
            axis = axis + eF;
            width = Math.Clamp(V2.Dot(b - _axisFixed, m) * sel.sd / k, 0.1, 100);
        }
        if (final)
        {
            // aggancio: il bordo spostato se si aggancia a un elemento; altrimenti resta quello del bordo fermo, se c'era
            var cur = an[sel.i];
            if (SideHost(b, sel.sd, e) is { } hn) { cur.El = hn.El; cur.S = hn.S; cur.Sd = hn.Sd; cur.Vs = sel.sd; }
            else if (sn != null) { cur.El = -1; cur.Vs = sel.sd; cur.Fx = b.X; cur.Fy = b.Y; AutoFollowBg(an, sel.i); }   // agganciato a una linea della mappa
            else if (_axisStartLink is { } sl && sl.Vs == -sel.sd && (sl.El >= 0 || sl.Fixed))
            { cur.El = sl.El; cur.S = sl.S; cur.Sd = sl.Sd; cur.Vs = sl.Vs; cur.Fx = sl.Fx; cur.Fy = sl.Fy; }
            if (cur.El >= 0) AutoFollow(an, sel.i);
            AttachKeep(e);
        }
        Project.Regenerate();
        Message = $"Bordo {(sel.sd > 0 ? "sinistro" : "destro")} spostato: larghezza {width:0.00} m in quel punto.";
        if (final) { AxisSideSel = null; NotifyAll(); } else NotifyRedraw();
    }

    /// <summary>Elemento su cui cade il nodo di bordo (per agganciarlo), escluso l'elemento stesso.</summary>
    (int El, double S, int Sd)? SideHost(V2 p, int sd, Element self)
    {
        if (!SnapOn || EditEdge is not { } edge) return null;
        if (OuterHost(p, edge.Id) is not { } h || h.e.Id == self.Id) return null;
        return (h.e.Id, PL.Project(h.e.Guide, p).Station, h.sd);
    }

    /// <summary>Dopo aver cambiato un aggancio: la linea si ricalcola, le larghezze restano ai loro punti.</summary>
    void AttachKeep(Element e)
    {
        var kb = KeyStations(e);
        ApplyLineEdit();
        RemapProfile(e, kb, KeyStations(e));
    }

    /// <summary>Tasto sinistro su un nodo di bordo: la vertebra si sposta tutta, con la sua larghezza.</summary>
    void MoveVertebra(Element e, List<EdgeAnchor> an, (int i, int sd) sel, V2 b, bool snapped, bool final)
    {
        var old = an[sel.i];
        var axis = new V2(old.X, old.Y);
        for (int it = 0; it < 4; it++)
        {
            var (t, m, k) = e.Miter(axis);
            var target = b - m * (sel.sd * e.WidthAt(t) / 2 * k);
            if (it > 0 && V2.Dist(target, axis) < 0.002) break;
            axis = target;
            var kb = KeyStations(e);
            an[sel.i] = new EdgeAnchor { X = axis.X, Y = axis.Y, Curve = old.Curve, Hx = old.Hx, Hy = old.Hy, Sw = old.Sw, SmoothNext = old.SmoothNext, Follow = old.Follow };
            ApplyLineEdit();
            RemapProfile(e, kb, KeyStations(e));
            Project.Regenerate();
        }
        string msg = "Vertebra spostata (larghezza invariata).";
        if (final)
        {
            if (SideHost(b, sel.sd, e) is { } h)
            {
                var cur = an[sel.i]; cur.El = h.El; cur.S = h.S; cur.Sd = h.Sd; cur.Vs = sel.sd;
                AutoFollow(an, sel.i);
                AttachKeep(e); Project.Regenerate();
                msg = $"Il nodo {(sel.sd > 0 ? "sinistro" : "destro")} è agganciato a {Project.Find(h.El)?.Name}: ora è il nodo di aggancio di questa vertebra.";
            }
            else if (snapped)
            {
                // agganciato a una linea della mappa (muro, marciapiede…): il nodo resta lì anche cambiando la larghezza
                var cur = an[sel.i]; cur.El = -1; cur.Vs = sel.sd; cur.Fx = b.X; cur.Fy = b.Y;
                AutoFollowBg(an, sel.i);
                AttachKeep(e); Project.Regenerate();
                msg = $"Il nodo {(sel.sd > 0 ? "sinistro" : "destro")} è agganciato alla mappa: ora è il nodo di aggancio di questa vertebra.";
            }
        }
        Message = msg;
        if (final) { AxisSideSel = null; NotifyAll(); } else NotifyRedraw();
    }

    /// <summary>
    /// Interasse disegnato da un bordo: «Inverti bordo di aggancio». L'elemento resta dov'è; il bordo di riferimento passa
    /// dall'altra parte e le vertebre agganciate col nodo di quel lato si agganciano al nodo opposto, fermo dov'è.
    /// </summary>
    void InvertAxisRef(Element e)
    {
        if (e.RefSide == 0 || OwnEdge(e.Base, e)?.Anchors is not { } an) return;
        int rs = e.RefSide;
        foreach (var a in an)
        {
            if (a.Auto || a.Vs != rs) continue;
            var (t, m, k) = e.Miter(new V2(a.X, a.Y));
            var g = PL.PointAt(e.Guide, t);
            var other = g - m * (rs * e.WidthAt(t) / 2 * k);
            a.Vs = -rs; a.El = -1; a.Fx = other.X; a.Fy = other.Y;
        }
        e.RefSide = -rs;
        Project.Regenerate();
        Message = $"{e.Name}: il bordo di riferimento ora è quello {(e.RefSide > 0 ? "sinistro" : "destro")}; l'elemento non si è spostato.";
        NotifyAll();
    }

    // ───────────── «Prosegui tracciato»: dal punto dell'interasse o da un nodo di bordo della prima o dell'ultima vertebra ─────────────

    /// <summary>Dopo «Prosegui tracciato»: si sceglie il punto da cui proseguire.</summary>
    public bool ExtendPicking;
    /// <summary>Da dove si prosegue: 0 = interasse, ±1 = bordo sinistro o destro (i nuovi punti sono punti di quel bordo).</summary>
    public int ExtendSide;

    /// <summary>Scelta del punto da cui proseguire limitata a un capo (−1 inizio, 1 fine; 0 entrambi).</summary>
    public int ExtendPickEnd;

    /// <summary>Clic sulla freccia di un capo: si illuminano i nodi della vertebra di quel capo (se c'è un solo punto si parte subito).</summary>
    public void StartExtendPickEnd(int end)
    {
        if (Mode != Mode.EditLine || EditIsPolygon) return;
        EditExtend = 0; ExtendSide = 0; EditSel = -1; ExtendPicking = true; ExtendPickEnd = end;
        var c = ExtendCandidates();
        if (c.Count == 1) { PickExtendFrom(c[0].p, 1); return; }
        Message = $"Clic sul nodo da cui proseguire {(end > 0 ? "dalla fine" : "dall'inizio")}: interasse, bordo sinistro o bordo destro. Un clic altrove annulla.";
        NotifyAll();
    }

    public void StartExtendPick()
    {
        if (Mode != Mode.EditLine || EditIsPolygon) return;
        EditExtend = 0; ExtendSide = 0; EditSel = -1; ExtendPicking = true; ExtendPickEnd = 0;
        Message = AxisEditElement != null
            ? "Clic sul punto da cui proseguire: un nodo della prima o dell'ultima vertebra (interasse, bordo sinistro o bordo destro)."
            : "Clic sul primo o sull'ultimo punto della linea, da dove proseguire.";
        NotifyAll();
    }

    /// <summary>Punti da cui si può proseguire: capo (−1 inizio, 1 fine), lato (0 interasse, ±1 bordo) e posizione.</summary>
    public List<(int end, int sd, V2 p)> ExtendCandidates()
    {
        var res = new List<(int, int, V2)>();
        if (EditEdge?.Anchors is not { Count: > 0 } an) return res;
        int first = an.FindIndex(a => !a.Auto), last = an.FindLastIndex(a => !a.Auto);
        if (first < 0) return res;
        res.Add((-1, 0, new V2(an[first].X, an[first].Y)));
        res.Add((1, 0, new V2(an[last].X, an[last].Y)));
        if (ExtendPicking && ExtendPickEnd != 0) res.RemoveAll(c => c.Item1 != ExtendPickEnd);
        if (AxisEditElement != null)
            foreach (var v in AxisVertebrae())
            {
                if (v.i == first && !(ExtendPicking && ExtendPickEnd > 0)) { res.Add((-1, 1, v.left)); res.Add((-1, -1, v.right)); }
                if (v.i == last && !(ExtendPicking && ExtendPickEnd < 0)) { res.Add((1, 1, v.left)); res.Add((1, -1, v.right)); }
            }
        return res;
    }

    public bool PickExtendFrom(V2 w, double tol)
    {
        if (!ExtendPicking) return false;
        (int end, int sd, V2 p)? best = null; double bd = Math.Max(tol, 0.01) * 1.5;
        foreach (var c in ExtendCandidates()) { double d = V2.Dist(c.p, w); if (d < bd) { bd = d; best = c; } }
        // un clic altrove: si torna alla modifica della linea
        if (best is not { } b) { ExtendPicking = false; ExtendPickEnd = 0; Message = "Modifica la linea."; NotifyAll(); return true; }
        ExtendPicking = false; ExtendPickEnd = 0; EditExtend = b.end; ExtendSide = b.sd; EditSel = -1;
        string from = b.sd == 0 ? "l'interasse" : b.sd > 0 ? "il bordo sinistro" : "il bordo destro";
        Message = $"Prosegui {(b.end > 0 ? "dalla fine" : "dall'inizio")} disegnando {from}: clic sulla mappa per ogni punto; Esc per smettere.";
        NotifyAll();
        return true;
    }

    /// <summary>Punto da cui parte il tratto in anteprima (il nodo scelto del capo).</summary>
    public V2? ExtendAnchorPoint()
    {
        if (EditExtend == 0) return null;
        foreach (var c in ExtendCandidates()) if (c.end == EditExtend && c.sd == ExtendSide) return c.p;
        return null;
    }

    /// <summary>
    /// Prosegue disegnando un bordo: il nuovo punto è un punto del bordo; il punto dell'interasse sta a metà larghezza verso
    /// l'elemento e la vertebra è agganciata con il nodo di quel bordo (all'elemento sotto, o fermo sulla mappa).
    /// </summary>
    void ExtendFromSide(Element e, V2 w, double tol)
    {
        var edge = EditEdge!; var an = edge.Anchors!;
        var bsn = FindSnap(w, tol); var b = bsn?.P ?? w;
        if (ExtendAnchorPoint() is not { } b0 || V2.Dist(b0, b) < 0.05) return;
        int sd = ExtendSide;
        double tEnd = EditExtend > 0 ? PL.Length(e.Guide) : 0;
        double hw = e.WidthAt(tEnd) / 2;
        var d = EditExtend > 0 ? b - b0 : b0 - b;   // verso della linea
        var n = d.Norm().LeftNormal;
        var axis = b - n * (sd * hw);
        var keysBefore = e.Profile.Count > 0 ? KeyStations(e) : null;
        var na = new EdgeAnchor { X = axis.X, Y = axis.Y, Vs = sd };
        if (SideHost(b, sd, e) is { } h) { na.El = h.El; na.S = h.S; na.Sd = h.Sd; }
        else { na.El = -1; na.Fx = b.X; na.Fy = b.Y; }
        if (EditExtend > 0) { an.Add(na); EditSel = an.Count - 1; } else { an.Insert(0, na); EditSel = 0; }
        if (na.El >= 0) AutoFollow(an, EditSel); else if (bsn != null) AutoFollowBg(an, EditSel);
        ApplyLineEdit();
        if (keysBefore != null) KeepProfileAfterExtend(e, keysBefore);
        Project.Regenerate();
        Message = DrawSession ? ExtendMessage() : $"Punto del bordo {(sd > 0 ? "sinistro" : "destro")} aggiunto; continua a cliccare, Esc per smettere.";
        NotifyAll();
    }

    /// <summary>Dopo un punto aggiunto all'inizio: le larghezze restano ai loro punti (le progressive si spostano).</summary>
    void KeepProfileAfterExtend(Element e, List<double> before)
    {
        var after = KeyStations(e);
        if (after.Count == before.Count + 1)
        {
            if (EditExtend < 0) RemapProfile(e, before, after.Skip(1).ToList());
            Project.Regenerate();
        }
    }

    /// <summary>Doppio clic durante «Prosegui tracciato»: fine del proseguimento (si resta in modifica della linea).</summary>
    public void FinishExtend()
    {
        if (Mode != Mode.EditLine || EditExtend == 0) return;
        EditExtend = 0; ExtendSide = 0; ExtendPicking = false;
        if (DrawSession) { DrawSession = false; FinishEditLine(); if (Selected is { } se) Message = $"{se.Name} disegnato: {se.Metrics.Length:0.00} m, {se.Metrics.Area:0.00} m²."; NotifyAll(); return; }
        Message = EditEdge is { } ed ? $"Tracciato proseguito: {PL.Length(ed.Points):0.00} m." : "Fine del proseguimento.";
        NotifyAll();
    }

    /// <summary>Disegno di un nuovo tracciato: dopo il secondo punto si prosegue in «Modifica linea» dall'ultima vertebra.</summary>
    public bool DrawSession;

    void ContinueAsElement()
    {
        TraceFinish();
        if (Mode != Mode.Idle || Selected is not { Mode: ElementMode.Offset, Centered: true } e) { NotifyAll(); return; }
        StartEditLine();
        if (Mode != Mode.EditLine) return;
        EditExtend = 1; ExtendSide = AxisEditElement != null ? e.RefSide : 0; DrawSession = true;
        Message = ExtendMessage();
        NotifyAll();
    }

    string ExtendMessage() =>
        $"Prosegui dal {(ExtendSide == 0 ? "punto dell'interasse" : ExtendSide > 0 ? "bordo sinistro" : "bordo destro")}: clic per ogni punto; "
        + "clic su un altro nodo dell'ultima vertebra per proseguire da lì; doppio clic, Invio o Esc per finire.";

    /// <summary>Durante il proseguimento: clic su un nodo della vertebra di testa = si prosegue da quel nodo (nessun punto aggiunto).</summary>
    public bool SwitchExtendNode(V2 w, double tol)
    {
        if (Mode != Mode.EditLine || EditExtend == 0) return false;
        (int end, int sd, V2 p)? best = null; double bd = tol;
        foreach (var c in ExtendCandidates()) { if (c.end != EditExtend) continue; double d = V2.Dist(c.p, w); if (d < bd) { bd = d; best = c; } }
        if (best is not { } b) return false;
        ExtendSide = b.sd;
        Message = ExtendMessage();
        NotifyAll();
        return true;
    }

    /// <summary>Doppio clic dentro l'elemento a interasse (non sulla linea): il tratto tra le due vertebre lì accanto va in curva dolce, o torna dritto.</summary>
    public bool ToggleSmoothInside(V2 w)
    {
        if (AxisEditElement is not { Polygon.Count: >= 3 } e || !InPoly(e.Polygon, w)) return false;
        return ToggleSmoothSegment(w, double.MaxValue);
    }

    static bool InPoly(List<V2> poly, V2 p)
    {
        bool inside = false;
        for (int i = 0, j = poly.Count - 1; i < poly.Count; j = i++)
            if ((poly[i].Y > p.Y) != (poly[j].Y > p.Y) && p.X < (poly[j].X - poly[i].X) * (p.Y - poly[i].Y) / (poly[j].Y - poly[i].Y) + poly[i].X)
                inside = !inside;
        return inside;
    }

    // ───────────── «Segui» (calamita): il bordo segue quello dell'elemento a cui i suoi due nodi sono agganciati ─────────────

    /// <summary>
    /// Tratti tra due vertebre consecutive i cui nodi dello stesso lato sono agganciati allo stesso bordo dello stesso
    /// elemento: indice della prima vertebra, lato, dove mettere l'icona e se segue già il bordo.
    /// </summary>
    public List<(int i, int sd, V2 at, bool on)> FollowIcons()
    {
        var res = new List<(int, int, V2, bool)>();
        if (AxisEditElement is not { } e || EditEdge?.Anchors is not { } an) return res;
        var line = new Dictionary<int, List<V2>>();
        for (int i = 0; i + 1 < an.Count; i++)
        {
            var a = an[i]; var b = an[i + 1];
            bool bg = BgPair(a, b);
            if (!bg && (a.Auto || b.Auto || a.Vs == 0 || a.Vs != b.Vs || a.El < 0 || a.El != b.El || a.Sd != b.Sd || Project.Find(a.El) is not { Error: null })) continue;
            // a metà del tratto, sul bordo di questo elemento da quel lato
            var side = a.Vs > 0 ? e.Inner : e.Outer;
            if (side.Count < 2) continue;
            double s0 = PL.Project(side, NodeOnSide(e, a)).Station, s1 = PL.Project(side, NodeOnSide(e, b)).Station;
            res.Add((i, a.Vs, PL.PointAt(side, (s0 + s1) / 2), a.Follow));
        }
        return res;
    }

    V2 NodeOnSide(Element e, EdgeAnchor a)
    {
        var (t, m, k) = e.Miter(new V2(a.X, a.Y));
        return PL.PointAt(e.Guide, t) + m * (a.Vs * e.WidthAt(t) / 2 * k);
    }

    /// <summary>Clic sulla calamita: il tratto segue il bordo dell'altro elemento; clic sulla calamita barrata: torna dritto.</summary>
    public void ToggleFollowSide(int i)
    {
        if (AxisEditElement is not { } e || EditEdge?.Anchors is not { } an || i < 0 || i + 1 >= an.Count) return;
        var a = an[i];
        var kb = KeyStations(e);
        a.Follow = !a.Follow;
        if (a.Follow) a.SmoothNext = false;
        ApplyLineEdit();
        if (e.Profile.Count > 0) { RemapProfile(e, kb, KeyStations(e)); Project.Regenerate(); }
        Message = a.Follow ? $"Il bordo segue {(a.El < 0 ? "la linea della mappa" : "quello di " + Project.Find(a.El)?.Name)} tra le due vertebre (calamita barrata per sganciarlo)."
                           : "Bordo sganciato: tra le due vertebre torna dritto.";
        NotifyAll();
    }

    /// <summary>
    /// Due nodi consecutivi dello stesso lato agganciati allo stesso bordo dello stesso elemento: di regola il bordo lo segue
    /// (calamita attiva). Si applica ai tratti accanto al punto i appena agganciato.
    /// </summary>
    internal static void AutoFollow(List<EdgeAnchor> an, int i)
    {
        static bool Pair(EdgeAnchor a, EdgeAnchor b) => !a.Auto && !b.Auto && a.Vs != 0 && a.Vs == b.Vs && a.El >= 0 && a.El == b.El && a.Sd == b.Sd;
        if (i > 0 && Pair(an[i - 1], an[i])) { an[i - 1].Follow = true; an[i - 1].SmoothNext = false; }
        if (i + 1 < an.Count && Pair(an[i], an[i + 1])) { an[i].Follow = true; an[i].SmoothNext = false; }
    }

    // ───────────── calamita sulle linee dello sfondo (muri, marciapiedi, recinzioni… dei dati) ─────────────

    /// <summary>Linea dello sfondo sotto il punto (solo i livelli dei dati, non gli elementi disegnati).</summary>
    SnapInfo? BgSnap(double x, double y) => FindSnap(new V2(x, y), 0.02, true);

    /// <summary>Due nodi consecutivi dello stesso lato fermi sulla mappa, sulla stessa linea dello sfondo.</summary>
    bool BgPair(EdgeAnchor a, EdgeAnchor b)
        => !a.Auto && !b.Auto && a.Vs != 0 && a.Vs == b.Vs && a.El < 0 && b.El < 0
           && BgSnap(a.Fx, a.Fy) is { Key: null } sa && BgSnap(b.Fx, b.Fy) is { } sb && sa.SameLine(sb);

    /// <summary>Di regola il bordo segue la linea dello sfondo se i due nodi vicini stanno sulla stessa linea.</summary>
    void AutoFollowBg(List<EdgeAnchor> an, int i)
    {
        if (i > 0 && BgPair(an[i - 1], an[i])) { an[i - 1].Follow = true; an[i - 1].SmoothNext = false; }
        if (i + 1 < an.Count && BgPair(an[i], an[i + 1])) { an[i].Follow = true; an[i].SmoothNext = false; }
    }

    /// <summary>Ricalcola i vertici della linea dello sfondo per ogni tratto con la calamita; senza più la coppia, si sgancia.</summary>
    void RefreshBgFollow(List<EdgeAnchor> an)
    {
        for (int i = 0; i < an.Count; i++)
        {
            var a = an[i];
            if (!(a.Follow && a.El < 0 && a.Vs != 0)) { a.Bg = null; continue; }
            if (i + 1 < an.Count && BgPair(a, an[i + 1]) && BgSnap(a.Fx, a.Fy) is { } sa && BgSnap(an[i + 1].Fx, an[i + 1].Fy) is { } sb)
                a.Bg = FollowPath(sa, sb).SelectMany(v => new[] { v.X, v.Y }).ToList();
            else { a.Follow = false; a.Bg = null; }
        }
    }
}
