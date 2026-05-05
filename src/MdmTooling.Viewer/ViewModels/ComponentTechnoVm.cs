using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MdmTooling.Data;
using MdmTooling.Data.Repositories;

namespace MdmTooling.Viewer.ViewModels;

/// Tab-VM fuer den Technologiedaten-Tab in der Komponenten-Bibliothek.
/// Liest <c>TechnoValues</c>-Zeilen einer Komponente, gruppiert nach
/// PartMaterial. Pro Material: N Varianten (Hallo Velo / Hallo 2 / ...).
/// Save-Strategie: DELETE-all-then-INSERT-all in einer Transaktion (siehe
/// <see cref="ComponentTechnoRepository.SaveAsync"/>) — robust gegen den
/// 10-Spalten-Composite-PK von TechnoValues.
public partial class ComponentTechnoVm : ObservableObject
{
    private readonly Func<MdmDbContext> _dbFactory;
    private string _manufactId = "";
    /// Default ToolType fuer neue Records (uebernommen vom ersten geladenen
    /// Datensatz; Fallback 10 = Bohrer). Aenderungen ueber UI nicht
    /// vorgesehen — neue Komponenten brauchen erst initial einen Eintrag,
    /// dann steht der Wert.
    private int _defaultToolType = 10;

    public ObservableCollection<TechnoMaterialGroupVm> Materials { get; } = new();
    /// Cache fuer Material-Display-Namen — wird beim Load mit den existierenden
    /// Werkstoffen befuellt, neue kommen ueber den MaterialPickerWindow.
    private readonly Dictionary<int, MaterialOption> _materialCache = new();

    [ObservableProperty] private TechnoMaterialGroupVm? selectedMaterial;
    [ObservableProperty] private TechnoVariantVm? selectedVariant;
    [ObservableProperty] private bool   isLoading;
    [ObservableProperty] private bool   isSaving;
    [ObservableProperty] private bool   isDirty;
    [ObservableProperty] private string statusText = "";
    [ObservableProperty] private StatusKind statusKind = StatusKind.Info;

    /// True wenn die Komponente keine Tech-Daten hat — fuer Empty-State-Hint.
    public bool IsEmpty => !IsLoading && Materials.Count == 0;

    public ComponentTechnoVm(Func<MdmDbContext> dbFactory)
    {
        _dbFactory = dbFactory;
        Materials.CollectionChanged += (_, _) => OnPropertyChanged(nameof(IsEmpty));
    }

    public void Clear()
    {
        DetachVariants();
        Materials.Clear();
        SelectedMaterial = null;
        SelectedVariant = null;
        StatusText = "";
        IsDirty = false;
        _manufactId = "";
    }

