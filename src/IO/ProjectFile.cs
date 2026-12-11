using System.Text.Json;
using System.Text.Json.Serialization;
using CicloCAD.Geometry;
using CicloCAD.Model;

namespace CicloCAD.IO;

/// <summary>Salvataggio del progetto (.ciclo, JSON). Le coordinate sono assolute (CRS del GeoPackage).</summary>
public static class ProjectFile
{
    public class Dto
    {
        public int Version { get; set; } = 1;
        public string? GpkgPath { get; set; }
        public double[]? Origin { get; set; }
        public Dictionary<string, int> LayerRoles { get; set; } = new();
        /// <summary>Livelli nascosti alla vista.</summary>
        public List<string> HiddenLayers { get; set; } = new();
        /// <summary>Oggetti dei livelli nascosti uno a uno: livello → chiavi (posizione assoluta).</summary>
        public Dictionary<string, List<string>>? HiddenFeatures { get; set; }
        public List<EdgeDto> Edges { get; set; } = new();
        public List<ElementDto> Elements { get; set; } = new();
        public int NextId { get; set; }
        public double ViewRotation { get; set; }
        public List<PhotoDto>? Photos { get; set; }
        public List<SectionDto>? Sections { get; set; }
        public List<GroupDto>? Groups { get; set; }
        public List<NoteDto>? Notes { get; set; }
        public List<MarkingDto>? Markings { get; set; }
        public List<DrivewayDto>? Driveways { get; set; }
        public List<ManeuverDto>? Maneuvers { get; set; }
    }
    public class DrivewayDto
    {
        public int Id { get; set; }
        /// <summary>Cancello in coordinate assolute.</summary>
        public double[] G { get; set; } = new double[2];
        public List<DrivewayLaneDto>? Lanes { get; set; }
        public DrivewayVehicle Vehicle { get; set; }
        public bool In { get; set; } = true;
        public bool Out { get; set; } = true;
        /// <summary>Formato vecchio (apertura tra due stipiti): si converte in una T all'apertura.</summary>
        public double[]? A { get; set; }
        public double[]? B { get; set; }
    }
    public class ManeuverDto
    {
        public int Id { get; set; }
        public DrivewayVehicle Vehicle { get; set; }
        /// <summary>Percorso dell'asse anteriore, in coordinate assolute.</summary>
        public List<double[]> Path { get; set; } = new();
    }
    public class DrivewayLaneDto
    {
        /// <summary>Incrocio con il gambo, in coordinate assolute.</summary>
        public double[] J { get; set; } = new double[2];
        /// <summary>Verso di marcia in gradi (0 = Est, antiorario).</summary>
        public double Angle { get; set; }
        public double Back { get; set; } = 12;
        public double Ahead { get; set; } = 12;
    }
    public class MarkingDto
    {
        public int Id { get; set; }
        public MarkingKind Kind { get; set; }
        /// <summary>Punto di posa in coordinate assolute.</summary>
        public double[] P { get; set; } = new double[2];
        /// <summary>Direzione di marcia in gradi (0 = Est, antiorario).</summary>
        public double Angle { get; set; }
        public double Width { get; set; } = 3;
        /// <summary>Strisce pedonali: larghezza dell'attraversamento (lunghezza delle strisce).</summary>
        public double Depth { get; set; } = RoadMarking.CrossDepth;
        /// <summary>Strisce pedonali disegnate come tracciato: punti in metri, relativi al punto di posa e alla direzione.</summary>
        public List<double[]>? Path { get; set; }
    }
    public class NoteDto
    {
        public bool Text { get; set; }
        public List<double[]> Pts { get; set; } = new();
        public string Color { get; set; } = "#E53935";
        public double Size { get; set; }
        public string? Content { get; set; }
    }
    public class GroupDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public bool Visible { get; set; } = true;
        public string? Color { get; set; }
    }
    public class SectionDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        /// <summary>Punti A e B in coordinate assolute.</summary>
        public double[] A { get; set; } = new double[2];
        public double[] B { get; set; } = new double[2];
        public bool Flip { get; set; }
    }
    public class PhotoDto
    {
        public string Path { get; set; } = "";
        /// <summary>Percorso relativo alla cartella del progetto (se il progetto viene spostato).</summary>
        public string? RelPath { get; set; }
        public string Name { get; set; } = "";
    }
    public class EdgeDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public List<double[]> Points { get; set; } = new();
        /// <summary>Punti agganciati agli elementi (coordinate assolute).</summary>
        public List<EdgeAnchor>? Anchors { get; set; }
        public int Owner { get; set; } = -1;
    }
    public class ElementDto
    {
        public int Id { get; set; }
        public int Group { get; set; }
        public string Name { get; set; } = "";
        public ElementType Type { get; set; }
        public ElementMode Mode { get; set; }
        public EdgeKind BaseKind { get; set; }
        public int BaseId { get; set; }
        public double Start { get; set; }
        public double End { get; set; }
        public int Side { get; set; }
        public double Width { get; set; }
        public double Smooth { get; set; }
        public bool ToEnd { get; set; }
        public List<double[]> Profile { get; set; } = new();
        /// <summary>Variatori di sezione: [inizio, fine, variazione] in metri.</summary>
        public List<double[]>? Variators { get; set; }
        /// <summary>Cambi di lato lungo la linea: [da, a] in metri.</summary>
        public List<double[]>? SideSwitches { get; set; }
        public EdgeKind? OtherKind { get; set; }
        public int? OtherId { get; set; }
        /// <summary>Riempimento dall'interasse: bordi a sinistra e a destra, come «tipo:id» (es. «Outer:3»).</summary>
        public List<string>? LeftBounds { get; set; }
        /// <summary>«Due bordi»: tra la linea Base (destra) e la linea Other (sinistra).</summary>
        public bool? TwoLines { get; set; }
        public List<string>? RightBounds { get; set; }
        public bool Centered { get; set; }
        public int RefSide { get; set; }
        public int Dividers { get; set; } = -1;
        public DividerStyle DividerStyle { get; set; }
        public bool? StallLines { get; set; }
        public double? StallLength { get; set; }
        public StallColor? StallColor { get; set; }
        public double? StallWidth { get; set; }
        public double? StallAngle { get; set; }
        public double? TreeHeight { get; set; }
        public bool? KeepTrees { get; set; }
        public double? TreeSpacing { get; set; }
        public double? InnerRadius { get; set; }
        /// <summary>Intersezione: testate unite [elemento, capo (0 inizio, 1 fine, −1 lato di poligono), E, N].</summary>
        public List<double[]>? Legs { get; set; }
        public double? Height { get; set; }
        public bool? Separated { get; set; }
        public bool? OneWay { get; set; }
        public bool? Reverse { get; set; }
    }

    static readonly JsonSerializerOptions Opts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Save(string path, Project p, GpkgData? data) => File.WriteAllText(path, ToJson(path, p, data));

    /// <summary>Il progetto come lo scriverebbe Save (serve anche a capire se ci sono modifiche non salvate).</summary>
    public static string ToJson(string path, Project p, GpkgData? data)
    {
        V2 o = data?.Origin ?? new V2(0, 0);
        var dto = new Dto
        {
            GpkgPath = data?.Path,
            Origin = new[] { o.X, o.Y },
            NextId = p.NextId,
            ViewRotation = p.ViewRotation,
            Notes = p.Annotations.Count == 0 ? null : p.Annotations.Select(a => new NoteDto
            {
                Text = a.IsText, Color = a.Color, Size = a.Size, Content = a.IsText ? a.Text : null,
                Pts = a.Pts.Select(v => new[] { v.X + o.X, v.Y + o.Y }).ToList()
            }).ToList(),
            Markings = p.Markings.Count == 0 ? null : p.Markings.Select(m => new MarkingDto
            {
                Id = m.Id, Kind = m.Kind, P = new[] { m.Pos.X + o.X, m.Pos.Y + o.Y }, Angle = Math.Round(m.Angle * 180 / Math.PI, 4), Width = m.Width, Depth = m.Depth,
                Path = m.Path?.Select(v => new[] { Math.Round(v.X, 4), Math.Round(v.Y, 4) }).ToList()
            }).ToList(),
            Maneuvers = p.Maneuvers.Count == 0 ? null : p.Maneuvers.Select(m => new ManeuverDto
            {
                Id = m.Id, Vehicle = m.Vehicle, Path = m.Path.Select(q => new[] { q.X + o.X, q.Y + o.Y }).ToList()
            }).ToList(),
            Driveways = p.Driveways.Count == 0 ? null : p.Driveways.Select(d => new DrivewayDto
            {
                Id = d.Id, G = new[] { d.G.X + o.X, d.G.Y + o.Y }, Vehicle = d.Vehicle, In = d.In, Out = d.Out,
                Lanes = d.Lanes.Select(l => new DrivewayLaneDto { J = new[] { l.J.X + o.X, l.J.Y + o.Y }, Angle = Math.Round(Math.Atan2(l.Dir.Y, l.Dir.X) * 180 / Math.PI, 4), Back = l.Back, Ahead = l.Ahead }).ToList()
            }).ToList(),
            Groups = p.Groups.Count == 0 ? null : p.Groups.Select(g => new GroupDto { Id = g.Id, Name = g.Name, Visible = g.Visible, Color = g.Color }).ToList(),
            Sections = p.Sections.Count == 0 ? null : p.Sections.Select(s => new SectionDto
            {
                Id = s.Id, Name = s.Name, Flip = s.Flip,
                A = new[] { s.A.X + o.X, s.A.Y + o.Y }, B = new[] { s.B.X + o.X, s.B.Y + o.Y }
            }).ToList(),
            Photos = p.Photos.Count == 0 ? null : p.Photos.Select(f => new PhotoDto
            {
                Path = f.Path, Name = f.Name,
                RelPath = Rel(Path.GetDirectoryName(Path.GetFullPath(path)), f.Path)
            }).ToList(),
            LayerRoles = data?.Layers.ToDictionary(l => l.Name, l => l.Role) ?? new(),
            HiddenLayers = data?.Layers.Where(l => !l.Visible).Select(l => l.Name).ToList() ?? new(),
            HiddenFeatures = data?.HiddenFeatures(),
            Edges = p.Edges.Select(e => new EdgeDto
            {
                Id = e.Id, Name = e.Name,
                Points = e.Points.Select(v => new[] { v.X + o.X, v.Y + o.Y }).ToList(),
                Anchors = e.Anchors?.Select(a => new EdgeAnchor { X = a.X + o.X, Y = a.Y + o.Y, El = a.El, S = a.S, Follow = a.Follow, Sd = a.Sd, Auto = a.Auto, Curve = a.Curve, Hx = a.Hx, Hy = a.Hy, Sw = a.Sw, Vs = a.Vs, Fx = a.Vs != 0 && a.El < 0 ? a.Fx + o.X : 0, Fy = a.Vs != 0 && a.El < 0 ? a.Fy + o.Y : 0, SmoothNext = a.SmoothNext, Bg = a.Bg?.Select((v, j) => v + (j % 2 == 0 ? o.X : o.Y)).ToList() }).ToList(),
                Owner = e.Owner
            }).ToList(),
            Elements = p.Elements.Select(e => new ElementDto
            {
                Group = e.Group,
                Id = e.Id, Name = e.Name, Type = e.Type, Mode = e.Mode,
                BaseKind = e.Base.Kind, BaseId = e.Base.Id, Start = e.Start, End = e.End,
                Side = e.Side, Width = e.Width, Smooth = e.Smooth, ToEnd = e.ToEnd,
                Profile = e.Profile.Select(w => new[] { w.T, w.W }).ToList(),
                Variators = e.Variators.Count == 0 ? null : e.Variators.Select(v => v.DivDelta != 0 ? new[] { v.T1, v.T2, v.Delta, v.DivDelta } : new[] { v.T1, v.T2, v.Delta }).ToList(),
                SideSwitches = e.SideSwitches.Count == 0 ? null : e.SideSwitches.Select(w => new[] { w.From, w.To, w.Id }).ToList(),
                OtherKind = e.Other?.Kind, OtherId = e.Other?.Id, Centered = e.Centered, RefSide = e.RefSide,
                TwoLines = e.TwoLines ? true : null,
                LeftBounds = e.LeftBounds.Count == 0 ? null : e.LeftBounds.Select(b => $"{b.Kind}:{b.Id}").ToList(),
                RightBounds = e.RightBounds.Count == 0 ? null : e.RightBounds.Select(b => $"{b.Kind}:{b.Id}").ToList(),
                Dividers = e.Dividers, DividerStyle = e.DividerStyle,
                StallLines = e.IsParking ? e.StallLines : null,
                StallLength = e.IsParking ? e.StallLength : null,
                StallWidth = e.Type is ElementType.ParcheggioPettine or ElementType.ParcheggioLisca ? e.StallWidth : null,
                StallAngle = e.Type == ElementType.ParcheggioLisca ? e.StallAngle : null,
                StallColor = e.IsParking ? e.StallColor : null,
                TreeHeight = e.IsTree ? e.TreeHeight : null,
                KeepTrees = e.Type == ElementType.Aiuola && !e.KeepTrees ? false : null,
                TreeSpacing = e.Type == ElementType.FilareAlberi ? e.TreeSpacing : null,
                InnerRadius = e.Type == ElementType.Rotatoria ? e.InnerRadius : null,
                Legs = e.Legs.Count == 0 ? null : e.Legs.Select(l => new double[] { l.El, l.End, l.X + o.X, l.Y + o.Y }).ToList(),
                Height = e.HasHeight ? e.Height : null,
                Separated = e.Type == ElementType.Ciclopedonale ? e.Separated : null,
                OneWay = e.Type == ElementType.Corsia ? e.OneWay : e.OneWay ? true : null,   // corsia: sempre scritto (di norma è a senso unico)
                Reverse = e.Reverse ? true : null
            }).ToList()
        };
        return JsonSerializer.Serialize(dto, Opts);
    }

    static string? Rel(string? dir, string file)
    {
        try { return dir == null ? null : Path.GetRelativePath(dir, file); } catch { return null; }
    }

    /// <summary>Foto del progetto: percorso salvato, oppure relativo alla cartella del progetto, oppure accanto al progetto.</summary>
    /// <summary>Nome del file da un percorso scritto su Windows o su Mac/Linux (le barre di entrambi valgono come separatori).</summary>
    public static string AnyFileName(string path) => path.Split('\\', '/').LastOrDefault(x => x.Length > 0) ?? path;

    /// <summary>Percorso relativo salvato su un altro sistema: si usano i separatori di questo.</summary>
    public static string LocalRel(string rel) => rel.Replace('\\', Path.DirectorySeparatorChar).Replace('/', Path.DirectorySeparatorChar);

    public static void LoadPhotos(Dto dto, Project p, string projectPath, V2 origin)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(projectPath)) ?? "";
        foreach (var f in dto.Photos ?? new())
        {
            string path = Path.IsPathRooted(f.Path) ? f.Path : Path.GetFullPath(Path.Combine(dir, LocalRel(f.Path)));
            if (!File.Exists(path) && f.RelPath != null && File.Exists(Path.Combine(dir, LocalRel(f.RelPath)))) path = Path.GetFullPath(Path.Combine(dir, LocalRel(f.RelPath)));
            if (!File.Exists(path) && File.Exists(Path.Combine(dir, AnyFileName(f.Path)))) path = Path.Combine(dir, AnyFileName(f.Path));
            var r = new PhotoInsertRef { Path = path, Name = f.Name };
            RefreshPhoto(r, origin);
            p.Photos.Add(r);
        }
    }

    public static string PhotoSidecar(string photo) => Path.ChangeExtension(photo, null) + ".fotoinserimento.json";

    /// <summary>Rilegge dai file accanto alla foto la fotocamera e il numero di punti.</summary>
    public static void RefreshPhoto(PhotoInsertRef r, V2 origin)
    {
        r.Missing = !File.Exists(r.Path);
        r.Cam = null; r.Pairs = 0;
        try
        {
            var sc = PhotoSidecar(r.Path);
            if (!File.Exists(sc)) return;
            var f = PhotoInsertFile.Load(sc);
            r.Pairs = f.Pairs.Count;
            if (f.Camera is { } c)
            {
                r.Cam = new V2(c.X - origin.X, c.Y - origin.Y);
                r.Yaw = c.Yaw;
                r.HFov = c.W > 0 && c.F > 0 ? c.HFov : 60;
            }
        }
        catch { }
    }

    public static string Serialize(Dto dto) => JsonSerializer.Serialize(dto, Opts);

    public static Dto FromJson(string json) =>
        JsonSerializer.Deserialize<Dto>(json, Opts) ?? throw new InvalidDataException("Progetto non valido");

    public static Dto Read(string path) =>
        JsonSerializer.Deserialize<Dto>(File.ReadAllText(path), Opts) ?? throw new InvalidDataException("File di progetto non valido");

    /// <summary>Riempie il progetto dal DTO, convertendo in coordinate locali rispetto a origin.</summary>
    static List<EdgeRef> ParseRefs(List<string>? l)
    {
        var res = new List<EdgeRef>();
        foreach (var x in l ?? new())
        {
            var parts = x.Split(':');
            if (parts.Length == 2 && Enum.TryParse<EdgeKind>(parts[0], out var k) && int.TryParse(parts[1], out var id)) res.Add(new EdgeRef(k, id));
        }
        return res;
    }

    public static Project ToProject(Dto dto, V2 origin)
    {
        var p = new Project { NextId = Math.Max(1, dto.NextId), ViewRotation = dto.ViewRotation };
        foreach (var e in dto.Edges)
        {
            var target = p.Edges.FirstOrDefault(x => x.Id == e.Id);
            if (target == null) { target = new RoadEdge { Id = e.Id }; p.Edges.Add(target); }
            target.Name = e.Name;
            target.Points = e.Points.Select(a => new V2(a[0] - origin.X, a[1] - origin.Y)).ToList();
            target.Anchors = e.Anchors?.Select(a => new EdgeAnchor { X = a.X - origin.X, Y = a.Y - origin.Y, El = a.El, S = a.S, Follow = a.Follow, Sd = a.Sd == 0 ? 1 : a.Sd, Auto = a.Auto, Curve = a.Curve, Hx = a.Hx, Hy = a.Hy, Sw = a.Sw, Vs = a.Vs, Fx = a.Vs != 0 && a.El < 0 ? a.Fx - origin.X : 0, Fy = a.Vs != 0 && a.El < 0 ? a.Fy - origin.Y : 0, SmoothNext = a.SmoothNext, Bg = a.Bg?.Select((v, j) => v - (j % 2 == 0 ? origin.X : origin.Y)).ToList() }).ToList();
            target.Owner = e.Owner;
        }
        foreach (var d in dto.Elements)
        {
            p.Elements.Add(new Element
            {
                Id = d.Id, Group = d.Group, Name = d.Name, Type = d.Type, Mode = d.Mode,
                Base = new EdgeRef(d.BaseKind, d.BaseId), Start = d.Start, End = d.End,
                Side = d.Side == 0 ? 1 : d.Side, Width = d.Width, Smooth = d.Smooth, ToEnd = d.ToEnd,
                Profile = d.Profile.Select(a => new WidthPoint { T = a[0], W = a[1] }).ToList(),
                Variators = d.Variators?.Where(a => a.Length >= 3).Select(a => new SectionVariator { T1 = a[0], T2 = a[1], Delta = a[2], DivDelta = a.Length >= 4 ? (int)a[3] : 0 }).ToList() ?? new(),
                SideSwitches = d.SideSwitches?.Where(a => a.Length >= 2).Select(a => new SideSwitch { From = a[0], To = a[1], Id = a.Length >= 3 ? (int)a[2] : 0 }).ToList() ?? new(),
                Other = d.OtherKind is { } k && d.OtherId is { } id ? new EdgeRef(k, id) : null,
                LeftBounds = ParseRefs(d.LeftBounds), RightBounds = ParseRefs(d.RightBounds), TwoLines = d.TwoLines == true,
                Centered = d.Centered, RefSide = d.RefSide, Dividers = d.Dividers, DividerStyle = d.DividerStyle,
                StallLines = d.StallLines ?? true, StallLength = d.StallLength is > 0 ? d.StallLength.Value : 5.0, StallColor = d.StallColor ?? StallColor.Blu, StallWidth = d.StallWidth ?? 2.5, StallAngle = d.StallAngle ?? 45, TreeHeight = d.TreeHeight ?? 8, KeepTrees = d.KeepTrees ?? true, TreeSpacing = d.TreeSpacing ?? 8, InnerRadius = d.InnerRadius ?? 7,
                Height = d.Height is >= 0 ? d.Height.Value : 0.15,
                Separated = d.Separated ?? false,
                OneWay = d.OneWay ?? d.Type == ElementType.Corsia,
                Reverse = d.Reverse ?? false,
                Legs = d.Legs?.Where(a => a.Length >= 4).Select(a => new JunctionLeg { El = (int)a[0], End = (int)a[1], X = a[2] - origin.X, Y = a[3] - origin.Y }).ToList() ?? new()
            });
            p.NextId = Math.Max(p.NextId, d.Id + 1);
        }
        // la corsia doppia non esiste più: diventa una carreggiata con una mezzeria tratteggiata
        foreach (var e in p.Elements.Where(e => e.Type == ElementType.CorsiaDoppia))
        {
            e.Type = ElementType.Carreggiata;
            if (e.Dividers < 0) { e.Dividers = 1; e.DividerStyle = DividerStyle.Tratteggiata; }
            if (e.Name.StartsWith("Corsia doppia")) e.Name = "Carreggiata" + e.Name["Corsia doppia".Length..];
        }
        foreach (var n in dto.Notes ?? new())
            if (n.Pts.Count > 0)
                p.Annotations.Add(new Annotation
                {
                    IsText = n.Text, Color = n.Color, Size = n.Size > 0 ? n.Size : 3, Text = n.Content ?? "",
                    Pts = n.Pts.Where(a => a.Length >= 2).Select(a => new V2(a[0] - origin.X, a[1] - origin.Y)).ToList()
                });
        foreach (var g in dto.Groups ?? new()) p.Groups.Add(new ElementGroup { Id = g.Id, Name = g.Name, Visible = g.Visible,
            Color = g.Color ?? ElementGroup.Palette[p.Groups.Count % ElementGroup.Palette.Length] });
        foreach (var e in p.Elements) if (e.Group != 0 && p.Groups.All(g => g.Id != e.Group)) e.Group = 0;
        foreach (var md in dto.Maneuvers ?? new())
        {
            var pts = md.Path.Where(a => a.Length >= 2).Select(a => new V2(a[0] - origin.X, a[1] - origin.Y)).ToList();
            if (pts.Count >= 2) p.Maneuvers.Add(new Maneuver { Id = md.Id, Vehicle = md.Vehicle, Path = pts });
        }
        foreach (var dd in dto.Driveways ?? new())
        {
            V2 L(double[] a) => new V2(a[0] - origin.X, a[1] - origin.Y);
            Driveway? d = null;
            if (dd.Lanes is { Count: > 0 } && dd.G is { Length: 2 })
            {
                d = new Driveway { G = L(dd.G) };
                foreach (var ld in dd.Lanes.Where(x => x.J is { Length: 2 }))
                {
                    double a = ld.Angle * Math.PI / 180;
                    d.Lanes.Add(new DrivewayLane { J = L(ld.J), Dir = new V2(Math.Cos(a), Math.Sin(a)), Back = ld.Back > 0 ? ld.Back : 12, Ahead = ld.Ahead > 0 ? ld.Ahead : 12 });
                }
            }
            else if (dd.A is { Length: 2 } && dd.B is { Length: 2 })
            {
                // formato vecchio: T dal centro dell'apertura alla strada più vicina
                var a = L(dd.A); var b = L(dd.B); var g = (a + b) * 0.5; var n = (b - a).Norm().LeftNormal;
                d = DrivewayCalc.Create(p, g, g - n * 4, null);
            }
            if (d == null || d.Lanes.Count == 0) continue;
            d.Id = dd.Id; d.Vehicle = dd.Vehicle; d.In = dd.In; d.Out = dd.Out;
            p.Driveways.Add(d);
        }
        foreach (var md in dto.Markings ?? new())
            if (md.P is { Length: 2 })
                p.Markings.Add(new RoadMarking { Id = md.Id, Kind = md.Kind, Pos = new V2(md.P[0] - origin.X, md.P[1] - origin.Y), Angle = md.Angle * Math.PI / 180, Width = md.Width > 0 ? md.Width : 3, Depth = md.Depth > 0 ? md.Depth : RoadMarking.CrossDepth,
                    Path = md.Path is { Count: >= 2 } mp ? mp.Where(a => a.Length >= 2).Select(a => new V2(a[0], a[1])).ToList() : null });
        foreach (var sd in dto.Sections ?? new())
            if (sd.A is { Length: 2 } && sd.B is { Length: 2 })
                p.Sections.Add(new CrossSection { Id = sd.Id, Name = sd.Name, Flip = sd.Flip, A = new V2(sd.A[0] - origin.X, sd.A[1] - origin.Y), B = new V2(sd.B[0] - origin.X, sd.B[1] - origin.Y) });
        p.Regenerate();
        return p;
    }
}
