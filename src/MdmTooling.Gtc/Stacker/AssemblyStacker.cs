using System.Diagnostics;
using System.Text.RegularExpressions;
using MdmTooling.Core.Models;
using MdmTooling.Data.Entities;
using MdmTooling.Gtc.Mapping;

namespace MdmTooling.Gtc.Stacker;

/// Computes the axial position of each assembly child along the tool axis.
///
/// Convention:
///   Tool tip at X = 0
///   Components stack toward NEGATIVE X (machine side)
///   PosIndex 0 → tool tip; higher PosIndex → toward machine
///
/// Algorithm (per child, in PosIndex order):
///   - Read child group mapping (oal_val, lf_val, axis)
///   - lengthAlongAxis  = mapping.OalVal ? Vals[oal] : bbox-axis-size
///   - localTipPos      = bbox.maxAxis  (component's "tip" in its local coord system)
///   - translation along axis = currentX - localTipPos
///   - currentX -= lengthAlongAxis
public sealed class AssemblyStacker
{
    public sealed record ChildInput(
        int PosIndex,
        string CompId,
        BoundingBox Bbox,
        IReadOnlyList<float?> Vals,
        int? GroupId,
        int? SubGroup,
        string? Description,
        string? KeyWord,
        string? ClampMe = null);

    public sealed record ChildPlacement(
        int PosIndex,
        string CompId,
        float TranslateX, float TranslateY, float TranslateZ,
        float RotXDeg, float RotYDeg, float RotZDeg,
        float LengthAlongAxis,
        string Axis,
        bool MappingUsed,
        bool MountInsertUsed);

    public sealed record AssemblyContext(
        int? AssemblyGroupId,
        IReadOnlyList<float?> AssemblyVals);

    private readonly PropertyMappingFile _mapping;
    private readonly IReadOnlyList<ToolMountInsert> _mountInserts;
    private readonly AssemblyContext? _ctx;

    public AssemblyStacker(
        PropertyMappingFile mapping,
        IReadOnlyList<ToolMountInsert>? mountInserts = null,
        AssemblyContext? assemblyContext = null)
    {
        _mapping = mapping;
        _mountInserts = mountInserts ?? Array.Empty<ToolMountInsert>();
        _ctx = assemblyContext;
    }

    /// Linear-stack mode for ALL components:
    /// PosIndex 0 sits at the tool tip; subsequent ones stack toward negative axis.
    /// Each component's local MaxX is aligned with the cumulative cursor, then cursor
    /// advances by the component's bbox length.
    /// Additionally every placement is shifted by `axialOffset` (= ToolAssembly.Val3,
    /// the holder's nominal length), pushing the whole assembly forward along +X so
    /// the tool overhang matches the catalog dimension.
    /// Special case: GroupId=1000 (Wendeplatten) are positioned via ToolMountInsert
    /// + the same axial offset so they ride along with the rest of the tool.
    /// Position-rules verified against ASM 626.111;3, 615.301;1, P8407498;1:
    ///
    /// 1) Holder = highest PosIndex → fixed at its local origin.
    /// 2) Tool   = the component whose GroupId == Assembly.GroupId
    ///    (i.e. the "main" component the tool catalog is named after).
    ///    Its local MaxX is positioned at HolderBboxMinX + OAL,
    ///    where OAL = ToolAssembly.{Val4 or Val5} (group-specific via mapping).
    /// 3) Wendeplatten (Group 1000) → ToolMountInsert relative to their HOST
    ///    (the component referenced by Manufact_ID in the table). The host's
    ///    own transform is composed onto the insert. PositionZ from the table
    ///    is the axial coordinate (along the tool axis), PositionX/Y are the
    ///    cross-section offsets.
    /// 4) Adapter components (between tool and holder) → linear stack in the
    ///    gap between them.
    /// Cumulative stacking from holder mesh-nullpunkt.
    ///
    /// Verified against ASM 880-D1700L20-03: holder nominal length (ToolComps.Val3 = 80),
    /// tool tip ends up at global X = 80 + 69 (tool bbox MaxX) = 149 = OAL.
    ///
    /// Algorithm:
    ///   - Holder (max PosIndex) → fix at lokal mesh nullpunkt (global X = 0)
    ///   - Cumulative_X starts at HolderNominalLength (= ToolComps[Holder].Val3)
    ///   - Iterate components from HIGHEST PosIndex toward 1, skipping holder + Wendeplatten:
    ///       transform[component].X = Cumulative_X
    ///       Cumulative_X += ToolComps[component].Val3
    ///   - Wendeplatten (Group 1000) → ToolMountInsert relative to their host's transform.
    public IReadOnlyList<ChildPlacement> Place(IEnumerable<ChildInput> childrenSeq) =>
        Place(childrenSeq, null);

