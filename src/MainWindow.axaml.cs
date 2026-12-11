using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using CicloCAD.Controls;
using CicloCAD.Geometry;
using CicloCAD.IO;
using CicloCAD.Model;

namespace CicloCAD;

/// <summary>Riga dell'elenco elementi: aggiornata al suo posto, mai ricreata durante una selezione.</summary>
public class ElementRow : System.ComponentModel.INotifyPropertyChanged
{
    public Element El { get; }
    string _name = "", _area = "";
    IBrush _swatch = Brushes.Transparent;
    public ElementRow(Element el) => El = el;
    public string Name { get => _name; set => Set(ref _name, value, nameof(Name)); }
    public string Area { get => _area; set => Set(ref _area, value, nameof(Area)); }
    public IBrush Swatch { get => _swatch; set => Set(ref _swatch, value, nameof(Swatch)); }
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    void Set<T>(ref T field, T value, string name)
    {
        if (Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(name));
    }
}
public record TotalRow(string Label, string Value, IBrush Swatch);
/// <summary>Voce della tendina dei tipi: nome e quadratino del colore.</summary>
public record TypeItem(string Label, IBrush Swatch)
{
    public static TypeItem Of(ElementType t) => new(Element.TypeLabel(t), MapCanvas.Colors(t, 255).fill);
}

