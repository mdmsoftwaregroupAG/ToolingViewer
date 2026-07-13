using MdmTooling.Core.Formats;
using MdmTooling.Core.Models;
using MdmTooling.Core.Util;
using MdmTooling.Data.Entities;
using MdmTooling.Data.Repositories;
using MdmTooling.Gtc.Mapping;
using MdmTooling.Gtc.Stacker;

namespace MdmTooling.Gtc;

/// Pfade, die der GTC-Build benötigt. Sowohl der WPF-Viewer (AppPaths) als auch
/// der CLI (explizite Argumente) bilden hierauf ab, damit der Build-Kern in
/// beiden Fällen identisch gefüttert wird.
public sealed record GtcBuildPaths(
    string StepDir,
    string PartsDir,
    string AssembliesDir,
    string PictureDir,
    string DrawingDir,
    string PropertyMappingPath,
    string GtcDllDir);

/// Ergebnis eines GTC-Builds. <see cref="ZipPath"/> ist der erzeugte ZIP-Pfad im
/// Ausgabe-/Temp-Verzeichnis (null bei Fehler); <see cref="Status"/> ist eine
/// menschenlesbare Kurzmeldung (z.B. "7/7" oder "FEHLGESCHLAGEN — ...").
public sealed record GtcBuildResult(bool Ok, string? ZipPath, string Status);

/// Gemeinsamer GTC-Build-Kern (Patches + Stacker + StepOverrides + GtcExporter).
/// EINZIGE Quelle dieser Logik — Viewer (GO2cam-/ZIP-Export) und CLI rufen
/// ausschließlich diesen Service, damit beide byte-identische Pakete erzeugen.
public sealed class GtcBuildService
{
    private readonly MdmPrtReader _prtReader = new();
    private readonly AsmBuildReader _asmReader = new();

    /// Baut das GTC-Paket der Baugruppe <paramref name="loaded"/> in
    /// <paramref name="tempRoot"/>. Patcht zuerst fehlende Schaft-Ø und
    /// Wendeplatten-Eckenradien in-memory, läuft dann Stacker + StepOverrides
    /// und ruft den <see cref="GtcExporter"/>. Liefert <see cref="GtcBuildResult"/>
    /// mit dem erzeugten ZIP-Pfad im Temp, den der Caller an sein Ziel verschiebt.
    public async Task<GtcBuildResult> BuildAsync(
        AssemblyWithChildren loaded, PropertyMappingFile mapping, GtcBuildPaths paths, string tempRoot,
        string? specificNumber = null)
    {
        // Schaft-Ø Patch: Drills wie A3389DPL haben Val10 (=DMM/DCON) in der DB
        // nicht gepflegt; ohne Patch faellt CatalogBuilder auf DcVal (=DC) zurueck.
        PatchMissingShankDiameters(loaded, mapping, paths);
        // Wendeplattenfräser-RE-Patch: effektiver Eckenradius kommt aus den
        // gemounteten Wendeplatten, nicht aus dem Cutter-Body.
        PatchInsertCornerRadiusOnHost(loaded, mapping);

        var docResolver = new DocumentResolver
        {
            StepDir = paths.StepDir,
            PictureDir = paths.PictureDir,
            DrawingDir = paths.DrawingDir,
        };
        var builder = new CatalogBuilder(mapping, docResolver)
        {
            // GO2cam-„specific number" (Tool_NcLists.T_NO der MDM-OP) durchreichen;
            // landet als specific_number am Assembly-Produkt.
            AssemblySpecificNumber = specificNumber,
        };
        var exporter = new GtcExporter(builder);

        var stack = await Task.Run(() => BuildStackerOutput(loaded, mapping, paths));
        var stepOverrides = await Task.Run(() => BuildStepOverrides(loaded, mapping, stack, docResolver, tempRoot));

        var result = await Task.Run(() => exporter.Export(loaded, new GtcExportOptions(
            OutputDirectory:     tempRoot,
            PropertyMappingPath: paths.PropertyMappingPath,
            GtcDllDirectory:     paths.GtcDllDir,
            AssetSearchPath:     paths.StepDir,
            StepDir:             paths.StepDir,
            PictureDir:          paths.PictureDir,
            DrawingDir:          paths.DrawingDir,
            AssembliesDir:       paths.AssembliesDir,
            StrictValidation:    false,
            GenerateZip:         true,
            StepOverrides:       stepOverrides), stack));

        if (result.ConverterResult is { Success: true } cr
            && !string.IsNullOrEmpty(cr.ZipPath) && File.Exists(cr.ZipPath))
            return new GtcBuildResult(true, cr.ZipPath, $"{cr.ProductsWritten}/{cr.ProductsTotal}");
        if (result.ConverterResult is { } cr2)
            return new GtcBuildResult(false, null, $"FEHLGESCHLAGEN — {cr2.Error}");
        return new GtcBuildResult(false, null, "DLL nicht gefunden — kein ZIP erzeugt");
    }

