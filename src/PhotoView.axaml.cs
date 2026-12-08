using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using CicloDraft.Controls;
using CicloDraft.Geometry;
using CicloDraft.IO;
using CicloDraft.Model;

namespace CicloDraft;

public record MaskRow(int Index, IBrush Back)
{
    public string Name => $"M{Index + 1}";
}

public record PairRow(ControlPair Pair, int N, string Text, string Err, IBrush ErrBrush, IBrush Frame)
{
    public string Name => $"P{N}";
    public decimal Z => (decimal)Math.Round(Pair.Z, 2);
}

public partial class PhotoView : UserControl
{
    readonly Editor? _ed;
    readonly ObservableCollection<PairRow> _rows = new();
    PhotoInsertFile _file = new();
    string? _photoPath;
    Rgba? _photo, _mask, _clean;   // _clean: la foto senza le auto che toccano il progetto
    bool _removing;
    PhotoCamera? _cam;       // coordinate locali
    Point? _pendingPhoto;
    /// <summary>L'utente ha premuto «Aggiungi un punto»: si illumina la foto, poi la mappa.</summary>
    bool _guideActive;
    ControlPair? _sel;
    CancellationTokenSource? _solveCts;
    bool _rendering, _renderAgain, _updating;
    DispatcherTimer? _renderTimer;
    static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public PhotoView() : this(null) { }