    public async Task LoadAsync(string manufactId)
    {
        _manufactId = manufactId.Trim();
        IsLoading = true;
        StatusText = "";
        try
        {
            await using var db = _dbFactory();
            var repo = new ComponentTechnoRepository(db);

            var rows = await repo.LoadAsync(_manufactId);

            // Material-Display-Namen NUR fuer die in den geladenen Records
            // vorkommenden PartMaterials nachschlagen — kein voller 5k-Load.
            var neededIds = rows.Select(r => r.PartMaterial).Distinct()
                .Where(id => !_materialCache.ContainsKey(id)).ToList();
            if (neededIds.Count > 0)
            {
                var allMats = await repo.LoadMaterialsAsync();
                foreach (var m in allMats.Where(m => neededIds.Contains(m.MatNormID)))
                    _materialCache[m.MatNormID] = new MaterialOption(m.MatNormID, m.DisplayName, m.Quality, m.TechCode);
            }
            DetachVariants();
            Materials.Clear();

            if (rows.Count > 0)
                _defaultToolType = rows[0].ToolType;

            foreach (var grp in rows.GroupBy(r => r.PartMaterial).OrderBy(g => g.Key))
            {
                var matOption = _materialCache.TryGetValue(grp.Key, out var mo)
                                ? mo
                                : new MaterialOption(grp.Key, $"#{grp.Key}", null, null);
                var matVm = new TechnoMaterialGroupVm(matOption);
                foreach (var rec in grp.OrderBy(r => r.MachineGroup).ThenBy(r => r.AutoId))
                {
                    var v = TechnoVariantVm.FromRecord(rec);
                    v.PropertyChanged += OnVariantChanged;
                    matVm.Variants.Add(v);
                }
                Materials.Add(matVm);
            }

            SelectedMaterial = Materials.FirstOrDefault();
            SelectedVariant = SelectedMaterial?.Variants.FirstOrDefault();

            IsDirty = false;
            StatusText = rows.Count == 0
                ? "Keine Technologiedaten hinterlegt."
                : $"{Materials.Count} Werkstoff(e), {rows.Count} Variante(n) geladen.";
            StatusKind = StatusKind.Info;
        }
        catch (Exception ex)
        {
            StatusText = $"Lade-Fehler: {ex.Message}";
            StatusKind = StatusKind.Error;
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(IsEmpty));
        }
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (string.IsNullOrEmpty(_manufactId)) return;
        IsSaving = true;
        try
        {
            var records = new List<ComponentTechnoRepository.TechnoRecord>();
            foreach (var mg in Materials)
                foreach (var v in mg.Variants)
                    records.Add(v.ToRecord(mg.MatNormID, _defaultToolType));

            await using var db = _dbFactory();
            var repo = new ComponentTechnoRepository(db);
            await repo.SaveAsync(_manufactId, records);

            IsDirty = false;
            StatusText = $"Gespeichert um {DateTime.Now:HH:mm:ss} ({records.Count} Variante(n))";
            StatusKind = StatusKind.Success;
        }
        catch (Exception ex)
        {
            StatusText = $"Save-Fehler: {ex.Message}";
            StatusKind = StatusKind.Error;
        }
        finally
        {
            IsSaving = false;
        }
    }

    [RelayCommand]
    private async Task AddMaterialAsync()
    {
        // MaterialPickerWindow als modaler Dialog — der Owner ist das
        // App-Hauptfenster (Application.Current.MainWindow), das in dieser
        // WPF-App eindeutig ist (Single-Window-App).
        var picked = await Views.MaterialPickerWindow.PickAsync(
            _dbFactory,
            System.Windows.Application.Current?.MainWindow);
        if (picked is null) return;

        // Wenn Werkstoff schon angelegt: zur existierenden Gruppe wechseln,
        // sonst neuen Block + Default-Variante anlegen. Doppelklick im
        // Picker auf einen schon-vorhandenen Werkstoff selektiert den
        // existierenden Block (kein zweiter Block fuer dasselbe Material).
        var existing = Materials.FirstOrDefault(m => m.MatNormID == picked.MatNormID);
        if (existing != null)
        {
            SelectedMaterial = existing;
            SelectedVariant  = existing.Variants.FirstOrDefault();
            StatusText = $"Werkstoff '{existing.Display}' ist bereits angelegt.";
            StatusKind = StatusKind.Info;
            return;
        }

        var matOption = new MaterialOption(picked.MatNormID, picked.DisplayName, picked.Quality, picked.TechCode);
        var mg = new TechnoMaterialGroupVm(matOption);
        var defVariant = new TechnoVariantVm { Describe = "Neu" };
        defVariant.PropertyChanged += OnVariantChanged;
        mg.Variants.Add(defVariant);
        Materials.Add(mg);
        SelectedMaterial = mg;
        SelectedVariant = defVariant;
        IsDirty = true;
    }

    [RelayCommand]
    private void RemoveMaterial(TechnoMaterialGroupVm? mg)
    {
        if (mg is null) return;
        var msg = mg.Variants.Count > 1
            ? $"Werkstoff '{mg.Display}' mit {mg.Variants.Count} Varianten entfernen?"
            : $"Werkstoff '{mg.Display}' entfernen?";
        if (System.Windows.MessageBox.Show(msg, "Werkstoff entfernen",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question)
            != System.Windows.MessageBoxResult.Yes) return;

        foreach (var v in mg.Variants) v.PropertyChanged -= OnVariantChanged;
        Materials.Remove(mg);
        if (SelectedMaterial == mg) SelectedMaterial = Materials.FirstOrDefault();
        SelectedVariant = SelectedMaterial?.Variants.FirstOrDefault();
        IsDirty = true;
    }

    [RelayCommand]
    private void AddVariant()
    {
        if (SelectedMaterial is null) return;
        var template = SelectedVariant ?? SelectedMaterial.Variants.LastOrDefault();
        var v = template != null ? template.Clone() : new TechnoVariantVm { Describe = "Neu" };
        v.Describe = $"{v.Describe} (Kopie)";
        v.PropertyChanged += OnVariantChanged;
        SelectedMaterial.Variants.Add(v);
        SelectedVariant = v;
        IsDirty = true;
    }

    [RelayCommand]
    private void RemoveVariant(TechnoVariantVm? v)
    {
        if (v is null || SelectedMaterial is null) return;
        var name = string.IsNullOrWhiteSpace(v.Describe) ? "(unbenannt)" : v.Describe;
        if (System.Windows.MessageBox.Show(
                $"Variante '{name}' entfernen?", "Variante entfernen",
                System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Question)
            != System.Windows.MessageBoxResult.Yes) return;

        v.PropertyChanged -= OnVariantChanged;
        SelectedMaterial.Variants.Remove(v);
        if (SelectedVariant == v) SelectedVariant = SelectedMaterial.Variants.FirstOrDefault();
        IsDirty = true;
    }

    private void OnVariantChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // Nur fuer Daten-Properties dirty-flaggen, nicht fuer UI-Selection.
        if (e.PropertyName is nameof(TechnoVariantVm.Describe)
            or nameof(TechnoVariantVm.RadialDepth) or nameof(TechnoVariantVm.AxialDepth)
            or nameof(TechnoVariantVm.SpeedVc) or nameof(TechnoVariantVm.SpeedRpm)
            or nameof(TechnoVariantVm.FeedFn) or nameof(TechnoVariantVm.Vf)
            or nameof(TechnoVariantVm.Power) or nameof(TechnoVariantVm.FluteCount)
            or nameof(TechnoVariantVm.Fz) or nameof(TechnoVariantVm.FPlunge)
            or nameof(TechnoVariantVm.FRetract))
        {
            IsDirty = true;
        }
    }

    private void DetachVariants()
    {
        foreach (var mg in Materials)
            foreach (var v in mg.Variants)
                v.PropertyChanged -= OnVariantChanged;
    }
}