    /// Fuer jeden Child mit gemapptem DMM/DCON-Slot, dessen DB-Val null/0 ist,
    /// den Schaft-Ø geometrisch aus dem Mesh ableiten und in die in-memory
    /// ToolComp-Val-Spalte schreiben. Damit landet der korrekte Schaft-Ø
    /// sowohl in p.Properties (DMM) als auch im machine-Connection-Interface
    /// (DCON) des GTC-Catalogs — der Empty-Properties-Fallback im
    /// CatalogBuilder, der sonst DC einsetzt, wird umgangen.
    /// Reihenfolge der Slot-Suche: main value_to_property zuerst (das ist
    /// der "kanonische" Slot), dann machine-side connection_interfaces.
    private void PatchMissingShankDiameters(AssemblyWithChildren loaded, PropertyMappingFile mapping, GtcBuildPaths paths)
    {
        foreach (var child in loaded.Children)
        {
            if (child.Component is null) continue;
            var compGm = mapping.FindForComponent(child.GroupNo, child.SubGroup, child.Component.GroupId, child.Component.SubGroup);
            if (compGm is null) continue;

            int? slotIdx = FindValSlotForProperty(compGm, "DMM")
                        ?? FindValSlotForProperty(compGm, "DCON");
            if (slotIdx is null) continue;

            var current = child.Component.GetVal(slotIdx.Value);
            if (current.HasValue && current.Value > 0) continue;

            var meshPath = MdmPartFiles.FindMdmPrt(paths.PartsDir, child.CompId);
            if (meshPath is null) continue;

            try
            {
                var doc = _prtReader.Read(meshPath, decodeMesh: true);
                var derived = MeshGeometry.DeriveShankDiameter(doc);
                if (derived <= 0) continue;
                var prop = typeof(ToolComp).GetProperty($"Val{slotIdx.Value}");
                prop?.SetValue(child.Component, (float)derived);
            }
            catch { /* mesh unreadable, skip */ }
        }
    }

    /// Wendeplattenfräser: der effektive Eckenradius (RE) des Werkzeugs ist
    /// der RE der gemounteten Wendeplatten, nicht der Cutter-Body-eigene Val.
    /// Pro ToolMountInsert wird die zugeordnete Wendeplatte gesucht (via
    /// MatchInsert-Wildcard) und ihr Val5=RE auf den Host-Val-Slot des
    /// Cutter-Bodies (z.B. Val11 fuer 130:*) kopiert. Wendeplatten selbst
    /// sind via include_in_catalog=false aus dem Catalog raus, deshalb muss
    /// die RE auf das Host-Item migriert werden.
    private void PatchInsertCornerRadiusOnHost(AssemblyWithChildren loaded, PropertyMappingFile mapping)
    {
        var insertGm = mapping.Find(1000, 0);
        if (insertGm is null) return;
        int? insertReSlot = FindValSlotForProperty(insertGm, "RE");
        if (insertReSlot is null) return;

        foreach (var mi in loaded.MountInserts)
        {
            if (string.IsNullOrWhiteSpace(mi.Manufact_ID)) continue;
            var hostId = mi.Manufact_ID.Trim();
            var hostChild = loaded.Children.FirstOrDefault(c =>
                string.Equals(c.CompId.Trim(), hostId, StringComparison.OrdinalIgnoreCase));
            if (hostChild?.Component is null) continue;

            var insertChild = FindMatchingInsertChild(loaded.Children, mi);
            if (insertChild?.Component is null) continue;

            var reValue = insertChild.Component.GetVal(insertReSlot.Value);
            if (!reValue.HasValue || reValue.Value <= 0) continue;

            var hostGm = mapping.FindForComponent(hostChild.GroupNo, hostChild.SubGroup, hostChild.Component.GroupId, hostChild.Component.SubGroup);
            if (hostGm is null) continue;
            int? hostReSlot = FindValSlotForProperty(hostGm, "RE");
            if (hostReSlot is null) continue;

            var prop = typeof(ToolComp).GetProperty($"Val{hostReSlot.Value}");
            prop?.SetValue(hostChild.Component, reValue.Value);
        }
    }