    /// Variant mit externem Cross-Offset-Override pro CompId. Wird nach der
    /// algorithmischen Stack-Platzierung auf <c>transforms</c> angewandt
    /// (Y/Z additiv), BEVOR die Wendeplatten platziert werden — so werden
    /// Wendeplatten relativ zum korrigierten Halter-Transform positioniert.
    /// Quelle der Offsets: <c>.AsmBuild</c>-Datei mit Cross-Offset-Daten
    /// fuer Drehmeissel-Halter (PDJNL etc.).
    public IReadOnlyList<ChildPlacement> Place(
        IEnumerable<ChildInput> childrenSeq,
        IReadOnlyDictionary<string, (float Y, float Z)>? crossOffsets)
    {
        var children = childrenSeq.OrderBy(c => c.PosIndex).ToList();
        if (children.Count == 0) return Array.Empty<ChildPlacement>();

        // Holder = max PosIndex unter den nicht-koaxialen Komponenten.
        // ADCNUT/ADSEAL/Schrauben (Group 4) sitzen koaxial und sollen NICHT als
        // Stack-Wurzel dienen — sonst würde z.B. eine Zylinderschraube mit Pos=3
        // fälschlich zum Maschinen-Halter erklärt.
        var nonCoaxial = children.Where(c => !IsCoaxialChild(c)).ToList();
        var holder = nonCoaxial.Count > 0
            ? nonCoaxial[nonCoaxial.Count - 1]
            : children[children.Count - 1];

        // The tool component = the one whose GroupId matches the assembly's GroupId.
        // Its tip is positioned at OAL (from ToolAssembly), measured from holder mesh-origin.
        var asmGroupId = _ctx?.AssemblyGroupId;
        var tool = children
            .Where(c => c.GroupId == asmGroupId && c.GroupId != 1000 && !ReferenceEquals(c, holder))
            .OrderBy(c => c.PosIndex)
            .FirstOrDefault();
        float oal = ResolveOal(asmGroupId);

        // Holder is fixed at its mesh nullpunkt (lokal X=0).
        var transforms = new Dictionary<string, (float tx, float ty, float tz, float rx, float ry, float rz)>(
            StringComparer.OrdinalIgnoreCase);
        transforms[holder.CompId.Trim()] = (0, 0, 0, 0, 0, 0);

        // Tool axis is ALWAYS X — confirmed by user: every component in every assembly
        // uses X as the tool axis (along the spindle). No auto-detect, no per-component
        // bbox heuristic, no mapping override.
        const string globalAxis = "X";

        // Cumulative cursor: starts at the holder's nominal length (Val3 from ToolComps).
        float holderNomLen = NominalLength(holder);
        float cumulative = holderNomLen;

        // ZEFP ("Zaehnezahl" / Anzahl Schneiden) — wenn ein Child >= 2 hat, wird
        // der Plattenhalter (Group 75) entsprechend N-fach um die Werkzeug-
        // achse rotiert kopiert (360°/N Step-Winkel). Beispiel Schruppkopf
        // SW148-203CKB6 (Group 5:5) mit Val8=ZEFP=2 → zwei Plattenhalter um
        // 180° versetzt. Aufgeloest via property_mapping.json `value_to_property`.
        // Damit eine Gruppe Multi-Copy ausloesen kann, muss ihr Mapping einen
        // expliziten ZEFP-Slot deklarieren — kein Val-Slot-Heuristik-Fallback,
        // sonst entstehen False Positives durch zufaellig kleine Float-Werte.
        Debug.WriteLine($"[Stacker] ===== Place start =====");
        Debug.WriteLine($"[Stacker] Children count: {children.Count}");
        foreach (var c in children)
        {
            int valCount = c.Vals?.Count ?? 0;
            string vals = c.Vals != null
                ? string.Join(",", c.Vals.Take(10).Select(v => v?.ToString("F2") ?? "-"))
                : "null";
            Debug.WriteLine($"[Stacker]   Child {c.CompId.Trim()} G{c.GroupId}/{c.SubGroup} PosIdx{c.PosIndex} Vals(0..9)=[{vals}] (total={valCount})");
        }
        Debug.WriteLine($"[Stacker] Mapping groups loaded: {_mapping.Groups.Count}");
        Debug.WriteLine($"[Stacker] Mapping has '5:5'? {_mapping.Groups.ContainsKey("5:5")}");
        if (_mapping.Groups.TryGetValue("5:5", out var gm55))
            Debug.WriteLine($"[Stacker]   5:5 ValueToProperty: {string.Join(", ", gm55.ValueToProperty.Select(kv => $"{kv.Key}={kv.Value}"))}");

        int multiCopyCount = 1;
        foreach (var c in children)
        {
            float zefp = ResolvePropertyValue(c, "ZEFP");
            Debug.WriteLine($"[Stacker]   ZEFP-Lookup {c.CompId.Trim()} (G{c.GroupId}/{c.SubGroup}) → {zefp}");
            if (zefp >= 2)
            {
                multiCopyCount = (int)zefp;
                Debug.WriteLine($"[Stacker]   → multiCopyCount = {multiCopyCount}");
                break;
            }
        }
        Debug.WriteLine($"[Stacker] Final multiCopyCount = {multiCopyCount}");

        // Process all non-holder, non-Wendeplatte components in decreasing PosIndex order
        // (Halter-side first, tool last) so we can stack outward from the machine side.
        var stackComponents = children
            .Where(c => !ReferenceEquals(c, holder) && c.GroupId != 1000)
            .OrderByDescending(c => c.PosIndex)
            .ToList();

        // Koaxiale Komponenten (Schrauben/Muttern) später platzieren — die brauchen
        // die Tool-Position als Referenz. Sie hängen nicht in der Stack-Kette.
        var coaxialDeferred = new List<ChildInput>();

        // ER-Spannsystem mit Dichtscheibe (3:62) — Dichtscheibe und Spannmutter (3:61)
        // werden um die Spannmutter-LF (Val4 = Protrusion vor Halter-Stirn) nach vorn
        // verschoben. Ohne Dichtscheibe oder ohne Spannmutter → 0 (kein Offset).
        float dichtscheibeShift = 0f;
        var dichtscheibeChild = stackComponents.FirstOrDefault(c => c.GroupId == 3 && c.SubGroup == 62);
        if (dichtscheibeChild != null)
        {
            var spannmutterChild = children.FirstOrDefault(c => c.GroupId == 3 && c.SubGroup == 61);
            if (spannmutterChild?.Vals is { Count: >= 4 } sv)
                dichtscheibeShift = sv[3] ?? 0f;
        }

        // Spannzangen-ZINS (Val5 von 3:50) — Tool-Insertion-Offset. Negativ wenn der
        // tap reference INNEN sitzt (z.B. ER-Gewindebohrzangen GB mit ZINS=-4: Tap wird
        // 4mm tiefer im Halter gegriffen). Verschiebt Spannzange UND Spannmutter (ohne
        // Dichtscheibe) um diesen Wert in X — die ganze Collet-Anordnung sitzt im Halter
        // entsprechend tiefer.
        // Bei normalen Spannzangen ist ZINS=0 → kein Offset.
        float spannzangeZins = 0f;
        var spannzangeChild = children.FirstOrDefault(c => c.GroupId == 3 && c.SubGroup == 50);
        if (spannzangeChild?.Vals is { Count: >= 5 } svz)
            spannzangeZins = svz[4] ?? 0f;

        foreach (var c in stackComponents)
        {
            var axis = globalAxis;

            if (IsCoaxialChild(c)) { coaxialDeferred.Add(c); continue; }

            // A component is treated as a concentric INSERT (sits inside the holder, does
            // NOT extend the stack chain) when either:
            //   1. Its mesh origin sits at the front face (bbox.MaxX ≈ 0, MinX < 0), OR
            //   2. It belongs to ToolGroup 3 (ER spring-collet system: collet, lock-nut,
            //      sealing washer, lock-screw — all sit concentrically inside the holder).
            bool isAnchoredInsert = IsAnchoredAlong(c.Bbox, axis);
            bool isErInsert       = c.GroupId == 3;
            bool isInsert         = isAnchoredInsert || isErInsert;

            // ER-Spannsystem: Spannzange (3:50) UND Dichtscheibe (3:62) sitzen beide
            // konzentrisch im Halter und INNEN in der Spannmutter — keine erweitert
            // den Tool-Stack. Die Halter-Nominallänge berücksichtigt schon den
            // Collet-Schaft im Bore. PG (PowerGrip) wird identisch behandelt.

            // For inserts: align the component's FRONT FACE (bbox.MaxX in local frame)
            // with holderNomLen. Equivalent to t = holderNomLen - bbox.MaxX.
            // For the TOOL: OAL-based position whenever property_mapping.json has an
            // explicit `oal_val` for the assembly's group. This makes the rule fully
            // data-driven (per-Gruppe stabil) — eintragen in der Mapping-JSON aktiviert
            // OAL-basierte Positionierung automatisch, kein Code-Change nötig.
            bool asmHasMappedOal = asmGroupId.HasValue
                && _mapping.Groups.TryGetValue($"{asmGroupId.Value}:0", out var asmGm)
                && !string.IsNullOrEmpty(asmGm.OalVal);
            bool toolUsesOal = ReferenceEquals(c, tool) && oal > 0 && asmHasMappedOal;

            float anchorPos;
            if (isInsert)
            {
                anchorPos = holderNomLen - GetAxisMax(c.Bbox, axis);
                // Dichtscheibe sitzt VOR dem Halter (back-face an holderNomLen statt
                // front-face) — verschiebt sich um Spannmutter.LF (= deren Protrusion
                // vor der Halter-Stirn) nach vorne, damit Dichtscheibe und Spannmutter
                // koplanar sitzen.
                if (c.GroupId == 3 && c.SubGroup == 62)
                    anchorPos += dichtscheibeShift;
                // Spannzange folgt dem ZINS-Offset (Tap-Insertion-Offset). Bei
                // Gewindebohrzangen mit ZINS=-4 sitzt die Collet-Stirn 4mm tiefer im
                // Halter → Mesh-Origin verschiebt sich entsprechend.
                if (c.GroupId == 3 && c.SubGroup == 50)
                    anchorPos += spannzangeZins;
            }
            else if (toolUsesOal)
            {
                anchorPos = oal - GetAxisMax(c.Bbox, axis);

                // OAL-Gap-Schließung: wenn der DB-OAL (oal_val) groesser ist als
                // die Cumulative-Mesh-Summe (= Holder.LF + sum(extension.LF)), sitzt
                // das Tool weiter vorn als die Mesh-Geometrie der vorherigen Stack-
                // Items reicht. Beispiel ASM 142643;1: Val5=140 vs. 95+33+4.55=132.55
                // → Tool an X=135.45, Verlängerungs-Tip an X=128 → 7.45 mm Spalt.
                // Wir schliessen den Spalt rueckwaerts, indem alle bereits in diesem
                // Loop platzierten non-tool/non-insert Stack-Items um genau diese
                // Differenz nach vorn geschoben werden. Holder bleibt fix bei X=0
                // (sitzt am Spindel-Gauge). Coaxiale Items sind eh in coaxialDeferred
                // und werden spaeter platziert.
                float gap = anchorPos - cumulative;
                if (gap > 1e-3f)
                {
                    foreach (var prev in stackComponents)
                    {
                        if (ReferenceEquals(prev, c)) break;
                        if (IsCoaxialChild(prev)) continue;
                        if (IsAnchoredAlong(prev.Bbox, axis)) continue;
                        if (prev.GroupId == 3) continue; // ER-Inserts ueberspringen
                        var prevId = prev.CompId.Trim();
                        if (!transforms.TryGetValue(prevId, out var tp)) continue;
                        float dx = (axis == "X") ? gap : 0;
                        float dy = (axis == "Y") ? gap : 0;
                        float dz = (axis == "Z") ? gap : 0;
                        transforms[prevId] = (tp.tx + dx, tp.ty + dy, tp.tz + dz, tp.rx, tp.ry, tp.rz);
                    }
                    cumulative = anchorPos;
                }
            }
            else
                anchorPos = cumulative;

            // -CenterOnAxis nur bei Inserts anwenden (deren CAD-Origin sitzt an
            // einem Feature, nicht zwingend auf der Rotationsachse → Mesh muss
            // radial zentriert werden). Für normale Stack-Komponenten und das
            // Tool selbst wird das Mesh AS-IS belassen — der CAD hat seinen
            // Origin schon korrekt auf der Achse, leichte Bbox-Asymmetrien
            // (z.B. durch Inserts auf dem Cutter) sollen nicht kompensiert werden.
            float tx, ty, tz;
            if (isInsert)
            {
                tx = (axis == "X") ? anchorPos : -CenterOnAxis(c.Bbox, "X");
                ty = (axis == "Y") ? anchorPos : -CenterOnAxis(c.Bbox, "Y");
                tz = (axis == "Z") ? anchorPos : -CenterOnAxis(c.Bbox, "Z");
            }
            else
            {
                tx = (axis == "X") ? anchorPos : 0;
                ty = (axis == "Y") ? anchorPos : 0;
                tz = (axis == "Z") ? anchorPos : 0;
            }
            // Multi-Copy bei Plattenhalter (Group 75): wenn ZEFP >= 2 vorhanden,
            // werden N Kopien um die Werkzeugachse (X) im 360°/N-Step rotiert.
            // Cross-Translation (ty, tz) wird mit dem Step-Winkel mit-rotiert,
            // damit die Kopien geometrisch symmetrisch um die Tool-Axis sitzen.
            if (multiCopyCount > 1 && c.GroupId == 75)
            {
                float stepDeg = 360f / multiCopyCount;
                Debug.WriteLine($"[Stacker] Multi-copy Plattenhalter {c.CompId.Trim()}: {multiCopyCount} Kopien, step={stepDeg}°, base=({tx:F2},{ty:F2},{tz:F2})");
                for (int i = 0; i < multiCopyCount; i++)
                {
                    float angDeg = i * stepDeg;
                    double rad = angDeg * Math.PI / 180.0;
                    double cosA = Math.Cos(rad);
                    double sinA = Math.Sin(rad);
                    double rotTy = ty * cosA - tz * sinA;
                    double rotTz = ty * sinA + tz * cosA;

                    string copyId = i == 0
                        ? c.CompId.Trim()
                        : $"{c.CompId.Trim()}#{i + 1}";
                    transforms[copyId] = (tx, (float)rotTy, (float)rotTz, angDeg, 0, 0);
                    Debug.WriteLine($"[Stacker]   → {copyId}: ({tx:F2},{rotTy:F2},{rotTz:F2}) RotX={angDeg}°");
                }
            }
            else
            {
                transforms[c.CompId.Trim()] = (tx, ty, tz, 0, 0, 0);
                if (c.GroupId == 75)
                    Debug.WriteLine($"[Stacker] Plattenhalter {c.CompId.Trim()} single-copy (multiCopyCount={multiCopyCount}, GroupId={c.GroupId})");
            }

            if (!isInsert)
                cumulative += NominalLength(c);
        }

        // Pass 2 — koaxiale Komponenten (Schrauben/Muttern). Tool ist jetzt platziert.
        // Position = tool_position + tool.ZPSC. Die Schraubenbreite (BL) ist nur
        // die Schrauben-Eigendimension, sie verschiebt die Position nicht.
        // Y/Z = 0 (Mesh-Origin liegt schon auf der Rotationsachse).
        //
        // Spezialfall ADCNUT (Spannmutter) im ER-System mit Dichtscheibe:
        // Spannmutter und Dichtscheibe teilen sich die gleiche Mesh-Origin-Konvention
        // (beide am gemeinsamen Front-Face). Daher wird die Spannmutter direkt auf die
        // Dichtscheiben-X-Position gesetzt — sonst entsteht ein Versatz von
        // (tool.tx + ZPSC) − (holderNomLen − dichtscheibe.bbox.MaxX) zwischen den beiden,
        // weil sie aus zwei unterschiedlichen Anker-Formeln kommen.
        foreach (var c in coaxialDeferred)
        {
            float baseX = 0f;
            var coaxKey = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
            bool isAdcnut = _mapping.Groups.TryGetValue(coaxKey, out var coaxMap)
                         && string.Equals(coaxMap.GtcGenericClassId, "ADCNUT", StringComparison.OrdinalIgnoreCase);

            if (isAdcnut)
            {
                // Spannmutter sitzt mit Back-Face am Halter-Front-Face.
                // Mit Dichtscheibe: gleiche X wie die Dichtscheibe (per früherem User-Feedback
                //   sollen Spannmutter & Dichtscheibe koplanar sitzen).
                // Ohne Dichtscheibe: an der Halter-Stirn (= holderNomLen) + ZINS-Offset
                //   der Spannzange (für Gewindebohrzangen mit ZINS=-4 verschiebt sich die
                //   ganze Collet-Anordnung 4mm nach hinten in den Halter).
                if (dichtscheibeChild != null
                    && transforms.TryGetValue(dichtscheibeChild.CompId.Trim(), out var dscPos))
                {
                    baseX = dscPos.tx;
                }
                else
                {
                    baseX = holderNomLen + spannzangeZins;
                }
            }
            else if (tool != null && transforms.TryGetValue(tool.CompId.Trim(), out var toolPos))
            {
                // Andere koaxiale Komponenten (z.B. Group 4 Zylinderschrauben für
                // Multifunktionsfräser) → tool-relativ via ZPSC.
                baseX = toolPos.tx + ResolvePropertyValue(tool, "ZPSC");
            }

            float ctx2 = (globalAxis == "X") ? baseX : 0;
            float cty2 = (globalAxis == "Y") ? baseX : 0;
            float ctz2 = (globalAxis == "Z") ? baseX : 0;
            transforms[c.CompId.Trim()] = (ctx2, cty2, ctz2, 0, 0, 0);
        }

        // External Cross-Offset-Override (z.B. aus .AsmBuild-Datei): vor dem
        // finalen Placement-Build auf transforms anwenden, damit auch
        // Wendeplatten (die transforms[host] lesen) den korrigierten
        // Halter-Transform sehen.
        if (crossOffsets != null && crossOffsets.Count > 0)
        {
            var keys = transforms.Keys.ToList();
            foreach (var key in keys)
            {
                // Multi-Copy-Kopien haben Suffix "#N" — fuer den Lookup aber
                // den Bare-CompId verwenden, damit alle Kopien den Cross-
                // Offset bekommen.
                string baseKey = key;
                int hashIdx = baseKey.IndexOf('#');
                if (hashIdx > 0) baseKey = baseKey.Substring(0, hashIdx);
                if (crossOffsets.TryGetValue(baseKey, out var off))
                {
                    var t = transforms[key];
                    // Wenn diese transforms-Zeile bereits einen RotX hat (Multi-
                    // Copy-Kopie #N), muss der Cross-Offset um denselben Winkel
                    // mitrotiert werden — sonst landen alle Kopien auf demselben
                    // (Y, Z)-Punkt und nur die Rotation ist verschieden, was
                    // Visuals voneinander wegfliegen laesst.
                    double rad = t.rx * Math.PI / 180.0;
                    double cosA = Math.Cos(rad);
                    double sinA = Math.Sin(rad);
                    double rotOffY = off.Y * cosA - off.Z * sinA;
                    double rotOffZ = off.Y * sinA + off.Z * cosA;
                    transforms[key] = (t.tx, t.ty + (float)rotOffY, t.tz + (float)rotOffZ, t.rx, t.ry, t.rz);
                }
            }
        }

        // Now build the placement list in the original PosIndex order.
        var result = new List<ChildPlacement>();
        foreach (var c in children)
        {
            var groupKey = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
            _mapping.Groups.TryGetValue(groupKey, out var gm);
            var axis = gm?.Axis ?? "X";
            float length = GetAxisSize(c.Bbox, axis);

            // ---- Wendeplatten (Group 1000) via ToolMountInsert ---------------
            if (c.GroupId == 1000)
            {
                var mi = TryFindMountInsert(c);
                if (mi != null)
                {
                    var hostId = mi.Manufact_ID.Trim();
                    // Alle Host-Kopien sammeln (multi-copy Plattenhalter haben
                    // <hostId>, <hostId>#2, ...). Pro Host-Kopie wird die
                    // Wendeplatte (oder deren eigene Amount-Kopien) platziert
                    // — dadurch sitzt auf jedem Plattenhalter eine Wendeplatte.
                    var hostCopies = transforms
                        .Where(kv => string.Equals(kv.Key, hostId, StringComparison.OrdinalIgnoreCase)
                                  || kv.Key.StartsWith(hostId + "#", StringComparison.OrdinalIgnoreCase))
                        .Select(kv => kv.Value)
                        .ToList();
                    if (hostCopies.Count == 0) hostCopies.Add((0f, 0f, 0f, 0f, 0f, 0f));
                    float mx = (float)(mi.PositionZ ?? 0);
                    float my = (float)(mi.PositionX ?? 0);
                    float mz = (float)(mi.PositionY ?? 0);
                    // RotAngleZ = step angle BETWEEN copies around the tool axis (X).
                    //              Often 360/Amount.
                    // RotAngleXY = "Winkel Plane" — the per-blade tilt of the cutting edge
                    //              away from the tool axis. Applied around Y.
                    // TiltAngle  = additional tilt around X (rare).
                    // StartAngleZ = offset for the first blade.
                    float stepAngle  = (float)NormalizeAngle(mi.RotAngleZ);
                    float rotXY      = (float)NormalizeAngle(mi.RotAngleXY);
                    float startAngle = (float)NormalizeAngle(mi.StartAngleZ);
                    float tilt       = (float)(mi.TiltAngle ?? 0);
                    int   amount     = (mi.Amount ?? 1);
                    if (amount < 1) amount = 1;

                    // Form↔DB↔MDM-Mapping (siehe ToolMountInsert.cs für Details):
                    //   PositionZ → MDM.X (axial, Werkzeugachse)
                    //   PositionX → MDM.Y (cross-section)
                    //   PositionY → MDM.Z (cross-section)
                    //   RotAngleZ ("Rotationswinkel Z") → Rotation um MDM.X = Werkzeugachse,
                    //     Step-Winkel zwischen Kopien (× index)
                    //   StartAngleZ → Anfangs-Index-Winkel um MDM.X
                    //   CopyZAngle ("Kippwinkel Y") → Rotation um MDM.Y
                    //     (visuell verifiziert mit AXD4000-063A05RA: KippY=-10°)
                    //   TiltAngle ("Kippwinkel X") + RotAngleXY ("Winkel Plane")
                    //     → Rotation um MDM.Z
                    float kippY = (float)(mi.CopyZAngle ?? 0);  // SQL-Schema-Misnomer

                    int totalIdx = 0;
                    int hostCopyCount = hostCopies.Count;
                    foreach (var host in hostCopies)
                    {
                        for (int i = 0; i < amount; i++)
                        {
                            // Index-Winkel um die Werkzeugachse: kombiniert Host-
                            // Rotation (Plattenhalter-Kopie via ZEFP) + Wendeplatte-
                            // Eigenrotation (Amount via RotAngleZ). Beide sind
                            // Rotationen um MDM.X = additiv kommutativ.
                            float indexAngleDeg = host.rx + startAngle + i * stepAngle;
                            double rad = indexAngleDeg * Math.PI / 180.0;
                            double cosA = Math.Cos(rad);
                            double sinA = Math.Sin(rad);

                            // Rotate the (my, mz) cross-section vector around X.
                            double rotY = my * cosA - mz * sinA;
                            double rotZ = my * sinA + mz * cosA;

                            float ftx = host.tx + mx;
                            float fty = host.ty + (float)rotY;
                            float ftz = host.tz + (float)rotZ;

                            // Eindeutige CopyId fuer multi-host und/oder multi-amount.
                            string copyId = (hostCopyCount * amount > 1)
                                ? $"{c.CompId.Trim()}#{totalIdx + 1}"
                                : c.CompId;
                            totalIdx++;

                            if (amount == 1)
                            {
                                // Single-Wendeplatte pro Host (Drehstahl, einzelne
                                // Klemmplatte, oder ein Wendeplatten-pro-Plattenhalter
                                // bei multi-host): direktes Form↔MDM Achsen-Mapping.
                                result.Add(new ChildPlacement(
                                    c.PosIndex, copyId, ftx, fty, ftz,
                                    tilt + host.rx,             // RotX = Tilt + Host-Rotation
                                    startAngle + stepAngle,     // RotY = StartAngleZ + RotAngleZ
                                    rotXY + kippY,              // RotZ = Plane + KippY
                                    length, axis, false, true));
                            }
                            else
                            {
                                // Multi-Copy Wendeplatten-Fraeser (z.B. AXD4000):
                                // RotAngleZ als Step-Winkel zwischen Kopien.
                                result.Add(new ChildPlacement(
                                    c.PosIndex, copyId, ftx, fty, ftz,
                                    indexAngleDeg,          // RotX = Host + Index-Winkel
                                    kippY,                  // RotY = Kippwinkel(Y)
                                    tilt + rotXY,           // RotZ = Kippwinkel(X) + Plane
                                    length, axis, false, true));
                            }
                        }
                    }
                    continue;
                }
            }

            // Multi-Copy-Komponenten (Plattenhalter mit ZEFP) haben mehrere
            // transforms-Eintraege: <compId>, <compId>#2, <compId>#3, ...
            // Wir geben fuer jede Kopie einen ChildPlacement aus.
            var compIdTrim = c.CompId.Trim();
            var copies = transforms
                .Where(kv => string.Equals(kv.Key, compIdTrim, StringComparison.OrdinalIgnoreCase)
                          || kv.Key.StartsWith(compIdTrim + "#", StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (copies.Count > 0)
            {
                if (copies.Count > 1)
                    Debug.WriteLine($"[Stacker] Final placement {compIdTrim}: {copies.Count} Kopien werden emittiert");
                foreach (var (key, pre) in copies)
                {
                    result.Add(new ChildPlacement(
                        c.PosIndex, key, pre.tx, pre.ty, pre.tz,
                        pre.rx, pre.ry, pre.rz, length, axis, false, false));
                }
                continue;
            }

            // Should not normally reach here; default to local origin.
            result.Add(new ChildPlacement(
                c.PosIndex, c.CompId, 0, 0, 0, 0, 0, 0,
                length, axis, false, false));
        }
        return result;
    }

    /// Component's nominal length = ToolComps.Val3 (verified for holders + tools).
    /// Special case Group 5:10 (Ausdrehkopf EWD mit HSK-Schaft): Val3 endet an der
    /// Vorderseite des Grundkörpers, Val6 ist der zusätzliche Bund/Schulter, an der
    /// die nächste Komponente (Werkzeughalter) anliegt → Nennlänge = Val3 + Val6.
    private static float NominalLength(ChildInput c)
    {
        if (c.Vals == null || c.Vals.Count < 3) return 0f;
        float val3 = c.Vals[2] ?? 0f;
        if (c.GroupId == 5 && c.SubGroup == 10)
        {
            float val6 = (c.Vals.Count >= 6 ? c.Vals[5] : null) ?? 0f;
            return val3 + val6;
        }
        return val3;
    }

    private static string LongestAxis(BoundingBox bb)
    {
        if (bb.SizeX >= bb.SizeY && bb.SizeX >= bb.SizeZ) return "X";
        if (bb.SizeY >= bb.SizeZ) return "Y";
        return "Z";
    }

    /// Detects "anchored insert" components: bbox.Max along axis ≈ 0 and MinX < 0.
    /// Origin sits at the front face — these are collets, lock-nuts, inserts, etc.
    /// They sit concentrically inside the holder/tool, not in series.
    private static bool IsAnchoredAlong(BoundingBox bb, string axis)
    {
        const float Eps = 0.5f;
        return axis switch
        {
            "Y" => Math.Abs(bb.MaxY) < Eps && bb.MinY < -Eps,
            "Z" => Math.Abs(bb.MaxZ) < Eps && bb.MinZ < -Eps,
            _   => Math.Abs(bb.MaxX) < Eps && bb.MinX < -Eps,
        };
    }

    private float ResolveOal(int? asmGroupId)
    {
        if (_ctx == null || asmGroupId == null) return 0f;
        // Try mapping override first.
        var key = $"{asmGroupId}:0";
        string slot = "Val4";
        if (_mapping.Groups.TryGetValue(key, out var gm) && !string.IsNullOrEmpty(gm.OalVal))
            slot = gm.OalVal!;
        // OAL-Slots werden jetzt durchgängig per property_mapping.json `oal_val`
        // konfiguriert (29:0→Val7, 100:0/101:0→Val5, …). Kein Code-Special-Case mehr.

        if (!slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return 0f;
        if (!int.TryParse(slot.AsSpan(3), out var idx)) return 0f;
        if (idx < 1 || idx > 25) return 0f;
        var v = _ctx.AssemblyVals[idx - 1];
        return v ?? 0f;
    }

    /// Koaxiale Komponente: ADCNUT-Klasse oder MDM-Group 4 (Schrauben).
    /// Diese sitzen NICHT in der Stack-Kette, sondern werden vom Tool über ZPSC
    /// (oder analog) positioniert. Werden auch von der Holder-Auswahl ausgeschlossen.
    ///
    /// ADSEAL (Dichtscheibe) wurde bewusst HERAUSGENOMMEN: die Dichtscheibe sitzt
    /// im ER-System INNEN in der Spannmutter, an der gleichen Position wie die
    /// Spannzange (= an der Halter-Vorderseite). Wird sie als koaxial behandelt,
    /// landet sie bei `tool+ZPSC` und ragt visuell vor die Spannmutter raus.
    /// Stattdessen läuft sie nun durch den Stack-Loop und wird wie die Spannzange
    /// als anchored insert an `holderNomLen - bbox.MaxX` platziert.
    private bool IsCoaxialChild(ChildInput c)
    {
        if (c.GroupId == 4) return true;   // Zylinderschrauben
        var key = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
        if (!_mapping.Groups.TryGetValue(key, out var gm))
            _mapping.Groups.TryGetValue($"{c.GroupId}:*", out gm);
        if (gm is null) return false;
        var cls = gm.GtcGenericClassId;
        return string.Equals(cls, "ADCNUT", StringComparison.OrdinalIgnoreCase);
    }

    /// Holt einen ISO-13399-Property-Wert via Mapping (z.B. "ZPSC") aus den
    /// Vals des Child. Liefert 0, wenn Property nicht gemappt oder Wert null.
    private float ResolvePropertyValue(ChildInput c, string propCode)
    {
        var key = $"{c.GroupId ?? -1}:{c.SubGroup ?? 0}";
        if (!_mapping.Groups.TryGetValue(key, out var gm))
            _mapping.Groups.TryGetValue($"{c.GroupId}:*", out gm);
        if (gm?.ValueToProperty is null) return 0f;
        foreach (var (valKey, code) in gm.ValueToProperty)
        {
            if (!string.Equals(code, propCode, StringComparison.OrdinalIgnoreCase)) continue;
            if (!valKey.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) continue;
            if (!int.TryParse(valKey.AsSpan(3), out var idx)) continue;
            if (idx < 1 || idx > c.Vals.Count) return 0f;
            return c.Vals[idx - 1] ?? 0f;
        }
        return 0f;
    }

    private static float GetAxisMin(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.MinY,
        "Z" => bb.MinZ,
        _   => bb.MinX,
    };

    private ToolMountInsert? TryFindMountInsert(ChildInput child)
    {
        if (_mountInserts.Count == 0) return null;

        // Strings to match against (Wendeplatte's identifying texts)
        var candidates = new List<string?>
        {
            child.Description,
            child.KeyWord,
            child.CompId,
        };

        // Pattern kann je nach Form-Belegung in <c>MatchInsert</c> ODER
        // <c>Describe</c> liegen — wir testen beide Spalten als Wildcard-
        // Pattern. So matchen Eintraege wo das Form-Feld "WP.Bez." in
        // einer der beiden Spalten landet (DB-Schema dokumentiert die
        // Zuordnung leider nicht eindeutig).
        foreach (var mi in _mountInserts)
        {
            foreach (var raw in new[] { mi.MatchInsert, mi.Describe })
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                var pattern = WildcardToRegex(raw.Trim());
                foreach (var cand in candidates)
                {
                    if (string.IsNullOrWhiteSpace(cand)) continue;
                    if (pattern.IsMatch(cand)) return mi;
                }
            }
        }
        return null;
    }

    private static Regex WildcardToRegex(string pattern)
    {
        // "DNM*1104**" → "DNM.*1104.*"
        // CAD-Tool-Konvention: das Pattern wird "anywhere in string" gesucht,
        // NICHT als full-match. Beispiel: Pattern "DNM*1104**" soll auf
        // Description "Wendeplatte DNMG110404E-3J" matchen — mit ^...$ Anchor
        // wuerde das fehlschlagen weil die Description nicht mit "DNM"
        // beginnt. Ohne Anchor matcht der Pattern als Substring-mit-Wildcards
        // ueberall im Kandidat.
        var escaped = Regex.Escape(pattern)
            .Replace("\\*\\*", ".*")
            .Replace("\\*",   ".*")
            .Replace("\\?",   ".");
        return new Regex(escaped, RegexOptions.IgnoreCase);
    }

    private static double NormalizeAngle(double? angleDeg)
    {
        if (!angleDeg.HasValue) return 0;
        var a = angleDeg.Value % 360.0;
        return a;
    }

    private static bool TryReadVal(IReadOnlyList<float?> vals, string slot, out float value)
    {
        value = 0;
        if (slot.Length < 4 || !slot.StartsWith("Val", StringComparison.OrdinalIgnoreCase)) return false;
        if (!int.TryParse(slot.AsSpan(3), out var idx)) return false;
        if (idx < 1 || idx > 25) return false;
        var v = vals[idx - 1];
        if (!v.HasValue) return false;
        value = v.Value;
        return true;
    }

    private static float GetAxisSize(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.SizeY,
        "Z" => bb.SizeZ,
        _   => bb.SizeX,
    };

    private static float GetAxisMax(BoundingBox bb, string axis) => axis switch
    {
        "Y" => bb.MaxY,
        "Z" => bb.MaxZ,
        _   => bb.MaxX,
    };

    private static float CenterOnAxis(BoundingBox bb, string axis) => axis switch
    {
        "Y" => (bb.MinY + bb.MaxY) / 2f,
        "Z" => (bb.MinZ + bb.MaxZ) / 2f,
        _   => (bb.MinX + bb.MaxX) / 2f,
    };
}