/// Werkstoff-Lookup-Eintrag aus MDM_MATERIALS (im UI-Layer flach, ohne EF-Bezug).
public sealed record MaterialOption(int MatNormID, string DisplayName, string? Quality, double? TechCode);

/// Eine PartMaterial-Gruppe innerhalb der Tech-Daten einer Komponente.
public sealed class TechnoMaterialGroupVm
{
    public int MatNormID { get; }
    public string Display { get; }
    public string? Quality { get; }
    /// MDM_MATERIALS.MaterialClass — Tech Code (1.0, 2.0, ...). Anzeige als
    /// gerade Zahl ohne Nachkommastellen.
    public double? TechCode { get; }
    public string TechCodeDisplay => TechCode.HasValue ? $"Tech {TechCode.Value:F0}" : "";
    public bool HasTechCode => TechCode.HasValue;
    /// ISO-513-Buchstabe (P/M/K/N/S/H/C/O), abgeleitet aus Quality.
    public string SymbolText { get; }
    public string SymbolColor { get; }
    public bool HasSymbol => !string.IsNullOrEmpty(SymbolText);
    public ObservableCollection<TechnoVariantVm> Variants { get; } = new();

    public TechnoMaterialGroupVm(MaterialOption material)
    {
        MatNormID = material.MatNormID;
        Display   = material.DisplayName;
        Quality   = material.Quality;
        TechCode  = material.TechCode;
        var sym = MaterialIsoSymbols.ForQuality(material.Quality);
        SymbolText  = sym.Letter;
        SymbolColor = sym.Color;
    }
}

/// Eine Variante (= eine TechnoValues-Zeile). Alle Werte als float? — leere
/// Felder im UI sollen null bleiben, nicht 0.
public partial class TechnoVariantVm : ObservableObject
{
    public int AutoId { get; set; }
    public int MachineGroup { get; set; }
    public int? Status { get; set; }
    public string? User1 { get; set; }
    public string? User2 { get; set; }

    [ObservableProperty] private string? describe;
    [ObservableProperty] private float radialDepth;
    [ObservableProperty] private float axialDepth;
    [ObservableProperty] private float speedVc;
    [ObservableProperty] private float speedRpm;
    /// fn (mm/U) — DB-Spaltenname "FeedFz" ist legacy.
    [ObservableProperty] private float feedFn;
    [ObservableProperty] private float? vf;        // Val1
    [ObservableProperty] private float? power;     // Val3
    [ObservableProperty] private float? fluteCount;// Val4
    [ObservableProperty] private float? fz;        // Val5
    [ObservableProperty] private float? fPlunge;   // Val6
    [ObservableProperty] private float? fRetract;  // Val7

    public static TechnoVariantVm FromRecord(ComponentTechnoRepository.TechnoRecord r) => new()
    {
        AutoId       = r.AutoId,
        MachineGroup = r.MachineGroup,
        Status       = r.Status,
        User1        = r.User1,
        User2        = r.User2,
        Describe     = r.Describe,
        RadialDepth  = r.RadialDepth,
        AxialDepth   = r.AxialDepth,
        SpeedVc      = r.SpeedVc,
        SpeedRpm     = r.SpeedRpm,
        FeedFn       = r.FeedFz,
        Vf           = r.Vf,
        Power        = r.Power,
        FluteCount   = r.FluteCount,
        Fz           = r.Fz,
        FPlunge      = r.FPlunge,
        FRetract     = r.FRetract,
    };

    public ComponentTechnoRepository.TechnoRecord ToRecord(int partMaterial, int toolType) => new(
        AutoId, partMaterial, toolType, MachineGroup, Describe,
        RadialDepth, AxialDepth, SpeedVc, SpeedRpm, FeedFn,
        Vf, Power, FluteCount, Fz, FPlunge, FRetract,
        Status, User1, User2);

    public TechnoVariantVm Clone() => new()
    {
        AutoId = 0,                  // neu => Identity wird beim Save vergeben
        MachineGroup = MachineGroup,
        Status = Status,
        User1 = User1,
        User2 = User2,
        Describe = Describe,
        RadialDepth = RadialDepth,
        AxialDepth = AxialDepth,
        SpeedVc = SpeedVc,
        SpeedRpm = SpeedRpm,
        FeedFn = FeedFn,
        Vf = Vf,
        Power = Power,
        FluteCount = FluteCount,
        Fz = Fz,
        FPlunge = FPlunge,
        FRetract = FRetract,
    };
}