    public PhotoView(Editor? editor)
    {
        InitializeComponent();
        _ed = editor;
        PairsList.ItemsSource = _rows;
        PickMap.Data = _ed?.Data; PickMap.Project = _ed?.Project;

        ModePoints.Click += (_, _) => SetMode(PhotoMode.Points);
        ModeVerify.Click += (_, _) => SetMode(PhotoMode.Verify);
        ModeInsert.Click += (_, _) => SetMode(PhotoMode.Insert);
        RotLeftBtn.Click += (_, _) => PickMap.RotateBy(15);
        RotRightBtn.Click += (_, _) => PickMap.RotateBy(-15);
        RotNorthBtn.Click += (_, _) => PickMap.SetRotation(0);
        RotCamBtn.Click += (_, _) =>
        {
            if (_cam == null) { Status("La vista «come la foto» è disponibile dopo il calcolo della fotocamera."); return; }
            PickMap.SetRotation(90 - _cam.Yaw); // la direzione di vista della foto verso l'alto
        };
        ShowProjectCheck.IsCheckedChanged += (_, _) => { PickMap.ShowProject = ShowProjectCheck.IsChecked == true; PickMap.InvalidateVisual(); };
        BrushSlider.ValueChanged += (_, _) => { Photo.BrushRadius = BrushSlider.Value; Photo.InvalidateVisual(); };
        ClearMaskBtn.Click += (_, _) =>
        {
            if (_mask == null) return;
            Array.Clear(_mask.Px); Photo.RefreshMaskBitmap(); Photo.InvalidateVisual(); SaveSidecar(); ScheduleRender();
        };
        ExportBtn.Click += async (_, _) => await Export();
        // «Rimuovi auto»: la prima volta calcola la foto senza auto, poi passa solo dalla foto ripulita all'originale
        CleanCheck.IsCheckedChanged += async (_, _) =>
        {
            if (_updating) return;
            if (CleanCheck.IsChecked == true && _clean == null)
            {
                if (!await RemoveCars()) { _updating = true; CleanCheck.IsChecked = false; _updating = false; }
                return;
            }
            if (CleanCheck.IsChecked == true && _cam != null && Photo.Mode != PhotoMode.Insert) SetMode(PhotoMode.Insert);
            else ScheduleRender(0);
        };
        foreach (var s in new[] { ExposureSlider, ShadowSlider, OpacitySlider }) s.ValueChanged += (_, _) => { UpdateSliderTexts(); ScheduleRender(); };
        foreach (var c in new[] { MarkingsCheck, BikeSymCheck, TreesCheck }) c.IsCheckedChanged += (_, _) => ScheduleRender();
        UsersCheck.IsCheckedChanged += (_, _) => { if (_updating) return; _file.Users = UsersCheck.IsChecked == true; SaveSidecar(); ScheduleRender(0); };
        // punti di controllo: scelti e spostati trascinandoli, sulla foto o sulla mappa
        Photo.MarkSelected += i => { if (i < _file.Pairs.Count) { _sel = _file.Pairs[i]; RefreshPairsView(); } };
        Photo.MarkMoved += (i, p) =>
        {
            if (i >= _file.Pairs.Count || _photo == null) return;
            var pr = _file.Pairs[i];
            pr.U = Math.Round(Math.Clamp(p.X, 0, _photo.W - 1), 1); pr.V = Math.Round(Math.Clamp(p.Y, 0, _photo.H - 1), 1);
            _sel = pr; SaveSidecar(); Solve();
            Status($"Punto {i + 1} spostato sulla foto: ricalcolo la fotocamera.");
        };
        PickMap.MarkSelected += i => { if (i < _file.Pairs.Count) { _sel = _file.Pairs[i]; RefreshPairsView(); } };
        PickMap.MarkMoved += (i, pts) =>
        {
            if (i >= _file.Pairs.Count) return;
            var pr = _file.Pairs[i];
            pr.Map = pts.Select(v => new[] { Math.Round(v.X + Origin.X, 3), Math.Round(v.Y + Origin.Y, 3) }).ToList();
            _sel = pr; SaveSidecar(); Solve();
            Status($"Punto {i + 1} spostato sulla mappa: ricalcolo la fotocamera.");
        };
        // maschere a poligono
        MaskModeBtn.Click += (_, _) => SetMaskMode(MaskModeBtn.IsChecked == true);
        Photo.MasksChanged += () => { StoreMasks(); ScheduleRender(0); if (Photo.MaskMode && Photo.MaskDraft.Count == 0) SetMaskMode(false); };
        Photo.MaskDraftChanged += () => { UpdateMaskInfo(); if (Photo.MaskDraft.Count > 0) Status($"Maschera: {Photo.MaskDraft.Count} vertici. Doppio clic, Invio o clic sul primo vertice per chiuderla; Esc annulla."); };
        MasksList.ItemsSource = _maskRows;
        MasksList.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is not Button b || b.DataContext is not MaskRow r) return;
            if (b.Classes.Contains("maskdel")) { Photo.MaskSel = r.Index; DeleteSelectedMask(); }
            else { Photo.MaskSel = Photo.MaskSel == r.Index ? -1 : r.Index; UpdateMaskInfo(); Photo.InvalidateVisual(); }
            e.Handled = true;
        });
        HideMasksCheck.IsCheckedChanged += (_, _) =>
        {
            Photo.ShowMasks = HideMasksCheck.IsChecked != true;
            if (!Photo.ShowMasks) Photo.MaskSel = -1;
            UpdateMaskInfo(); Photo.InvalidateVisual();
        };
        HeightHintCombo.SelectionChanged += (_, _) => { if (!_updating) { _file.CameraHeightHint = HeightHint; Solve(); } };

        Photo.PhotoClicked += p =>
        {
            _pendingPhoto = p; Photo.Pending = p; PickMap.AwaitingPick = true; UpdateGuide();
            Status("Ora clicca lo stesso punto sulla mappa a destra (Maiusc+clic per una linea). Esc per annullare.");
            Photo.InvalidateVisual(); PickMap.InvalidateVisual();
        };
        Photo.MaskChanged += () => { SaveSidecar(); ScheduleRender(); };
        PickMap.Picked += (pts, line) => AddPair(pts, line);

        // riquadri dei punti: clic = sceglie il punto, cestino = lo elimina
        PairsList.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is not Button b || b.DataContext is not PairRow r) return;
            if (b.Classes.Contains("pairdel")) { _file.Pairs.Remove(r.Pair); if (_sel == r.Pair) _sel = null; SaveSidecar(); Solve(); }
            else if (b.Classes.Contains("pairh"))
            {
                _sel = r.Pair;
                if (BuildingHeightAt(r.Pair) is { } hv) { r.Pair.Z = Math.Round(hv, 2); SaveSidecar(); Solve(); }
                else { Status("Nessun edificio con l'altezza vicino a questo punto."); RefreshPairsView(); }
            }
            else { _sel = _sel == r.Pair ? null : r.Pair; RefreshPairsView(); }
            e.Handled = true;
        });
        Body.SizeChanged += (_, _) => LayoutStep();
        CameraText.PropertyChanged += (_, e) =>
        {
            if (e.Property != TextBlock.TextProperty) return;
            CameraText2.Text = CameraText.Text;
            // nella fascia in basso su una riga sola
            if (CameraText.Text is { } t && t.Contains('\n')) CameraText.Text = t.Replace("\n", "  ·  ");
        };
        // quota direttamente nel riquadro del punto
        PairsList.AddHandler(NumericUpDown.ValueChangedEvent, (_, e) =>
        {
            if (_updating || e.Source is not NumericUpDown nu || nu.DataContext is not PairRow r || nu.Value is not { } v) return;
            if (Math.Abs(r.Pair.Z - (double)v) < 1e-9) return;
            r.Pair.Z = (double)v; _sel = r.Pair; SaveSidecar(); Solve();
        });
        KeyDown += (_, e) =>
        {
            if (Photo.Mode == PhotoMode.Insert && !Photo.MaskMode && Photo.MaskSel >= 0 && e.Key == Key.Delete) { DeleteSelectedMask(); e.Handled = true; return; }
            if (Photo.MaskMode)
            {
                if (e.Key == Key.Enter && Photo.FinishMaskDraft()) { e.Handled = true; return; }
                if (e.Key == Key.Escape) { if (Photo.MaskDraft.Count > 0) { Photo.MaskDraft.Clear(); Photo.InvalidateVisual(); UpdateMaskInfo(); } else SetMaskMode(false); e.Handled = true; return; }
                if (e.Key is Key.Delete or Key.Back && Photo.MaskSel >= 0) { DeleteSelectedMask(); e.Handled = true; return; }
            }
            if (e.Key == Key.Escape && Photo.DeformMode) { SetDeform(false); return; }
            if (e.Key == Key.Escape) { _guideActive = false; _pendingPhoto = null; Photo.Pending = null; PickMap.AwaitingPick = false; UpdateGuide(); SetBrush(BrushMode.None); Photo.InvalidateVisual(); PickMap.InvalidateVisual(); }
            if (e.Key == Key.Delete && _sel != null && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not NumericUpDown) { _file.Pairs.Remove(_sel); _sel = null; SaveSidecar(); Solve(); }
        };
        CloseViewBtn.Click += (_, _) => CloseRequested?.Invoke();
        ResetPointsBtn.Click += async (_, _) => await ResetPoints();
        NextStepBtn.Click += (_, _) => { ModeVerify.IsChecked = true; SetMode(PhotoMode.Verify); };
        VerifyDoneBtn.Click += (_, _) => { ModeInsert.IsChecked = true; SetMode(PhotoMode.Insert); };
        AddPointBtn.Click += (_, _) => { _guideActive = true; UpdateGuide(); Photo.Focus(); };
        ResetWarpBtn.Click += (_, _) =>
        {
            Photo.ClearWarp(); StoreWarp();
            Status("Deformazione annullata: il progetto è di nuovo come lo calcola la fotocamera.");
        };
        // «Deforma»: quattro clic posano i vertici del poligono, poi trascinandoli si deforma il progetto
        DeformBtn.Click += (_, _) => SetDeform(DeformBtn.IsChecked == true);
        Photo.PlacingProgress += () =>
        {
            int n = Photo.Placed.Count;
            Status(Photo.Placing
                ? $"Deforma: clic sul {n + 1}° vertice ({n} di 4)."
                : "I quattro vertici formavano un poligono non valido: clicca di nuovo quattro vertici girando attorno all'area.");
        };
        Photo.PolygonCreated += () =>
        {
            StoreWarp();
            Status("Poligono creato: trascina i suoi vertici per deformare il progetto e farlo combaciare con la foto (trascina dentro per spostarlo tutto).");
        };
        Photo.WarpChanged += () =>
        {
            StoreWarp();
            Status("Deformazione salvata. Clic fuori dal poligono per aggiungerne un altro; premi «Deforma» per uscire.");
        };
        AttachedToVisualTree += (_, _) =>
        {
            if (_ed?.Data != null) PickMap.ZoomTo(_ed.Project.Shown.Any()
                ? _ed.Project.Shown.Where(e => e.Polygon.Count > 0).Select(e => BBox.Of(e.Polygon)).Aggregate((a, b) => a.Union(b))
                : _ed.Extent());
            UpdateSliderTexts();
        };
    }

    double HeightHint => HeightHintCombo.SelectedIndex switch { 1 => 2.5, 2 => 6.0, _ => 1.7 };

    /// <summary>Foto appena aggiunta: niente punti e nessuna fotocamera calcolata.</summary>
    public bool IsNewPhoto => _file.Pairs.Count == 0 && Camera == null;

    /// <summary>Altezza di ripresa scelta fuori dal riquadro: 0 a piedi, 1 Street View, 2 finestra.</summary>
    public void SetHeightHintIndex(int i) => HeightHintCombo.SelectedIndex = Math.Clamp(i, 0, 2);
    V2 Origin => _ed?.Data?.Origin ?? new V2(0, 0);
    void Status(string s) => StatusText.Text = s;

    void UpdateSliderTexts()
    {
        ExposureText.Text = ExposureSlider.Value.ToString("0.00", It);
        ShadowText.Text = ShadowSlider.Value.ToString("0.00", It);
        OpacityText.Text = OpacitySlider.Value.ToString("0.00", It);
    }

    // ───────────── foto e file dei punti ─────────────

    async Task OpenPhotoDialog()
    {
        var res = await TopLevel.GetTopLevel(this)!.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Apri la foto della via", AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Immagini") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png" } } }
        });
        if (res.Count > 0 && res[0].TryGetLocalPath() is { } p) await OpenPhoto(p);
    }

    static string SidecarPath(string photo) => Path.ChangeExtension(photo, null) + ".fotoinserimento.json";
    static string MaskPath(string photo) => Path.ChangeExtension(photo, null) + ".maschera.png";
    static string CleanPath(string photo) => Path.ChangeExtension(photo, null) + ".senza_auto.png";

    public async Task OpenPhoto(string path)
    {
        try
        {
            _photo = await Task.Run(() => Rgba.Load(path));
            _photoPath = path;
            _mask = File.Exists(MaskPath(path)) ? Rgba.Load(MaskPath(path)) : new Rgba(_photo.W, _photo.H);
            if (_mask.W != _photo.W || _mask.H != _photo.H) _mask = new Rgba(_photo.W, _photo.H);
            _clean = File.Exists(CleanPath(path)) ? Rgba.Load(CleanPath(path)) : null;
            if (_clean != null && (_clean.W != _photo.W || _clean.H != _photo.H)) _clean = null;
            _file = File.Exists(SidecarPath(path)) ? PhotoInsertFile.Load(SidecarPath(path)) : new PhotoInsertFile { CameraHeightHint = HeightHint };
            _file.Photo = Path.GetFileName(path);
            _updating = true;
            HeightHintCombo.SelectedIndex = _file.CameraHeightHint >= 5 ? 2 : _file.CameraHeightHint >= 2.2 ? 1 : 0;
            CleanCheck.IsEnabled = true; CleanCheck.IsChecked = false;   // all'apertura si vede la foto originale
            _updating = false;
            Photo.Photo = PhotoCanvas.ToBitmap(_photo);
            Photo.Mask = _mask; Photo.RefreshMaskBitmap();
            Photo.Result = null; _cam = null;
            Photo.LayerBmp = Photo.BaseBmp = Photo.FrontBmp = null;
            Photo.ClearWarp();
            Photo.WarpBase = _file.WarpBase is { Length: 9 } wb ? wb : _file.Warp is { Length: 8 } wq ? Homography.RectToQuad(_photo.W, _photo.H, wq) : null;
            if (_file.WarpSrc is { Length: 8 } ws && _file.WarpDst is { Length: 8 } wd) { Photo.PolySrc = ws; Photo.PolyDst = wd; }
            Photo.MaskPolys = (_file.Masks ?? new()).Where(m => m.Length >= 6).Select(m => Enumerable.Range(0, m.Length / 2).Select(k => new Point(m[2 * k], m[2 * k + 1])).ToList()).ToList();
            Photo.MaskSel = -1; Photo.MaskDraft.Clear();
            _updating = true; UsersCheck.IsChecked = _file.Users; _updating = false;
            UpdateMaskInfo();
            Photo.Fit();
            TitleText.Text = Path.GetFileName(path);
            Status($"Foto {Path.GetFileName(path)} ({_photo.W} × {_photo.H} px)." + (_file.Pairs.Count > 0 ? $" Ripresi {_file.Pairs.Count} punti salvati." : " Clicca un punto riconoscibile sulla foto."));
            Solve();
            PhotoOpened?.Invoke(path);
        }
        catch (Exception ex) { Status("Non riesco ad aprire la foto: " + ex.Message); }
    }

    void SaveSidecar()
    {
        if (_photoPath == null) return;
        try
        {
            _file.Mask = Path.GetFileName(MaskPath(_photoPath));
            _file.CameraHeightHint = HeightHint;
            _file.Camera = _cam is { } c ? PhotoCamera.FromArray(new[] { c.X + Origin.X, c.Y + Origin.Y, c.Z, c.Yaw, c.Pitch, c.Roll, c.F }, c.W, c.H) : null;
            _file.Save(SidecarPath(_photoPath));
            if (_mask != null) _mask.SavePng(MaskPath(_photoPath));
            Saved?.Invoke(_photoPath);
        }
        catch (Exception ex) { Status("Non riesco a salvare i punti accanto alla foto: " + ex.Message); }
    }

    // ───────────── punti ─────────────

    void AddPair(List<V2> pts, bool line)
    {
        if (_pendingPhoto is not { } p || _photo == null) return;
        _guideActive = false;   // punto inserito: le cornici si spengono fino al prossimo «Aggiungi»
        var pair = new ControlPair
        {
            U = Math.Round(p.X, 1), V = Math.Round(p.Y, 1), Kind = line ? PairKind.Line : PairKind.Point,
            Map = pts.Select(v => new[] { Math.Round(v.X + Origin.X, 3), Math.Round(v.Y + Origin.Y, 3) }).ToList(),
            Note = line ? "linea" : "punto"
        };
        _file.Pairs.Add(pair);
        _sel = pair;
        _pendingPhoto = null; Photo.Pending = null; PickMap.AwaitingPick = false; UpdateGuide();
        SaveSidecar();
        Solve();
    }

    double? BuildingHeightAt(ControlPair pair)
    {
        if (_ed?.Data == null || pair.Map.Count == 0) return null;
        var q = new V2(pair.Map[0][0] - Origin.X, pair.Map[0][1] - Origin.Y);
        var pt = new NetTopologySuite.Geometries.Point(q.X, q.Y);
        double? best = null; double bd = 1.0;
        foreach (var l in _ed.Data.Layers.Where(l => (LayerRole)l.Role is LayerRole.Edifici3D or LayerRole.Muri))
            foreach (var lp in l.Polys)
            {
                if (lp.Height is not (> 0.5 and < 400)) continue;
                double d = lp.Poly.Distance(pt);
                if (d < bd || (d == 0 && best != null && lp.Height > best)) { bd = d; best = lp.Height; }
            }
        return best;
    }

    void RefreshPairsView()
    {
        UpdateGuide();
        _updating = true;
        try
        {
            _rows.Clear();
            int n = 1;
            foreach (var p in _file.Pairs)
            {
                string kind = p.Kind == PairKind.Line ? "linea" : "punto";
                string z = Math.Abs(p.Z) > 1e-6 ? $" · quota {p.Z.ToString("0.0", It)} m" : " · a terra";
                string err = double.IsNaN(p.Residual) || _cam == null ? "" : $"{p.Residual.ToString("0.0", It)} px";
                IBrush brush = double.IsNaN(p.Residual) || _cam == null ? Brushes.Gray : p.Residual < 6 ? new SolidColorBrush(Color.Parse("#5EE09A")) : p.Residual < 15 ? new SolidColorBrush(Color.Parse("#FFB547")) : new SolidColorBrush(Color.Parse("#FF6B6B"));
                IBrush frame = p == _sel ? (IBrush)this.FindResource("AccentBrush")! : Brushes.Transparent;
                _rows.Add(new PairRow(p, n++, (string.IsNullOrWhiteSpace(p.Note) || p.Note is "punto" or "linea" ? kind : p.Note) + z, err, brush, frame));
            }

            // marcatori sulla foto e sulla mappa
            Photo.Marks = _file.Pairs.Select((p, i) =>
            {
                Point? pred = null;
                if (_cam != null && p.Kind == PairKind.Point && p.Map.Count > 0)
                {
                    var pr = _cam.Project(p.Map[0][0] - Origin.X, p.Map[0][1] - Origin.Y, p.Z);
                    if (pr.depth > 0) pred = new Point(pr.u, pr.v);
                }
                return (i + 1, new Point(p.U, p.V), pred, p == _sel);
            }).ToList();
            PickMap.Marks = _file.Pairs.Select((p, i) => (i + 1, p.Map.Select(m => new V2(m[0] - Origin.X, m[1] - Origin.Y)).ToList(), p.Kind == PairKind.Line, p == _sel)).ToList();
            PickMap.Camera = _cam;
            BuildWire();
            Photo.InvalidateVisual(); PickMap.InvalidateVisual();
        }
        finally { _updating = false; }
    }

    // ───────────── calcolo della fotocamera ─────────────

    void Solve()
    {
        if (_photo == null) { RefreshPairsView(); return; }
        _solveCts?.Cancel();
        var cts = _solveCts = new CancellationTokenSource();
        var pairs = _file.Pairs.ToList(); var origin = Origin; int w = _photo.W, h = _photo.H; double hint = HeightHint;
        var start = _cam;
        int eq = pairs.Sum(p => p.Kind == PairKind.Point ? 2 : 1);
        if (eq < 6)
        {
            _cam = null;
            CameraText.Text = $"Fotocamera non ancora calcolata: servono altri punti ({pairs.Count} inseriti; minimo 3, meglio 6–8).";
            RefreshPairsView();
            return;
        }
        CameraText.Text = "Calcolo della fotocamera…";
        Task.Run(() => CameraSolver.Solve(pairs, origin, w, h, hint, start)).ContinueWith(t =>
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (cts.IsCancellationRequested) return;
                if (t.Exception != null || t.Result == null) { CameraText.Text = "Calcolo non riuscito: controlla i punti."; _cam = null; RefreshPairsView(); return; }
                var r = t.Result;
                _cam = r.Camera;
                for (int i = 0; i < pairs.Count; i++) pairs[i].Residual = r.PairResiduals[i];
                var c = r.Camera;
                CameraText.Text = $"Fotocamera: E {(c.X + origin.X).ToString("0.0", It)}  N {(c.Y + origin.Y).ToString("0.0", It)}  ·  quota {c.Z.ToString("0.00", It)} m\n" +
                                  $"direzione {Bearing(c.Yaw)}  ·  inclinazione {c.Pitch.ToString("0.0", It)}°  ·  campo {c.HFov.ToString("0", It)}°\n" +
                                  $"Errore medio {r.Rms.ToString("0.0", It)} px" + (r.Warning != null ? "\n⚠ " + r.Warning : r.Rms < 6 ? " · buono" : "");
                SaveSidecar();
                RefreshPairsView();
                if (Photo.Mode == PhotoMode.Insert) ScheduleRender();
                Status(r.Rms < 6 ? "Fotocamera calcolata. Controlla in «Verifica» che il disegno della mappa combaci con la foto, poi passa a «Fotoinserimento»."
                                 : "Fotocamera calcolata, ma l'errore è alto: il punto con l'errore maggiore (in rosso) è probabilmente sbagliato.");
            });
        });
        RefreshPairsView();
    }

    static string Bearing(double yawDeg)
    {
        // yaw: 0 = Est, antiorario → azimut: 0 = Nord, orario
        double az = ((90 - yawDeg) % 360 + 360) % 360;
        string[] n = { "N", "NE", "E", "SE", "S", "SO", "O", "NO" };
        return $"{n[(int)Math.Round(az / 45) % 8]} ({az.ToString("0", It)}°)";
    }

    // ───────────── verifica: disegno della mappa sulla foto ─────────────

    void BuildWire()
    {
        Photo.Wire.Clear();
        if (_cam == null || _ed?.Data == null) return;
        var red = new SolidColorBrush(Color.FromArgb(220, 255, 64, 64));
        var yellow = new SolidColorBrush(Color.FromArgb(220, 255, 214, 0));
        var cyan = new SolidColorBrush(Color.FromArgb(220, 0, 229, 255));
        var blue = new SolidColorBrush(Color.FromArgb(240, 41, 121, 255));
        void Seg(V2 a, V2 b, double z, IBrush col, double w)
        {
            var s = _cam.ProjectSegment(a.X, a.Y, z, b.X, b.Y, z);
            if (s is { } r) Photo.Wire.Add((new Point(r.a.u, r.a.v), new Point(r.b.u, r.b.v), col, w));
        }
        var camP = new V2(_cam.X, _cam.Y);
        foreach (var l in _ed.Data.Layers.Where(l => (LayerRole)l.Role is LayerRole.Muri or LayerRole.Marciapiedi or LayerRole.Edifici3D))
        {
            bool walls = (LayerRole)l.Role == LayerRole.Muri;
            foreach (var r in l.Rings)
            {
                if (!r.Box.Contains(camP, 300)) continue;
                for (int i = 0; i < r.Pts.Count; i++)
                {
                    int j = (i + 1) % r.Pts.Count; if (!r.Closed && j == 0) break;
                    Seg(r.Pts[i], r.Pts[j], 0, (LayerRole)l.Role == LayerRole.Marciapiedi ? cyan : red, walls ? 1.4 : 1);
                }
            }
            if ((LayerRole)l.Role == LayerRole.Edifici3D)
                foreach (var lp in l.Polys)
                {
                    if (lp.Height is not (> 0.5 and < 400)) continue;
                    var c = lp.Poly.ExteriorRing.Coordinates;
                    if (!new BBox(c.Min(q => q.X), c.Min(q => q.Y), c.Max(q => q.X), c.Max(q => q.Y)).Contains(camP, 300)) continue;
                    for (int i = 0; i + 1 < c.Length; i++) Seg(new V2(c[i].X, c[i].Y), new V2(c[i + 1].X, c[i + 1].Y), lp.Height, yellow, 1);
                }
        }
        foreach (var e in _ed.Project.Shown.Where(e => e.Polygon.Count >= 3))
            for (int i = 0; i < e.Polygon.Count; i++) Seg(e.Polygon[i], e.Polygon[(i + 1) % e.Polygon.Count], 0.02, blue, 2);
    }

    // ───────────── modalità, pennello, resa ─────────────

    void SetMode(PhotoMode m)
    {
        Photo.Mode = m;
        ModePoints.IsChecked = m == PhotoMode.Points; ModeVerify.IsChecked = m == PhotoMode.Verify; ModeInsert.IsChecked = m == PhotoMode.Insert;
        ResetWarpBtn.IsVisible = DeformBtn.IsVisible = MaskModeBtn.IsVisible = CleanCheck.IsVisible = ExportBtn.IsVisible = m == PhotoMode.Insert;
        HeightHintRow.IsVisible = CtxRight.IsVisible = CtxLeft.IsVisible = CtxCenter.IsVisible = m == PhotoMode.Points;
        // passo 1: foto e mappa affiancate, punti sotto; passi 2 e 3: foto grande, a destra verifica o resa e maschere
        bool pts = m == PhotoMode.Points;
        MapBox.IsVisible = PointsPanel.IsVisible = pts;
        SidePanel.IsVisible = !pts;
        VerifySection.IsVisible = m == PhotoMode.Verify;
        RenderSection.IsVisible = MasksSection.IsVisible = ToolsSection.IsVisible = m == PhotoMode.Insert;
        bool ver = m == PhotoMode.Verify;
        Grid.SetRowSpan(PhotoBox, pts || ver ? 1 : 2);
        VerifyDoneBtn.IsVisible = VerifyGuide.IsVisible = ver;
        if (!pts)
        {
            Body.ColumnDefinitions[0].Width = new GridLength(1, GridUnitType.Star);
            Body.ColumnDefinitions[1].Width = new GridLength(0);
            Body.ColumnDefinitions[2].Width = new GridLength(380);
            MapBox.Width = double.NaN;
        }
        SideScroll.Offset = new Vector(0, 0);
        LayoutStep();
        UpdateGuide();
        if (m != PhotoMode.Insert && Photo.DeformMode) SetDeform(false);
        if (m != PhotoMode.Insert && Photo.MaskMode) SetMaskMode(false);
        if (m == PhotoMode.Insert)
        {
            if (_cam == null) Status("Prima calcola la fotocamera con almeno 4 punti di controllo.");
            else ScheduleRender(0);
        }
        else if (m == PhotoMode.Verify)
            Status("Se le linee combaciano con la foto, la fotocamera è giusta.");
        Photo.InvalidateVisual();
    }

    /// <summary>Al passo 1 foto e mappa sono due riquadri 16:9 della stessa altezza, in alto; negli altri la foto prende tutto lo spazio.</summary>
    /// <summary>
    /// Guida ai punti: cornice verde e titolo sul riquadro dove cliccare adesso (prima la foto, poi la mappa) finché non ci
    /// sono almeno 3 punti; il riquadro della mappa si illumina sempre quando aspetta il punto corrispondente.
    /// Con 3 punti o più compare «Prosegui».
    /// </summary>
    void UpdateGuide()
    {
        bool pts = Photo.Mode == PhotoMode.Points;
        bool waitMap = pts && _pendingPhoto != null;
        bool waitPhoto = pts && !waitMap && _guideActive;
        int n = _file.Pairs.Count;
        AddPointText.Text = n == 0 ? "Per calibrare l'immagine sono necessari almeno 3 punti.\nProcedi inserendo il primo punto"
                          : n < 3 ? $"Aggiungi\npunto ({n}/3)" : "Aggiungi\npunto";
        AddPointBtn.Width = n == 0 ? 300 : double.NaN;
        IBrush on = (IBrush)this.FindResource("AccentBrush")!, off = (IBrush)this.FindResource("CardBorder")!;
        bool maskDraw = Photo.Mode == PhotoMode.Insert && Photo.MaskMode;
        bool sideOn = Photo.Mode == PhotoMode.Insert && !Photo.MaskMode;
        bool photoOn = waitPhoto || Photo.Mode == PhotoMode.Verify || maskDraw;
        // passo 3: verde sulla colonna delle regolazioni; mentre si disegna una maschera il verde passa sulla foto
        MaskGuide.IsVisible = maskDraw; SideGuide.IsVisible = sideOn;
        SidePanel.BorderBrush = sideOn ? on : off; SidePanel.BorderThickness = new Thickness(sideOn ? 3 : 1, sideOn ? 3 : 0, sideOn ? 3 : 0, sideOn ? 3 : 0);
        PhotoBox.BorderBrush = photoOn ? on : off; PhotoBox.BorderThickness = new Thickness(photoOn ? 3 : 1);
        MapBox.BorderBrush = waitMap ? on : off; MapBox.BorderThickness = new Thickness(waitMap ? 3 : 1);
        PhotoGuide.IsVisible = waitPhoto; MapGuide.IsVisible = waitMap;
        // mentre si clicca su foto e mappa il pulsante si spegne (il verde è sul riquadro dove cliccare)
        AddPointBtn.Classes.Set("primary", !(waitPhoto || waitMap));
        NextStepBtn.IsVisible = pts && _file.Pairs.Count >= 3;
    }

    void LayoutStep()
    {
        if (Photo.Mode == PhotoMode.Points)
        {
            // foto 16:9 a sinistra; la mappa è alta come la foto e larga quanto lo spazio che resta (almeno 360 px)
            double W = Body.Bounds.Width;
            double h = Math.Max(120, Math.Min((W - 12 - Math.Max(360, W * 0.25)) * 9 / 16, Body.Bounds.Height - 200));
            PhotoBox.Height = MapBox.Height = h;
            MapBox.Width = double.NaN;
            Body.ColumnDefinitions[0].Width = new GridLength(h * 16 / 9);
            Body.ColumnDefinitions[1].Width = new GridLength(12);
            Body.ColumnDefinitions[2].Width = new GridLength(1, GridUnitType.Star);
            Photo.CenterVertically = true;
            PhotoBox.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            PhotoBox.Width = double.NaN;
        }
        else if (Photo.Mode is PhotoMode.Verify or PhotoMode.Insert)
        {
            // passo 2: la cornice verde abbraccia la foto; sotto resta posto per «Punti corretti, procedi»
            double W = Math.Max(200, Body.Bounds.Width - 380), H = Body.Bounds.Height;
            double ar = _photo != null && _photo.W > 0 ? (double)_photo.H / _photo.W : 9.0 / 16;
            double h = Math.Max(120, Math.Min(W * ar, H - (Photo.Mode == PhotoMode.Verify ? 100 : 0)));
            PhotoBox.Height = h; PhotoBox.Width = Math.Min(W, h / ar);
            PhotoBox.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
            Photo.CenterVertically = true;
        }
        else
        {
            PhotoBox.Height = PhotoBox.Width = double.NaN;
            PhotoBox.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Stretch;
            Photo.CenterVertically = false;
        }
    }

    void SetBrush(BrushMode b)
    {
        Photo.Brush = b;
        if (b != BrushMode.None) Status("Dipingi sulla foto ciò che deve restare davanti al progetto (auto, persone, pali). Ctrl+rotella cambia la dimensione del pennello.");
        Photo.InvalidateVisual();
    }

    PhotoRenderOptions RenderOptions() => new()
    {
        Exposure = ExposureSlider.Value, ShadowTransfer = ShadowSlider.Value, Opacity = OpacitySlider.Value,
        Markings = MarkingsCheck.IsChecked == true, BikeSymbols = BikeSymCheck.IsChecked == true,
        Trees = TreesCheck.IsChecked == true
    };

    // ───────────── maschere a poligono ─────────────

    void SetMaskMode(bool on)
    {
        if (on && Photo.DeformMode) SetDeform(false);
        MaskModeBtn.IsChecked = on;
        Photo.MaskMode = on;
        if (!on) Photo.MaskDraft.Clear();
        if (on && HideMasksCheck.IsChecked == true) HideMasksCheck.IsChecked = false;
        UpdateMaskInfo();
        UpdateGuide();
        Status(on ? "Nuova maschera: clic sui vertici attorno a ciò che deve stare davanti al progetto; doppio clic, Invio o clic sul primo vertice per chiuderla; Esc annulla."
                  : "Clic su una maschera per sceglierla; trascina i vertici o l'interno per correggerla.");
        Photo.InvalidateVisual();
    }

    void DeleteSelectedMask()
    {
        if (Photo.MaskSel < 0 || Photo.MaskSel >= Photo.MaskPolys.Count) return;
        Photo.MaskPolys.RemoveAt(Photo.MaskSel); Photo.MaskSel = -1;
        StoreMasks(); ScheduleRender(0); Photo.InvalidateVisual();
    }

    void StoreMasks()
    {
        _file.Masks = Photo.MaskPolys.Count == 0 ? null : Photo.MaskPolys.Select(m => m.SelectMany(q => new[] { Math.Round(q.X, 1), Math.Round(q.Y, 1) }).ToArray()).ToList();
        SaveSidecar();
        UpdateMaskInfo();
    }

    readonly ObservableCollection<MaskRow> _maskRows = new();

    void UpdateMaskInfo()
    {
        _maskRows.Clear();
        IBrush sel = new SolidColorBrush(Color.Parse("#4000B8D4")), none = (IBrush)this.FindResource("CardBackground")!;
        for (int i = 0; i < Photo.MaskPolys.Count; i++) _maskRows.Add(new MaskRow(i, i == Photo.MaskSel ? sel : none));
    }

    /// <summary>Maschera usata per il disegno: quella dipinta (auto, persone) più i poligoni.</summary>
    Rgba? EffectiveMask() => EffectiveMask(_mask, Photo.MaskPolys.Select(q => q.ToList()).ToList());

    static Rgba? EffectiveMask(Rgba? _mask, List<List<Point>> polys)
    {
        if (_mask == null || polys.Count == 0) return _mask;
        var m = new Rgba(_mask.W, _mask.H);
        Array.Copy(_mask.Px, m.Px, m.Px.Length);
        var info = new SkiaSharp.SKImageInfo(m.W, m.H, SkiaSharp.SKColorType.Alpha8, SkiaSharp.SKAlphaType.Premul);
        using var bmp = new SkiaSharp.SKBitmap(info);
        using (var cv = new SkiaSharp.SKCanvas(bmp))
        using (var paint = new SkiaSharp.SKPaint { Color = SkiaSharp.SKColors.White, IsAntialias = true, Style = SkiaSharp.SKPaintStyle.Fill })
        {
            cv.Clear(SkiaSharp.SKColors.Transparent);
            foreach (var poly in polys.Where(q => q.Count >= 3))
            {
                using var path = new SkiaSharp.SKPath();
                path.MoveTo((float)poly[0].X, (float)poly[0].Y);
                foreach (var q in poly.Skip(1)) path.LineTo((float)q.X, (float)q.Y);
                path.Close();
                cv.DrawPath(path, paint);
            }
        }
        var a = bmp.Bytes; int rowBytes = bmp.RowBytes;
        for (int y = 0; y < m.H; y++)
            for (int x = 0; x < m.W; x++)
            {
                byte v = a[y * rowBytes + x];
                int i = 4 * (y * m.W + x) + 3;
                if (v > m.Px[i]) m.Px[i] = v;
            }
        return m;
    }

    void ScheduleRender(int delayMs = 250)
    {
        if (Photo.Mode != PhotoMode.Insert || _cam == null) return;
        _renderTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, async (_, _) => { _renderTimer!.Stop(); await RenderNow(); });
        _renderTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, delayMs));
        _renderTimer.Stop(); _renderTimer.Start();
    }

    public async Task<PhotoRender.Result?> RenderNow()
    {
        if (_cam == null || _photo == null || _ed == null) return null;
        if (_rendering) { _renderAgain = true; return null; }
        _rendering = true;
        Status("Disegno del progetto sulla foto…");
        try
        {
            var cam = _cam; var photo = CleanCheck.IsChecked == true && _clean != null ? _clean : _photo; var o = RenderOptions();
            bool wantUsers = UsersCheck.IsChecked == true; var project = _ed.Project;
            var baseMask = _mask; var polys = Photo.MaskPolys.Select(q => q.ToList()).ToList();
            var mask = await Task.Run(() => EffectiveMask(baseMask, polys));
            if (wantUsers) o.Users = await Task.Run(() => View3D.UsersForVr(project));
            var res = await Task.Run(() => PhotoRender.Render(cam, photo, mask, _ed.Project, _ed.Data, o));
            var front = await Task.Run(() => FrontOf(photo, mask));
            Photo.Result = PhotoCanvas.ToBitmap(res.Composite);
            Photo.LayerBmp = PhotoCanvas.ToBitmap(res.Raw);
            Photo.BaseBmp = PhotoCanvas.ToBitmap(photo);
            Photo.FrontBmp = front != null ? PhotoCanvas.ToBitmap(front) : null;
            Photo.InvalidateVisual();
            Status("Fotoinserimento pronto. Se non combacia, premi «Deforma», clicca quattro vertici sulla foto e trascinali per deformare il progetto; poi «Esporta immagine».");
            return res;
        }
        catch (Exception ex) { Status("Disegno non riuscito: " + ex.Message); return null; }
        finally
        {
            _rendering = false;
            if (_renderAgain) { _renderAgain = false; ScheduleRender(); }
        }
    }

    async Task Export()
    {
        if (_cam == null || _photoPath == null) { Status("Prima calcola la fotocamera."); return; }
        var f = await TopLevel.GetTopLevel(this)!.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Esporta il fotoinserimento", SuggestedFileName = Path.GetFileNameWithoutExtension(_photoPath) + "_progetto.png",
            DefaultExtension = "png", ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType("PNG") { Patterns = new[] { "*.png" } }, new FilePickerFileType("JPEG") { Patterns = new[] { "*.jpg" } } }
        });
        if (f?.TryGetLocalPath() is not { } path) return;
        await ExportTo(path);
    }

    public async Task ExportTo(string path)
    {
        while (_rendering) await Task.Delay(50);   // si aspetta un eventuale disegno in corso
        var res = await RenderNow();
        if (res == null || _photo == null) return;
        var basePhoto = CleanCheck.IsChecked == true && _clean != null ? _clean : _photo;
        var warp = Photo.HasWarp ? Photo.WarpMatrix : null; var mask = EffectiveMask();
        await Task.Run(() =>
        {
            Rgba comp = res.Composite, layer = res.Layer;
            if (warp != null) (comp, layer) = PhotoRender.ApplyWarp(res.Raw, basePhoto, mask, warp);
            comp.SavePng(path);
            layer.SavePng(Path.ChangeExtension(path, null) + "_livello.png");
        });
        SaveSidecar();
        Status($"Esportati {Path.GetFileName(path)} e {Path.GetFileNameWithoutExtension(path)}_livello.png (solo il progetto, con trasparenza, per il fotoritocco).");
    }

    // ───────────── rimozione delle auto ─────────────

    public async Task<bool> RemoveCars()
    {
        if (_removing) return false;
        if (_cam == null || _photo == null || _photoPath == null || _ed == null) { Status("Per riconoscere le auto sul progetto serve la fotocamera: inserisci prima i punti di controllo."); return false; }
        if (!_ed.Project.Shown.Any(e => e.Polygon.Count >= 3)) { Status("Nel progetto non ci sono ancora elementi disegnati: nessuna auto da togliere."); return false; }
        var dir = CarRemoval.FindModels();
        if (dir == null)
        {
            // la prima volta: si propone di scaricare i modelli (una volta sola)
            if (TopLevel.GetTopLevel(this) is Window owner) dir = await new ModelDownloadWindow().ShowDialog<string?>(owner);
            if (dir == null || CarRemoval.FindModels() is not { } found)
            {
                Status("Per togliere le auto servono i modelli: spunta di nuovo «Rimuovi auto» per scaricarli.");
                return false;
            }
            dir = found;
        }
        _removing = true; CleanCheck.IsEnabled = false;
        try
        {
            var cam = _cam; var photo = _photo; var project = _ed.Project;
            var prog = new Progress<string>(m => Status(m + " (la prima volta può richiedere circa un minuto)"));
            var r = await Task.Run(() => CarRemoval.Run(photo, cam, project, dir, prog));
            if (_photo != photo) return false;   // nel frattempo è stata aperta un'altra foto
            _clean = r.Clean;
            // le auto rimaste e le persone passano davanti al progetto; dove le auto sono state tolte la maschera si svuota
            _mask ??= new Rgba(photo.W, photo.H);
            for (int i = 0; i < photo.W * photo.H; i++)
            {
                if (r.Front[i]) _mask.Px[4 * i + 3] = 255;
                else if (r.Removed[i]) _mask.Px[4 * i + 3] = 0;
            }
            Photo.Mask = _mask; Photo.RefreshMaskBitmap();
            await Task.Run(() => _clean.SavePng(CleanPath(_photoPath)));
            SaveSidecar();
            _updating = true; CleanCheck.IsEnabled = true; CleanCheck.IsChecked = true; _updating = false;
            int nRem = r.Detections.Count(d => d.Remove), nKeep = r.Detections.Count - nRem;
            SetMode(PhotoMode.Insert);
            await RenderNow();
            Status(nRem == 0
                ? $"Nessuna auto tocca i tracciati del progetto. {nKeep} oggetti (auto, persone) sono stati aggiunti alla maschera e passano davanti al progetto."
                : $"Tolte {nRem} auto che toccavano il progetto e ricostruita la foto ({r.Time.TotalSeconds:0} s). Altri {nKeep} oggetti restano e passano davanti al progetto (maschera). " +
                  "Togli il segno a «Rimuovi auto» per rivedere la foto originale.");
            return true;
        }
        catch (Exception ex) { Status("Rimozione delle auto non riuscita: " + ex.Message); return false; }
        finally { _removing = false; CleanCheck.IsEnabled = true; }
    }

    // per le prove automatiche
    /// <summary>Foto aperta nella finestra (null finché non se ne apre una).</summary>
    public string? PhotoPath => _photoPath;
    public event Action<string>? PhotoOpened;
    /// <summary>«Mappa»: si torna alla mappa.</summary>
    public event Action? CloseRequested;
    public event Action<string>? Saved;
    public PhotoInsertFile File_ => _file;
    public PhotoCamera? Camera => _cam;
    public PhotoCanvas PhotoCanvasView => Photo;
    public void SetModeForTest(PhotoMode m) => SetMode(m);

    /// <summary>«Reset»: dopo conferma toglie tutti i punti di controllo e la fotocamera e torna al passo 1 · Punti.</summary>
    async Task ResetPoints()
    {
        if (_photo == null) { Status("Apri prima una foto."); return; }
        int n = _file.Pairs.Count;
        if (n == 0 && _cam == null) { SetMode(PhotoMode.Points); Status("Non ci sono punti da eliminare: clicca un punto riconoscibile sulla foto."); return; }
        if (TopLevel.GetTopLevel(this) is not Window owner || !await Confirm(owner, "Ricominciare da capo?",
                (n == 1 ? "Viene eliminato il punto di controllo" : $"Vengono eliminati tutti i punti di controllo ({n})") + " e la fotocamera calcolata. La maschera e la foto senza auto restano.", "Elimina i punti"))
            return;
        _solveCts?.Cancel();
        _file.Pairs.Clear(); _sel = null; _cam = null;
        Photo.ClearWarp(); _file.Warp = _file.WarpBase = _file.WarpSrc = _file.WarpDst = null; Photo.LayerBmp = Photo.BaseBmp = Photo.FrontBmp = null;
        _guideActive = false; _pendingPhoto = null; Photo.Pending = null; PickMap.AwaitingPick = false; UpdateGuide();
        Photo.Result = null;
        SetMode(PhotoMode.Points);
        SaveSidecar();
        Solve();
        Photo.InvalidateVisual(); PickMap.InvalidateVisual();
        Status($"Punti eliminati ({n}). Ricomincia: clicca un punto riconoscibile sulla foto, poi lo stesso punto sulla mappa.");
    }

    static async Task<bool> Confirm(Window owner, string title, string text, string okText)
    {
        bool ok = false;
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var yes = new Button { Content = okText, Classes = { "primary" }, MinWidth = 110, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var no = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true, IsDefault = true };
        yes.Click += (_, _) => { ok = true; dlg.Close(); };
        no.Click += (_, _) => dlg.Close();
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 460,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { no, yes } }
                }
            }
        };
        await dlg.ShowDialog(owner);
        return ok;
    }


    /// <summary>Ciò che sta davanti al progetto: la foto dove c'è la maschera (auto, persone), trasparente altrove.</summary>
    static Rgba? FrontOf(Rgba photo, Rgba? mask)
    {
        if (mask == null || mask.W != photo.W || mask.H != photo.H) return null;
        var f = new Rgba(photo.W, photo.H); bool any = false;
        for (int i = 0; i < photo.W * photo.H; i++)
        {
            byte a = mask.Px[4 * i + 3];
            if (a == 0) continue;
            any = true;
            f.Px[4 * i] = photo.Px[4 * i]; f.Px[4 * i + 1] = photo.Px[4 * i + 1]; f.Px[4 * i + 2] = photo.Px[4 * i + 2]; f.Px[4 * i + 3] = a;
        }
        return any ? f : null;
    }


    /// <summary>La deformazione (parte fissata e poligono) si salva con il fotoinserimento.</summary>
    void StoreWarp()
    {
        _file.Warp = null;
        _file.WarpBase = Photo.WarpBase;
        _file.WarpSrc = Photo.PolySrc; _file.WarpDst = Photo.PolyDst;
        if (!Photo.HasWarp && Photo.PolySrc == null) _file.WarpBase = null;
        SaveSidecar();
        Photo.InvalidateVisual();
    }


    /// <summary>Entra o esce dalla modalità «Deforma» (il pulsante resta verde finché è attiva).</summary>
    void SetDeform(bool on)
    {
        if (on && Photo.MaskMode) SetMaskMode(false);
        if (on && Photo.LayerBmp == null)
        {
            on = false;
            Status("Aspetta che il progetto sia disegnato sulla foto, poi premi «Deforma».");
        }
        DeformBtn.IsChecked = on;
        Photo.DeformMode = on;
        if (!on)
        {
            if (Photo.Placing) Photo.CancelPlacing();
            if (Photo.LayerBmp != null) Status(Photo.HasWarp ? "Modalità Deforma chiusa: la deformazione resta applicata." : "Modalità Deforma chiusa.");
        }
        else if (Photo.PolyDst == null)
        {
            Photo.StartPlacing();
            Status("Deforma: clic sul 1° vertice del poligono (per esempio un angolo del marciapiede o della corsia). Premi «Deforma» o Esc per uscire.");
        }
        else Status("Deforma: trascina i vertici del poligono per deformare il progetto, oppure clicca fuori dal poligono per crearne un altro. Premi «Deforma» o Esc per uscire.");
        Photo.InvalidateVisual();
    }

}
