using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using MdmTooling.Data;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.ViewModels;

public enum MappingScope
{
    /// Mapping gegen ToolComp.Val* — Quelle ist ToolGroups-Tabelle.
    Component,
    /// Mapping gegen ToolAssembly.Val* — Quelle ist DISTINCT GroupId/SubGroup
    /// aus ToolAssembly-Tabelle (mit Description aus ToolGroups gejoint).
    Assembly,
}

public partial class MappingEditorVm : ObservableObject
{
    private readonly AppPaths _paths;
    private readonly Func<MdmDbContext> _dbFactory;
    private readonly MappingScope _scope;

    private PropertyMappingFile _file = new();
    private PlibRegistry? _registry;

    public ObservableCollection<ToolGroupRow> Groups { get; } = new();
    public ObservableCollection<PlibProperty> KnownProperties { get; } = new();
    public ObservableCollection<MappingRow> Rows { get; } = new();

    [ObservableProperty] private ToolGroupRow? selectedGroup;
    [ObservableProperty] private string? gtcGenericClassId;
    [ObservableProperty] private string toolType = "tool_item";
    [ObservableProperty] private string statusText = "";

    public MappingEditorVm(AppPaths paths, Func<MdmDbContext> dbFactory, MappingScope scope = MappingScope.Component)
    {
        _paths = paths;
        _dbFactory = dbFactory;
        _scope = scope;
        if (_scope == MappingScope.Assembly) toolType = "assembly";
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        StatusText = "Lade ...";

        if (File.Exists(_paths.PlibRegistry))
        {
            try
            {
                _registry = PlibRegistryLoader.Load(_paths.PlibRegistry);
                KnownProperties.Clear();
                foreach (var p in _registry.Properties.OrderBy(x => x.Code))
                    KnownProperties.Add(p);
            }
            catch (Exception ex) { StatusText = "PLIB-Ladevorgang fehlgeschlagen: " + ex.Message; }
        }

        _file = PropertyMappingLoader.Load(_paths.PropertyMapping);
        var mappingExists = File.Exists(_paths.PropertyMapping);
        // Absoluter Pfad — der konfigurierte Pfad ist relativ (CWD-abhängig).
        // Wenn die App aus bin/ läuft, zeigt das die echte tatsächlich gelesene
        // Datei und nicht die config/ im Source-Tree.
        var resolvedPath = Path.GetFullPath(_paths.PropertyMapping);

        if (_scope == MappingScope.Assembly)
        {
            // Assembly-Mapping = EIN flacher Eintrag, keine Gruppen-Liste.
            // Rows direkt aus _file.AssemblyMapping.value_to_property befüllen.
            LoadAssemblyRows();
            StatusText = $"Assembly-Mapping geladen | {Rows.Count(r => !string.IsNullOrWhiteSpace(r.PropertyCode))} Slots gemappt | "
                       + $"{KnownProperties.Count} PLIB-Codes\nDatei: {resolvedPath} (exists={mappingExists})";
            return;
        }

        // Component-Scope: Liste aller Tool-Groups aus DB.
        Groups.Clear();
        try
        {
            await using var db = _dbFactory();
            var rows = await db.ToolGroups.ToListAsync();
            foreach (var g in rows.Where(g => g.MGroup.HasValue)
                                  .OrderBy(g => g.MGroup).ThenBy(g => g.SGroup))
            {
                var key = $"{g.MGroup}:{g.SGroup ?? 0}";
                var wildcardKey = $"{g.MGroup}:*";
                Groups.Add(new ToolGroupRow
                {
                    MGroup = g.MGroup ?? 0,
                    SGroup = g.SGroup ?? 0,
                    Description = (g.Description ?? g.DisplayName ?? "").Trim(),
                    IsMapped = _file.Groups.ContainsKey(key) || _file.Groups.ContainsKey(wildcardKey),
                });
            }
        }
        catch (Exception ex)
        {
            StatusText = "DB-Fehler: " + ex.Message;
            return;
        }

        StatusText = $"{Groups.Count} Gruppen · {_file.Groups.Count} Mappings · {KnownProperties.Count} PLIB-Codes";
    }