public partial class MainWindow : Window
{
    readonly Editor _ed = new();
    readonly ObservableCollection<ElementRow> _rows = new();
    readonly ObservableCollection<TotalRow> _totals = new();
    bool _updating;
    /// <summary>I livelli sono stati controllati e confermati: si possono tracciare i bordi e aggiungere elementi.</summary>
    bool _layersConfirmed;
    /// <summary>Il riquadro «Aggiungi elemento» è aperto (si apre dal pulsante sulla mappa).</summary>
    bool _addOpen;
    int _lastElemCount;
    public Editor Editor => _ed;
    public void ConfirmLayersForDemo() { _layersConfirmed = true; UpdatePanels(); }
    public MapCanvas MapView => Map;
    public void AttachDataForDemo(GpkgData d) { AttachLayers(d); Map.InvalidateBackground(); }
    static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public MainWindow()
    {
        InitializeComponent();
        Map.Editor = _ed;
        Map3D.Editor = _ed;
        _ed.StructureChanged += UpdatePanels;
        Map.PointerWorldMoved += w =>
        {
            CoordText.Text = w is { } v && _ed.Data != null
                ? $"E {(v.X + _ed.Data.Origin.X).ToString("0.00", It)}   N {(v.Y + _ed.Data.Origin.Y).ToString("0.00", It)}   ·   1 px = {(1 / Map.Scale).ToString("0.000", It)} m"
                : "";
        };

        TypeCombo.ItemsSource = Enum.GetValues<ElementType>().Where(t => t != ElementType.Indefinito).Select(Element.TypeLabel).ToList();
        TypeCombo.SelectedIndex = -1;
        TypeCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || TypeCombo.SelectedIndex < 0) return;
            var t = (ElementType)TypeCombo.SelectedIndex;
            _typeChosen = true;
            // si cambia solo l'elemento: la linea e la modalità restano
            if (_ed.Mode != Mode.Idle) Avalonia.Threading.Dispatcher.UIThread.Post(() => { _ed.SetDraftType(t); UpdatePanels(); });
            else UpdatePanels();
        };
        SelTypeCombo.ItemsSource = Element.Choosable.Select(TypeItem.Of).ToList();
        foreach (var tb in new[] { GroupSearch, PhotoSearch, SectionSearch, ElemSearch })
            tb.TextChanged += (_, _) => UpdatePanels();
        LeftTabs.SelectionChanged += (_, _) => { if (!_updating && LeftTabs.SelectedIndex >= 0 && LeftTabs.SelectedIndex != _leftTab) SetLeftTab(LeftTabs.SelectedIndex); };
        NewGroupBtn.Click += (_, _) => { _editGroupId = _ed.NewGroup().Id; _groupSig = ""; };
        SaveGroupBtn.Click += (_, _) => { if (_ed.FindGroup(_ed.AssignGroup) is { } sg) _ed.ToggleAssign(sg); Map.Focus(); };
        NewGroupFromSelBtn.Click += (_, _) => { _leftTab = 0; _editGroupId = _ed.GroupFromSelection().Id; _groupSig = ""; };
        AddToGroupBtn.Click += (_, _) =>
        {
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var g in _ed.Project.Groups)
            {
                var gg = g;
                var mi = new MenuItem { Header = g.Name, Icon = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(6), Background = new SolidColorBrush(Color.Parse(g.Color)) } };
                mi.Click += (_, _) => { _ed.AddSelectionToGroup(gg); Map.Focus(); };
                menu.Items.Add(mi);
            }
            menu.ShowAt(AddToGroupBtn);
        };
        SelGroupCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || SelGroupCombo.SelectedIndex < 0) return;
            int i = SelGroupCombo.SelectedIndex;
            int id = i == 0 ? 0 : _ed.Project.Groups[i - 1].Id;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ed.SetSelectedGroup(id));
        };
        SelTypeCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || SelTypeCombo.SelectedIndex < 0) return;
            if (SelTypeCombo.SelectedIndex >= Element.Choosable.Length) return;   // «Indefinito»
            var t = Element.Choosable[SelTypeCombo.SelectedIndex];
            // applicato dopo che la tendina si è chiusa
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ed.SetSelectedType(t));
        };
        DivCountBox.ValueChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se || DivCountBox.Value is not { } v) return;
            _ed.SetSelectedDividers((int)v, (DividerStyle)Math.Max(0, DivStyleCombo.SelectedIndex));
        };
        DivStyleCombo.SelectionChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se) return;
            int cnt = se.Dividers >= 0 ? se.Dividers : se.EffectiveDividers;
            var st = (DividerStyle)Math.Max(0, DivStyleCombo.SelectedIndex);
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ed.SetSelectedDividers(cnt, st));
        };
        StallCheck.IsCheckedChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se) return;
            _ed.SetSelectedStalls(StallCheck.IsChecked == true, se.StallLength);
        };
        void StallCol(StallColor c) { if (_ed.Selected is { } se) _ed.SetSelectedStalls(se.StallLines, se.StallLength, c); UpdatePanels(); }
        StallBlueBtn.Click += (_, _) => StallCol(StallColor.Blu);
        StallWhiteBtn.Click += (_, _) => StallCol(StallColor.Bianco);
        StallYellowBtn.Click += (_, _) => StallCol(StallColor.Giallo);
        MixedBtn.Click += (_, _) => { _ed.SetSelectedSeparated(false); UpdatePanels(); };
        SeparatedBtn.Click += (_, _) => { _ed.SetSelectedSeparated(true); UpdatePanels(); };
        HeightBox.ValueChanged += (_, _) =>
        {
            if (_updating || HeightBox.Value is not { } v) return;
            _ed.SetSelectedHeight((double)v);
        };
        StallLenBox.ValueChanged += (_, _) =>
        {
            if (_updating || _ed.Selected is not { } se || StallLenBox.Value is not { } v) return;
            if (se.Type == ElementType.Parcheggio) _ed.SetSelectedStalls(se.StallLines, (double)v);
            else _ed.SetSelectedStallShape((double)v, null);
        };
        StallAngleBox.ValueChanged += (_, _) =>
        {
            if (_updating || StallAngleBox.Value is not { } v) return;
            _ed.SetSelectedStallShape(null, (double)v);
        };
        DivAutoBtn.Click += (_, _) => { if (_ed.Selected is { } se) _ed.SetSelectedDividers(-1, se.DividerStyle); };
        ElementsList.ItemsSource = _rows;

        OpenGpkgBtn.Click += async (_, _) => await OpenGpkg();
        ClipMenu.Click += (_, _) => OpenClip(Array.Empty<string>());
        OpenGpkgMenu.Click += async (_, _) => await OpenGpkg();
        OpenProjMenu.Click += async (_, _) => await OpenProject();
        SetupDrop();
        SetupSupport();
        ConfirmLayersBtn.Click += (_, _) =>
        {
            _layersConfirmed = true;
            var p = _ed.Project;
            _ed.Message = p.Edges.All(e => e.Points.Count >= 2)
                ? "Livelli confermati. Premi «Aggiungi» in alto sulla mappa per disegnare un elemento."
                : "Livelli confermati. Premi «Aggiungi» in alto sulla mappa per disegnare un elemento.";
            _ed.NotifyAll();
        };
        EditLayersBtn.Click += (_, _) =>
        {
            if (_ed.Mode != Mode.Idle) { if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); else _ed.CancelDraft(); }
            // anche la modifica dei livelli è uno stato a sé
            if (Map3D.IsVisible) Toggle3D();
            ClosePhotoView();
            _addOpen = false;
            _ed.Selected = null; _ed.SelectedSection = null; _ed.SelectedMarking = null; _ed.SelectedDriveway = null; _ed.SelectedManeuver = null; _ed.ClearPick();
            _layersConfirmed = false;
            _ed.Message = "Modifica ruoli e visibilità dei livelli, poi conferma.";
            _ed.NotifyAll();
        };
        NewPhotoBtn.Click += async (_, _) => await NewPhoto();
        UndoMenu.Click += (_, _) => Undo();
        RedoMenu.Click += (_, _) => Redo();
        _ed.StructureChanged += ScheduleHistory;
        NewSectionBtn.Click += (_, _) => { _ed.StartSection(); Map.Focus(); };
        FlipSectionBtn.Click += (_, _) => _ed.FlipSection();
        SaveSectionPngBtn.Click += async (_, _) => await SaveSectionPng();
        DeleteSectionBtn.Click += (_, _) => { if (_ed.SelectedSection is { } s) _ed.DeleteSection(s); };
        CloseSectionBtn.Click += (_, _) => _ed.SelectSection(null);
        SectionNameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { RenameSection(); Map.Focus(); } };
        SectionNameBox.LostFocus += (_, _) => RenameSection();
        Closing += async (_, e) => await OnClosingAsk(e);
        InitMcp();
        Map.PhotoClicked += r => _ = OpenPhotoRef(r);
        Map.StreetViewRequested += (w, heading) => _ = OpenStreetView(w, heading);
        VrMenu.Click += (_, _) => OpenVr();
        HideFeaturesBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.HideFeatures) _ed.StopHideFeatures();
            else { _addOpen = false; _ed.StartHideFeatures(); }
            Map.InvalidateBackground(); Map.Focus();
        };
        ShowAllFeaturesBtn.Click += (_, _) => { _ed.ShowAllFeatures(); Map.InvalidateBackground(); };
        VrBtn.Click += (_, _) => OpenVr();
        Export3DMenu.Click += (_, _) =>
        {
            if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
            new Export3DWindow(_ed.Project, _ed.Data).ShowDialog(this);
        };
        OpenProjBtn.Click += async (_, _) => await OpenProject();
        // schermata di avvio: «Crea nuovo progetto» porta alla scelta della mappa di base, «Indietro» torna
        NewProjBtn.Click += (_, _) => ShowStartPage(true);
        StartBackBtn.Click += (_, _) => ShowStartPage(false);
        SaveProjMenu.Click += async (_, _) => await SaveProject(direct: true);
        SaveAsProjMenu.Click += async (_, _) => await SaveProject();
        ShareProjMenu.Click += (_, _) =>
        {
            if (_ed.Data == null) { Fail("Apri prima un progetto o un GeoPackage."); return; }
            new SharePackageWindow(_ed.Project, _ed.Data, _projectPath != null ? Path.GetFileNameWithoutExtension(_projectPath) : BaseName).ShowDialog(this);
        };
        ExportDxfMenu.Click += async (_, _) => await ExportDxf();
        ExportCsvMenu.Click += async (_, _) => await ExportCsv();
        ExportPdfMenu.Click += (_, _) =>
        {
            if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
            new ExportPdfWindow(this, _ed.Project, _projectPath != null ? Path.GetFileNameWithoutExtension(_projectPath) : BaseName).ShowDialog(this);
        };
        ZoomBtn.Click += (_, _) => { if (Map3D.IsVisible) Map3D.Fit(); else FitView(); };
        View3DBtn.Click += (_, _) => Toggle3D();
        BlenderBtn.Click += async (_, _) => await ExportBlender();
        BlenderRenderBtn.Click += (_, _) =>
        {
            if (BlenderJob() is not { } job) return;
            new BlenderRenderWindow(job.export, job.cam).Show(this);
        };
        PhotoRealBtn.Click += (_, _) =>
        {
            if (Map3D.PhotoSetup() is not { } ps) return;
            new PhotoRealWindow(ps.build, ps.camera, Map3D.Bounds.Width / Math.Max(1, Map3D.Bounds.Height)).Show(this);
        };
        UsersBtn.IsCheckedChanged += (_, _) => { Map3D.ShowUsers = UsersBtn.IsChecked == true; Map3D.Focus(); };
        FacadesBtn.IsCheckedChanged += (_, _) => { Map3D.Facades = FacadesBtn.IsChecked == true; Map3D.Focus(); };
        AutoHideBtn.IsCheckedChanged += (_, _) =>
        {
            Map3D.AutoHide = AutoHideBtn.IsChecked == true;
            AutoHideIcon.Data = (Avalonia.Media.Geometry)this.FindResource(Map3D.AutoHide ? "IconEyeOff" : "IconEye")!;
            Map3D.Focus();
        };
        RotPlusBtn.Click += (_, _) => { if (Map3D.IsVisible) Map3D.RotateBy(-5); else Map.Rotate(5); };
        AddVarBtn.Click += (_, _) => { _ed.StartVariator(); Map.Focus(); };
        AddSwitchBtn.Click += (_, _) => { if (_ed.Mode == Mode.PickSwitch) _ed.CancelDraft(); else _ed.StartSideSwitch(); Map.Focus(); };
        SelTabs.SelectionChanged += (_, _) => { if (SelTabs.SelectedIndex >= 0) _selTab = SelTabs.SelectedIndex; };
        CancelVarBtn.Click += (_, _) => _ed.CancelVariator();
        MapLabelsMenu.Click += (_, _) => { Map.ShowLabels = MapLabelsMenu.IsChecked; UpdatePanels(); };
        PhotoIconsMenu.Click += (_, _) => { Map.ShowPhotoIcons = PhotoIconsMenu.IsChecked; UpdatePanels(); };
        NotesMenu.Click += (_, _) => { Map.ShowNotes = NotesMenu.IsChecked; if (!NotesMenu.IsChecked) SetNoteTool(MapCanvas.NoteTool.None); };
        SetupNoteTools();
        RotMinusBtn.Click += (_, _) => { if (Map3D.IsVisible) Map3D.RotateBy(5); else Map.Rotate(-5); };
        RotResetBtn.Click += (_, _) => Map.Rotate(-Map.Rotation);
        Map.ViewChanged += UpdateRotationLabel;

        EditSelLineBtn.Click += (_, _) =>
        {
            if (_ed.Selected is { IsJunction: true } sj) { _chosenType = ElementType.Intersezione; _typeChosen = true; _kind = 4; _drawStarted = true; _ed.StartJunction(sj); OpenAddPanelForJunction(); Map.Focus(); return; }
            _ed.EditOtherLine = false; _ed.StartEditLine(); Map.Focus();
        };
        JunctionCreateBtn.Click += (_, _) => { _ed.FinishJunction(); Map.Focus(); UpdatePanels(); };
        ConvOneBtn.Click += (_, _) => _ed.ConvertSelected(Editor.TrackKind.OneBorder, _ed.Selected is { } cs && Editor.KindOf(cs) == Editor.TrackKind.TwoBorders ? true : null);
        ConvAxisBtn.Click += (_, _) => { _ed.ConvertSelected(Editor.TrackKind.Axis); Map.Focus(); };
        ConvOneLeftBtn.Click += (_, _) => _ed.ConvertSelected(Editor.TrackKind.OneBorder, false);
        ConvTwoBtn.Click += (_, _) => _ed.ConvertSelected(Editor.TrackKind.TwoBorders);
        EditSelLine2Btn.Click += (_, _) => { _ed.EditOtherLine = true; _ed.StartEditLine(); _ed.EditOtherLine = false; Map.Focus(); };
        EditDraftLineBtn.Click += (_, _) => { _ed.StartEditLine(); Map.Focus(); };
        FinishEditBtn.Click += (_, _) => _ed.FinishEditLine();
        CloseEditLineBtn.Click += (_, _) => { if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); Map.Focus(); };
        CloseSelBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
            else if (_ed.Mode != Mode.Idle) _ed.CancelDraft();
            _ed.Select(null); Map.Focus();
        };
        EditSnapCheck.IsCheckedChanged += (_, _) => { _ed.SnapOn = EditSnapCheck.IsChecked == true; if (!_updating) SnapCheck.IsChecked = EditSnapCheck.IsChecked; };
        EditFollowCheck.IsCheckedChanged += (_, _) => { _ed.FollowOn = EditFollowCheck.IsChecked == true; if (!_updating) FollowCheck.IsChecked = EditFollowCheck.IsChecked; };
        MapAddBtn.Click += (_, _) => OpenAddCard();
        CutBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.Cut) _ed.CancelDraft();
            else
            {
                // dalla modifica della linea o dei variatori si passa al taglio (le modifiche fatte restano)
                if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
                else if (_ed.Mode == Mode.PickVar) _ed.CancelDraft(false);
                _ed.StartCut();
            }
            Map.Focus();
        };
        ShowGroupsBtn.Click += (_, _) =>
        {
            // il pulsante annulla anche la selezione del singolo gruppo (bordi di quel gruppo soltanto)
            if (_ed.CurrentGroup != 0) { _ed.CurrentGroup = 0; _groupSig = ""; UpdateGroups(); }
            Map.ShowGroups = !Map.ShowGroups; UpdatePanels(); Map.Focus();
        };
        ShowLabelsBtn.Click += (_, _) => { Map.ShowLabels = MapLabelsMenu.IsChecked = !Map.ShowLabels; UpdatePanels(); Map.Focus(); };
        ShowSectionsBtn.Click += (_, _) => { Map.ShowSections = !Map.ShowSections; UpdatePanels(); Map.Focus(); };
        FilterTypesBtn.Click += async (_, _) => { await ShowTypeFilter(); Map.Focus(); };
        ShowPhotosBtn.Click += (_, _) => { Map.ShowPhotoIcons = PhotoIconsMenu.IsChecked = !Map.ShowPhotoIcons; UpdatePanels(); Map.Focus(); };
        CreateAreaBtn.Click += async (_, _) =>
        {
            // il pulsante è sempre acceso: se la scelta non va bene lo si dice qui
            if (_ed.PickBlocker() is { } why) { await ShowAlert("Non posso creare l'elemento", why); return; }
            // da «Aggiungi elemento › Seleziona poligoni esistenti» il tipo è già scelto
            if (_ed.PickType is { } pt)
            {
                _ed.PickType = null; _addOpen = false; _kind = 0;
                _ed.CreateFromPick(pt); SetSelTab(0); Map.Focus(); return;
            }
            // si sceglie solo il tipo: poi ogni gruppo di parti che si toccano diventa un elemento di quel tipo
            var menu = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var t in Element.Choosable)
            {
                var tt = t;
                var mi = new MenuItem
                {
                    Header = Element.TypeLabel(t),
                    Icon = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(2), Background = MapCanvas.Colors(t).fill }
                };
                mi.Click += (_, _) => { _lastPolyType = tt; _ed.CreateFromPick(tt); SetSelTab(0); Map.Focus(); };
                menu.Items.Add(mi);
            }
            menu.ShowAt(CreateAreaBtn);
        };
        NewElemListBtn.Click += (_, _) => OpenAddCard();
        CloseAddBtn.Click += (_, _) =>
        {
            if (_ed.Mode == Mode.Trace) _ed.TraceCancel();
            else if (_ed.Mode != Mode.Idle) _ed.CancelDraft();
            _ed.StopPickFor();
            _addOpen = false; UpdatePanels();
        };
        KindTrackBtn.Click += (_, _) => ChooseKind(1);
        KindPolyBtn.Click += (_, _) => ChooseKind(2);
        KindPickBtn.Click += (_, _) => ChooseKind(3);
        RepeatBtn.Click += (_, _) => RepeatLast();
        BoundsNextBtn.Click += (_, _) => { _ed.BoundsNext(); Map.Focus(); };
        BoundsBackBtn.Click += (_, _) => { _ed.BoundsBack(); Map.Focus(); };
        BoundsCancelBtn.Click += (_, _) => _ed.CancelDraft();
        SubBorderBtn.Click += (_, _) => ChooseSub(1);
        SubBorderLeftBtn.Click += (_, _) => ChooseSub(5);
        SubAxisBtn.Click += (_, _) => ChooseSub(2);
        SubFillBtn.Click += (_, _) => ChooseSub(3);
        SubTwoBtn.Click += (_, _) => ChooseSub(4);
        void StopDraft() { _ed.StopPickFor(); if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode != Mode.Idle) _ed.CancelDraft(false); }
        // percorso nel titolo: Aggiungi › tipo › Tracciato/Poligono › Bordo…; clic per tornare a quella scelta
        AddCrumbTypeBtn.Click += (_, _) => { StopDraft(); _kind = 0; _sub = 0; ResetTypeStep(); UpdatePanels(); };
        AddCrumbKindBtn.Click += (_, _) => { StopDraft(); _kind = 0; _sub = 0; _drawStarted = false; UpdatePanels(); };
        AddCrumbSubBtn.Click += (_, _) => { StopDraft(); _sub = 0; _drawStarted = false; UpdatePanels(); };
        BuildTypeList();
        TraceUndoBtn.Click += (_, _) => _ed.TraceUndo();
        MatchHostBtn.Click += (_, _) => { _ed.MatchFirstHostLength(); Map.Focus(); };
        TraceFinishBtn.Click += (_, _) => _ed.TraceFinish();
        TraceCancelBtn.Click += (_, _) => _ed.TraceCancel();
        SnapCheck.IsCheckedChanged += (_, _) => _ed.SnapOn = SnapCheck.IsChecked == true;
        FollowCheck.IsCheckedChanged += (_, _) => _ed.FollowOn = FollowCheck.IsChecked == true;

        RangeFrom.ValueChanged += (_, _) => { if (!_updating) _ed.SetRange((double)(RangeFrom.Value ?? 0), (double)(RangeTo.Value ?? 0)); };
        RangeTo.ValueChanged += (_, _) => { if (!_updating) _ed.SetRange((double)(RangeFrom.Value ?? 0), (double)(RangeTo.Value ?? 0)); };
        WholeEdgeBtn.Click += (_, _) => _ed.WholeEdge();
        ConfirmRangeBtn.Click += (_, _) => _ed.ConfirmRange();
        DraftWidthBox.ValueChanged += (_, _) => { if (!_updating && DraftWidthBox.Value is { } v) _ed.SetDraftWidth((double)v); };
        DraftSmoothBox.ValueChanged += (_, _) => { if (!_updating && DraftSmoothBox.Value is { } v) _ed.SetDraftSmooth((double)v); };
        SelSmoothBox.ValueChanged += (_, _) => { if (!_updating && SelSmoothBox.Value is { } v) _ed.SetSelectedSmooth((double)v); };
        FlipDraftBtn.Click += (_, _) => _ed.FlipDraftSide();
        CommitBtn.Click += (_, _) => { if (_typeChosen) _ed.Commit(); };
        CancelDraftBtn.Click += (_, _) => _ed.CancelDraft();

        ElementsList.SelectionChanged += (_, _) =>
        {
            if (_updating) return;
            // La selezione viene applicata dopo che l'elenco ha finito di gestire il clic
            if (ElementsList.SelectedItem is ElementRow r && _ed.Selected != r.El)
                Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (_ed.Selected != r.El) _ed.Select(r.El); });
        };
        NameBox.LostFocus += (_, _) => RenameSelected();
        NameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { RenameSelected(); Map.Focus(); } };
        KeepTreesCheck.IsCheckedChanged += (_, _) => { if (!_updating && _ed.Selected is { Type: ElementType.Aiuola } se) { se.KeepTrees = KeepTreesCheck.IsChecked == true; _ed.NotifyAll(); } };
        TreeHeightBox.ValueChanged += (_, _) => { if (!_updating && TreeHeightBox.Value is { } v) _ed.SetSelectedTree((double)v, null); };
        TreeSpacingBox.ValueChanged += (_, _) => { if (!_updating && TreeSpacingBox.Value is { } v) _ed.SetSelectedTree(null, (double)v); };
        InnerRadiusBox.ValueChanged += (_, _) => { if (!_updating && InnerRadiusBox.Value is { } v) _ed.SetSelectedInnerRadius((double)v); };
        MinWidthBtn.Click += (_, _) => { if (_ed.Selected is { } se && Element.MinWidth(se.Type) is { } mw) { _ed.SetSelectedWidth(mw); UpdatePanels(); } };
        SelWidthBox.ValueChanged += (_, _) => { if (!_updating && SelWidthBox.Value is { } v) _ed.SetSelectedWidth((double)v); };
        WMinus50.Click += (_, _) => Nudge(-0.5);
        WMinus10.Click += (_, _) => Nudge(-0.1);
        WPlus10.Click += (_, _) => Nudge(0.1);
        WPlus50.Click += (_, _) => Nudge(0.5);
        FlipSelBtn.Click += (_, _) => _ed.FlipSelected();
        InvertAnchorBtn.Click += (_, _) => { _ed.InvertAnchor(); Map.Focus(); };
        ReverseSelBtn.Click += (_, _) => _ed.ReverseSelected();
        OneWayCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetSelectedOneWay(OneWayCheck.IsChecked == true); };
        // segnaletica orizzontale
        SignStopMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Stop); Map.Focus(); };
        SignStraightMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Dritto); Map.Focus(); };
        SignRightMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Destra); Map.Focus(); };
        SignStraightRightMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.DrittoDestra); Map.Focus(); };
        SignCrossMenu.Click += (_, _) => { _ed.StartMarking(MarkingKind.Pedonale); Map.Focus(); };
        CloseMarkBtn.Click += (_, _) => _ed.SelectMarking(null);
        // passi carrai
        ManeuverMenu.Click += (_, _) => { _ed.StartManeuver(); Map.Focus(); };
        CloseManBtn.Click += (_, _) => _ed.SelectManeuver(null);
        ManVehicleCombo.SelectionChanged += (_, _) => { if (!_updating && ManVehicleCombo.SelectedIndex >= 0) _ed.SetManeuverVehicle((DrivewayVehicle)ManVehicleCombo.SelectedIndex); };
        ManReverseBtn.Click += (_, _) => _ed.ReverseManeuver();
        ManDeleteBtn.Click += (_, _) => _ed.DeleteManeuver();
        DriveOneWayMenu.Click += (_, _) => { _ed.StartDriveway(false); Map.Focus(); };
        DriveTwoWayMenu.Click += (_, _) => { _ed.StartDriveway(true); Map.Focus(); };
        DriveOneWayRadio.IsCheckedChanged += (_, _) => { if (!_updating && DriveOneWayRadio.IsChecked == true) _ed.SetDrivewayTwoWay(false); };
        DriveTwoWayRadio.IsCheckedChanged += (_, _) => { if (!_updating && DriveTwoWayRadio.IsChecked == true) _ed.SetDrivewayTwoWay(true); };
        DriveReverseBtn.Click += (_, _) => _ed.ReverseDriveway();
        CloseDriveBtn.Click += (_, _) => _ed.SelectDriveway(null);
        DriveVehicleCombo.SelectionChanged += (_, _) => { if (!_updating && DriveVehicleCombo.SelectedIndex >= 0) _ed.SetDriveway(v: (DrivewayVehicle)DriveVehicleCombo.SelectedIndex); };
        DriveInCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetDriveway(inn: DriveInCheck.IsChecked == true); };
        DriveOutCheck.IsCheckedChanged += (_, _) => { if (!_updating) _ed.SetDriveway(outt: DriveOutCheck.IsChecked == true); };
        DriveDeleteBtn.Click += (_, _) => _ed.DeleteDriveway();
        MarkKindCombo.SelectionChanged += (_, _) => { if (!_updating && MarkKindCombo.SelectedIndex >= 0) _ed.SetMarkingKind((MarkingKind)MarkKindCombo.SelectedIndex); };
        MarkWidthBox.ValueChanged += (_, _) => { if (!_updating && MarkWidthBox.Value is { } v) _ed.SetMarkingWidth((double)v); };
        MarkDepthBox.ValueChanged += (_, _) => { if (!_updating && MarkDepthBox.Value is { } v) _ed.SetMarkingDepth((double)v); };
        MarkRotLeftBtn.Click += (_, _) => _ed.RotateMarking(15);
        MarkRotRightBtn.Click += (_, _) => _ed.RotateMarking(-15);
        MarkFlipBtn.Click += (_, _) => _ed.RotateMarking(180);
        MarkAlignBtn.Click += (_, _) => _ed.RealignMarking();
        MarkDeleteBtn.Click += (_, _) => _ed.DeleteMarking();
        SelFrom.ValueChanged += (_, _) => { if (!_updating) _ed.SetSelectedRange((double)(SelFrom.Value ?? 0), (double)(SelTo.Value ?? 0)); };
        SelTo.ValueChanged += (_, _) => { if (!_updating) _ed.SetSelectedRange((double)(SelFrom.Value ?? 0), (double)(SelTo.Value ?? 0)); };
        DeleteBtn.Click += (_, _) => _ed.DeleteSelected();
        ToPolygonBtn.Click += async (_, _) => await ConvertToPolygon();
        AddLeftBtn.Click += (_, _) => { _ed.AddAlongside(true); Map.Focus(); };
        AddRightBtn.Click += (_, _) => { _ed.AddAlongside(false); Map.Focus(); };

        _ed.AutoCommit = true;   // finito il disegno si salva subito e si passa a «Elemento selezionato»
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        if (string.IsNullOrEmpty(_ed.Message)) _ed.Message = "Per iniziare apri un progetto o dei dati (anche trascinandoli sulla finestra).";
        UpdatePanels();
    }

    /// <summary>Allinea l'elenco agli elementi del progetto toccando solo le righe che cambiano.</summary>
    void SyncRows(Project p)
    {
        var eq = (ElemSearch.Text ?? "").Trim();
        var shown = p.Shown.Where(e => Match(e.Name, eq) || Match(Element.TypeLabel(e.Type), eq)).OrderBy(e => e.Group == 0 ? int.MaxValue : p.Groups.FindIndex(g => g.Id == e.Group)).ToList();
        bool same = _rows.Count == shown.Count && _rows.Select(r => r.El).SequenceEqual(shown);
        if (!same)
        {
            for (int i = _rows.Count - 1; i >= 0; i--)
                if (!shown.Contains(_rows[i].El)) _rows.RemoveAt(i);
            for (int i = 0; i < shown.Count; i++)
            {
                var e = shown[i];
                int at = -1;
                for (int k = i; k < _rows.Count; k++) if (_rows[k].El == e) { at = k; break; }
                if (at < 0) _rows.Insert(i, new ElementRow(e));
                else if (at != i) _rows.Move(at, i);
            }
        }
        foreach (var r in _rows)
        {
            var e = r.El;
            r.Name = e.Name + (e.Error != null ? "  ⚠" : "");
            r.Area = e.Error == null ? M(e.Metrics.Area, "m²") : "—";
            r.Swatch = MapCanvas.Colors(e.Type).fill;
        }
    }

    void Nudge(double d)
    {
        if (_ed.Selected is { } e) _ed.SetSelectedWidth(Math.Round(e.Width + d, 2));
    }

    void RenameSelected()
    {
        if (_ed.Selected is { } e && !string.IsNullOrWhiteSpace(NameBox.Text) && NameBox.Text != e.Name)
        {
            e.Name = NameBox.Text.Trim(); _ed.NotifyAll();
        }
    }

    void OnKey(object? sender, KeyEventArgs e)
    {
        // con il fotoinserimento aperto i tasti vanno a lui (salvo Ctrl+S)
        if (PhotoHost.IsVisible && !(e.Key == Key.S && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))) return;
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta))
        {
            if (e.Key == Key.O) { _ = OpenProject(); e.Handled = true; return; }
            // Ctrl+Z / Ctrl+Y (⌘ sul Mac): annulla e ripeti, tranne mentre si scrive in una casella di testo
            if ((e.Key == Key.Z || e.Key == Key.Y) && FocusManager?.GetFocusedElement() is not TextBox && !PhotoHost.IsVisible)
            {
                if (e.Key == Key.Y || e.KeyModifiers.HasFlag(KeyModifiers.Shift)) Redo(); else Undo();
                e.Handled = true; return;
            }
            if (e.Key == Key.S) { _ = SaveProject(direct: true); e.Handled = true; return; }
        }
        if (FocusManager?.GetFocusedElement() is TextBox or NumericUpDown) return;
        switch (e.Key)
        {
            case Key.Escape:
                if (_ed.PickType != null && _ed.Mode == Mode.Idle) { _ed.StopPickFor(); _kind = 0; UpdatePanels(); e.Handled = true; break; }
                if (_ed.Mode is Mode.PlaceMarking or Mode.PlaceDriveway or Mode.PlaceManeuver or Mode.PlacePoint or Mode.HideFeatures) { _ed.CancelDraft(); Map.InvalidateBackground(); e.Handled = true; break; }
                if (_ed.SelectedManeuver != null && _ed.Mode == Mode.Idle) { _ed.SelectManeuver(null); e.Handled = true; break; }
                if (_ed.SelectedDriveway != null && _ed.Mode == Mode.Idle) { _ed.SelectDriveway(null); e.Handled = true; break; }
                if (_ed.SelectedMarking != null && _ed.Mode == Mode.Idle) { _ed.SelectMarking(null); e.Handled = true; break; }
                if (_ed.AssignGroup != 0 && _ed.FindGroup(_ed.AssignGroup) is { } ag) { _ed.ToggleAssign(ag); e.Handled = true; break; }
                if (Map.Tool != MapCanvas.NoteTool.None && _ed.Mode == Mode.Idle) { SetNoteTool(MapCanvas.NoteTool.None); e.Handled = true; break; }
                if (_ed.Mode == Mode.EditLine) { if (_ed.EditExtend != 0 || _ed.ExtendPicking) _ed.StartExtend(0); else _ed.FinishEditLine(); }
                else if (_ed.Mode == Mode.Trace) _ed.TraceCancel();
                else if (_ed.Mode != Mode.Idle) _ed.CancelDraft();
                else if (_ed.SelectedSection != null) _ed.SelectSection(null);
                else _ed.Select(null);
                e.Handled = true; break;
            case Key.Enter:
                if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
                else if (_ed.PickingJunction) _ed.FinishJunction();
                else if (_ed.Mode == Mode.PlacePoint && _ed.PointCenter != null) _ed.FinishRoundabout(_ed.Mouse is { } em ? _ed.PointPreviewRadius(em) : null);
                else if (_ed.Mode == Mode.Trace) _ed.TraceFinish();
                else if (_ed.Mode == Mode.PickRange) _ed.ConfirmRange();
                else if (_ed.Mode == Mode.PlaceMarking) _ed.FinishCrossing();
                else if (_ed.Mode == Mode.PlaceManeuver) _ed.FinishManeuver();
                else if (_ed.Mode == Mode.PickBounds) _ed.BoundsNext();
                else if (_ed.Mode is Mode.SetWidth or Mode.PickOther) { if (_typeChosen) _ed.Commit(); }
                e.Handled = true; break;
            case Key.Back:
                if (_ed.Mode == Mode.Trace) { _ed.TraceUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PlaceMarking) { _ed.CrossUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PlaceManeuver) { _ed.ManeuverUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PickBounds) { _ed.BoundsUndo(); e.Handled = true; }
                else if (_ed.Mode == Mode.PlaceDriveway && _ed.DrivewayPts.Count > 0) { _ed.DrivewayPts.RemoveAt(_ed.DrivewayPts.Count - 1); _ed.NotifyRedraw(); e.Handled = true; }
                break;
            case Key.Delete:
                if (_ed.Mode == Mode.EditLine) { _ed.DeleteKeyPoint(); e.Handled = true; break; }
                if (_ed.Mode == Mode.Idle && _ed.Selected != null) { _ed.DeleteSelected(); e.Handled = true; }
                else if (_ed.Mode == Mode.Idle && _ed.SelectedMarking != null) { _ed.DeleteMarking(); e.Handled = true; }
                else if (_ed.Mode == Mode.Idle && _ed.SelectedDriveway != null) { _ed.DeleteDriveway(); e.Handled = true; }
                else if (_ed.Mode == Mode.Idle && _ed.SelectedManeuver != null) { _ed.DeleteManeuver(); e.Handled = true; }
                break;
            case Key.Add or Key.OemPlus:
                if (_ed.Selected != null) { Nudge(0.1); e.Handled = true; }
                break;
            case Key.Subtract or Key.OemMinus:
                if (_ed.Selected != null) { Nudge(-0.1); e.Handled = true; }
                break;
        }
    }

    /// <summary>Aggiungi elemento: 0 = non ancora scelto, 1 = tracciato, 2 = poligono.</summary>
    int _kind;
    /// <summary>Tracciato: 0 = non ancora scelto, 1 = bordo, 2 = interasse, 3 = riempimento.</summary>
    int _sub;

    /// <summary>Clic su Bordo / Interasse / Riempimento: la scelta vale subito e il disegno parte.</summary>
    /// <summary>Clic su Bordo / Interasse / Riempimento: poi si sceglie il tipo di elemento.</summary>
    void ChooseSub(int s)
    {
        if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode != Mode.Idle) _ed.CancelDraft(false);
        _sub = s;
        StartDrawing();
    }

    /// <summary>Il disegno è partito (dopo la scelta del tipo): se torna a riposo senza salvare, si torna alla scelta del tipo.</summary>
    bool _drawStarted;
    ElementType _chosenType;

    void ResetTypeStep() { _typeChosen = false; _drawStarted = false; TypeCombo.SelectedIndex = -1; }

    /// <summary>
    /// Il riquadro «Aggiungi»: tutto ciò che si mette sulla mappa, diviso in gruppi (stradale, verde, segnaletica, ingombri,
    /// altro). Ogni gruppo in due colonne, in ordine alfabetico per colonna. Un clic sceglie e il disegno parte.
    /// </summary>
    void BuildTypeList()
    {
        TypeList.Children.Clear();
        var cmp = StringComparer.Create(new System.Globalization.CultureInfo("it-IT"), true);
        (string label, Avalonia.Media.IBrush color, Action act) El(ElementType t) => (Element.TypeLabel(t), MapCanvas.Colors(t, 255).fill, () => ChooseType(t));
        // «icon:…» al posto del colore: al posto del quadratino si disegna un'icona
        var iconOf = new Dictionary<Avalonia.Media.IBrush, string>();
        Avalonia.Media.IBrush Br(string hex)
        {
            if (!hex.StartsWith("icon:")) return new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(hex));
            var b = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Colors.Transparent); iconOf[b] = hex[5..]; return b;
        }
        void Other(Action a) { _addOpen = false; ResetTypeStep(); a(); Map.Focus(); UpdatePanels(); }
        var groups = new (string title, List<(string label, Avalonia.Media.IBrush color, Action act)> items)[]
        {
            ("STRADALE", new[] { ElementType.Carreggiata, ElementType.Corsia, ElementType.Intersezione, ElementType.Rotatoria }.Select(El).ToList()),
            ("MOBILITÀ DEBOLE", new[] { ElementType.Ciclabile, ElementType.CiclabileMono, ElementType.Ciclopedonale, ElementType.CorsiaCiclabile, ElementType.Marciapiede }.Select(El).ToList()),
            ("SOSTA", new[] { ElementType.Parcheggio, ElementType.ParcheggioPettine, ElementType.ParcheggioLisca, ElementType.SostaBus }.Select(El).ToList()),
            ("VERDE", new[] { ElementType.Aiuola, ElementType.Albero, ElementType.FilareAlberi, ElementType.Arbusto }.Select(El).ToList()),
            ("SEGNALETICA", new List<(string, Avalonia.Media.IBrush, Action)>
            {
                El(ElementType.Separatore),
                ("Stop", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Stop))),
                ("Freccia dritto", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Dritto))),
                ("Freccia a destra", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Destra))),
                ("Freccia dritto e a destra", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.DrittoDestra))),
                ("Strisce pedonali", Br("#F4F4F0"), () => Other(() => _ed.StartMarking(MarkingKind.Pedonale))),
            }),
            ("INGOMBRI", new List<(string, Avalonia.Media.IBrush, Action)>
            {
                ("Passo carraio · senso unico", Br("#F59E0B"), () => Other(() => _ed.StartDriveway(false))),
                ("Passo carraio · doppio senso", Br("#F59E0B"), () => Other(() => _ed.StartDriveway(true))),
                ("Manovra mezzo", Br("#A855F7"), () => Other(() => _ed.StartManeuver())),
            }),
            ("ALTRO", new List<(string, Avalonia.Media.IBrush, Action)>
            {
                ("Fotoinserimento", Br("icon:eye"), () => { _addOpen = false; ResetTypeStep(); UpdatePanels(); _ = NewPhoto(); }),
                ("Sezione", Br("icon:section"), () => Other(() => _ed.StartSection())),
            }),
        };
        // un'icona per ogni gruppo, a sinistra dei suoi pulsanti
        var groupIcons = GroupIcons;
        foreach (var (title, items0) in groups)
        {
            var items = items0.OrderBy(i => i.label, cmp).ToList();
            TypeList.Children.Add(new TextBlock { Text = title, Classes = { "step" }, Margin = new Avalonia.Thickness(38, TypeList.Children.Count == 0 ? 0 : 8, 0, 2) });
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*"), ColumnSpacing = 6, RowSpacing = 6 };
            int rows = (items.Count + 2) / 3;   // tre colonne, in ordine alfabetico per colonna
            for (int r = 0; r < rows; r++) grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            for (int i = 0; i < items.Count; i++)
            {
                var (label, color, act) = items[i];
                var row = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8 };
                if (iconOf.TryGetValue(color, out var ic))
                    row.Children.Add(new PathIcon
                    {
                        Width = 15, Height = 15, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                        // occhio (fotoinserimento) o «|←» (sezione: la linea e il verso in cui si guarda)
                        Data = ic == "eye" ? (Avalonia.Media.Geometry)this.FindResource("IconEye")!
                             : Avalonia.Media.Geometry.Parse("M3,3H6V21H3Z M21,10.5V13.5H12.5L16,17L13.9,19.1L6.8,12L13.9,4.9L16,7L12.5,10.5Z")
                    });
                else
                    row.Children.Add(new Border { Width = 14, Height = 14, CornerRadius = new Avalonia.CornerRadius(3), Background = color,
                        BorderBrush = Br("#55FFFFFF"), BorderThickness = new Avalonia.Thickness(1), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = label, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis });
                var b = new Button { Classes = { "wide" }, Content = row, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(10, 6) };
                ToolTip.SetTip(b, label);
                b.Click += (_, _) => act();
                Grid.SetRow(b, i % rows); Grid.SetColumn(b, i / rows);
                grid.Children.Add(b);
            }
            var wrap = new Grid { ColumnDefinitions = new ColumnDefinitions("38,*") };
            if (groupIcons.TryGetValue(title, out var gi))
                wrap.Children.Add(new PathIcon { Data = Avalonia.Media.Geometry.Parse(gi), Width = 22, Height = 22, Opacity = 0.75,
                    HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            Grid.SetColumn(grid, 1); wrap.Children.Add(grid);
            TypeList.Children.Add(wrap);
        }
    }

    /// <summary>Primo passo: il tipo di elemento. Poi si sceglie come disegnarlo.</summary>
    void ChooseType(ElementType t)
    {
        _typeChosen = true; _chosenType = t; _kind = 0; _sub = 0; _drawStarted = false;
        _updating = true; TypeCombo.SelectedIndex = (int)t; _updating = false;
        if (t is ElementType.Albero or ElementType.Arbusto or ElementType.Rotatoria)
        {
            // albero e rotatoria: si mettono con un clic, senza scegliere la modalità
            _kind = 4; _drawStarted = true; _lastRecipe = new Recipe(t, 4, 0);
            _ed.StartPlacePoint(t); Map.Focus(); UpdatePanels(); return;
        }
        if (t == ElementType.Intersezione)
        {
            // intersezione: clic sulle testate delle corsie da unire
            _kind = 4; _drawStarted = true; _lastRecipe = new Recipe(t, 4, 0);
            _ed.StartJunction(); Map.Focus(); UpdatePanels(); return;
        }
        if (t == ElementType.FilareAlberi) { _kind = 1; ChooseSub(2); return; }   // filare: una linea, gli alberi lungo l'interasse
        UpdatePanels();
    }

    /// <summary>Ricetta di un elemento: tipo, modalità (1 tracciato, 2 poligono, 3 poligoni esistenti) e sotto-modalità del tracciato.</summary>
    record Recipe(ElementType Type, int Kind, int Sub);
    /// <summary>Quella con cui si sta creando l'elemento, e quella dell'ultimo elemento creato (per «ripeti»).</summary>
    Recipe? _pendingRecipe, _lastRecipe;

    static string RecipeLabel(Recipe r) => Element.TypeLabel(r.Type) + " · " + r.Kind switch
    {
        2 => "Poligono",
        3 => "Poligoni esistenti",
        4 => "Clic sulla mappa",
        _ => "Tracciato › " + (r.Sub == 5 ? "Bordo sinistro" : r.Sub == 4 ? "Due bordi" : r.Sub == 3 ? "Riempimento" : r.Sub == 2 ? "Interasse" : "Bordo destro")
    };

    /// <summary>Ripete l'ultimo elemento: tipo, modalità e sotto-modalità già scelti, il disegno parte subito.</summary>
    void RepeatLast()
    {
        if (_lastRecipe is not { } r) return;
        ChooseType(r.Type);
        if (r.Kind == 4 || r.Type == ElementType.FilareAlberi) return;
        if (r.Kind == 1) { _kind = 1; ChooseSub(Math.Max(1, r.Sub)); }
        else ChooseKind(r.Kind);
    }

    /// <summary>Modo di disegno di un elemento già creato (se non si sa come è stato creato).</summary>
    static Recipe RecipeOf(Element e) => e.Mode switch
    {
        ElementMode.Polygon => new(e.Type, 2, 0),
        ElementMode.Fill => new(e.Type, 1, e.TwoLines ? 4 : 3),
        _ => new(e.Type, 1, e.IsBounded ? 3 : e.Centered ? 2 : 1)
    };

    /// <summary>Scelti tipo e modalità: il disegno parte.</summary>
    void StartDrawing()
    {
        _drawStarted = true;
        var t = _chosenType;
        _pendingRecipe = new Recipe(t, _kind, _kind == 1 ? _sub : 0);
        if (_kind == 2) _ed.StartDrawElement(t, false, polygon: true);
        else if (_sub == 3) _ed.StartBoundedFill(t);
        else if (_sub == 4) _ed.StartTwoLines(t);
        else _ed.StartDrawElement(t, _sub == 2, side: _sub == 5 ? -1 : _sub == 1 ? 1 : 0);
        Map.Focus();
        UpdatePanels();
    }
    bool _typeChosen;
    /// <summary>Ultimo tipo usato per un poligono: il prossimo poligono parte da lì.</summary>
    ElementType _lastPolyType = ElementType.Aiuola;

    void ChooseKind(int k)
    {
        // cambiando modalità si lascia il disegno in corso
        if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode != Mode.Idle) _ed.CancelDraft(false);
        _kind = k; _sub = 0; _drawStarted = false;
        _ed.StopPickFor();
        if (k == 2) { StartDrawing(); return; }   // poligono: si disegna subito
        if (k == 3) { _pendingRecipe = new Recipe(_chosenType, 3, 0); _ed.StartPickFor(_chosenType); Map.Focus(); UpdatePanels(); return; }
        UpdatePanels();
    }

    /// <summary>Due pulsanti affiancati: se uno è nascosto l'altro prende tutta la riga; se lo sono entrambi sparisce la riga.</summary>
    static void PairRow(Grid row, Control a, Control b)
    {
        Grid.SetColumn(a, 0); Grid.SetColumnSpan(a, b.IsVisible ? 1 : 2);
        Grid.SetColumn(b, a.IsVisible ? 1 : 0); Grid.SetColumnSpan(b, a.IsVisible ? 1 : 2);
        row.IsVisible = a.IsVisible || b.IsVisible;
    }

    /// <summary>Pulsanti della stessa larghezza su una riga: si dividono la riga solo quelli visibili.</summary>
    static void EqualRow(Grid row, params Control[] items)
    {
        var vis = items.Where(c => c.IsVisible).ToList();
        row.ColumnDefinitions.Clear();
        foreach (var _ in vis) row.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
        for (int k = 0; k < vis.Count; k++) Grid.SetColumn(vis[k], k);
    }

    static void SetActive(Border b, bool on) => b.Classes.Set("active", on);

    static string M(double v, string unit = "m") => v.ToString("0.00", It) + " " + unit;

    // un'icona per ogni gruppo di «Aggiungi» (anche nel titolo del riquadro dell'elemento)
    static readonly Dictionary<string, string> GroupIcons = new()
        {
            ["STRADALE"] = "M18.1,4.8C18,4.3 17.6,4 17.1,4H13L13.2,7H10.8L11,4H6.8C6.3,4 5.9,4.4 5.8,4.8L3.1,18.8C3,19.4 3.5,20 4.1,20H10L10.3,16H13.7L14,20H19.8C20.4,20 20.9,19.4 20.7,18.8L18.1,4.8M10.4,13L10.6,9H13.2L13.4,13H10.4Z",
            ["MOBILITÀ DEBOLE"] = "M5,20.5A3.5,3.5 0 0,1 1.5,17A3.5,3.5 0 0,1 5,13.5A3.5,3.5 0 0,1 8.5,17A3.5,3.5 0 0,1 5,20.5M5,12A5,5 0 0,0 0,17A5,5 0 0,0 5,22A5,5 0 0,0 10,17A5,5 0 0,0 5,12M14.8,10H19V8.2H15.8L13.86,4.93C13.57,4.43 13,4.1 12.4,4.1C11.93,4.1 11.5,4.29 11.2,4.6L7.5,8.29C7.19,8.6 7,9 7,9.5C7,10.13 7.33,10.66 7.85,10.97L11.2,13V18H13V11.5L10.75,9.85L13.07,7.5M19,20.5A3.5,3.5 0 0,1 15.5,17A3.5,3.5 0 0,1 19,13.5A3.5,3.5 0 0,1 22.5,17A3.5,3.5 0 0,1 19,20.5M19,12A5,5 0 0,0 14,17A5,5 0 0,0 19,22A5,5 0 0,0 24,17A5,5 0 0,0 19,12M16,4.8C17,4.8 17.8,4 17.8,3C17.8,2 17,1.2 16,1.2C15,1.2 14.2,2 14.2,3C14.2,4 15,4.8 16,4.8Z",
            ["SOSTA"] = "M13.2,11H10V7H13.2A2,2 0 0,1 15.2,9A2,2 0 0,1 13.2,11M13,3H6V21H10V15H13A6,6 0 0,0 19,9C19,5.68 16.31,3 13,3Z",
            ["VERDE"] = "M11,21V16.74C10.53,16.91 10.03,17 9.5,17C7,17 5,15 5,12.5C5,11.23 5.5,10.09 6.36,9.27C6.13,8.73 6,8.13 6,7.5C6,5 8,3 10.5,3C12.06,3 13.44,3.8 14.25,5C14.33,5 14.41,5 14.5,5A5.5,5.5 0 0,1 20,10.5A5.5,5.5 0 0,1 14.5,16C14,16 13.5,15.93 13,15.79V21H11Z",
            ["SEGNALETICA"] = "M11,2H13V7H18L22,11L18,15H13V22H11V15H4V7H11V2Z",
            ["INGOMBRI"] = "M18,18.5A1.5,1.5 0 0,1 16.5,17A1.5,1.5 0 0,1 18,15.5A1.5,1.5 0 0,1 19.5,17A1.5,1.5 0 0,1 18,18.5M19.5,9.5L21.46,12H17V9.5M6,18.5A1.5,1.5 0 0,1 4.5,17A1.5,1.5 0 0,1 6,15.5A1.5,1.5 0 0,1 7.5,17A1.5,1.5 0 0,1 6,18.5M20,8H17V4H3C1.89,4 1,4.89 1,6V17H3A3,3 0 0,0 6,20A3,3 0 0,0 9,17H15A3,3 0 0,0 18,20A3,3 0 0,0 21,17H23V12L20,8Z",
            ["ALTRO"] = "M16,12A2,2 0 0,1 18,10A2,2 0 0,1 20,12A2,2 0 0,1 18,14A2,2 0 0,1 16,12M10,12A2,2 0 0,1 12,10A2,2 0 0,1 14,12A2,2 0 0,1 12,14A2,2 0 0,1 10,12M4,12A2,2 0 0,1 6,10A2,2 0 0,1 8,12A2,2 0 0,1 6,14A2,2 0 0,1 4,12Z",
        };

    void UpdatePanels()
    {
        UpdateFilterBtn();
        _updating = true;
        try
        {
            var p = _ed.Project;
            StatusText.Text = _ed.Message;
            // un solo stato alla volta: una nuova selezione chiude l'aggiunta (se non si sta disegnando) e il fotoinserimento
            object? selKey = (object?)_ed.Selected ?? (object?)_ed.SelectedMarking ?? (object?)_ed.SelectedDriveway ?? (object?)_ed.SelectedManeuver ?? _ed.SelectedSection;
            if (selKey != null && !ReferenceEquals(selKey, _lastSelKey))
            {
                if (_addOpen && _ed.Mode == Mode.Idle && !_ed.HasPick) _addOpen = false;
                if (PhotoHost.IsVisible) Avalonia.Threading.Dispatcher.UIThread.Post(ClosePhotoView);
            }
            _lastSelKey = selKey;

            // Guida: un riquadro alla volta ha la cornice verde
            bool hasData = _ed.Data != null;
            bool draftingNow = _ed.Mode is Mode.PickBase or Mode.PickRange or Mode.SetWidth or Mode.PickOther or Mode.PickBounds;
            StartCard.IsVisible = !hasData;
            if (hasData && StartNewPage.IsVisible) ShowStartPage(false);
            if (!hasData) UpdateRecentList();
            UpdateUndoMenu();
            // nessun elemento ancora: «+ Nuovo» verde e cornice verde sul riquadro Elementi
            bool noElems = hasData && _layersConfirmed && p.Elements.Count == 0 && !_addOpen && _ed.Mode == Mode.Idle;
            ElementsCard.Classes.Set("active", noElems);
            NewElemListBtn.Classes.Set("primary", noElems);
            NewElemListBtn.IsEnabled = hasData && _layersConfirmed && _ed.Mode == Mode.Idle;
            ViewBtns.IsVisible = hasData;
            if (!hasData && Map3D.IsVisible) Toggle3D();
            TopBtns.IsVisible = !Map3D.IsVisible;
            Top3DBtns.IsVisible = Map3D.IsVisible;
            UpdateRotationLabel();
            LayersCard.IsVisible = hasData;
            SetActive(LayersCard, hasData && !_layersConfirmed);
            LayersBody.IsVisible = !_layersConfirmed;
            LayersSummary.IsVisible = EditLayersBtn.IsVisible = _layersConfirmed;
            // confermati, i livelli di base stanno in fondo; mentre si scelgono i ruoli prendono tutta la colonna
            LeftGrid.RowDefinitions[0].Height = _layersConfirmed || !LayersCard.IsVisible ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
            LeftGrid.RowDefinitions[1].Height = _layersConfirmed || !LayersCard.IsVisible ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
            HideRow.IsVisible = _layersConfirmed && !Map3D.IsVisible;
            HideFeaturesBtn.IsChecked = _ed.Mode == Mode.HideFeatures;
            int nHidden = _ed.Data?.Layers.Sum(l => l.HiddenCount) ?? 0;
            HideFeaturesText.Text = _ed.Mode == Mode.HideFeatures ? "Fine" : nHidden > 0 ? $"Nascondi oggetti ({nHidden} nascosti)" : "Nascondi oggetti";
            ShowAllFeaturesBtn.IsVisible = nHidden > 0;
            // elemento appena aggiunto: il riquadro si chiude (si riapre con il pulsante sulla mappa)
            if (p.Elements.Count > _lastElemCount && p.Elements.Count > 0)
            {
                // ultimo elemento creato: per «ripeti» si tiene come è stato fatto (o, se non si sa, come è fatto)
                var last = p.Elements[^1];
                _lastRecipe = _pendingRecipe is { } pr && pr.Type == last.Type ? pr : RecipeOf(last);
                _pendingRecipe = null;
            }
            if (p.Elements.Count > _lastElemCount && _ed.Mode == Mode.Idle)
            {
                _addOpen = false;
                if (p.Elements[^1].Mode == ElementMode.Polygon && p.Elements[^1].Type != ElementType.Indefinito) _lastPolyType = p.Elements[^1].Type;
            }
            _lastElemCount = p.Elements.Count;
            // finita (o annullata) la modifica delle testate di un'intersezione, il riquadro si chiude
            if (_junctionEdit && !_ed.PickingJunction) { _junctionEdit = false; _addOpen = false; _kind = 0; _typeChosen = false; _drawStarted = false; }
            // il riquadro resta aperto mentre si disegna; si apre con il pulsante sulla mappa
            if (draftingNow || _ed.Mode == Mode.Trace && _ed.DrawingElement) _addOpen = true;
            bool editingLine = _ed.Mode == Mode.EditLine;
            AddCard.IsVisible = hasData && _layersConfirmed && _addOpen && !editingLine;
            EditLineCard.IsVisible = editingLine;
            // tipo di elemento: si sceglie alla fine; finché non è scelto la tendina resta vuota
            // per il poligono la tendina c'è già mentre si disegna (alla chiusura si salva subito)
            bool polyDrawing = _ed.Mode == Mode.Trace && _ed.DrawingElement && _ed.DraftPolygon;
            bool chooseType = _ed.Mode is Mode.SetWidth or Mode.PickOther;
            if (polyDrawing && !_typeChosen && _ed.DraftType != ElementType.Indefinito && TypeCombo.SelectedIndex != (int)_ed.DraftType) TypeCombo.SelectedIndex = (int)_ed.DraftType;   // siamo già dentro _updating
            TypeRow.IsVisible = false;   // il tipo si è scelto all'inizio
            if (!_typeChosen && !polyDrawing && TypeCombo.SelectedIndex != -1) TypeCombo.SelectedIndex = -1;
            if (_typeChosen && chooseType && TypeCombo.SelectedIndex != (int)_ed.DraftType) TypeCombo.SelectedIndex = (int)_ed.DraftType;
            TypeRow.Classes.Set("missing", chooseType && !_typeChosen && !polyDrawing);
            CommitBtn.IsEnabled = _typeChosen;
            if (editingLine && _ed.EditEdge is { Anchors: { } ean } eedge)
            {
                EditLineInfo.Text = $"{ean.Count(a => !a.Auto)} punti chiave · {M(PL.Length(eedge.Points))}"
                    + (_ed.EditExtend > 0 ? " · aggiungi punti alla fine" : _ed.EditExtend < 0 ? " · aggiungi punti all'inizio" : "");
                EditLineTitle.Text = _ed.DrawSession ? "Disegno tracciato" : _ed.EditIsPolygon ? "Modifica poligono" : _ed.EditEdge2 != null ? "Modifica le due linee" : "Modifica linea";
                EditLineHelp.Text = _ed.AxisEditElement != null
                    ? "Trascina un punto o un nodo di bordo per spostare la vertebra (Ctrl: cambia la larghezza) · clic su un punto e Canc per toglierlo · doppio clic sull'interasse: nuova vertebra · doppio clic dentro l'elemento, tra due vertebre: tratto in curva dolce (di nuovo: dritto) · doppio clic su un punto: curva con maniglie. I nodi rossi sono agganciati."
                    : _ed.EditIsPolygon
                    ? "Trascina un punto per spostarlo · Canc per toglierlo · doppio clic sul contorno per inserirne uno · doppio clic su un punto per renderlo curvo (trascina le maniglie) o tornare spigolo."
                    : "Trascina un punto per spostarlo · clic su un punto e Canc per toglierlo · doppio clic sulla linea per inserirne uno nuovo · doppio clic su un punto per renderlo curvo (trascina le maniglie) o tornare spigolo. I punti verdi sono agganciati a un altro elemento e lo seguono.";
                // nello stato «disegno tracciato» il pulsante chiude il disegno: «Fine tracciato», verde
                // sempre verde: «Prosegui tracciato»; mentre si prosegue (o si sceglie da dove) diventa «Fine tracciato»
                EditSnapCheck.IsChecked = _ed.SnapOn; EditFollowCheck.IsChecked = _ed.FollowOn;
            }
            EditDraftLineBtn.IsVisible = _ed.Mode == Mode.SetWidth && _ed.EditableLine() != null;
            SetActive(AddCard, AddCard.IsVisible);
            // con elementi scelti (Maiusc+clic) in alto ci sono solo «Crea gruppo» e «Aggiungi a gruppo»
            // pulsanti in alto secondo la modalità: normale → «Aggiungi elemento»; modifica di un gruppo → «Salva gruppo»;
            // elementi scelti → «Crea gruppo» / «Aggiungi a gruppo»; aree scelte → «Crea elemento»
            bool editGroup = hasData && _layersConfirmed && _ed.FindGroup(_ed.AssignGroup) != null;
            bool groupSel = hasData && _layersConfirmed && _ed.Mode == Mode.Idle && _ed.GroupSel.Count > 0 && !editGroup;
            SaveGroupBtn.IsVisible = editGroup;
            if (editGroup) SaveGroupText.Text = $"Salva gruppo «{_ed.FindGroup(_ed.AssignGroup)!.Name}»";
            NewGroupFromSelBtn.IsVisible = AddToGroupBtn.IsVisible = groupSel;
            AddToGroupBtn.IsEnabled = p.Groups.Count > 0;
            // cutter: in «modifica elemento» (elemento selezionato, anche mentre se ne modifica la linea o i variatori)
            // nello stato «disegno tracciato» nessun pulsante di contesto in alto
            CutBtn.IsVisible = hasData && _layersConfirmed && !_addOpen && !_ed.DrawSession && (_ed.Mode == Mode.Cut || _ed.Mode is Mode.Idle or Mode.EditLine or Mode.PickVar && Editor.CanCut(_ed.Selected) && _ed.MultiSel.Count == 0);
            CutBtn.IsChecked = _ed.Mode == Mode.Cut;
            MapAddBtn.IsVisible = hasData && _layersConfirmed && !_addOpen && _ed.Mode == Mode.Idle && !groupSel && !editGroup && _ed.SelectedMarking == null && _ed.SelectedDriveway == null && _ed.SelectedManeuver == null && !_ed.HasPick;
            MapDriveBtn.IsVisible = false;   // segnaletica e ingombri stanno nel riquadro «Aggiungi»
            // in basso a sinistra: che cosa mostrare (sempre, con i dati aperti e la mappa in 2D)
            ViewToggles.IsVisible = hasData && _layersConfirmed && !Map3D.IsVisible;
            foreach (var (ic, on) in new[] { (ShowGroupsIcon, Map.ShowGroups), (ShowLabelsIcon, Map.ShowLabels), (ShowSectionsIcon, Map.ShowSections), (ShowPhotosIcon, Map.ShowPhotoIcons) })
                ic.Data = (Avalonia.Media.Geometry)this.FindResource(on ? "IconEye" : "IconEyeOff")!;
            ViewToggles.Margin = new Avalonia.Thickness(14, 0, 0, SectionPanel.IsVisible ? 334 : 14);
            Map.ScaleBarLift = ViewToggles.IsVisible && !SectionPanel.IsVisible ? 46 : 0;
            MapSignBtn.IsVisible = false;
            CreateAreaBtn.IsVisible = hasData && _layersConfirmed && _ed.Mode == Mode.Idle && _ed.HasPick && !groupSel && !editGroup;
            // «Seleziona poligoni esistenti»: dal primo poligono scelto si accende «Conferma (n) poligoni selezionati»
            int nPick = _ed.PickCount;
            CreateAreaText.Text = _ed.PickType is not null ? $"Conferma ({nPick}) {(nPick == 1 ? "poligono selezionato" : "poligoni selezionati")}" : "Crea elemento";
            CreateAreaBtn.Classes.Set("primary", _ed.PickType is not null);
            CreateAreaBtn.Classes.Set("accent", _ed.PickType is null);
            if (CreateAreaBtn.IsVisible)
            {
                CreateAreaBtn.IsEnabled = true;
                ToolTip.SetTip(CreateAreaBtn, _ed.PickBlocker());
            }
            // tracciato / poligono: se si sta disegnando un poligono resta acceso «Poligono»
            if (_ed.Mode == Mode.Trace && _ed.DrawingElement) _kind = _ed.DraftPolygon ? 2 : 1;
            else if (draftingNow) _kind = _ed.DraftMode == ElementMode.Polygon ? 2 : 1;
            bool addBusy = _ed.Mode == Mode.Trace && _ed.DrawingElement || draftingNow || _ed.Mode == Mode.PlacePoint;
            if (_ed.Mode == Mode.PlacePoint) { _kind = 4; _typeChosen = true; _chosenType = _ed.PointType; }
            // annullato il disegno (Esc) si torna alla scelta della modalità; il tipo resta
            if (!addBusy && _ed.Mode == Mode.Idle && _drawStarted) { _drawStarted = false; if (_kind == 4) { _kind = 0; _typeChosen = false; } else if (_kind == 2) _kind = 0; else _sub = 0; }
            if (addBusy && _kind == 1 && _sub == 0) _sub = _ed.DraftTwoLines ? 4 : _ed.DraftMode == ElementMode.Fill || _ed.DraftBounded ? 3 : _ed.DraftCentered ? 2 : 1;
            if (addBusy && !_typeChosen && _ed.Mode != Mode.PlacePoint) { _typeChosen = true; _drawStarted = true; _chosenType = _ed.DraftType; }
            // 1) tipo  2) tracciato o poligono  3) per il tracciato: bordo / interasse / riempimento
            TypeList.IsVisible = _addOpen && !_typeChosen && _ed.Mode == Mode.Idle;
            RepeatBtn.IsVisible = TypeList.IsVisible && _lastRecipe != null;
            if (_lastRecipe is { } lr)
            {
                RepeatText.Text = RecipeLabel(lr);
                RepeatSwatch.Background = MapCanvas.Colors(lr.Type, 255).fill;
            }
            // la scelta dei poligoni finisce se si chiude il riquadro o si cambia modalità
            if (_ed.PickType != null && (!_addOpen || _kind != 3)) _ed.PickType = null;
            if (_addOpen && _kind == 3 && _ed.PickType == null && _typeChosen) _kind = 0;
            KindTrackBtn.IsChecked = _kind is 0 or 1; KindPolyBtn.IsChecked = _kind is 0 or 2; KindPickBtn.IsChecked = _kind is 0 or 3;
            bool chosen = _kind is 2 or 3 || (_kind == 1 && _sub > 0);
            PickOptions.IsVisible = _addOpen && _kind == 3;
            JunctionOptions.IsVisible = _addOpen && _ed.PickingJunction;
            if (JunctionOptions.IsVisible)
            {
                int nl = _ed.JunctionLegs.Count;
                string? jerr = null;
                bool ok = nl >= 2 && Junction.Ring(_ed.Project, _ed.JunctionLegs, out jerr) != null;
                JunctionInfo.Text = nl == 0 ? "Nessuna testata scelta." : $"{nl} testat{(nl == 1 ? "a" : "e")} scelt{(nl == 1 ? "a" : "e")}" + (nl >= 2 && !ok ? " · " + jerr : "");
                JunctionCreateBtn.IsEnabled = ok;
                JunctionCreateText.Text = _ed.JunctionTarget != null ? "Aggiorna l'intersezione" : "Crea intersezione";
            }
            if (PickOptions.IsVisible)
                PickInfo.Text = !_ed.HasPick ? "Niente di scelto." : $"Scelti: {_ed.AreaParts.Count} poligon{(_ed.AreaParts.Count == 1 ? "o" : "i")} della mappa, {_ed.MultiSel.Count} element{(_ed.MultiSel.Count == 1 ? "o" : "i")}" + (_ed.PickBlocker() is { } why && why != "Niente di scelto." ? " · " + why : "");
            KindRow.IsVisible = _typeChosen && !chosen && _kind == 0;   // scelta la modalità, i due pulsanti spariscono (si torna indietro dal titolo)
            TrackOptions.IsVisible = _typeChosen && _kind == 1 && _sub == 0;
            AddSep0.IsVisible = AddCrumbTypeBtn.IsVisible = _typeChosen;
            if (_typeChosen) AddCrumbTypeBtn.Content = Element.TypeLabel(addBusy && _ed.Mode != Mode.PlacePoint ? _ed.DraftType : _chosenType);
            AddTitle.Text = "Aggiungi";
            AddSep1.IsVisible = AddCrumbKindBtn.IsVisible = _kind != 0;
            AddCrumbKindBtn.Content = _kind == 4 && _chosenType == ElementType.Intersezione ? "Testate" : _kind == 4 ? "Clic sulla mappa" : _kind == 3 ? "Poligoni esistenti" : _kind == 2 ? "Poligono" : "Tracciato";
            AddSep2.IsVisible = AddCrumbSubBtn.IsVisible = _kind == 1 && _sub > 0;
            AddCrumbSubBtn.Content = _sub == 5 ? "Bordo sinistro" : _sub == 4 ? "Due bordi" : _sub == 3 ? "Riempimento" : _sub == 2 ? "Interasse" : "Bordo destro";

            // Livelli
            if (_ed.Data is { } d)
            {
                FileText.Text = "File: " + Path.GetFileName(d.Path);
                CrsText.Text = "Sistema di riferimento: " + (string.IsNullOrWhiteSpace(d.Crs) ? "non indicato" : d.Crs);
                if (!ReferenceEquals(LayersList.ItemsSource, d.Layers)) LayersList.ItemsSource = d.Layers;
                int Count(LayerRole r) => d.Layers.Count(l => (LayerRole)l.Role == r);
                var parts = new List<string>();
                if (Count(LayerRole.Muri) > 0) parts.Add($"{Count(LayerRole.Muri)} muri");
                if (Count(LayerRole.Marciapiedi) > 0) parts.Add($"{Count(LayerRole.Marciapiedi)} marciapiedi");
                if (Count(LayerRole.Edifici3D) > 0) parts.Add($"{Count(LayerRole.Edifici3D)} edifici 3D");
                if (Count(LayerRole.Recinzioni) > 0) parts.Add($"{Count(LayerRole.Recinzioni)} muretti e recinzioni");
                if (Count(LayerRole.Sfondo) > 0) parts.Add($"{Count(LayerRole.Sfondo)} sfondo");
                int hidden = d.Layers.Count(l => l.Role != 0 && !l.Visible);
                LayersSummary.Text = $"{d.Layers.Count(l => l.Role != 0)} livelli in uso" + (parts.Count > 0 ? ": " + string.Join(", ", parts) : "")
                                     + (hidden > 0 ? $" · {hidden} non visibili sulla mappa" : "") + ".";
            }
            if (hasData && !_layersConfirmed && _ed.Mode == Mode.Idle && !_ed.Message.StartsWith("Modifica ruoli"))
                StatusText.Text = "Controlla i livelli a sinistra (ruolo e visibilità) e premi «Conferma i livelli».";

            // Disegno della linea
            DrawPanel.IsVisible = _ed.Mode == Mode.Trace;
            TracePanel.IsVisible = _ed.Mode == Mode.Trace;
            var fh = _ed.FirstPointHost;
            MatchHostBtn.IsVisible = fh != null;
            if (fh is { } fhv) MatchHostBtn.Content = $"Lungo come «{fhv.e.Name}»";
            TraceNote.IsVisible = _ed.Mode == Mode.Trace;

            // Nuovo elemento
            bool drafting = _ed.Mode is Mode.PickBase or Mode.PickRange or Mode.SetWidth or Mode.PickOther;   // non PickBounds: ha il suo riquadro
            TypeCombo.IsEnabled = true;   // l'elemento si può cambiare in ogni momento
            SubBorderBtn.IsEnabled = SubBorderLeftBtn.IsEnabled = SubAxisBtn.IsEnabled = SubFillBtn.IsEnabled = SubTwoBtn.IsEnabled = hasData;
            // il tratto si sceglie solo riempiendo tra due elementi; una linea disegnata si usa per intero
            RangePanel.IsVisible = _ed.DraftMode == ElementMode.Fill && _ed.Mode is Mode.PickRange or Mode.PickOther;
            if (RangePanel.IsVisible && _ed.DraftBase is { } db)
            {
                double L = _ed.DraftBaseLength;
                RangeInfo.Text = $"Agganciato a: {p.EdgeName(db)} (lunghezza {M(L)})";
                RangeFrom.Maximum = RangeTo.Maximum = (decimal)Math.Ceiling(L * 100) / 100;
                RangeFrom.Value = (decimal)Math.Round(Math.Min(_ed.DraftStart, _ed.DraftEnd), 2);
                RangeTo.Value = (decimal)Math.Round(Math.Max(_ed.DraftStart, _ed.DraftEnd), 2);
                ConfirmRangeBtn.IsVisible = WholeEdgeBtn.IsVisible = _ed.Mode == Mode.PickRange;
            }
            WidthPanel.IsVisible = _ed.Mode == Mode.SetWidth && _ed.DraftMode != ElementMode.Polygon;
            FlipDraftBtn.IsVisible = WidthPanel.IsVisible && !(_ed.Preview?.Centered ?? false);
            EqualRow(DraftBtnRow, FlipDraftBtn, EditDraftLineBtn, CancelDraftBtn);
            DraftWidthBox.Value = (decimal)_ed.DraftWidth;
            DraftSmoothBox.Value = (decimal)_ed.DraftSmooth;
            OtherInfo.IsVisible = _ed.Mode == Mode.PickOther;
            OtherInfo.Text = _ed.DraftOther is { } o ? "Secondo elemento: " + p.EdgeName(o) : "Clicca sul contorno del secondo elemento nella mappa.";
            CommitPanel.IsVisible = drafting;
            BoundsPanel.IsVisible = _ed.Mode == Mode.PickBounds;
            if (BoundsPanel.IsVisible)
            {
                bool right = _ed.BoundSide < 0;
                var list = right ? _ed.DraftRight : _ed.DraftLeft;
                BoundsStep.Text = right ? "Passo 2 di 3 · bordi a destra" : "Passo 3 di 3 · bordi a sinistra";
                BoundsInfo.Text = (list.Count == 0 ? $"Clicca sulla mappa i bordi degli elementi a {(right ? "destra" : "sinistra")} della linea a cui l'elemento si deve allineare (anche più di uno; un altro clic lo toglie). Senza bordi, quel lato sta a metà larghezza."
                    : $"Bordi a {(right ? "destra" : "sinistra")}: " + string.Join(", ", list.Select(p.EdgeName)) + ".")
                    + (!right && _ed.DraftRight.Count > 0 ? "\nA destra: " + string.Join(", ", _ed.DraftRight.Select(p.EdgeName)) + "." : "");
                BoundsBackBtn.IsEnabled = !right;
                BoundsNextBtn.Content = right ? "Avanti ›" : "Salva";
            }
            ViewHelp.IsVisible = !drafting && _ed.Mode != Mode.Trace;
            CommitBtn.IsVisible = _ed.Mode is Mode.SetWidth or Mode.PickOther;

            // Elenco elementi
            SyncRows(p);
            NoElemText.IsVisible = p.Elements.Count == 0;
            var wanted = _rows.FirstOrDefault(r => r.El == _ed.Selected);
            if (!ReferenceEquals(ElementsList.SelectedItem, wanted)) ElementsList.SelectedItem = wanted;

            // Selezione
            var s = _ed.Selected;
            SelPanel.IsVisible = s != null && !editingLine;
            var mk = _ed.SelectedMarking;
            if (mk != null && !p.Markings.Contains(mk)) { _ed.SelectedMarking = mk = null; }
            MarkCard.IsVisible = mk != null && s == null && !editingLine;
            if (mk != null)
            {
                if (MarkKindCombo.SelectedIndex != (int)mk.Kind) MarkKindCombo.SelectedIndex = (int)mk.Kind;
                MarkWidthRow.IsVisible = mk.Kind == MarkingKind.Stop || mk.Kind == MarkingKind.Pedonale && mk.Path == null;
                MarkPathNote.IsVisible = MarkDepthRow.IsVisible = mk.Kind == MarkingKind.Pedonale;
                if (!MarkDepthBox.IsFocused) MarkDepthBox.Value = (decimal)Math.Round(mk.Depth, 2);
                MarkWidthLabel.Text = mk.Kind == MarkingKind.Pedonale ? "Lunghezza dell'attraversamento, da bordo a bordo (m)" : "Lunghezza della linea di arresto (m)";
                if (!MarkWidthBox.IsFocused) MarkWidthBox.Value = (decimal)Math.Round(mk.Width, 2);
            }
            var dw = _ed.SelectedDriveway;
            if (dw != null && !p.Driveways.Contains(dw)) { _ed.SelectedDriveway = dw = null; }
            DriveCard.IsVisible = dw != null && s == null && !editingLine;
            if (dw != null)
            {
                DrivewayCalc.Ensure(dw, p);
                if (DriveVehicleCombo.SelectedIndex != (int)dw.Vehicle) DriveVehicleCombo.SelectedIndex = (int)dw.Vehicle;
                bool upd = _updating; _updating = true;
                DriveInCheck.IsChecked = dw.In; DriveOutCheck.IsChecked = dw.Out;
                DriveOneWayRadio.IsChecked = !dw.TwoWay; DriveTwoWayRadio.IsChecked = dw.TwoWay;
                _updating = upd;
                DriveInfo.Text = dw.Problem ?? $"Area di manovra {(dw.Area?.Area ?? 0):0.0} m² · gambo {V2.Dist(dw.G, dw.Lanes[0].J):0.0} m";
                DriveConflicts.Text = dw.Conflicts.Count == 0
                    ? (dw.Problem == null ? "✓ Nessuna sosta nell'area di manovra." : "")
                    : "✕ L'area di manovra attraversa: " + string.Join(", ", dw.Conflicts.Select(c => $"{c.el.Name} ({c.area:0.0} m²)"));
                DriveConflicts.Foreground = dw.Conflicts.Count == 0 ? Avalonia.Media.Brushes.SeaGreen : Avalonia.Media.Brushes.IndianRed;
            }
            var mn = _ed.SelectedManeuver;
            if (mn != null && !p.Maneuvers.Contains(mn)) { _ed.SelectedManeuver = mn = null; }
            ManCard.IsVisible = mn != null && s == null && !editingLine;
            if (mn != null)
            {
                ManeuverCalc.Ensure(mn, p, _ed.Data);
                bool upd = _updating; _updating = true;
                if (ManVehicleCombo.SelectedIndex != (int)mn.Vehicle) ManVehicleCombo.SelectedIndex = (int)mn.Vehicle;
                _updating = upd;
                ManInfo.Text = mn.Problem ?? $"Percorso {mn.Length:0.0} m · ingombro {(mn.Area?.Area ?? 0):0.0} m²";
                var bad = new List<string>();
                foreach (var c in mn.Conflicts) bad.Add($"{c.el.Name} ({c.area:0.0} m²)");
                if (mn.BuildingArea > 0.05) bad.Add($"edifici ({mn.BuildingArea:0.0} m²)");
                ManConflicts.Text = (bad.Count == 0 ? (mn.Problem == null ? "✓ L'ingombro resta sulla strada." : "") : "✕ L'ingombro attraversa: " + string.Join(", ", bad))
                    + (mn.Tight.Count > 0 ? $"\n✕ {mn.Tight.Count} curv{(mn.Tight.Count == 1 ? "a troppo stretta" : "e troppo strette")}: i tratti vicini sono troppo corti per girare con il raggio del mezzo (allontana i punti, o serve una manovra in più tempi)." : "");
                ManConflicts.Foreground = bad.Count == 0 && mn.Tight.Count == 0 ? Avalonia.Media.Brushes.SeaGreen : Avalonia.Media.Brushes.IndianRed;
            }
            // i riquadri di destra galleggiano sulla mappa e compaiono solo quando servono
            RightHintCard.IsVisible = false;
            RightPanel.IsVisible = (AddCard.IsVisible || SelPanel.IsVisible || EditLineCard.IsVisible || MarkCard.IsVisible || DriveCard.IsVisible || ManCard.IsVisible) && !Map3D.IsVisible;
            // scelta del tipo e della modalità: il riquadro sta al centro; quando si disegna torna a destra
            bool centerAdd = AddCard.IsVisible && !addBusy && _ed.Mode == Mode.Idle && _kind != 3
                             && !SelPanel.IsVisible && !EditLineCard.IsVisible && !MarkCard.IsVisible && !DriveCard.IsVisible && !ManCard.IsVisible;
            RightPanel.HorizontalAlignment = centerAdd ? Avalonia.Layout.HorizontalAlignment.Center : Avalonia.Layout.HorizontalAlignment.Right;
            RightPanel.VerticalAlignment = centerAdd ? Avalonia.Layout.VerticalAlignment.Center : Avalonia.Layout.VerticalAlignment.Stretch;
            RightPanel.Margin = centerAdd ? new Avalonia.Thickness(0, 12, 0, 64) : new Avalonia.Thickness(0, 12, 12, 64);
            RightPanel.Width = centerAdd && TypeList.IsVisible ? 760 : 360;   // l'elenco di «Aggiungi» ha nomi lunghi
            UpdateState();
            NoteTools.IsVisible = hasData;
            PenBtn.IsVisible = TextBtn.IsVisible = hasData && _layersConfirmed && !Map3D.IsVisible;
            // i pulsanti in basso a destra restano fermi: il riquadro di destra si ferma sopra di loro
            NoteTools.Margin = new Avalonia.Thickness(0, 0, 14, 14);   // il riquadro della sezione si apre sopra di loro
            RightHintText.Text = !hasData ? "Apri un progetto o dei dati per iniziare."
                : !_layersConfirmed ? "Conferma i livelli a sinistra: poi qui potrai aggiungere e modificare gli elementi."
                : "Nessun elemento selezionato. Clicca un elemento sulla mappa o nell'elenco a sinistra per modificarlo, oppure premi «Aggiungi».";
            bool leftOn = _ed.Data != null && _layersConfirmed;
            // una sezione aperta (dalla mappa o appena disegnata) mostra la scheda delle sezioni
            if (_ed.SelectedSection?.Id != _lastSecTab) { _lastSecTab = _ed.SelectedSection?.Id; if (_lastSecTab != null) _leftTab = 2; }
            LeftTabs.IsVisible = leftOn;
            // un riquadro alla volta, scelto con le schede (con il numero di voci)
            if (LeftTabs.SelectedIndex != _leftTab) LeftTabs.SelectedIndex = _leftTab;
            LCntGroups.Text = $"({p.Groups.Count})";
            LCntPhotos.Text = $"({p.Photos.Count})";
            LCntSections.Text = $"({p.Sections.Count})";
            LCntElements.Text = $"({p.Elements.Count})";
            UpdateSections();
            UpdateGroups();
            UpdatePhotoList();
            if (s != null)
            {
                if (NameBox.Text != s.Name && !NameBox.IsFocused) NameBox.Text = s.Name;
                // «Indefinito» compare in fondo solo per gli elementi che lo sono ancora
                bool undef = s.Type == ElementType.Indefinito;
                if (SelTypeCombo.ItemCount != Element.Choosable.Length + (undef ? 1 : 0))
                    SelTypeCombo.ItemsSource = Element.Choosable.Select(TypeItem.Of).Concat(undef ? new[] { TypeItem.Of(ElementType.Indefinito) } : Array.Empty<TypeItem>()).ToList();
                int ti = undef ? Element.Choosable.Length : Array.IndexOf(Element.Choosable, s.Type);
                if (SelTypeCombo.SelectedIndex != ti) SelTypeCombo.SelectedIndex = ti;
                // titolo: come è disegnato l'elemento
                // titolo: come è disegnato l'elemento, con un'icona davanti a ogni voce
                var (t1, i1, t2, i2) = s.IsJunction ? ("Intersezione", GroupIcons["STRADALE"], "Testate", "IconPick")
                    : s.IsPoint ? (s.Type == ElementType.Rotatoria ? ("Rotatoria", GroupIcons["STRADALE"], "Centro e raggi", "IconPick")
                        : (s.Type == ElementType.Arbusto ? "Arbusto" : "Albero", GroupIcons["VERDE"], "Punto", "IconPick"))
                    : s.Mode switch
                    {
                        ElementMode.Polygon => ("Poligono", "IconPolygon", (string?)null, (string?)null),
                        ElementMode.Fill => s.TwoLines ? ("Tracciato", "IconTrack", "Due bordi", "IconModeTwo") : ("Tracciato", "IconTrack", "Riempimento", "IconModeFill"),
                        _ when s.IsBounded => ("Tracciato", "IconTrack", "Riempimento", "IconModeFill"),
                        _ => s.Centered ? ("Tracciato", "IconTrack", "Interasse", "IconModeAxis") : ("Tracciato", "IconTrack", "Un bordo", "IconModeBorder")
                    };
                Avalonia.Media.Geometry? Ic(string? k) => k == null ? null : k.StartsWith("Icon") ? this.FindResource(k) as Avalonia.Media.Geometry : Avalonia.Media.Geometry.Parse(k);
                SelTitle.Text = t1; SelTitleIcon.Data = Ic(i1);
                SelTitle2.Text = t2 ?? ""; SelTitleIcon2.Data = Ic(i2);
                SelTitleSep.IsVisible = SelTitle2.IsVisible = SelTitleIcon2.IsVisible = t2 != null;
                SelTypeRow.Classes.Set("missing", s.Type == ElementType.Indefinito);
                SelGroupRow.IsVisible = p.Groups.Count > 0;
                var gnames = new List<string> { "Nessuno" }; gnames.AddRange(p.Groups.Select(g => g.Name));
                if (SelGroupCombo.ItemsSource is not List<string> cur || !cur.SequenceEqual(gnames)) SelGroupCombo.ItemsSource = gnames;
                int gi = s.Group == 0 ? 0 : p.Groups.FindIndex(g => g.Id == s.Group) + 1;
                if (SelGroupCombo.SelectedIndex != gi) SelGroupCombo.SelectedIndex = gi;
                DividerPanel.IsVisible = s.SupportsDividers && s.Type != ElementType.Ciclabile;   // la pista bidirezionale ha sempre la sua mezzeria
                StallPanel.IsVisible = s.IsParking && s.Mode == ElementMode.Offset;
                if (StallPanel.IsVisible)
                {
                    StallCheck.IsChecked = s.StallLines;
                    bool filare = s.Type == ElementType.Parcheggio;
                    StallLenLabel.Text = filare ? "Lunghezza degli stalli (m)" : "Larghezza degli stalli (m)";
                    StallLenBox.Value = (decimal)Math.Round(filare ? s.StallLength : s.StallWidth, 2);
                    StallLenBox.IsEnabled = s.StallLines;
                    StallAngleRow.IsVisible = s.Type == ElementType.ParcheggioLisca;
                    StallAngleBox.Value = (decimal)Math.Round(s.StallAngle);
                    StallColorRow.IsEnabled = s.StallLines;
                    StallBlueBtn.IsChecked = s.StallColor == StallColor.Blu;
                    StallWhiteBtn.IsChecked = s.StallColor == StallColor.Bianco;
                    StallYellowBtn.IsChecked = s.StallColor == StallColor.Giallo;
                    int ns = s.StallCount;
                    StallInfo.Text = s.StallLines ? $"circa {ns} stalli lungo {M(s.Metrics.Length)}" : "";
                    StallInfo.IsVisible = s.StallLines;
                }
                SepPanel.IsVisible = s.Type == ElementType.Ciclopedonale && s.Mode != ElementMode.Polygon;
                MixedBtn.IsChecked = !s.Separated; SeparatedBtn.IsChecked = s.Separated;
                HeightPanel.IsVisible = s.HasHeight;
                if (s.HasHeight) HeightBox.Value = (decimal)Math.Round(s.Height, 2);
                OneWayPanel.IsVisible = s.SupportsOneWay;
                OneWayCheck.IsChecked = s.OneWay;
                KeepTreesCheck.IsVisible = s.Type == ElementType.Aiuola;
                KeepTreesCheck.IsChecked = s.KeepTrees;
                TreePanel.IsVisible = s.IsTree;
                if (s.IsTree)
                {
                    bool shrub = s.Type == ElementType.Arbusto;
                    TreeHeightLabel.Text = shrub ? "Altezza (m, al massimo 1,2)" : "Altezza degli alberi (m)";
                    TreeHeightBox.Minimum = shrub ? 0.2m : 2; TreeHeightBox.Maximum = shrub ? (decimal)Element.ShrubMaxHeight : 40;
                    TreeHeightBox.Increment = shrub ? 0.1m : 0.5m; TreeHeightBox.FormatString = shrub ? "0.00" : "0.0";
                    TreeHeightBox.Value = (decimal)Math.Round(s.TreeHeight, 2);
                    TreeSpacingRow.IsVisible = s.Type == ElementType.FilareAlberi;
                    TreeSpacingBox.Value = (decimal)Math.Round(s.TreeSpacing, 1);
                    int nt = s.TreePositions().Count;
                    TreeInfo.Text = s.Type == ElementType.FilareAlberi ? $"{nt} alberi lungo {M(s.Metrics.Length)}, uno ogni {M(nt > 1 ? s.Metrics.Length / (nt - 1) : 0)}" : "";
                    TreeInfo.IsVisible = s.Type == ElementType.FilareAlberi;
                }
                RoundPanel.IsVisible = s.Type == ElementType.Rotatoria;
                if (RoundPanel.IsVisible)
                {
                    InnerRadiusBox.Maximum = (decimal)Math.Max(0, s.Width - 2.5);
                    InnerRadiusBox.Value = (decimal)Math.Round(s.IslandRadius, 1);
                    RoundInfo.Text = $"Anello largo {M(s.Radius - s.IslandRadius)}, diametro esterno {M(2 * s.Radius)}. Sulla mappa: trascina il centro per spostarla, il cerchio esterno o quello dell'isola per cambiare i raggi.";
                }
                OptNone.IsVisible = !DividerPanel.IsVisible && !StallPanel.IsVisible && !HeightPanel.IsVisible && !SepPanel.IsVisible && !OneWayPanel.IsVisible && !TreePanel.IsVisible && !RoundPanel.IsVisible && !KeepTreesCheck.IsVisible;
                if (s.SupportsDividers)
                {
                    int nd = s.EffectiveDividers;
                    DivCountBox.Value = nd;
                    DivStyleCombo.SelectedIndex = (int)s.DividerStyle;
                    DivInfo.Text = (s.Dividers < 0 ? "automatico · " : "") + (nd == 0 ? "nessuna striscia" : $"{nd + 1} parti da {M(s.Metrics.WMean / (nd + 1))}");
                    DivAutoBtn.IsVisible = s.Dividers >= 0;
                }
                var own = s.Base.Kind == EdgeKind.Road && p.FindEdge(s.Base.Id) is { } be && be.Owner == s.Id ? be : null;
                var follows = own?.Anchors?.Where(x => x.El >= 0).Select(x => p.Find(x.El)?.Name).Where(n => n != null).Distinct().ToList();
                AttachText.Text = s.IsJunction ? $"Intersezione · unisce {s.Legs.Count} testate: " + string.Join(", ", s.Legs.Select(l => p.Find(l.El)?.Name ?? "?").Distinct()) + " · segue le corsie quando cambiano"
                    : s.IsPoint ? $"{Element.TypeLabel(s.Type)} · centro in E {s.Center.X + (_ed.Data?.Origin.X ?? 0):0.00}  N {s.Center.Y + (_ed.Data?.Origin.Y ?? 0):0.00} · trascina il centro sulla mappa per spostarlo"
                    : s.Mode == ElementMode.Polygon
                    ? $"{Element.TypeLabel(s.Type)} · poligono di {s.Polygon.Count} vertici" + (follows is { Count: > 0 } ? " · segue " + string.Join(", ", follows) : "")
                    : own != null
                    ? $"{Element.TypeLabel(s.Type)} · disegnato dal{(s.Centered ? "l'interasse" : " bordo")} ({M(PL.Length(own.Points))})"
                      + (follows is { Count: > 0 } ? " · segue " + string.Join(", ", follows) : "")
                    : $"{Element.TypeLabel(s.Type)} · agganciato a {p.EdgeName(s.Base)}"
                      + (s.Mode == ElementMode.Fill && s.Other is { } so ? $" e {p.EdgeName(so)}" : "");
                EditSelLineBtn.IsVisible = own != null || (s.TwoLines && _ed.EditableLine() != null);
                EditSelLine2Btn.IsVisible = false;   // le due linee si modificano insieme
                bool baseRight = _ed.BaseIsRight(s) ?? true;
                EditSelLineText.Text = s.IsJunction ? "Cambia le testate" : s.TwoLines ? "Modifica le linee" : "Modifica la linea";
                if (s.IsJunction) EditSelLineBtn.IsVisible = true;
                EditSelLine2Text.Text = baseRight ? "Linea sinistra" : "Linea destra";
                var tk = Editor.KindOf(s);
                bool track = tk != Editor.TrackKind.None;
                ConvOneBtn.IsVisible = track && tk is not (Editor.TrackKind.OneBorder or Editor.TrackKind.Axis);   // i tracciati sono su interasse: non si torna a un bordo
                ConvTwoBtn.IsVisible = track && tk != Editor.TrackKind.TwoBorders;
                ToPolygonBtn.IsVisible = s.Mode != ElementMode.Polygon && !s.IsTree;
                bool two = tk == Editor.TrackKind.TwoBorders;
                ConvOneLeftBtn.IsVisible = two;
                ConvOneText.Text = two ? "1 bordo dx" : "Un bordo";
                ToolTip.SetTip(ConvOneBtn, two ? "Resta la linea di destra, con una larghezza (la media di adesso)" : "Una linea sola e una larghezza (la media di adesso)");
                // con due bordi: a sinistra «1 bordo sx» (barretta a sinistra), a destra «1 bordo dx» (barretta a destra)
                ConvOneIcon.RenderTransform = two ? Avalonia.Media.Transformation.TransformOperations.Parse("scale(-1,1)") : null;
                ConvOneLeftBtn.IsVisible = two;
                // «Trasforma in»: un bordo / due bordi (con due bordi: 1 bordo sx, 1 bordo dx) e poligono, divisi in parti uguali
                ConvAxisBtn.IsVisible = tk is Editor.TrackKind.OneBorder or Editor.TrackKind.TwoBorders;
                // fino a tre pulsanti su una riga; quattro su due righe da due (le scritte restano leggibili)
                {
                    var conv = new Control[] { ConvOneLeftBtn, ConvOneBtn, ConvTwoBtn, ConvAxisBtn, ToPolygonBtn }.Where(c => c.IsVisible).ToList();
                    ConvRow.RowDefinitions.Clear();
                    if (conv.Count <= 3) { foreach (var c in conv) Grid.SetRow(c, 0); EqualRow(ConvRow, ConvOneLeftBtn, ConvOneBtn, ConvTwoBtn, ConvAxisBtn, ToPolygonBtn); }
                    else
                    {
                        ConvRow.ColumnDefinitions.Clear();
                        ConvRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star)); ConvRow.ColumnDefinitions.Add(new ColumnDefinition(GridLength.Star));
                        int rows = (conv.Count + 1) / 2;
                        for (int r = 0; r < rows; r++) ConvRow.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                        ConvRow.RowSpacing = 6;
                        for (int k = 0; k < conv.Count; k++) { Grid.SetRow(conv[k], k / 2); Grid.SetColumn(conv[k], k % 2); Grid.SetColumnSpan(conv[k], 1); }
                    }
                }
                ConvPanel.IsVisible = s.Error == null && (ConvOneBtn.IsVisible || ConvTwoBtn.IsVisible || ConvAxisBtn.IsVisible || ToPolygonBtn.IsVisible);
                PairRow(EditLineRow, EditSelLineBtn, EditSelLine2Btn);
                if (s.IsPoint) { EditSelLineBtn.IsVisible = false; PairRow(EditLineRow, EditSelLineBtn, EditSelLine2Btn); }
                if (s.IsTree) { ConvPanel.IsVisible = false; }
                AlongPanel.IsVisible = _ed.CanAddAlongside && !s.IsTree && !s.IsPoint;
                SelRangeLabel.IsVisible = SelRangeGrid.IsVisible = own == null && !s.IsJunction;
                FlipSelBtn.IsVisible = !s.Centered && s.Mode == ElementMode.Offset;
                InvertAnchorBtn.IsVisible = _ed.CanInvertAnchor && !s.IsTree && !s.IsPoint;
                ReverseSelBtn.IsVisible = s.Mode != ElementMode.Polygon;
                PairRow(LineBtns, FlipSelBtn, ReverseSelBtn);
                SelError.IsVisible = s.Error != null; SelError.Text = s.Error;
                SelWidthPanel.IsVisible = s.Mode == ElementMode.Offset && !s.IsBounded || s.IsPoint;
                SelWidthLabel.Text = s.Type == ElementType.Arbusto ? "Diametro (m)" : s.IsTree ? "Diametro della chioma (m)" : s.Type == ElementType.Rotatoria ? "Raggio esterno (m)" : "Larghezza (m)";
                SmoothRow.IsVisible = !s.IsPoint && !s.IsTree;
                SelBoundsNote.IsVisible = s.IsBounded;
                if (s.IsBounded)
                    SelBoundsNote.Text = "Riempimento: la larghezza la danno i bordi a cui si allinea. A destra: "
                        + (s.RightBounds.Count == 0 ? "nessuno (metà larghezza)" : string.Join(", ", s.RightBounds.Select(p.EdgeName)))
                        + ". A sinistra: " + (s.LeftBounds.Count == 0 ? "nessuno (metà larghezza)" : string.Join(", ", s.LeftBounds.Select(p.EdgeName)))
                        + ". Se quegli elementi cambiano, il riempimento li segue; «Modifica la linea» sposta l'interasse.";
                UpdateSwitches(s);
                UpdateVariators(s);
                TabVarText.Text = $"Variatori ({s.Variators.Count + (s.CanSwitchSide ? s.SideSwitches.Count : 0)})";
                bool canVar = s.Mode == ElementMode.Offset && !s.IsTree;
                VarNotAvail.IsVisible = !canVar; VarPanel.IsVisible = canVar;
                if (_ed.Mode == Mode.PickVar && _selTab != 2) SetSelTab(2);
                SelWidthBox.Value = (decimal)Math.Round(s.Width, 2);
                var mw = s.Centered && s.Mode != ElementMode.Offset ? null : Element.MinWidth(s.Type);
                MinWidthBtn.IsVisible = mw != null && !s.IsPoint && !s.IsTree;
                if (mw is { } mwv) MinWidthBtn.Content = $"minima {mwv.ToString("0.00", It)} m";
                SelSmoothBox.Value = (decimal)Math.Round(s.Smooth, 2);
                double L = p.GetEdge(s.Base) is { } bl ? PL.Length(bl) : 0;
                SelFrom.Maximum = SelTo.Maximum = (decimal)Math.Ceiling(L * 100) / 100;
                SelFrom.Value = (decimal)Math.Round(Math.Min(s.Start, L), 2);
                SelTo.Value = (decimal)Math.Round(Math.Min(s.End, L), 2);
                bool isPoly = s.Mode == ElementMode.Polygon;
                MLenLabel.Text = isPoly ? "Perimetro" : "Estensione";
                MLen.Text = M(s.Metrics.Length);
                MArea.Text = M(s.Metrics.Area, "m²");
                MWMin.Text = isPoly ? "—" : M(s.Metrics.WMin);
                MWMax.Text = isPoly ? "—" : M(s.Metrics.WMax);
                MWMean.Text = isPoly ? "—" : M(s.Metrics.WMean);
            }

            _totals.Clear();
            foreach (var g in p.Shown.Where(e => e.Error == null).GroupBy(e => e.Type).OrderBy(g => g.Key))
                _totals.Add(new TotalRow(Element.TypeLabel(g.Key),
                    $"{M(g.Sum(e => e.Metrics.Area), "m²")}  ·  {M(g.Sum(e => e.Metrics.Length))}",
                    MapCanvas.Colors(g.Key).fill));
        }
        finally { _updating = false; }
    }

    // ───────────── file ─────────────

    async Task<string?> PickOpen(string title, string label, string pattern)
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType(label) { Patterns = pattern.Split(';') } }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    async Task<string?> PickSave(string title, string label, string ext, string suggested)
    {
        var f = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = title, SuggestedFileName = suggested, DefaultExtension = ext, ShowOverwritePrompt = true,
            FileTypeChoices = new[] { new FilePickerFileType(label) { Patterns = new[] { "*." + ext } } }
        });
        return f?.TryGetLocalPath();
    }

    void AttachLayers(GpkgData d)
    {
        foreach (var l in d.Layers)
            l.PropertyChanged += (_, _) => Map.InvalidateBackground();
    }

    string BaseName => _ed.Data != null ? Path.GetFileNameWithoutExtension(_ed.Data.Path) : "ciclocad";

    /// <summary>Oltre questa dimensione il GeoPackage passa prima dal ritaglio.</summary>
    const long LargeFileBytes = 25L * 1024 * 1024;

    void OpenClip(IEnumerable<string> files)
    {
        var w = new ClipWindow(files, path => LoadGpkg(path));
        w.Show(this);
    }

    async Task OpenGpkg()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Apri dati", AllowMultiple = true,
            FileTypeFilter = new[]
            {
                new FilePickerFileType("Dati geografici (gpkg, shp, zip, geojson, kml, kmz, gml, dxf)") { Patterns = Importers.Patterns },
                new FilePickerFileType("Progetto CicloCAD") { Patterns = new[] { "*.ciclo", "*.ciclozip", "*.cicloz" } },
            }
        });
        var paths = files.Select(f => f.TryGetLocalPath()).Where(p => p != null).Cast<string>().ToList();
        if (paths.Count > 0) await OpenData(paths);
    }

    public void LoadGpkg(string path)
    {
        ClosePhotoView();
        try
        {
            var d = GpkgReader.Load(path);
            AttachLayers(d);
            LayersList.ItemsSource = null;
            _layersConfirmed = false;
            _addOpen = false;
            _ed.SetData(d);
            _projectPath = null; MarkSaved(); ResetHistory();
            RecentFiles.Add(path, "geopackage");
            _ed.Message = $"GeoPackage aperto: {d.Layers.Count} livelli. Controlla i ruoli e conferma i livelli.";
            _ed.NotifyAll();
            Map.InvalidateBackground();
            Map.ZoomTo(_ed.Extent());
            Avalonia.Threading.Dispatcher.UIThread.Post(FitView, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il GeoPackage: " + ex.Message); }
    }

    async Task OpenProject()
    {
        var path = await PickOpen("Apri progetto", "Progetto CicloCAD (.ciclo, .ciclozip)", "*.ciclo;*.ciclozip;*.cicloz");
        if (path == null) return;
        await OpenProjectPath(path);
    }

    public async Task OpenProjectPath(string path)
    {
        if (ProjectPackage.IsPackage(path)) await OpenPackage(path);
        else await OpenProjectPath(path, false);
    }

    /// <summary>Apre un file passato al programma (doppio clic, riga di comando): progetto, pacchetto o GeoPackage.</summary>
    public async Task OpenFile(string path)
    {
        if (!File.Exists(path)) return;
        if (path.EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase) || ProjectPackage.IsPackage(path)) await OpenProjectPath(path);
        else await OpenData(new[] { path });
    }

    /// <summary>
    /// Pacchetto .ciclozip: si sceglie dove metterlo, viene estratto in una cartella nuova con il nome del progetto
    /// e poi aperto come un progetto normale (si salva lì).
    /// </summary>
    public async Task OpenPackage(string path, string? parentDir = null)
    {
        try
        {
            var info = ProjectPackage.ReadInfo(path);
            var name = info?.Nome is { Length: > 0 } n ? n : Path.GetFileNameWithoutExtension(path);
            // si estrae accanto al pacchetto, in una cartella con il suo nome (se lì non si può scrivere, in Documenti\CicloCAD)
            parentDir ??= Importers.WritableDir(Path.GetDirectoryName(Path.GetFullPath(path))!);
            var dest = ProjectPackage.FreeFolder(parentDir, name);
            var ciclo = await Task.Run(() => ProjectPackage.Extract(path, dest));
            await OpenProjectPath(ciclo, false);
            Ok($"Progetto «{name}» estratto in {dest}" + (info?.Fotoinserimenti > 0 ? $", con {info.Fotoinserimenti} fotoinserimenti." : "."));
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il pacchetto: " + ex.Message); }
    }

    async Task OpenProjectPath(string path, bool keepView)
    {
        var view = Map.View;
        ClosePhotoView();
        try
        {
            var dto = ProjectFile.Read(path);
            var gp = dto.GpkgPath;
            // percorso relativo (pacchetti .ciclozip): rispetto alla cartella del progetto
            if (gp != null && !Path.IsPathRooted(gp)) gp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ProjectFile.LocalRel(gp));
            if (gp == null || !File.Exists(gp))
            {
                var alt = gp != null ? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, ProjectFile.AnyFileName(gp)) : null;
                if (alt != null && File.Exists(alt)) gp = alt;
                else
                {
                    _ed.Message = "Il GeoPackage del progetto non è stato trovato: indicane la posizione.";
                    StatusText.Text = _ed.Message;
                    gp = await PickOpen("Dov'è il GeoPackage del progetto?", "GeoPackage", "*.gpkg");
                    if (gp == null) return;
                }
            }
            V2? origin = dto.Origin is { Length: 2 } o ? new V2(o[0], o[1]) : null;
            var d = GpkgReader.Load(gp, origin);
            foreach (var l in d.Layers)
            {
                if (dto.LayerRoles.TryGetValue(l.Name, out var r)) l.Role = r;
                l.Visible = !dto.HiddenLayers.Contains(l.Name);
            }
            d.ApplyHidden(dto.HiddenFeatures);
            AttachLayers(d);
            LayersList.ItemsSource = null;
            // un progetto salvato ha già i livelli impostati: il riquadro resta chiuso (si riapre con «Modifica»)
            _layersConfirmed = true;
            _addOpen = false;
            var proj = ProjectFile.ToProject(dto, d.Origin);
            ProjectFile.LoadPhotos(dto, proj, path, d.Origin);
            _ed.SetData(d, proj);
            // i progetti fatti prima: i tracciati a un bordo diventano su interasse (come quelli disegnati ora)
            int conv = _ed.ConvertLegacyTracks();
            _projectPath = path; if (conv == 0) MarkSaved(); ResetHistory();
            RecentFiles.Add(path, "progetto");
            _lastElemCount = _ed.Project.Elements.Count;
            _ed.Message = $"Progetto aperto: {_ed.Project.Elements.Count} elementi{(conv > 0 ? $" ({conv} tracciati a un bordo portati su interasse)" : "")}. Seleziona un elemento per modificarlo o premi «Aggiungi».";
            _ed.NotifyAll();
            Map.InvalidateBackground();
            WatchProject(path);
            if (keepView) { Map.View = view; return; }
            Map.ZoomTo(_ed.Extent());
            Avalonia.Threading.Dispatcher.UIThread.Post(FitView, Avalonia.Threading.DispatcherPriority.Background);
        }
        catch (Exception ex) { Fail("Non riesco ad aprire il progetto: " + ex.Message); }
    }

    /// <summary>Salva il progetto; con direct = true e un progetto già salvato scrive nello stesso file senza chiedere.</summary>
    async Task<bool> SaveProject(bool direct = false)
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return false; }
        var path = direct && _projectPath != null ? _projectPath
            : await PickSave("Salva progetto", "Progetto CicloCAD", "ciclo", _projectPath != null ? Path.GetFileName(_projectPath) : BaseName + ".ciclo");
        if (path == null) return false;
        try
        {
            ProjectFile.Save(path, _ed.Project, _ed.Data);
            _projectPath = path; _savedSnap = Snapshot();
            WatchProject(path);
            Ok("Progetto salvato in " + path);
            return true;
        }
        catch (Exception ex) { Fail("Salvataggio non riuscito: " + ex.Message); return false; }
    }

    // ───────────── progetto modificato da fuori (es. dal server MCP) ─────────────

    FileSystemWatcher? _watch;
    string? _diskText;              // contenuto del file come l'abbiamo letto o scritto noi
    int _watchVer;
    bool _askingReload;

    void WatchProject(string path)
    {
        try { _diskText = File.ReadAllText(path); } catch { _diskText = null; }
        _watch?.Dispose(); _watch = null;
        try
        {
            var full = Path.GetFullPath(path);
            _watch = new FileSystemWatcher(Path.GetDirectoryName(full)!, Path.GetFileName(full))
            { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.Size | NotifyFilters.FileName, EnableRaisingEvents = true };
            // si aspetta che il file smetta di cambiare (scrittura finita) prima di rileggerlo
            void Kick()
            {
                int v = Interlocked.Increment(ref _watchVer);
                Task.Delay(700).ContinueWith(_ =>
                {
                    if (v == Volatile.Read(ref _watchVer))
                        Avalonia.Threading.Dispatcher.UIThread.Post(async () => await ProjectChangedOnDisk());
                });
            }
            _watch.Changed += (_, _) => Kick();
            _watch.Created += (_, _) => Kick();
            _watch.Renamed += (_, _) => Kick();
        }
        catch { _watch = null; }
    }

    async Task ProjectChangedOnDisk()
    {
        if (_projectPath is not { } path || _askingReload || !File.Exists(path)) return;
        string text;
        try { text = File.ReadAllText(path); } catch { return; }
        if (text == _diskText) return;
        _diskText = text;
        if (HasUnsavedChanges)
        {
            _askingReload = true;
            try
            {
                if (!await AskConfirm("Progetto modificato", $"Il file «{Path.GetFileName(path)}» è stato modificato da un altro programma (per esempio dall'assistente tramite il server MCP). Ricaricarlo? Le modifiche non salvate qui andrebbero perse.", "Ricarica"))
                    return;
            }
            finally { _askingReload = false; }
        }
        await OpenProjectPath(path, keepView: true);
        _ed.Message = "Progetto ricaricato: è stato modificato da un altro programma.";
        _ed.NotifyAll();
    }

    // ───────────── modifiche non salvate ─────────────

    string? _projectPath;   // file .ciclo aperto o salvato per ultimo
    string? _savedSnap;     // il progetto com'era all'ultimo salvataggio o apertura
    bool _closeConfirmed;

    string Snapshot() => _ed.Data == null ? "" : ProjectFile.ToJson(_projectPath ?? Path.Combine(Path.GetTempPath(), "progetto.ciclo"), _ed.Project, _ed.Data);

    /// <summary>Ci sono modifiche da salvare (un GeoPackage appena aperto e ancora vuoto non conta).</summary>
    public bool HasUnsavedChanges =>
        _ed.Data != null && (_ed.Project.Elements.Count > 0 || _ed.Project.Photos.Count > 0 || _projectPath != null) && Snapshot() != _savedSnap;

    void MarkSaved() => _savedSnap = Snapshot();

    async Task OnClosingAsk(WindowClosingEventArgs e)
    {
        if (_closeConfirmed || !HasUnsavedChanges) return;
        e.Cancel = true;
        var r = await AskUnsaved();
        if (r == 0) return;                                  // Annulla: si resta nel programma
        if (r == 2 && !await SaveProject(direct: true)) return;  // Salva (se il salvataggio non riesce o viene annullato, si resta)
        _closeConfirmed = true;
        Close();
    }

    /// <summary>Finestra «Modifiche non salvate»: 2 = Salva, 1 = Non salvare, 0 = Annulla.</summary>
    async Task<int> AskUnsaved()
    {
        int result = 0;
        var dlg = new Window
        {
            Title = "Modifiche non salvate", SizeToContent = SizeToContent.WidthAndHeight, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false
        };
        var save = new Button { Content = "Salva", Classes = { "primary" }, MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsDefault = true };
        var dont = new Button { Content = "Non salvare", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var cancel = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true };
        save.Click += (_, _) => { result = 2; dlg.Close(); };
        dont.Click += (_, _) => { result = 1; dlg.Close(); };
        cancel.Click += (_, _) => { result = 0; dlg.Close(); };
        var name = _projectPath != null ? $"«{Path.GetFileName(_projectPath)}»" : "Il progetto";
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 460,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new TextBlock { Text = "Ci sono modifiche non salvate", FontSize = 16, FontWeight = FontWeight.SemiBold },
                    new TextBlock { Text = $"{name} è stato modificato dopo l'ultimo salvataggio. Vuoi salvare le modifiche prima di chiudere?", TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")! },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { cancel, dont, save } }
                }
            }
        };
        await dlg.ShowDialog(this);
        return result;
    }

    async Task ExportDxf()
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
        var path = await PickSave("Esporta DXF", "Disegno DXF", "dxf", BaseName + "_progetto.dxf");
        if (path == null) return;
        try
        {
            DxfWriter.Write(path, _ed.Project, _ed.Data, DxfContextOnMenu.IsChecked, DxfLabelsOnMenu.IsChecked);
            Ok($"DXF esportato in {path} (unità: metri, {_ed.Project.Shown.Count()} elementi).");
        }
        catch (Exception ex) { Fail("Esportazione DXF non riuscita: " + ex.Message); }
    }

    async Task ExportCsv()
    {
        if (!_ed.Project.Shown.Any()) { Fail("Non ci sono elementi visibili da esportare."); return; }
        var path = await PickSave("Esporta tabella", "CSV (Excel)", "csv", BaseName + "_misure.csv");
        if (path == null) return;
        try { CsvWriter.Write(path, _ed.Project); Ok("Tabella esportata in " + path); }
        catch (Exception ex) { Fail("Esportazione CSV non riuscita: " + ex.Message); }
    }

    void Ok(string m) { _ed.Message = m; _ed.NotifyAll(); }
    void Fail(string m) { _ed.Message = m; _ed.NotifyAll(); }

    /// <summary>Passa dalla mappa 2D alla vista 3D (solo da guardare) e viceversa.</summary>
    public void Toggle3D()
    {
        bool on = !Map3D.IsVisible;
        if (on)
        {
            if (_ed.Data == null || _ed.Mode != Mode.Idle) return;
            SetNoteTool(MapCanvas.NoteTool.None);
            _ed.Selected = null; _ed.SelectedSection = null; _ed.ClearPick();
            _addOpen = false;
            var (cx, cy, sc) = Map.View;
            Map3D.StartFrom(cx, cy, _ed.Project.ViewRotation, Map.Bounds.Width / Math.Max(1e-6, sc));
        }
        Map3D.IsVisible = on;
        Map.IsHitTestVisible = !on;
        View3DBtn.Content = on ? "2D" : "3D";
        UpdateState();
        ToolTip.SetTip(View3DBtn, on ? "Torna alla mappa 2D" : "Vista 3D della mappa");
        View3DBtn.Classes.Set("accent", on);
        _ed.Message = on ? "Vista 3D: trascina per ruotare, tasto destro per spostare, rotella per avvicinare. «Nascondi automaticamente edifici» toglie quelli davanti al progetto." : "";
        _ed.NotifyAll();
        if (on) Map3D.Focus(); else Map.Focus();
    }

    /// <summary>Accanto ai pulsanti di rotazione: l'angolo attuale (clic = nord in alto), solo se il disegno è ruotato.</summary>
    void UpdateRotationLabel()
    {
        double r = Map.Rotation;
        RotResetBtn.IsVisible = Math.Abs(r) > 1e-9 && !Map3D.IsVisible;
        RotResetBtn.Content = $"{(r > 0 ? "+" : "")}{r.ToString("0.#", It)}°  ·  N ↑";
    }


    string _varSig = "";
    /// <summary>Elenco dei variatori di sezione dell'elemento selezionato: tratto, larghezza prima → dopo, − / + 10 cm, elimina.</summary>
    string _switchSig = "";
    /// <summary>Cambi di lato dell'elemento: una riga per ognuno con «da», «a» e il cestino.</summary>
    void UpdateSwitches(Element s)
    {
        bool picking = _ed.Mode == Mode.PickSwitch;
        // «Taglia e inverti bordo di aggancio» sta nella scheda Disegna, accanto a «Inverti bordo di aggancio»
        AddSwitchBtn.IsVisible = s.Error == null && (picking || s.Mode == ElementMode.Offset && (!s.Centered || s.RefSide != 0) && !s.IsBounded && Junction.CanJoin(s));
        // «Inverti bordo di aggancio» e «Taglia e inverti»: non servono più (i tracciati sono su interasse, con le vertebre)
        AnchorRow.IsVisible = false;
        // nella scheda Variatori restano solo i cambi di lato fatti con le versioni precedenti
        SwitchPanel.IsVisible = s.Error == null && s.HasSideSwitches;
        AddSwitchBtn.Classes.Set("primary", picking);
        AddSwitchBtn.IsEnabled = picking || _ed.CanAddSideSwitch;
        if (!SwitchPanel.IsVisible) { _switchSig = ""; SwitchList.Children.Clear(); return; }
        var sig = s.Id + "|" + string.Join(";", s.SideSwitches.Select(w => $"{w.From:0.00},{w.To:0.00}"));
        if (sig == _switchSig) return;
        _switchSig = sig;
        SwitchList.Children.Clear();
        double L = s.Guide.Count >= 2 ? PL.Length(s.Guide) : 0;
        for (int i = 0; i < s.SideSwitches.Count; i++)
        {
            int k = i; var w = s.SideSwitches[i];
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,*,Auto"), ColumnSpacing = 6 };
            NumericUpDown Box(double v) => new NumericUpDown { Value = (decimal)Math.Round(v, 2), Increment = 0.5m, FormatString = "0.00", Minimum = 0,
                Maximum = (decimal)Math.Ceiling(L * 100) / 100, FontSize = 12 };
            var from = Box(w.From); var to = Box(w.To);
            from.ValueChanged += (_, _) => { if (!_updating) _ed.SetSideSwitch(k, (double)(from.Value ?? 0), (double)(to.Value ?? 0)); };
            to.ValueChanged += (_, _) => { if (!_updating) _ed.SetSideSwitch(k, (double)(from.Value ?? 0), (double)(to.Value ?? 0)); };
            var lab = new TextBlock { Text = $"⇄{i + 1}  da", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontSize = 12 };
            var a2 = new TextBlock { Text = "a", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontSize = 12 };
            var del = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(5, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 13, Height = 13, Foreground = (IBrush)this.FindResource("TextSecondary")! } };
            ToolTip.SetTip(del, "Togli il cambio di lato");
            del.Click += (_, _) => { _ed.RemoveSideSwitch(k); Map.Focus(); };
            Grid.SetColumn(from, 1); Grid.SetColumn(a2, 2); Grid.SetColumn(to, 3); Grid.SetColumn(del, 4);
            row.Children.Add(lab); row.Children.Add(from); row.Children.Add(a2); row.Children.Add(to); row.Children.Add(del);
            SwitchList.Children.Add(row);
        }
    }

    void UpdateVariators(Element s)
    {
        bool picking = _ed.Mode == Mode.PickVar;
        AddVarBtn.IsVisible = !picking;
        AddVarBtn.IsEnabled = _ed.CanAddVariator;
        VarPickPanel.IsVisible = picking;
        if (picking)
            VarPickText.Text = _ed.VarStart is { } t1
                ? $"Inizio a {t1.ToString("0.00", It)} m. Clic sull'elemento dove finisce il cambio di larghezza."
                : "Clic sull'elemento nel punto in cui inizia il cambio di larghezza.";
        var sig = s.Id + "|" + _ed.VarSel + "|" + string.Join(";", s.Variators.Select((v, i) =>
        {
            var (b, a) = _ed.VariatorWidths(s, i);
            return $"{v.T1:0.00},{v.T2:0.00},{b:0.00},{a:0.00},{_ed.DividersAfter(s, i)}";
        }));
        if (sig == _varSig) return;
        _varSig = sig;
        VarList.Children.Clear();
        for (int i = 0; i < s.Variators.Count; i++)
        {
            int idx = i;
            var v = s.Variators[i];
            var (wb, wa) = _ed.VariatorWidths(s, i);
            var row = new Border { Classes = { "inset" }, Padding = new Avalonia.Thickness(8, 6) };
            if (i == _ed.VarSel) row.BorderBrush = (IBrush)this.FindResource("AccentBrush")!;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), ColumnSpacing = 4 };
            var info = new StackPanel { Spacing = 1, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Classes = { "v" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
                Text = $"V{i + 1}   {wb.ToString("0.00", It)} → {wa.ToString("0.00", It)} m" });
            info.Children.Add(new TextBlock { Classes = { "note" },
                Text = $"da {v.T1.ToString("0.0", It)} a {v.T2.ToString("0.0", It)} m · {(v.Delta >= 0 ? "+" : "")}{(v.Delta * 100).ToString("0", It)} cm" });
            g.Children.Add(info);
            Button B(string text, int col, string tip, Action act)
            {
                var b = new Button { Content = text, Padding = new Avalonia.Thickness(10, 4), FontSize = 14, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                ToolTip.SetTip(b, tip);
                Grid.SetColumn(b, col);
                b.Click += (_, _) => { act(); Map.Focus(); };
                g.Children.Add(b);
                return b;
            }
            B("−", 1, "Restringe il tratto in uscita di 10 cm", () => _ed.ChangeVariator(idx, -0.10));
            B("+", 2, "Allarga il tratto in uscita di 10 cm", () => _ed.ChangeVariator(idx, 0.10));
            var del = B("", 3, "Elimina il variatore", () => _ed.RemoveVariator(idx));
            del.Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 13, Height = 13 };
            var box = new StackPanel { Spacing = 6 };
            box.Children.Add(g);
            if (s.SupportsDividers)
            {
                // linee di mezzeria da qui in avanti
                int nd = _ed.DividersAfter(s, i);
                var g2 = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 4 };
                g2.Children.Add(new TextBlock { Classes = { "note" }, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Text = $"Linee di mezzeria da qui: {nd}" + (v.DivDelta != 0 ? $" ({(v.DivDelta > 0 ? "+" : "")}{v.DivDelta})" : "") });
                Button B2(string text, int col, string tip, int d)
                {
                    var b = new Button { Content = text, Padding = new Avalonia.Thickness(10, 4), FontSize = 14, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                    ToolTip.SetTip(b, tip); Grid.SetColumn(b, col);
                    b.Click += (_, _) => { _ed.ChangeVariatorDividers(idx, d); Map.Focus(); };
                    g2.Children.Add(b); return b;
                }
                B2("−", 1, "Una linea di mezzeria in meno da qui in avanti", -1).IsEnabled = nd > 0;
                B2("+", 2, "Una linea di mezzeria in più da qui in avanti", 1).IsEnabled = nd < 8;
                box.Children.Add(g2);
            }
            row.Child = box;
            VarList.Children.Add(row);
        }
    }


    // ───────────── Fotoinserimenti ─────────────

    PhotoView? _photoView;
    PhotoInsertRef? _photoRef;
    string _photoSig = "";
    public bool PhotoViewOpen => PhotoHost.IsVisible;
    public PhotoView? CurrentPhotoView => _photoView;

    async Task NewPhoto()
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage o un progetto."); return; }
        var path = await PickOpenImage();
        if (path == null) return;
        var r = EnsurePhotoRef(path);
        await OpenPhotoRef(r);
        await AskPhotoHeightIfNew();
    }

    /// <summary>Foto nuova: per prima cosa da che altezza è stata scattata (tre pulsanti; il clic chiude).</summary>
    public async Task AskPhotoHeightIfNew()
    {
        if (_photoView is not { } pv || !pv.IsNewPhoto) return;
        int k = await ChooseOne("Da che altezza è stata scattata la foto?", "a piedi\n1,7 m", "da Street View\n2,5 m", "da una finestra\n6 m");
        if (k >= 0) pv.SetHeightHintIndex(k);
    }

    async Task<string?> PickOpenImage()
    {
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Nuovo fotoinserimento: scegli la foto",
            AllowMultiple = false,
            FileTypeFilter = new[] { new FilePickerFileType("Foto") { Patterns = new[] { "*.jpg", "*.jpeg", "*.png", "*.JPG", "*.JPEG", "*.PNG" } } }
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    public PhotoInsertRef EnsurePhotoRef(string path)
    {
        var full = Path.GetFullPath(path);
        var r = _ed.Project.Photos.FirstOrDefault(x => string.Equals(Path.GetFullPath(x.Path), full, StringComparison.OrdinalIgnoreCase));
        if (r == null)
        {
            r = new PhotoInsertRef { Path = full, Name = Path.GetFileNameWithoutExtension(full) };
            _ed.Project.Photos.Add(r);
            _ed.Message = $"Fotoinserimento «{r.Name}» aggiunto al progetto. Punti, fotocamera e maschera si salvano accanto alla foto; salva il progetto per ritrovarlo nell'elenco.";
        }
        if (_ed.Data != null) ProjectFile.RefreshPhoto(r, _ed.Data.Origin);
        _ed.NotifyAll();
        Map.InvalidateVisual();
        return r;
    }

    /// <summary>Apre il fotoinserimento al posto della mappa centrale (la colonna di sinistra resta).</summary>
    public async Task OpenPhotoRef(PhotoInsertRef r)
    {
        SetLeftTab(1);
        if (_ed.Data == null) return;
        if (_photoRef == r && PhotoHost.IsVisible) { _photoView?.Focus(); return; }
        if (!File.Exists(r.Path)) { Fail($"Non trovo la foto «{r.Path}»."); r.Missing = true; UpdatePhotoList(); return; }
        if (_ed.Mode != Mode.Idle) { if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine(); else _ed.CancelDraft(); }
        ClosePhotoView();
        // il fotoinserimento è uno stato a sé: si chiudono l'aggiunta e le selezioni
        _addOpen = false;
        _ed.Selected = null; _ed.SelectedSection = null; _ed.SelectedMarking = null; _ed.SelectedDriveway = null; _ed.SelectedManeuver = null; _ed.ClearPick();
        _lastSelKey = null;
        _ed.NotifyAll();
        var v = new PhotoView(_ed);
        _photoView = v; _photoRef = r;
        // se nel fotoinserimento si apre un'altra foto, diventa un altro fotoinserimento del progetto
        v.PhotoOpened += path =>
        {
            if (_photoRef != null && string.Equals(Path.GetFullPath(path), Path.GetFullPath(_photoRef.Path), StringComparison.OrdinalIgnoreCase)) return;
            _photoRef = EnsurePhotoRef(path);
        };
        v.Saved += _ => { if (_ed.Data != null && _photoRef != null) ProjectFile.RefreshPhoto(_photoRef, _ed.Data.Origin); _photoSig = ""; UpdatePhotoList(); };
        v.CloseRequested += ClosePhotoView;
        PhotoHost.Child = v;
        PhotoHost.IsVisible = true;
        LeftColumn.IsVisible = false;   // il fotoinserimento prende tutta la larghezza
        MainStatusBar.IsVisible = false; // e non serve la riga di stato
        _photoSig = ""; UpdatePhotoList(); UpdateState();
        await v.OpenPhoto(r.Path);
        v.Focus();
    }

    /// <summary>Chiude il fotoinserimento e torna alla mappa (punti, fotocamera e maschera sono già salvati accanto alla foto).</summary>
    public void ClosePhotoView()
    {
        if (_photoView == null) return;
        var r = _photoRef;
        PhotoHost.Child = null; PhotoHost.IsVisible = false;
        LeftColumn.IsVisible = true;
        MainStatusBar.IsVisible = true;
        _photoView = null; _photoRef = null;
        if (r != null && _ed.Data != null) ProjectFile.RefreshPhoto(r, _ed.Data.Origin);
        _photoSig = ""; UpdatePhotoList(); UpdateState();
        Map.InvalidateVisual(); Map.Focus();
    }

    void RemovePhotoRef(PhotoInsertRef r)
    {
        _ed.Project.Photos.Remove(r);
        if (_photoRef == r) ClosePhotoView();
        _ed.Message = $"«{r.Name}» tolto dall'elenco del progetto (la foto e i suoi file restano dove sono).";
        _ed.NotifyAll();
        Map.InvalidateVisual();
    }

    /// <summary>«Adatta vista»: tutta la piantina visibile (livelli mostrati, elementi visibili, sezioni) al massimo
    /// ingrandimento, nell'area della mappa non coperta da pulsanti e riquadri.</summary>
    void FitView()
    {
        IEnumerable<V2> Pts()
        {
            if (_ed.Data is { } d)
                foreach (var l in d.Layers)
                    if (l.Visible && l.Role != 0)
                        foreach (var r in l.Rings) { yield return new V2(r.Box.MinX, r.Box.MinY); yield return new V2(r.Box.MaxX, r.Box.MaxY);
                                                     if (Math.Abs(_ed.Project.ViewRotation) > 1e-9) foreach (var q in r.Pts) yield return q; }
            foreach (var e in _ed.Project.Shown) foreach (var q in e.Polygon) yield return q;
            foreach (var ed in _ed.Project.Edges) if (_ed.Project.IsShown(ed)) foreach (var q in ed.Points) yield return q;
            foreach (var sc in _ed.Project.Sections) { yield return sc.A; yield return sc.B; }
        }
        double right = RightPanel.IsVisible ? RightPanel.Bounds.Width + 24 : 16;
        if (!Map.FitPoints(Pts(), new Avalonia.Thickness(16, 64, right, 64))) Map.ZoomTo(_ed.Extent());
    }

    // ───────────── note: penna e testo ─────────────

    static readonly string[] NoteColorList = { "#E53935", "#FB8C00", "#FDD835", "#43A047", "#1E88E5", "#8E24AA", "#212121", "#FFFFFF" };
    static readonly double[] PenSizes = { 2, 4, 8 };
    static readonly double[] TextSizes = { 12, 16, 24 };
    Annotation? _editingNote;
    V2 _noteAt;

    void SetupNoteTools()
    {
        PenBtn.Click += (_, _) => SetNoteTool(PenBtn.IsChecked == true ? MapCanvas.NoteTool.Pen : MapCanvas.NoteTool.None);
        TextBtn.Click += (_, _) => SetNoteTool(TextBtn.IsChecked == true ? MapCanvas.NoteTool.Text : MapCanvas.NoteTool.None);
        EraserBtn.Click += (_, _) => SetNoteTool(EraserBtn.IsChecked == true ? MapCanvas.NoteTool.Eraser : _lastNoteTool);
        Map.TextRequested += (w, sp, existing) =>
        {
            CommitNoteText();
            _editingNote = existing; _noteAt = w;
            if (existing != null) { Map.NoteColor = existing.Color; Map.TextSize = existing.Size; BuildNoteBar(); }
            NoteTextBox.Text = existing?.Text ?? "";
            NoteTextBox.FontSize = Map.TextSize;
            NoteTextBox.Foreground = new SolidColorBrush(Color.Parse(Map.NoteColor == "#FFFFFF" ? "#212121" : Map.NoteColor));
            Canvas.SetLeft(NoteTextBox, sp.X - 5); Canvas.SetTop(NoteTextBox, sp.Y - 3);
            NoteTextBox.IsVisible = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { NoteTextBox.Focus(); NoteTextBox.SelectAll(); });
        };
        NoteTextBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift)) { CommitNoteText(); Map.Focus(); e.Handled = true; }
            else if (e.Key == Key.Escape) { _editingNote = null; NoteTextBox.IsVisible = false; Map.Focus(); e.Handled = true; }
        };
        NoteTextBox.LostFocus += (_, _) => CommitNoteText();
        BuildNoteBar();
    }

    MapCanvas.NoteTool _lastNoteTool = MapCanvas.NoteTool.Pen;

    void SetNoteTool(MapCanvas.NoteTool t)
    {
        CommitNoteText();
        if (t is MapCanvas.NoteTool.Pen or MapCanvas.NoteTool.Text) _lastNoteTool = t;
        if (t != MapCanvas.NoteTool.None && _ed.Mode != Mode.Idle) { if (_ed.Mode == Mode.Trace) _ed.TraceCancel(); else _ed.CancelDraft(); }
        if (t != MapCanvas.NoteTool.None) { _ed.Select(null); }
        Map.Tool = t;
        PenBtn.IsChecked = t == MapCanvas.NoteTool.Pen || (t == MapCanvas.NoteTool.Eraser && _lastNoteTool == MapCanvas.NoteTool.Pen);
        TextBtn.IsChecked = t == MapCanvas.NoteTool.Text || (t == MapCanvas.NoteTool.Eraser && _lastNoteTool == MapCanvas.NoteTool.Text);
        EraserBtn.IsChecked = t == MapCanvas.NoteTool.Eraser;
        NoteBar.IsVisible = t != MapCanvas.NoteTool.None;
        BuildNoteBar();
        Map.Focus();
    }

    /// <summary>Menu sopra penna e testo: colori e dimensioni (del tratto o del testo).</summary>
    void BuildNoteBar()
    {
        bool text = _lastNoteTool == MapCanvas.NoteTool.Text;
        NoteColors.Children.Clear();
        foreach (var c in NoteColorList)
        {
            var cc = c; bool on = string.Equals(Map.NoteColor, c, StringComparison.OrdinalIgnoreCase);
            var b = new Button { Width = 20, Height = 20, Padding = new Avalonia.Thickness(0), CornerRadius = new Avalonia.CornerRadius(10),
                Background = new SolidColorBrush(Color.Parse(c)), BorderThickness = new Avalonia.Thickness(on ? 2.5 : 1),
                BorderBrush = on ? Brushes.White : new SolidColorBrush(Color.Parse("#66FFFFFF")) };
            b.Click += (_, _) => { Map.NoteColor = cc; if (_editingNote != null || NoteTextBox.IsVisible) NoteTextBox.Foreground = new SolidColorBrush(Color.Parse(cc == "#FFFFFF" ? "#212121" : cc)); BuildNoteBar(); };
            NoteColors.Children.Add(b);
        }
        NoteSizes.Children.Clear();
        var sizes = text ? TextSizes : PenSizes;
        foreach (var sz in sizes)
        {
            var s = sz; bool on = Math.Abs((text ? Map.TextSize : Map.PenSize) - sz) < 0.01;
            object content = text
                ? new TextBlock { Text = "A", FontSize = sz * 0.75 + 4, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
                : new Avalonia.Controls.Shapes.Ellipse { Width = sz * 1.3 + 3, Height = sz * 1.3 + 3, Fill = Brushes.White };
            var b = new Button { Width = 28, Height = 28, Padding = new Avalonia.Thickness(0), Content = content,
                HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalContentAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Background = on ? new SolidColorBrush(Color.Parse("#FF3A414C")) : Brushes.Transparent, BorderThickness = new Avalonia.Thickness(on ? 1.5 : 0), BorderBrush = (IBrush)this.FindResource("AccentBrush")! };
            ToolTip.SetTip(b, text ? $"Testo {sz:0} px" : $"Tratto {sz:0} px");
            b.Click += (_, _) =>
            {
                if (text) { Map.TextSize = s; if (NoteTextBox.IsVisible) NoteTextBox.FontSize = s; } else Map.PenSize = s;
                BuildNoteBar();
            };
            NoteSizes.Children.Add(b);
        }
    }

    void CommitNoteText()
    {
        if (!NoteTextBox.IsVisible) return;
        NoteTextBox.IsVisible = false;
        var txt = (NoteTextBox.Text ?? "").TrimEnd();
        var n = _editingNote; _editingNote = null;
        if (n != null)
        {
            if (txt.Length == 0) _ed.Project.Annotations.Remove(n);
            else { n.Text = txt; n.Color = Map.NoteColor; n.Size = Map.TextSize; }
        }
        else if (txt.Length > 0)
            _ed.Project.Annotations.Add(new Annotation { IsText = true, Pts = new() { _noteAt }, Text = txt, Color = Map.NoteColor, Size = Map.TextSize });
        else return;
        _ed.NotifyAll();
    }

    /// <summary>Scheda della colonna di sinistra: 0 gruppi, 1 fotoinserimenti, 2 sezioni, 3 elementi.</summary>
    /// <summary>Ricerca nelle schede di sinistra: il testo è contenuto nel nome (senza badare a maiuscole e accenti).</summary>
    static bool Match(string? name, string q) =>
        q.Length == 0 || System.Globalization.CultureInfo.GetCultureInfo("it-IT").CompareInfo.IndexOf(name ?? "", q,
            System.Globalization.CompareOptions.IgnoreCase | System.Globalization.CompareOptions.IgnoreNonSpace) >= 0;

    int _leftTab = 0;   // all'avvio si apre il tab Gruppi
    int? _lastSecTab;
    public void SetLeftTab(int t) { _leftTab = t; UpdatePanels(); }

    string _groupSig = "";
    /// <summary>Gruppo di cui si sta scrivendo il nome (0 = nessuno).</summary>
    int _editGroupId;

    /// <summary>
    /// Clic sul gruppo nell'elenco: diventa il gruppo corrente, sulla mappa si vedono solo i bordi dei suoi elementi e la
    /// vista lo inquadra per intero. Un secondo clic lo toglie (tornano i bordi di tutti i gruppi).
    /// </summary>
    public void SelectGroup(ElementGroup g)
    {
        if (_ed.CurrentGroup == g.Id) { _ed.CurrentGroup = 0; _groupSig = ""; UpdateGroups(); Map.InvalidateVisual(); return; }
        _ed.CurrentGroup = g.Id;
        if (!g.Visible) _ed.SetGroupVisible(g, true);
        var pts = _ed.Project.Elements.Where(e => e.Group == g.Id && e.Polygon.Count >= 3).SelectMany(e => e.Polygon).ToList();
        if (pts.Count > 0)
        {
            double right = RightPanel.IsVisible ? RightPanel.Bounds.Width + 24 : 16;
            Map.FitPoints(pts, new Avalonia.Thickness(40, 80, right + 24, 80));
        }
        _groupSig = ""; UpdateGroups(); Map.InvalidateVisual();
    }

    /// <summary>Elenco dei blocchi: occhio (mostra/nascondi), nome modificabile, numero di elementi, nuova versione, elimina.
    /// Clic sulla riga = blocco corrente (i nuovi elementi ci entrano).</summary>
    // trascinamento dei gruppi per cambiarne l'ordine
    readonly List<(ElementGroup g, Border b)> _groupRows = new();
    ElementGroup? _dragGroup;
    bool _dragging;
    double _dragY;
    int _dropAt = -1;

    /// <summary>Posizione d'inserimento (0 = prima della prima riga, n = dopo l'ultima) per un punto dell'elenco.</summary>
    int DropSlot(double y)
    {
        for (int i = 0; i < _groupRows.Count; i++)
        {
            var b = _groupRows[i].b;
            var top = Avalonia.VisualExtensions.TranslatePoint(b, new Avalonia.Point(0, 0), GroupList)?.Y ?? 0;
            if (y < top + b.Bounds.Height / 2) return i;
        }
        return _groupRows.Count;
    }

    /// <summary>Linea colorata dove andrà il gruppo trascinato (-1 = nessuna).</summary>
    void ShowDropSlot(int slot)
    {
        var accent = (IBrush)this.FindResource("AccentBrush")!;
        for (int i = 0; i < _groupRows.Count; i++)
        {
            var b = _groupRows[i].b;
            bool top = slot == i, bottom = slot == _groupRows.Count && i == _groupRows.Count - 1;
            b.BorderBrush = accent;
            b.BorderThickness = new Avalonia.Thickness(0, top ? 2 : 0, 0, bottom ? 2 : 0);
        }
    }

    void UpdateGroups()
    {
        var p = _ed.Project;
        if (_ed.FindGroup(_ed.CurrentGroup) == null) _ed.CurrentGroup = 0;
        var gq = (GroupSearch.Text ?? "").Trim();
        var sig = gq + "§" + _ed.CurrentGroup + "/" + _ed.AssignGroup + "#" + string.Join("|", p.Groups.Select(g => $"{g.Id},{g.Name},{g.Visible},{g.Color},{p.Elements.Count(e => e.Group == g.Id)},{p.Elements.Where(e => e.Group == g.Id).Sum(e => e.StallCount)}"));
        if (sig == _groupSig) return;
        // mentre si scrive il nome non si ricostruisce l'elenco (finita la modifica, _editGroupId torna 0 e si ridisegna subito)
        if (_editGroupId != 0 && GroupList.Children.OfType<Border>().Select(b => b.Child).OfType<Grid>().SelectMany(x => x.Children).OfType<TextBox>().Any(t => t.IsFocused)) return;
        _groupSig = sig;
        GroupList.Children.Clear();
        _groupRows.Clear();
        IBrush Res(string k) => (IBrush)this.FindResource(k)!;
        Avalonia.Media.Geometry Ico(string k) => (Avalonia.Media.Geometry)this.FindResource(k)!;
        Button IconBtn(string icon, string tip, IBrush fg, Action click)
        {
            var b = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(5, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = Ico(icon), Width = 14, Height = 14, Foreground = fg } };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
        TextBox? last = null;
        foreach (var g in p.Groups.Where(x => Match(x.Name, gq)))
        {
            var gg = g;
            bool cur = g.Id == _ed.CurrentGroup;
            // due righe: 1) occhio, colore, nome  2) elementi (E3), posti auto (P10) e comandi
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 2 };
            // maniglia: trascinando la riga in su o in giù si cambia la posizione del gruppo
            var grip = new TextBlock { Text = "⠿", FontSize = 14, Foreground = Res("TextTertiary"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Margin = new Avalonia.Thickness(4, 0, 6, 0), Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth) };
            ToolTip.SetTip(grip, "Trascina in su o in giù per cambiare la posizione del gruppo");
            Grid.SetColumn(grip, 3); row.Children.Add(grip);
            var border = new Border { CornerRadius = new Avalonia.CornerRadius(6), Padding = new Avalonia.Thickness(2, 2, 2, 3), Child = row,
                Background = cur ? Res("SelectedBackground") : Brushes.Transparent, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            // clic = seleziona il gruppo; trascinando su o giù si cambia la sua posizione nell'elenco
            border.PointerPressed += (_, e) =>
            {
                if (e.Source is TextBox || (e.Source is Avalonia.Visual sv && (sv is Button || Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<Button>(sv) != null))) return;
                if (!e.GetCurrentPoint(border).Properties.IsLeftButtonPressed) return;
                // doppio clic sul nome: modifica del nome
                if (e.ClickCount >= 2 && e.Source is TextBlock { Tag: "groupName" })
                {
                    _editGroupId = gg.Id; _groupSig = "";
                    Avalonia.Threading.Dispatcher.UIThread.Post(UpdateGroups);
                    e.Handled = true; return;
                }
                _dragGroup = gg; _dragging = false; _dragY = e.GetPosition(GroupList).Y;
                e.Pointer.Capture(border);
                e.Handled = true;
            };
            border.PointerMoved += (_, e) =>
            {
                if (_dragGroup != gg) return;
                double y = e.GetPosition(GroupList).Y;
                if (!_dragging && Math.Abs(y - _dragY) < 6) return;
                if (!_dragging) { _dragging = true; border.Opacity = 0.45; GroupList.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth); }
                _dropAt = DropSlot(y);
                ShowDropSlot(_dropAt);
            };
            border.PointerReleased += (_, e) =>
            {
                if (_dragGroup != gg) return;
                bool moved = _dragging;
                _dragGroup = null; _dragging = false;   // prima di rilasciare: il rilascio fa scattare PointerCaptureLost
                e.Pointer.Capture(null);
                border.Opacity = 1; GroupList.Cursor = null;
                ShowDropSlot(-1);
                if (!moved) { SelectGroup(gg); return; }
                // posizione tra le righe visibili (con la ricerca alcune possono mancare) → posizione nell'elenco completo
                var vis = _groupRows.Select(r => r.g).ToList();
                var all = _ed.Project.Groups;
                int target = _dropAt >= vis.Count ? all.IndexOf(vis[^1]) + 1 : all.IndexOf(vis[_dropAt]);
                int from = all.IndexOf(gg);
                if (from < target) target--;
                _ed.MoveGroup(gg, target);
            };
            border.PointerCaptureLost += (_, _) =>
            {
                if (_dragGroup != gg) return;
                _dragGroup = null; _dragging = false; border.Opacity = 1; GroupList.Cursor = null; ShowDropSlot(-1);
            };
            _groupRows.Add((gg, border));
            row.Children.Add(IconBtn(g.Visible ? "IconEye" : "IconEyeOff", g.Visible ? "Nascondi il gruppo" : "Mostra il gruppo",
                g.Visible ? Res("AccentBrush") : Res("TextTertiary"), () => _ed.SetGroupVisible(gg, !gg.Visible)));
            var dot = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(6), Margin = new Avalonia.Thickness(2, 0),
                Background = new SolidColorBrush(Color.Parse(g.Color)), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            ToolTip.SetTip(dot, "Colore del gruppo: il bordo dei suoi elementi sulla mappa");
            Grid.SetColumn(dot, 1); row.Children.Add(dot);
            Control nameCell;
            if (_editGroupId == g.Id)
            {
                var name = new TextBox { Text = g.Name, FontSize = 12, Padding = new Avalonia.Thickness(4, 3), MinHeight = 0, MinWidth = 120,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontWeight = FontWeight.SemiBold };
                bool done = false;
                void Commit(bool keep)
                {
                    if (done) return; done = true;
                    if (keep && !string.IsNullOrWhiteSpace(name.Text)) _ed.RenameGroup(gg, name.Text!);
                    _editGroupId = 0; _groupSig = ""; UpdateGroups();
                }
                name.LostFocus += (_, _) => Commit(true);
                name.KeyDown += (_, e) =>
                {
                    if (e.Key == Avalonia.Input.Key.Enter) { Commit(true); Map.Focus(); e.Handled = true; }
                    else if (e.Key == Avalonia.Input.Key.Escape) { Commit(false); Map.Focus(); e.Handled = true; }
                };
                nameCell = name;
                last = name;
            }
            else
                nameCell = new TextBlock { Tag = "groupName", Text = g.Name, FontSize = 12.5, Padding = new Avalonia.Thickness(4, 3), TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Foreground = g.Visible ? Res("TextPrimary") : Res("TextTertiary"),
                    FontWeight = cur ? FontWeight.SemiBold : FontWeight.Medium };
            Grid.SetColumn(nameCell, 2); row.Children.Add(nameCell);

            // seconda riga, allineata sotto il nome
            var line2 = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto,Auto,Auto"), ColumnSpacing = 4, Margin = new Avalonia.Thickness(0, 0, 0, 0) };
            Grid.SetRow(line2, 1); Grid.SetColumn(line2, 2); Grid.SetColumnSpan(line2, 2); row.Children.Add(line2);
            Border Badge(string text, string bg, string tip)
            {
                var bd = new Border { CornerRadius = new Avalonia.CornerRadius(4), Padding = new Avalonia.Thickness(5, 1), Background = new SolidColorBrush(Color.Parse(bg)),
                    VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Avalonia.Thickness(4, 0, 0, 0),
                    Child = new TextBlock { Text = text, FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Res("TextPrimary") } };
                ToolTip.SetTip(bd, tip);
                return bd;
            }
            int nEl = p.Elements.Count(e => e.Group == g.Id);
            line2.Children.Add(Badge($"E{nEl}", "#33808A99", nEl == 1 ? "1 elemento nel gruppo" : $"{nEl} elementi nel gruppo"));
            // posti auto dei parcheggi del gruppo: P1, P10…
            int stalls = p.Elements.Where(e => e.Group == g.Id).Sum(e => e.StallCount);
            if (stalls > 0)
            {
                var park = Badge($"P{stalls}", "#336E9BC9", stalls == 1 ? "1 posto auto nei parcheggi del gruppo" : $"{stalls} posti auto nei parcheggi del gruppo");
                Grid.SetColumn(park, 1); line2.Children.Add(park);
            }
            Button Small(Button b) { b.Padding = new Avalonia.Thickness(4, 2); ((PathIcon)b.Content!).Width = 12; ((PathIcon)b.Content!).Height = 12; return b; }
            var pen = Small(IconBtn("IconPencil", "Rinomina il gruppo", Res("TextSecondary"), () => { _editGroupId = gg.Id; _groupSig = ""; UpdateGroups(); }));
            Grid.SetColumn(pen, 3); line2.Children.Add(pen);
            bool assigning = _ed.AssignGroup == g.Id;
            // «+» attiva soltanto la modifica del gruppo; si esce con «Salva gruppo» in alto (o Esc)
            var add = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(6, 0), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new TextBlock { Text = "+", FontSize = 14, FontWeight = FontWeight.Bold }, IsEnabled = !assigning };
            ToolTip.SetTip(add, "Modifica il gruppo: clic sugli elementi della mappa per aggiungerli o toglierli");
            add.Click += (_, _) => { if (_ed.AssignGroup != gg.Id) _ed.ToggleAssign(gg); Map.Focus(); };
            Grid.SetColumn(add, 4); line2.Children.Add(add);
            var dup = Small(IconBtn("IconCopy", "Nuova versione: copia il gruppo e nasconde questo", Res("TextSecondary"), () => _ed.DuplicateGroup(gg)));
            Grid.SetColumn(dup, 5); line2.Children.Add(dup);
            var del = Small(IconBtn("IconTrash", "Elimina il gruppo (gli elementi restano, senza gruppo)", Res("TextTertiary"), () => _ed.DeleteGroup(gg)));
            Grid.SetColumn(del, 6); line2.Children.Add(del);
            // sottile riga di separazione tra un gruppo e l'altro
            if (GroupList.Children.Count > 0)
                GroupList.Children.Add(new Border { Height = 1, Background = Res("CardBorder"), Margin = new Avalonia.Thickness(6, 2) });
            GroupList.Children.Add(border);
        }
        if (last != null)
        {
            var t = last;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { t.Focus(); t.SelectAll(); }, Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    void UpdatePhotoList()
    {
        var ph = _ed.Project.Photos;
        NoPhotoText.IsVisible = ph.Count == 0;
        var pq = (PhotoSearch.Text ?? "").Trim();
        var sig = pq + "§" + (_photoRef?.Name ?? "") + "#" + string.Join("|", ph.Select(r => $"{r.Name},{r.Pairs},{r.Cam.HasValue},{r.Missing}"));
        if (sig == _photoSig) return;
        _photoSig = sig;
        PhotoList.Children.Clear();
        foreach (var r in ph.Where(x => Match(x.Name, pq)))
        {
            var rr = r;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2 };
            var open = new Button { Classes = { "transparent" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(6, 4) };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
            row.Children.Add(new PathIcon
            {
                Data = (Avalonia.Media.Geometry)this.FindResource("IconEye")!, Width = 15, Height = 15, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Foreground = r.Cam.HasValue ? (IBrush)this.FindResource("AccentBrush")! : (IBrush)this.FindResource("TextTertiary")!
            });
            var txt = new StackPanel { Spacing = 0 };
            txt.Children.Add(new TextBlock { Text = r.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock
            {
                FontSize = 11, Foreground = (IBrush)this.FindResource("TextSecondary")!,
                Text = r.Missing ? "foto non trovata" : r.Cam.HasValue ? $"fotocamera calcolata · {r.Pairs} punti" : r.Pairs > 0 ? $"{r.Pairs} punti · fotocamera da calcolare" : "da iniziare"
            });
            Grid.SetColumn(txt, 1); row.Children.Add(txt);
            open.Content = row;
            ToolTip.SetTip(open, rr.Path);
            if (rr == _photoRef) { open.Background = (IBrush)this.FindResource("SelectedBackground")!; open.FontWeight = FontWeight.SemiBold; }
            open.Click += (_, _) => _ = OpenPhotoRef(rr);
            g.Children.Add(open);
            var del = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(6, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 12, Height = 12, Foreground = (IBrush)this.FindResource("TextTertiary")! } };
            ToolTip.SetTip(del, "Togli dall'elenco (la foto e i suoi file restano)");
            del.Click += (_, _) => RemovePhotoRef(rr);
            Grid.SetColumn(del, 1); g.Children.Add(del);
            PhotoList.Children.Add(g);
        }
    }


    int _selTab;
    /// <summary>Schede del riquadro «Elemento selezionato»: 0 = Dati, 1 = Variatori, 2 = Info.</summary>
    public void SetSelTab(int t)
    {
        _selTab = t;
        if (SelTabs.SelectedIndex != t) SelTabs.SelectedIndex = t;
    }


    /// <summary>Esporta l'inquadratura della vista 3D per Blender e, se Blender c'è, lo apre con la scena pronta.</summary>
    async Task ExportBlender()
    {
        if (BlenderJob() is not { } job) return;
        var dirs = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Dove salvo la cartella per Blender? Verrà creata «CicloCAD-Blender»", AllowMultiple = false });
        if (dirs.Count == 0 || dirs[0].TryGetLocalPath() is not { } parent) return;
        var dest = ProjectPackage.FreeFolder(parent, "CicloCAD-Blender");
        _ed.Message = "Preparo la scena per Blender…"; _ed.NotifyAll();
        try
        {
            await Task.Run(() => job.export(dest));
            var blender = BlenderExport.FindBlender();
            if (blender != null)
            {
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(blender) { ArgumentList = { "--python", Path.Combine(dest, "scena.py") }, WorkingDirectory = dest, UseShellExecute = false });
                Ok($"Scena per Blender in {dest}: apro Blender (premi F12 per il render). La prossima volta basta aprire scena.blend.");
            }
            else Ok($"Scena per Blender in {dest}. Blender non è installato in una cartella nota: installalo da blender.org e fai doppio clic su «Apri in Blender.bat» (o apri scena.py nella scheda Scripting).");
        }
        catch (Exception ex) { Fail("Esportazione per Blender non riuscita: " + ex.Message); }
    }

    /// <summary>Scena dell'inquadratura per Blender: come scriverla in una cartella e la camera.</summary>
    (Action<string> export, BlenderExport.Camera cam)? BlenderJob()
    {
        if (Map3D.BlenderSetup(1920) is not { } bs || _ed.Data is not { } data) return null;
        var o = new Export3DOptions { Textures = true, Buildings = true, Trees = true, BikeSymbols = true, Ground = true, HiddenBuildings = bs.hidden };
        return (dir => BlenderExport.Write(dir, bs.copy, data, o, bs.users ? View3D.UsersForVr(bs.copy) : null, bs.cam), bs.cam);
    }

    VrWindow? _vrWin;
    /// <summary>Visore VR: una sola finestra (che tiene acceso il server) alla volta.</summary>
    void OpenVr()
    {
        if (_ed.Data == null) { Fail("Apri prima un GeoPackage."); return; }
        if (_vrWin != null) { _vrWin.Activate(); return; }
        _vrWin = new VrWindow(_ed, () => (Map.ViewCenter, Map.ViewUp));
        _vrWin.Closed += (_, _) => _vrWin = null;
        _vrWin.Show(this);
    }

    object? _lastSelKey;

    /// <summary>Stato della finestra principale (in basso al centro): da qui dipendono i pulsanti di contesto. Uno solo alla volta.</summary>
    void UpdateState()
    {
        bool hasData = _ed.Data != null;
        bool placing = _ed.Mode is Mode.Trace or Mode.PlacePoint or Mode.PickBase or Mode.PickRange or Mode.SetWidth or Mode.PickOther or Mode.PickBounds
                       or Mode.PlaceMarking or Mode.PlaceDriveway or Mode.PlaceManeuver;
        bool editGroup = hasData && _ed.FindGroup(_ed.AssignGroup) != null;
        (string text, string color) st =
            !hasData ? ("nessun progetto", "#FF7D8593")
            : !_layersConfirmed ? ("modifica livelli", "#FFFFB547")
            : PhotoHost.IsVisible ? ("edit fotoinserimento", "#FFC792EA")
            : Map3D.IsVisible ? ("vista 3D", "#FF7D8593")
            : _ed.Mode == Mode.HideFeatures ? ("nascondi oggetti", "#FFFF6B6B")
            : _ed.Mode == Mode.Cut ? ("taglio elemento", "#FFE5484D")
            : _ed.Mode == Mode.PickSection || _ed.SelectedSection != null ? ("edit sezione", "#FFFFB547")
            // disegno di un tracciato (dal primo punto fino alla fine del proseguimento) e modifica della linea
            : _ed.DrawSession || _ed.Mode == Mode.Trace && _ed.DrawingElement && !_ed.DraftPolygon ? ("disegno tracciato", "#FF00E676")
            : _ed.Mode == Mode.EditLine ? ("modifica linea", "#FF4CC2FF")
            : _addOpen || placing || _ed.HasPick ? ("aggiunta elemento", "#FF00E676")
            : _ed.Mode is Mode.EditLine or Mode.PickVar || _ed.Selected != null || _ed.SelectedMarking != null || _ed.SelectedDriveway != null || _ed.SelectedManeuver != null ? ("modifica elemento", "#FF4CC2FF")
            : editGroup ? ("modifica gruppo", "#FF4CC2FF")
            : _ed.GroupSel.Count > 0 ? ("selezione multipla", "#FF4CC2FF")
            : ("navigazione", "#FF7D8593");
        StateText.Text = "Stato: " + st.text;
        StateDot.Fill = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.Parse(st.color));
    }

    bool _junctionEdit;

    /// <summary>«Cambia le testate» di un'intersezione: il riquadro Aggiungi mostra la scelta delle testate.</summary>
    void OpenAddPanelForJunction()
    {
        if (Map3D.IsVisible) Toggle3D();
        _junctionEdit = true; _addOpen = true; _lastElemCount = _ed.Project.Elements.Count; UpdatePanels();
    }

    void OpenAddCard()
    {
        if (Map3D.IsVisible) Toggle3D();
        ClosePhotoView();
        _ed.SelectedSection = null; _ed.SelectedMarking = null; _ed.SelectedDriveway = null; _ed.SelectedManeuver = null; _ed.ClearPick();
        _kind = 0; _sub = 0; ResetTypeStep();
        _addOpen = true; _lastElemCount = _ed.Project.Elements.Count; _ed.Select(null); UpdatePanels();
    }

    // ───────────── file aperti di recente (riquadro «Inizia») ─────────────

    string _recentSig = "";

    void ShowStartPage(bool newProject)
    {
        StartMainPage.IsVisible = !newProject;
        StartNewPage.IsVisible = newProject;
    }

    /// <summary>Elenchi della schermata di avvio: i progetti (.ciclo) nella prima pagina, le mappe di base nella seconda.</summary>
    void UpdateRecentList()
    {
        var all = RecentFiles.Visible();
        var sig = string.Join("|", all.Select(e => e.Path + e.Pinned + File.Exists(e.Path)));
        if (sig == _recentSig) return;
        _recentSig = sig;
        var proj = all.Where(e => e.Kind != "geopackage" && e.Path.EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase)).ToList();
        var data = all.Where(e => e.Kind == "geopackage" && !e.Path.EndsWith(".ciclo", StringComparison.OrdinalIgnoreCase)).ToList();
        RecentPanel.IsVisible = proj.Count > 0;
        RecentDataPanel.IsVisible = data.Count > 0;
        FillRecent(RecentList, proj);
        FillRecent(RecentDataList, data);
    }

    void FillRecent(StackPanel panel, List<RecentFiles.Entry> list)
    {
        panel.Children.Clear();
        IBrush R(string k) => (IBrush)this.FindResource(k)!;
        foreach (var e in list)
        {
            var en = e;
            bool exists = File.Exists(e.Path);
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2 };
            var open = new Button { Classes = { "transparent" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(8, 5), Opacity = exists ? 1 : 0.5 };
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 10 };
            row.Children.Add(new PathIcon
            {
                Data = (Avalonia.Media.Geometry)this.FindResource(e.Kind == "geopackage" ? "IconMap" : "IconFile")!, Width = 15, Height = 15,
                Foreground = R(e.Kind == "geopackage" ? "LineABrush" : "AccentBrush"), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center
            });
            var txt = new StackPanel { Spacing = 0 };
            txt.Children.Add(new TextBlock { Text = Path.GetFileName(e.Path), FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock
            {
                Text = exists ? Path.GetDirectoryName(e.Path) : "file non trovato · " + Path.GetDirectoryName(e.Path),
                FontSize = 11, Foreground = R("TextTertiary"), TextTrimming = TextTrimming.PrefixCharacterEllipsis
            });
            Grid.SetColumn(txt, 1); row.Children.Add(txt);
            open.Content = row;
            ToolTip.SetTip(open, e.Path);
            open.Click += async (_, _) => await OpenRecent(en);
            g.Children.Add(open);
            var pin = new Button
            {
                Classes = { "transparent" }, Padding = new Avalonia.Thickness(7, 5), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource(e.Pinned ? "IconPin" : "IconPinOutline")!, Width = 14, Height = 14, Foreground = e.Pinned ? R("AccentBrush") : R("TextTertiary") }
            };
            ToolTip.SetTip(pin, e.Pinned ? "Togli la puntina" : "Fissa in alto all'elenco");
            pin.Click += (_, _) => { RecentFiles.TogglePin(en.Path); _recentSig = ""; UpdateRecentList(); };
            Grid.SetColumn(pin, 1); g.Children.Add(pin);
            panel.Children.Add(g);
        }
    }

    async Task OpenRecent(RecentFiles.Entry e)
    {
        if (!File.Exists(e.Path))
        {
            Fail($"Non trovo «{e.Path}»: forse è stato spostato o cancellato. L'ho tolto dall'elenco.");
            RecentFiles.Remove(e.Path); _recentSig = ""; UpdateRecentList();
            return;
        }
        if (e.Kind == "geopackage")
        {
            if (new FileInfo(e.Path).Length > LargeFileBytes) OpenClip(new[] { e.Path });
            else LoadGpkg(e.Path);
        }
        else await OpenProjectPath(e.Path);
    }


    /// <summary>«Converti in poligono»: avviso che non si torna indietro, poi conversione.</summary>
    async Task ConvertToPolygon()
    {
        if (_ed.Selected is not { } e) return;
        if (_ed.PolygonConversionBlocker() is { } why) { Fail(why); return; }
        var linked = _ed.LinkedToSelected();
        var text = $"Una volta convertito in poligono, «{e.Name}» non potrà più tornare un tracciato: larghezza, variatori di sezione, " +
                   "strisce di mezzeria e lato non saranno più modificabili. Resteranno il tipo, il nome e la forma attuale, e potrai spostare i vertici del contorno.";
        if (linked.Count > 0)
            text += $"\n\n{string.Join(", ", linked.Select(l => "«" + l.Name + "»"))} {(linked.Count == 1 ? "è agganciato" : "sono agganciati")} a questo elemento: {(linked.Count == 1 ? "resterà" : "resteranno")} dove {(linked.Count == 1 ? "è" : "sono")} ma non lo {(linked.Count == 1 ? "seguirà" : "seguiranno")} più.";
        if (!await AskConfirm("Convertire in poligono?", text, "Converti in poligono")) return;
        _ed.ConvertSelectedToPolygon();
    }

    /// <summary>Finestra di conferma con Annulla (predefinito) e il pulsante dell'azione.</summary>
    async Task<bool> AskConfirm(string title, string text, string okText)
    {
        bool ok = false;
        var dlg = new Window { Title = title, SizeToContent = SizeToContent.WidthAndHeight, CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false };
        var yes = new Button { Content = okText, Classes = { "primary" }, MinWidth = 110, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center };
        var no = new Button { Content = "Annulla", MinWidth = 96, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Center, IsCancel = true, IsDefault = true };
        yes.Click += (_, _) => { ok = true; dlg.Close(); };
        no.Click += (_, _) => dlg.Close();
        dlg.Content = new Border
        {
            Padding = new Avalonia.Thickness(24, 20), MaxWidth = 480,
            Child = new StackPanel
            {
                Spacing = 14,
                Children =
                {
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children =
                    {
                        new TextBlock { Text = "⚠", FontSize = 18, Foreground = (IBrush)this.FindResource("WarnBrush")!, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center },
                        new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
                    } },
                    new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = (IBrush)this.FindResource("TextSecondary")! },
                    new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 8, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, Margin = new Avalonia.Thickness(0, 6, 0, 0), Children = { no, yes } }
                }
            }
        };
        await dlg.ShowDialog(this);
        return ok;
    }


    // ───────────── Sezioni ─────────────

    string _secListSig = "", _secTableSig = "";

    void RenameSection()
    {
        if (_ed.SelectedSection is { } s && !string.IsNullOrWhiteSpace(SectionNameBox.Text) && SectionNameBox.Text.Trim() != s.Name)
        { s.Name = SectionNameBox.Text.Trim(); _ed.NotifyAll(); }
    }

    void UpdateSections()
    {
        var p = _ed.Project;
        NoSectionText.IsVisible = p.Sections.Count == 0;
        NewSectionBtn.IsEnabled = _ed.Data != null && (_ed.Mode == Mode.Idle || _ed.Mode == Mode.PickSection);
        NewSectionBtn.Classes.Set("primary", _ed.Mode == Mode.PickSection);

        // elenco nel riquadro a sinistra
        var sq = (SectionSearch.Text ?? "").Trim();
        var sig = sq + "§" + (_ed.SelectedSection?.Id ?? -1) + "#" + string.Join("|", p.Sections.Select(s => $"{s.Id},{s.Name},{s.Length:0.0}"));
        if (sig != _secListSig)
        {
            _secListSig = sig;
            SectionList.Children.Clear();
            foreach (var s in p.Sections.Where(x => Match(x.Name, sq)))
            {
                var ss = s;
                var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 2 };
                var open = new Button { Classes = { "transparent" }, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch, HorizontalContentAlignment = Avalonia.Layout.HorizontalAlignment.Left, Padding = new Avalonia.Thickness(6, 4) };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
                row.Children.Add(new Border { Width = 14, Height = 3, Background = Brushes.White, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
                var nm = new TextBlock { Text = s.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                Grid.SetColumn(nm, 1); row.Children.Add(nm);
                var ln = new TextBlock { Text = M(s.Length), FontSize = 11.5, Foreground = (IBrush)this.FindResource("TextSecondary")!, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
                Grid.SetColumn(ln, 2); row.Children.Add(ln);
                open.Content = row;
                if (ss == _ed.SelectedSection) { open.Background = (IBrush)this.FindResource("SelectedBackground")!; nm.FontWeight = FontWeight.SemiBold; }
                open.Click += (_, _) => { _ed.SelectSection(ss); Map.Focus(); };
                g.Children.Add(open);
                var del = new Button { Classes = { "transparent" }, Padding = new Avalonia.Thickness(6, 4), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                    Content = new PathIcon { Data = (Avalonia.Media.Geometry)this.FindResource("IconTrash")!, Width = 12, Height = 12, Foreground = (IBrush)this.FindResource("TextTertiary")! } };
                ToolTip.SetTip(del, "Elimina la sezione");
                del.Click += (_, _) => _ed.DeleteSection(ss);
                Grid.SetColumn(del, 1); g.Children.Add(del);
                SectionList.Children.Add(g);
            }
        }

        // disegno in sezione
        var sec = _ed.SelectedSection;
        SectionPanel.IsVisible = sec != null && !PhotoHost.IsVisible;
        SectionPanel.Margin = new Avalonia.Thickness(12, 0, RightPanel.IsVisible ? 384 : 12, 12);
        ViewToggles.Margin = new Avalonia.Thickness(14, 0, 0, SectionPanel.IsVisible ? 334 : 14);
        Map.ScaleBarLift = ViewToggles.IsVisible && !SectionPanel.IsVisible ? 46 : 0;
        if (sec == null) return;
        if (!SectionNameBox.IsFocused && SectionNameBox.Text != sec.Name) SectionNameBox.Text = sec.Name;
        var r = SectionCalc.Compute(sec, p, _ed.Data);
        SectionDrawing.Section = sec; SectionDrawing.Result = r; SectionDrawing.InvalidateVisual();
        var (lft, rgt) = sec.Flip ? ("B", "A") : ("A", "B");
        SectionInfo.Text = $"linea di {M(sec.Length)} · vista con {lft} a sinistra e {rgt} a destra";
        var tsig = sec.Id + "|" + string.Join(";", r.Pieces.Select(x => $"{x.Element!.Id},{x.Element.Name},{x.Element.Type},{x.Width:0.00},{x.Inside?.Id}")) + "|" + r.BetweenBuildings;
        if (tsig == _secTableSig) return;
        _secTableSig = tsig;
        SectionTable.Children.Clear();
        int n = 0;
        foreach (var x in r.Pieces)
        {
            n++;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8 };
            var badge = new Border { Width = 18, Height = 18, CornerRadius = new Avalonia.CornerRadius(9), Background = (IBrush)this.FindResource("AccentBrush")!,
                Child = new TextBlock { Text = n.ToString(), FontSize = 10, FontWeight = FontWeight.Bold, Foreground = Brushes.Black, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } };
            g.Children.Add(badge);
            var sw = new Border { Width = 12, Height = 12, CornerRadius = new Avalonia.CornerRadius(2), Background = MapCanvas.Colors(x.Element!.Type, 255).fill, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Grid.SetColumn(sw, 1); g.Children.Add(sw);
            var txt = new StackPanel { Spacing = 0 };
            txt.Children.Add(new TextBlock { Text = x.Element.Name, FontSize = 12, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
            txt.Children.Add(new TextBlock { Text = Element.TypeLabel(x.Element.Type) + (x.Inside is { } ins ? $" · dentro {ins.Name}" : ""), FontSize = 11, Foreground = (IBrush)this.FindResource("TextSecondary")!, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(txt, 2); g.Children.Add(txt);
            var wd = new TextBlock { Text = M(x.Width), FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            Grid.SetColumn(wd, 3); g.Children.Add(wd);
            SectionTable.Children.Add(g);
        }
        if (n > 0)
        {
            SectionTable.Children.Add(new Avalonia.Controls.Shapes.Rectangle { Height = 1, Fill = (IBrush)this.FindResource("CardBorder")!, Margin = new Avalonia.Thickness(0, 4) });
            SectionTable.Children.Add(TotRow("Larghezza complessiva degli elementi", M(r.ElementsWidth), true));
            if (r.BetweenBuildings is { } bb) SectionTable.Children.Add(TotRow("Tra gli edifici", M(bb), false));
        }
        else SectionTable.Children.Add(new TextBlock { Classes = { "note" }, Text = "La linea non attraversa nessun elemento: spostane i capi A e B trascinandoli sulla mappa." });

        Grid TotRow(string label, string value, bool bold)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(new TextBlock { Text = label, FontSize = 12, Foreground = (IBrush)this.FindResource(bold ? "TextPrimary" : "TextSecondary")!, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap });
            var v = new TextBlock { Text = value, FontSize = 12.5, FontWeight = FontWeight.Bold, Foreground = (IBrush)this.FindResource(bold ? "AccentBrush" : "TextPrimary")! };
            Grid.SetColumn(v, 1); g.Children.Add(v);
            return g;
        }
    }


    /// <summary>Immagine PNG della sezione su fondo bianco: titolo, disegno (con pedoni, ciclisti e auto) e legenda con le misure e la somma.</summary>
    async Task SaveSectionPng()
    {
        if (_ed.SelectedSection is not { } sec || SectionDrawing.Result is not { } r) return;
        var path = await PickSave("Salva sezione come immagine", "Immagine PNG", "png", (string.IsNullOrWhiteSpace(sec.Name) ? "sezione" : sec.Name) + ".png");
        if (path == null) return;
        try
        {
            var bmp = RenderSectionImage(sec, r);
            bmp.Save(path);
            Ok("Sezione salvata in " + path);
        }
        catch (Exception ex) { Fail("Non riesco a salvare l'immagine: " + ex.Message); }
    }

    public Avalonia.Media.Imaging.RenderTargetBitmap RenderSectionImage(CrossSection sec, SectionResult r)
    {
        var (page, size) = BuildSectionPage(sec, r);
        // a 96 dpi (scala 1): con scale diverse alcune primitive del disegno uscivano fuori posto
        var bmp = new Avalonia.Media.Imaging.RenderTargetBitmap(new Avalonia.PixelSize((int)Math.Ceiling(size.Width), (int)Math.Ceiling(size.Height)), new Avalonia.Vector(96, 96));
        bmp.Render(page);
        return bmp;
    }

    /// <summary>Pagina della sezione (titolo, disegno, legenda) pronta da disegnare, con la sua misura.</summary>
    (Control page, Avalonia.Size size) BuildSectionPage(CrossSection sec, SectionResult r)
    {
        const double W = 2200;
        IBrush ink = Brushes.Black, grey = new SolidColorBrush(Color.Parse("#FF5E6672")), line = new SolidColorBrush(Color.Parse("#FFD5D9DE"));
        var root = new StackPanel { Spacing = 14, Width = W };
        root.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(sec.Name) ? "Sezione" : sec.Name, FontSize = 24, FontWeight = FontWeight.Bold, Foreground = ink });
        root.Children.Add(new SectionView { Light = true, TextScale = 1.7, Result = r, Section = sec, Height = 560, Width = W });
        // legenda: numero, colore, nome, tipo, larghezza; poi la somma
        var legend = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,Auto,Auto,Auto"), ColumnSpacing = 12, RowSpacing = 6, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, MinWidth = 420 };
        int row = 0, n = 0;
        void Add(Control c, int col) { Grid.SetRow(c, row); Grid.SetColumn(c, col); legend.Children.Add(c); }
        foreach (var x in r.Pieces)
        {
            n++;
            legend.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Add(new Border { Width = 24, Height = 24, CornerRadius = new Avalonia.CornerRadius(12), Background = new SolidColorBrush(Color.Parse("#FF00E676")),
                Child = new TextBlock { Text = n.ToString(), FontSize = 13, FontWeight = FontWeight.Bold, Foreground = Brushes.Black, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center } }, 0);
            Add(new Border { Width = 18, Height = 18, CornerRadius = new Avalonia.CornerRadius(3), Background = MapCanvas.Colors(x.Element!.Type, 255).fill, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 1);
            Add(new TextBlock { Text = x.Element.Name, FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = ink, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 2);
            Add(new TextBlock { Text = Element.TypeLabel(x.Element.Type) + (x.Inside is { } ins ? $" · dentro {ins.Name}" : ""), FontSize = 15, Foreground = grey, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 3);
            Add(new TextBlock { Text = M(x.Width), FontSize = 16, FontWeight = FontWeight.SemiBold, Foreground = ink, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, 4);
            row++;
        }
        legend.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        var sep = new Avalonia.Controls.Shapes.Rectangle { Height = 1, Fill = line, Margin = new Avalonia.Thickness(0, 4) };
        Grid.SetColumnSpan(sep, 5); Add(sep, 0); row++;
        void Tot(string label, string value, bool bold)
        {
            legend.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var l = new TextBlock { Text = label, FontSize = 16, FontWeight = bold ? FontWeight.Bold : FontWeight.Normal, Foreground = bold ? ink : grey };
            Grid.SetColumnSpan(l, 4); Add(l, 0);
            Add(new TextBlock { Text = value, FontSize = 16, FontWeight = FontWeight.Bold, Foreground = ink, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right }, 4);
            row++;
        }
        Tot($"Totale ({n} {(n == 1 ? "elemento" : "elementi")})", M(r.ElementsWidth), true);
        if (r.BetweenBuildings is { } bb) Tot("Tra gli edifici", M(bb), false);
        root.Children.Add(legend);
        var page = new Border { Background = Brushes.White, Padding = new Avalonia.Thickness(32), Child = root };
        page.Measure(new Avalonia.Size(W + 64, double.PositiveInfinity));
        page.Arrange(new Avalonia.Rect(page.DesiredSize));
        return (page, page.DesiredSize);
    }

    // ───────────── Annulla / Ripeti ─────────────
    // Dopo ogni modifica completata si tiene una copia del progetto (come quando si salva): Annulla torna alla copia precedente.

    readonly List<string> _undo = new(), _redo = new();
    string? _histSnap;
    bool _restoring;
    const int MaxHistory = 100;

    void ResetHistory()
    {
        _undo.Clear(); _redo.Clear();
        _histSnap = _ed.Data != null ? Snapshot() : null;
        UpdateUndoMenu();
    }

    bool _histPending;
    /// <summary>Le notifiche dello stesso momento diventano un solo passo: si registra appena l'operazione è finita.</summary>
    void ScheduleHistory()
    {
        if (_restoring || _ed.Data == null || _histPending) return;
        _histPending = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { _histPending = false; RecordHistory(); }, Avalonia.Threading.DispatcherPriority.Background);
    }

    /// <summary>Se il progetto è cambiato (e non si sta disegnando), la versione precedente va nella cronologia.</summary>
    void RecordHistory()
    {
        if (_restoring || _ed.Data == null || _ed.Mode is not (Mode.Idle or Mode.HideFeatures)) return;
        var snap = Snapshot();
        if (_histSnap == null) { _histSnap = snap; UpdateUndoMenu(); return; }
        if (snap == _histSnap) return;
        _undo.Add(_histSnap);
        if (_undo.Count > MaxHistory) _undo.RemoveAt(0);
        _redo.Clear();
        _histSnap = snap;
        UpdateUndoMenu();
    }

    public void Undo()
    {
        if (_ed.Data == null) return;
        if (_ed.Mode is not (Mode.Idle or Mode.HideFeatures)) { CancelCurrent(); return; }   // prima si annulla il disegno in corso (nascondendo oggetti si annulla l'ultimo)
        RecordHistory();
        if (_undo.Count == 0) { _ed.Message = "Niente da annullare."; _ed.NotifyAll(); return; }
        _redo.Add(_histSnap!);
        var prev = _undo[^1]; _undo.RemoveAt(_undo.Count - 1);
        Restore(prev);
        _ed.Message = $"Annullato. ({_undo.Count} {(_undo.Count == 1 ? "passo" : "passi")} ancora da annullare)";
        _ed.NotifyAll();
    }

    public void Redo()
    {
        if (_ed.Data == null || _ed.Mode != Mode.Idle) return;
        RecordHistory();
        if (_redo.Count == 0) { _ed.Message = "Niente da ripetere."; _ed.NotifyAll(); return; }
        _undo.Add(_histSnap!);
        var next = _redo[^1]; _redo.RemoveAt(_redo.Count - 1);
        Restore(next);
        _ed.Message = "Ripetuto.";
        _ed.NotifyAll();
    }

    void CancelCurrent()
    {
        if (_ed.Mode == Mode.Trace) _ed.TraceCancel();
        else if (_ed.Mode == Mode.EditLine) _ed.FinishEditLine();
        else _ed.CancelDraft();
    }

    static bool SameHidden(Dictionary<string, List<string>>? a, Dictionary<string, List<string>>? b)
    {
        if ((a?.Count ?? 0) != (b?.Count ?? 0)) return false;
        if (a == null || b == null) return true;
        foreach (var (k, v) in a) if (!b.TryGetValue(k, out var w) || !v.OrderBy(x => x).SequenceEqual(w.OrderBy(x => x))) return false;
        return true;
    }

    /// <summary>Rimette il progetto com'era in quella copia, tenendo selezionato (se c'è ancora) lo stesso elemento o la stessa sezione.</summary>
    void Restore(string json)
    {
        if (_ed.Data is not { } d) return;
        _restoring = true;
        try
        {
            int? selId = _ed.Selected?.Id, secId = _ed.SelectedSection?.Id;
            var dto = ProjectFile.FromJson(json);
            var proj = ProjectFile.ToProject(dto, d.Origin);
            ProjectFile.LoadPhotos(dto, proj, _projectPath ?? Path.Combine(Path.GetTempPath(), "progetto.ciclo"), d.Origin);
            foreach (var l in d.Layers)
            {
                if (dto.LayerRoles.TryGetValue(l.Name, out var r)) l.Role = r;
                l.Visible = !dto.HiddenLayers.Contains(l.Name);
            }
            if (!SameHidden(d.HiddenFeatures(), dto.HiddenFeatures)) d.ApplyHidden(dto.HiddenFeatures);
            _ed.Project = proj;
            _ed.ClearPick();
            _ed.Selected = selId is { } si ? proj.Find(si) : null;
            _ed.SelectedSection = secId is { } ci ? proj.Sections.FirstOrDefault(s => s.Id == ci) : null;
            if (_photoRef != null && !proj.Photos.Any(p => string.Equals(p.Path, _photoRef.Path, StringComparison.OrdinalIgnoreCase))) ClosePhotoView();
            _histSnap = json;
            Map.InvalidateBackground();
            UpdateUndoMenu();
        }
        finally { _restoring = false; }
    }

    void UpdateUndoMenu()
    {
        UndoMenu.IsEnabled = _undo.Count > 0 || _ed.Mode != Mode.Idle;
        RedoMenu.IsEnabled = _redo.Count > 0;
    }


    /// <summary>Apre Street View nel browser, nel punto della mappa, guardando verso l'alto dello schermo.</summary>
    async Task OpenStreetView(V2 w, double heading)
    {
        if (_ed.Data == null) return;
        var ll = Wgs84.FromLocal(_ed.Data, w);
        if (ll == null) { _ed.Message = $"Street View: non so convertire in latitudine e longitudine il sistema di riferimento del GeoPackage ({_ed.Data.Crs})."; _ed.NotifyAll(); return; }
        var url = Wgs84.StreetViewUrl(ll.Value.lat, ll.Value.lon, heading);
        _ed.Message = string.Format(System.Globalization.CultureInfo.InvariantCulture, "Street View in {0:0.000000}, {1:0.000000}: si apre nel browser (se in quel punto non c'è una foto, Google mostra la più vicina).", ll.Value.lat, ll.Value.lon);
        _ed.NotifyAll();
        try
        {
            var launcher = TopLevel.GetTopLevel(this)?.Launcher;
            bool ok = launcher != null && await launcher.LaunchUriAsync(new Uri(url));
            if (!ok) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) { _ed.Message = "Non riesco ad aprire il browser: " + ex.Message; _ed.NotifyAll(); }
    }
}