    /// Sucht das Wendeplatten-Child (Group 1000), dessen CompId/Description/
    /// KeyWord/ClampMe auf das MatchInsert-Wildcard-Pattern matcht. Liefert
    /// das ERSTE matchende Child — bei mehreren identischen Wendeplatten an
    /// einem Halter haben sie alle den gleichen RE.
    private static AssemblyChildRow? FindMatchingInsertChild(
        IReadOnlyList<AssemblyChildRow> children, ToolMountInsert mi)
    {
        var pattern = mi.MatchInsert?.Trim();
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        foreach (var c in children)
        {
            if (c.Component is null) continue;
            if (c.GroupNo != 1000 && c.Component.GroupId != 1000) continue;
            if (MatchesWildcard(c.CompId.Trim(), pattern)
                || MatchesWildcard(c.Component.Description?.Trim() ?? "", pattern)
                || MatchesWildcard(c.Component.KeyWord?.Trim() ?? "", pattern)
                || MatchesWildcard(c.Component.ClampMe?.Trim() ?? "", pattern))
                return c;
        }
        return null;
    }

    /// Sucht den ersten Val-Slot, der in main value_to_property ODER in einem
    /// connection_interface[machine].value_to_property auf <c>propCode</c>
    /// abbildet. Behandelt Mehrfach-Codes per Semikolon ("DMM;DCON").
    private static int? FindValSlotForProperty(GroupMapping gm, string propCode)
    {
        int? Match(IEnumerable<KeyValuePair<string, string>> map)
        {
            foreach (var kv in map)
            {
                foreach (var code in kv.Value.Split(';',
                             StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (!string.Equals(code, propCode, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!kv.Key.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
                    if (int.TryParse(kv.Key.AsSpan(3), out var idx) && idx >= 1 && idx <= 25)
                        return idx;
                }
            }
            return null;
        }

        var found = Match(gm.ValueToProperty);
        if (found.HasValue) return found;

        if (gm.ConnectionInterfaces != null)
        {
            foreach (var iface in gm.ConnectionInterfaces)
            {
                if (!string.Equals(iface.Side, "machine", StringComparison.OrdinalIgnoreCase)) continue;
                found = Match(iface.ValueToProperty);
                if (found.HasValue) return found;
            }
        }
        return null;
    }

    /// Runs the stacker on the loaded assembly and packages the result so the
    /// CatalogBuilder can fill axis_placements per ISO 13399.
    private CatalogBuilder.StackerOutput? BuildStackerOutput(AssemblyWithChildren loaded, PropertyMappingFile mapping, GtcBuildPaths paths)
    {
        var asmIdTrim = loaded.Assembly.Manufact_ID.Trim();
        var stackInfos = new List<(AssemblyChildRow Child, MdmPrtDocument Doc, IReadOnlyList<float?> Vals)>();
        var bboxes = new Dictionary<string, BoundingBox>(StringComparer.OrdinalIgnoreCase);

        foreach (var c in loaded.Children)
        {
            var mesh = MdmPartFiles.FindMdmPrt(paths.PartsDir, c.CompId);
            if (mesh == null) continue;
            var compIdTrim = c.CompId.Trim();
            var isSelfRef = string.Equals(compIdTrim, asmIdTrim, StringComparison.OrdinalIgnoreCase);
            if (isSelfRef) continue;
            try
            {
                var doc = _prtReader.Read(mesh, decodeMesh: false);
                if (doc.BoundingBox.IsEmpty) continue;
                var vals = ToolVals.Extract(c.Component, null);
                stackInfos.Add((c, doc, vals));
                bboxes[compIdTrim] = doc.BoundingBox;
            }
            catch { /* unreadable */ }
        }
        if (stackInfos.Count == 0) return null;

        var asmVals = ToolVals.Extract(null, loaded.Assembly);
        var ctx = new AssemblyStacker.AssemblyContext(loaded.Assembly.GroupId, asmVals);
        var stacker = new AssemblyStacker(mapping, loaded.MountInserts, ctx);

        // Cross-Section-Offsets aus .AsmBuild-Datei — siehe LoadAsync fuer Details.
        Dictionary<string, (float Y, float Z)>? crossOffsets = null;
        var asmBuildPath = MdmPartFiles.FindAsmBuild(paths.AssembliesDir, loaded.Assembly.Manufact_ID);
        if (asmBuildPath != null)
        {
            try
            {
                var doc = _asmReader.Read(asmBuildPath);
                if (doc.Children.Count > 0
                    && doc.Children[0].BackInterface is { } bi
                    && (Math.Abs(bi.Y) > 1e-3 || Math.Abs(bi.Z) > 1e-3))
                {
                    crossOffsets = new Dictionary<string, (float Y, float Z)>(
                        StringComparer.OrdinalIgnoreCase)
                    {
                        [doc.PartNumber.Trim()] = (bi.Y, bi.Z)
                    };
                }
            }
            catch { /* unreadable .AsmBuild → fall back to algorithmic only */ }
        }

        var placements = stacker.Place(stackInfos.Select(s => new AssemblyStacker.ChildInput(
            s.Child.PosIndex, s.Child.CompId, s.Doc.BoundingBox, s.Vals,
            s.Child.GroupNo, s.Child.SubGroup,
            s.Child.Component?.Description?.Trim(),
            s.Child.Component?.KeyWord?.Trim(),
            s.Child.Component?.ClampMe?.Trim())), crossOffsets);

        // Index placements by trimmed CompId (strip "#N" multi-copy suffix).
        var byId = new Dictionary<string, AssemblyStacker.ChildPlacement>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in placements)
        {
            var key = p.CompId.Trim();
            var hashIdx = key.IndexOf('#');
            if (hashIdx > 0) key = key.Substring(0, hashIdx);
            if (!byId.ContainsKey(key)) byId[key] = p;
        }

        // Assembly OAL = farthest cutting tip along the tool axis (MDM +X).
        // = max over children of (translateX + bbox.MaxX).
        // Assembly DC = 2 × max radial extent in der YZ-Ebene =
        //              2 × max sqrt((ty + cornerY)² + (tz + cornerZ)²) über alle Bbox-
        //              Eckpunkte. Achtung: ist eine OBERSCHRANKE — für zylindrische
        //              Body-Komponenten (deren AABB den Zylinder umschreibt) zu groß
        //              um √2. Der CatalogBuilder bevorzugt deshalb diesen geometrischen
        //              Wert nur, wenn er > 0; sonst fällt er auf den DC des Cutter-
        //              Body-Kindes zurück (per Val→DC-Mapping).
        float oal = 0f;
        float maxRadial = 0f;
        foreach (var p in placements)
        {
            var key = p.CompId.Trim();
            var hashIdx = key.IndexOf('#');
            if (hashIdx > 0) key = key.Substring(0, hashIdx);
            if (!bboxes.TryGetValue(key, out var bb)) continue;
            var tip = p.TranslateX + bb.MaxX;
            if (tip > oal) oal = tip;

            float[] ys = { bb.MinY, bb.MaxY };
            float[] zs = { bb.MinZ, bb.MaxZ };
            foreach (var cy in ys)
            foreach (var cz in zs)
            {
                var wy = p.TranslateY + cy;
                var wz = p.TranslateZ + cz;
                var r = (float)Math.Sqrt(wy * wy + wz * wz);
                if (r > maxRadial) maxRadial = r;
            }
        }
        var dc = 2f * maxRadial;

        return new CatalogBuilder.StackerOutput(byId, bboxes, oal, dc, placements.ToList());
    }

    /// Erzeugt für jede Cutter-Komponente, an der mindestens eine Wendeplatte mountet,
    /// eine merged.stp die das Cutter-Original PLUS alle Wendeplatten-Kopien an ihren
    /// jeweiligen Position+Rotation enthält. Liefert eine Map kanonischer-Asset-Name
    /// → Pfad-zur-merged-Datei zurück, die GtcExporter bevorzugt vor dem normalen
    /// DocumentResolver verwendet.
    private IReadOnlyDictionary<string, string>? BuildStepOverrides(
        AssemblyWithChildren loaded,
        PropertyMappingFile mapping,
        CatalogBuilder.StackerOutput? stack,
        DocumentResolver docResolver,
        string outDir)
    {
        if (stack?.AllPlacements is null || stack.AllPlacements.Count == 0) return null;

        // Gruppiere Insert-Placements nach ihrem HOST-Cutter (über ToolMountInsert.Manufact_ID).
        // Jede Wendeplatten-Zeile in loaded.Children → suche zugehörigen Mount-Insert →
        // dessen Manufact_ID ist der Cutter-Host. Kopien einer Wendeplatte teilen sich
        // ihren Compid (mit "#N"-Suffix für i≥2).
        var mountByPattern = loaded.MountInserts; // already pre-loaded from AssemblyRepository
        var insertsByHost = new Dictionary<string, List<AssemblyStacker.ChildPlacement>>(StringComparer.OrdinalIgnoreCase);

        // Map child CompId → mount-insert host id. Match via ToolMountInsert.MatchInsert
        // (Wildcard-Pattern wie "XDGX175***") gegen Wendeplatten-Beschreibungs/CompId-Felder.
        foreach (var c in loaded.Children)
        {
            if (c.Component is null) continue;
            if (c.GroupNo != 1000 && c.Component.GroupId != 1000) continue;
            var compIdTrim = c.CompId.Trim();
            // Versuche, einen ToolMountInsert-Eintrag zu finden, dessen MatchInsert auf diese
            // Wendeplatte passt. Manufact_ID dieses Eintrags = Host-CompId (= Cutter-Body).
            foreach (var mi in mountByPattern)
            {
                if (string.IsNullOrWhiteSpace(mi.MatchInsert)) continue;
                var pat = mi.MatchInsert.Trim();
                if (!MatchesWildcard(compIdTrim, pat)
                    && !MatchesWildcard(c.Component.Description?.Trim() ?? "", pat)
                    && !MatchesWildcard(c.Component.KeyWord?.Trim() ?? "", pat)
                    && !MatchesWildcard(c.Component.ClampMe?.Trim() ?? "", pat))
                    continue;
                var host = mi.Manufact_ID.Trim();

                // Hole alle Placements für diese Wendeplatte (auch #2..#N Kopien)
                foreach (var p in stack.AllPlacements!)
                {
                    var pKey = p.CompId.Trim();
                    var hash = pKey.IndexOf('#');
                    var pBase = hash > 0 ? pKey.Substring(0, hash) : pKey;
                    if (!string.Equals(pBase, compIdTrim, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!insertsByHost.TryGetValue(host, out var list))
                        insertsByHost[host] = list = new List<AssemblyStacker.ChildPlacement>();
                    list.Add(p);
                }
                break;
            }
        }

        var mergedDir = System.IO.Path.Combine(outDir, "_merged");
        var overrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (insertsByHost.Count > 0)
            System.IO.Directory.CreateDirectory(mergedDir);

        foreach (var (hostId, insertPlacements) in insertsByHost)
        {
            // Cutter-STP-Quelle (Original) finden
            var canonical = "CAD_" + DocumentResolver.ToFileNameStem(hostId, prefix: "");
            // ToFileNameStem für hostId="AXD4000-063A05RA" → "AXD4000-063A05RA"; mit prefix "CAD_" gehändelt manuell:
            var cutterStem = DocumentResolver.ToFileNameStem(hostId, prefix: "CAD_");
            var cutterCanonical = cutterStem + ".stp";
            if (!docResolver.TryFindSource(cutterCanonical, isAssembly: false, out var cutterSrc) || cutterSrc is null)
                continue;

            // Cutter-Placement im Stacker
            if (!stack.Placements.TryGetValue(hostId, out var cutterPlace)) continue;

            // Insert-STP-Quelle finden (alle Kopien teilen die gleiche Quelle)
            var firstInsertCompId = insertPlacements[0].CompId.Trim();
            var hash0 = firstInsertCompId.IndexOf('#');
            var insertBase = hash0 > 0 ? firstInsertCompId.Substring(0, hash0) : firstInsertCompId;
            var insertCanonical = "CAD_" + DocumentResolver.ToFileNameStem(insertBase, prefix: "") + ".stp";
            // ToFileNameStem ohne prefix gibt nur den base-stem; mit prefix:
            var insertStem = DocumentResolver.ToFileNameStem(insertBase, prefix: "CAD_");
            var insertCanonical2 = insertStem + ".stp";
            if (!docResolver.TryFindSource(insertCanonical2, isAssembly: false, out var insertSrc) || insertSrc is null)
                continue;

            // Insert-Placements in Cutter-LOCAL-Frame: Welt-Position minus Cutter-Welt-Position.
            // Wendeplattenfräser-Bake: Z-Translation und RotZ werden hart genullt — der
            // GTC-Konsument verteilt die Schneiden über ZEFP, die merged.stp dient als
            // referenzielle Cutter+Schneide-Geometrie ohne Plane-Tilt-Komponente. Das
            // Viewer-Bild ist davon unberührt, weil dort die Original-Stacker-Placements
            // pro Visual angewendet werden.
            var stepPlacements = insertPlacements
                .Select(p => new MdmTooling.Core.Formats.StepInsertPlacement(
                    insertSrc,
                    p.TranslateX - cutterPlace.TranslateX,
                    p.TranslateY - cutterPlace.TranslateY,
                    0,
                    p.RotXDeg, p.RotYDeg, 0))
                .ToList();

            var mergedPath = System.IO.Path.Combine(mergedDir, cutterCanonical);
            try
            {
                MdmTooling.Core.Formats.StepMerger.Merge(cutterSrc, stepPlacements, mergedPath);
                overrides[cutterCanonical] = mergedPath;
            }
            catch
            {
                // Merge fehlgeschlagen → Original-STP bleibt im Staging.
            }
        }

        // ER-Spannsystem- ODER PG-Spannsystem-Merge: alle Sub-Komponenten (Spannzange
        // 3:50, Dichtscheibe 3:62, Spannmutter 3:61) werden in den Halter-STP
        // eingebacken — analog zu Wendeplatten im Cutter. Mastercam bekommt einen
        // einzigen Halter-STP der die komplette konzentrische Anordnung enthält,
        // statt N separate Komponenten die über die Chain falsch komponiert werden
        // würden.
        // Trigger: Spannzange (3:50) ist vorhanden — gilt für ER (mit/ohne Dicht-
        // scheibe + Spannmutter) und für PG (Halter+Spannzange, keine Spannmutter).
        var smRowEr = loaded.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 61);
        var dsRowEr = loaded.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 62);
        var szRowEr = loaded.Children.FirstOrDefault(c =>
            c.Component != null && c.GroupNo == 3 && c.SubGroup == 50);

        // Halter = nicht-koaxiale, nicht-Group-3, nicht-Group-4-Komponente mit
        // adaptive_item-Mapping und höchstem PosIndex (= maschinenseitig).
        AssemblyChildRow? holderRowEr = null;
        if (szRowEr != null)
        {
            holderRowEr = loaded.Children
                .Where(c => c.Component != null
                         && c.GroupNo != 3 && c.GroupNo != 4 && c.GroupNo != 1000)
                .Select(c =>
                {
                    var m = mapping.FindForComponent(c.GroupNo, c.SubGroup, c.Component!.GroupId, c.Component.SubGroup);
                    return new { Row = c, Mapping = m };
                })
                .Where(x => x.Mapping is not null
                         && string.Equals(x.Mapping.ToolType, "adaptive_item", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(x => x.Row.PosIndex)
                .Select(x => x.Row)
                .FirstOrDefault();
        }

        if (holderRowEr != null && stack?.Placements != null
            && stack.Placements.TryGetValue(holderRowEr.CompId.Trim(), out var holderPlace))
        {
            var holderStem = DocumentResolver.ToFileNameStem(holderRowEr.CompId.Trim(), prefix: "CAD_");
            var holderCanonical = holderStem + ".stp";
            if (docResolver.TryFindSource(holderCanonical, isAssembly: false, out var holderSrc) && holderSrc is not null)
            {
                var subPlacements = new List<MdmTooling.Core.Formats.StepInsertPlacement>();
                foreach (var sub in new[] { szRowEr, dsRowEr, smRowEr })
                {
                    if (sub is null) continue;
                    if (!stack.Placements.TryGetValue(sub.CompId.Trim(), out var subPlace)) continue;
                    var subStem = DocumentResolver.ToFileNameStem(sub.CompId.Trim(), prefix: "CAD_");
                    var subCanonical = subStem + ".stp";
                    if (!docResolver.TryFindSource(subCanonical, isAssembly: false, out var subSrc) || subSrc is null)
                        continue;
                    subPlacements.Add(new MdmTooling.Core.Formats.StepInsertPlacement(
                        subSrc,
                        subPlace.TranslateX - holderPlace.TranslateX,
                        subPlace.TranslateY - holderPlace.TranslateY,
                        subPlace.TranslateZ - holderPlace.TranslateZ,
                        subPlace.RotXDeg - holderPlace.RotXDeg,
                        subPlace.RotYDeg - holderPlace.RotYDeg,
                        subPlace.RotZDeg - holderPlace.RotZDeg));
                }

                if (subPlacements.Count > 0)
                {
                    System.IO.Directory.CreateDirectory(mergedDir);
                    var mergedPath = System.IO.Path.Combine(mergedDir, holderCanonical);
                    try
                    {
                        MdmTooling.Core.Formats.StepMerger.Merge(holderSrc, subPlacements, mergedPath);
                        overrides[holderCanonical] = mergedPath;
                    }
                    catch { /* Original bleibt im Staging */ }

                    // Spannzange ist via include_in_catalog=false aus dem Catalog raus.
                    // Ihre Geometrie steckt im merged Halter-STP. Damit Halter→Tool die
                    // Chain bilden kann (Halter hat workpiece SZD-02, Tool hat machine
                    // ZYL-01), muss der Halter die Spannzangen-workpiece-Connection
                    // (ZYL-01) übernehmen — siehe ER-Override im CatalogBuilder.
                }
            }
        }

        return overrides.Count > 0 ? overrides : null;
    }

    private static bool MatchesWildcard(string s, string pattern)
    {
        if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(pattern)) return false;
        // CAD-Tool-Konvention: Pattern matcht als SUBSTRING (kein ^...$ Anker) —
        // gleicher Konvention wie AssemblyStacker.WildcardToRegex. Beispiel
        // ToolMountInsert.MatchInsert "XDHT*******FR" muss auf
        // "XDHT 11T302FR-27 H216T" (endet mit H216T, nicht FR) matchen, weil
        // das Pattern den XDHT...FR-Schluessel im Insert-Code findet, nicht
        // das Ende der Bezeichnung. Mit Anker schlaegt das fehl und der
        // StepMerger backt die Wendeplatte nicht in die Cutter-STP ein.
        var escaped = System.Text.RegularExpressions.Regex.Escape(pattern)
            .Replace("\\*\\*", ".*")
            .Replace("\\*",   ".*")
            .Replace("\\?",   ".");
        return System.Text.RegularExpressions.Regex.IsMatch(s, escaped,
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    }
}