    private void LoadAssemblyRows()
    {
        Rows.Clear();
        var asm = _file.AssemblyMapping;
        GtcGenericClassId = asm?.GtcGenericClassId;
        ToolType = "assembly";
        for (int i = 1; i <= 25; i++)
        {
            var valKey = $"Val{i}";
            string? code = null;
            asm?.ValueToProperty.TryGetValue(valKey, out code);
            Rows.Add(new MappingRow { ValIndex = i, PropertyCode = code });
        }
    }

    partial void OnSelectedGroupChanged(ToolGroupRow? value)
    {
        if (_scope == MappingScope.Assembly) return;   // Assembly hat keine Gruppen-Liste.
        Rows.Clear();
        if (value is null) { GtcGenericClassId = null; ToolType = "tool_item"; return; }
        var key = $"{value.MGroup}:{value.SGroup}";
        // Lookup: erst exakt, dann Wildcard "MGroup:*". So zeigt der Editor das
        // gleiche Mapping für alle 130/x wenn nur "130:*" gepflegt ist.
        GroupMapping? g = null;
        var wildcardKey = $"{value.MGroup}:*";
        if (!_file.Groups.TryGetValue(key, out g))
            _file.Groups.TryGetValue(wildcardKey, out g);
        var existing = g ?? new GroupMapping { Description = value.Description };
        GtcGenericClassId = existing.GtcGenericClassId;
        ToolType = existing.ToolType;
        for (int i = 1; i <= 25; i++)
        {
            var valKey = $"Val{i}";
            existing.ValueToProperty.TryGetValue(valKey, out var code);
            Rows.Add(new MappingRow { ValIndex = i, PropertyCode = code });
        }
    }

    [RelayCommand]
    public void Save()
    {
        if (_scope == MappingScope.Assembly)
        {
            var asm = _file.AssemblyMapping ?? new GroupMapping { ToolType = "assembly" };
            asm.GtcGenericClassId = GtcGenericClassId;
            asm.ToolType = "assembly";
            asm.ValueToProperty.Clear();
            foreach (var row in Rows)
            {
                if (!string.IsNullOrWhiteSpace(row.PropertyCode))
                    asm.ValueToProperty[$"Val{row.ValIndex}"] = row.PropertyCode!.Trim();
            }
            _file.AssemblyMapping = asm;
            PropertyMappingLoader.Save(_paths.PropertyMapping, _file);
            StatusText = $"assembly_mapping gespeichert → {asm.ValueToProperty.Count} Slots gemappt.";
            return;
        }

        if (SelectedGroup is null) return;
        var key = $"{SelectedGroup.MGroup}:{SelectedGroup.SGroup}";
        if (!_file.Groups.TryGetValue(key, out var g))
        {
            g = new GroupMapping { Description = SelectedGroup.Description };
            _file.Groups[key] = g;
        }
        g.GtcGenericClassId = GtcGenericClassId;
        g.ToolType = ToolType;
        g.ValueToProperty.Clear();
        foreach (var row in Rows)
        {
            if (!string.IsNullOrWhiteSpace(row.PropertyCode))
                g.ValueToProperty[$"Val{row.ValIndex}"] = row.PropertyCode!.Trim();
        }
        PropertyMappingLoader.Save(_paths.PropertyMapping, _file);
        SelectedGroup.IsMapped = true;
        StatusText = $"{key} gespeichert → {g.ValueToProperty.Count} Mappings.";
    }
}

public partial class ToolGroupRow : ObservableObject
{
    public int MGroup { get; init; }
    public int SGroup { get; init; }
    public string Description { get; init; } = "";
    [ObservableProperty] private bool isMapped;
    public string Display => $"{MGroup}/{SGroup}  {Description}";
}

public partial class MappingRow : ObservableObject
{
    public int ValIndex { get; init; }
    [ObservableProperty] private string? propertyCode;
    public string ValName => $"Val{ValIndex}";
}
