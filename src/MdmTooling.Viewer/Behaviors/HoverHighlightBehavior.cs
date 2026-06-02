using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using HelixToolkit.Wpf;
using MdmTooling.Viewer.Services;

namespace MdmTooling.Viewer.Behaviors;

/// Attached behavior auf <see cref="HelixViewport3D"/>: highlightet beim
/// Mouse-Hover die Komponente unter dem Cursor durch additives gelbes
/// EmissiveMaterial. "Komponente" = Subtree mit
/// <see cref="Visual3DHelpers.IsBodyRootProperty"/> = true (gesetzt von
/// <see cref="Visual3DHelpers.BuildBodiesVisual"/>).
///
/// XAML:
///     &lt;h:HelixViewport3D b:HoverHighlightBehavior.IsEnabled="True" .../&gt;
///
/// Highlight-Strategie: Pro <see cref="GeometryModel3D"/> im Subtree wird
/// das Material in eine <see cref="MaterialGroup"/> gewrappt (falls noch
/// nicht), und ein frisches <see cref="EmissiveMaterial"/> mit
/// <see cref="HighlightColor"/> als Layer darueber gelegt. Beim
/// Component-Wechsel (oder MouseLeave) werden genau diese Emissive-Layer
/// aus den Groups entfernt — robust auch wenn der Subtree zwischenzeitlich
/// aus der Szene entfernt wurde (Item-Reload), weil
/// <see cref="MaterialCollection.Remove"/> auf orphaned Groups no-op-safe ist.
///
/// Ausgenommen: <see cref="Visual3DHelpers.IsMeshEdgeProperty"/>-markierte
/// <see cref="LinesVisual3D"/>. Diese verwalten ihr Material intern (Helix
/// MeshElement3D) und wuerden bei <see cref="LinesVisual3D.Color"/>-Updates
/// (z.B. via Transparenz-Toggle) unsere Emissive-Layer ueberschreiben. Die
/// Body-Bodies leuchten auch ohne Edge-Glow ausreichend deutlich.
public static class HoverHighlightBehavior
{
    /// Hover-Glow-Farbe. Warmes Gelb, additiv ueber dem Diffuse-Material —
    /// dunkle Bauteile bekommen einen sichtbaren Glow ohne dass helle
    /// Bauteile in pures Weiss-Gelb umkippen.
    private static readonly Color HighlightColor = Color.FromRgb(0xCC, 0xA0, 0x00);

    /// Pixel-Schwelle Mouse-Down → Mouse-Up: bleibt die Bewegung darunter,
    /// werten wir den Up-Event als Click. Ueber der Schwelle war's eine
    /// Helix-Drag-Geste (Rotation/Pan) und wir schlucken den Click.
    private const double ClickPixelThreshold = 4.0;

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(HoverHighlightBehavior),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject d) =>
        (bool)d.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject d, bool value) =>
        d.SetValue(IsEnabledProperty, value);

    /// Optionaler Click-Handler: Wenn der User auf eine Komponente klickt
    /// (= Mouse-Down/Up am gleichen Pixel, keine Drag-Geste), wird der
    /// gebundene <see cref="ICommand"/> mit dem
    /// <see cref="ModelVisual3D"/> der getroffenen Komponente als Parameter
    /// ausgefuehrt. Im AssemblyDetailVm bindet das auf
    /// <c>SelectChildByVisualCommand</c> — dadurch springt der Children-
    /// Grid und der Bauteil-Viewport rechts auf das angeklickte Bauteil.
    public static readonly DependencyProperty ClickCommandProperty =
        DependencyProperty.RegisterAttached(
            "ClickCommand",
            typeof(ICommand),
            typeof(HoverHighlightBehavior),
            new PropertyMetadata(null));

    public static ICommand? GetClickCommand(DependencyObject d) =>
        (ICommand?)d.GetValue(ClickCommandProperty);

    public static void SetClickCommand(DependencyObject d, ICommand? value) =>
        d.SetValue(ClickCommandProperty, value);

    /// Optionaler Hover-Handler: Wird beim WECHSEL der gehoverten
    /// Komponente mit dem <see cref="Visual3D"/> der neuen Komponente
    /// ausgefuehrt — oder mit <c>null</c> wenn der Cursor das Modell
    /// verlaesst. Feuert NICHT auf jedem MouseMove ueber derselben
    /// Komponente. Im AssemblyDetailVm bindet das auf
    /// <c>UpdateHoverByVisualCommand</c> — fuellt die Hover-Karte mit
    /// CompId, Description und gemappten ToolComp.Val*-Werten.
    public static readonly DependencyProperty HoverCommandProperty =
        DependencyProperty.RegisterAttached(
            "HoverCommand",
            typeof(ICommand),
            typeof(HoverHighlightBehavior),
            new PropertyMetadata(null));

    public static ICommand? GetHoverCommand(DependencyObject d) =>
        (ICommand?)d.GetValue(HoverCommandProperty);

    public static void SetHoverCommand(DependencyObject d, ICommand? value) =>
        d.SetValue(HoverCommandProperty, value);

    /// Pro-Viewport-State: aktuell hervorgehobene Komponente plus die Liste
    /// der zugefuegten Emissive-Layer fuer das Cleanup.
    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached(
            "State",
            typeof(HoverState),
            typeof(HoverHighlightBehavior),
            new PropertyMetadata(null));

    /// Pro-Viewport-State: Mouse-Down-Position, fuer die Click-vs-Drag-
    /// Unterscheidung. Wert ist null wenn aktuell kein Down-Event offen ist.
    private static readonly DependencyProperty MouseDownPosProperty =
        DependencyProperty.RegisterAttached(
            "MouseDownPos",
            typeof(Point?),
            typeof(HoverHighlightBehavior),
            new PropertyMetadata(null));

    /// Pro-Viewport-State: aktuell selektierter Body. Persistent ueber
    /// Maus-Events hinweg — Linksklick auf Body setzt, Linksklick ins
    /// Leere clear't, Rechtsklick auf einen Body uebernimmt ihn als
    /// Selektion (damit der Color-Editor direkt funktioniert auch wenn
    /// vorher kein Linksklick erfolgte). Solange ein Body selektiert
    /// ist, sind seine Mesh-Edges in CAD-Selektions-Blau gehighlightet
    /// (via <see cref="Visual3DHelpers.ApplySelectionHighlight"/>).
    private static readonly DependencyProperty SelectedBodyProperty =
        DependencyProperty.RegisterAttached(
            "SelectedBody",
            typeof(Visual3D),
            typeof(HoverHighlightBehavior),
            new PropertyMetadata(null));

    public static Visual3D? GetSelectedBody(DependencyObject d) =>
        (Visual3D?)d.GetValue(SelectedBodyProperty);

    /// Selektion setzen + Highlight pflegen. Klar't das alte Highlight
    /// und appliciert das neue. Bei <c>null</c> wird die Selektion
    /// vollstaendig aufgeraeumt.
    private static void UpdateSelectedBody(HelixViewport3D vp, Visual3D? body)
    {
        var old = (Visual3D?)vp.GetValue(SelectedBodyProperty);
        if (ReferenceEquals(old, body)) return;
        if (old != null) Visual3DHelpers.ClearSelectionHighlight(old);
        if (body != null) Visual3DHelpers.ApplySelectionHighlight(body);
        vp.SetValue(SelectedBodyProperty, body);
    }

    private sealed class HoverState
    {
        public ModelVisual3D? Component;
        public readonly List<(MaterialGroup Group, EmissiveMaterial Em)> Added = new();
    }

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not HelixViewport3D vp) return;

        // Idempotent: alte Handler runter, alten Hover-State aufraeumen,
        // dann neu binden falls eingeschaltet. Preview-Phase fuer Down/Up
        // damit wir vor Helix' CameraController dran sind und den Down-
        // Punkt mitbekommen — den Drag selber ueberlassen wir Helix.
        vp.MouseMove -= OnMouseMove;
        vp.MouseLeave -= OnMouseLeave;
        vp.PreviewMouseLeftButtonDown -= OnPreviewMouseLeftButtonDown;
        vp.PreviewMouseLeftButtonUp -= OnPreviewMouseLeftButtonUp;
        vp.PreviewMouseRightButtonDown -= OnPreviewMouseRightButtonDown;
        bool hadHover = (vp.GetValue(StateProperty) as HoverState)?.Component != null;
        ClearHover(vp);
        if (hadHover) NotifyHoverCommand(vp, null);
        vp.ClearValue(MouseDownPosProperty);
        UpdateSelectedBody(vp, null);

        if (e.NewValue is true)
        {
            vp.MouseMove += OnMouseMove;
            vp.MouseLeave += OnMouseLeave;
            vp.PreviewMouseLeftButtonDown += OnPreviewMouseLeftButtonDown;
            vp.PreviewMouseLeftButtonUp += OnPreviewMouseLeftButtonUp;
            vp.PreviewMouseRightButtonDown += OnPreviewMouseRightButtonDown;
        }
    }

    /// Right-Click vor dem ContextMenu-Open: Body unter dem Cursor finden
    /// und (wenn getroffen) als Selektion uebernehmen. Damit klappt das
    /// "Farbe..."-MenuItem auch wenn der User direkt rechts auf einen
    /// Body klickt ohne vorher links zu klicken — Solidworks-aehnliche
    /// Auto-Selection. Klick auf leeren Bereich laesst die bisherige
    /// Selektion unangetastet (nicht jeden Right-Click-Pan zerstoeren).
    /// Helix-CameraController-Right-Drag (Pan) bleibt unberuehrt — wir
    /// lesen nur die Position und propagieren den Event durch.
    private static void OnPreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not HelixViewport3D vp) return;
        var pt = e.GetPosition(vp.Viewport);
        var body = HitTestBody(vp.Viewport, pt);
        if (body != null) UpdateSelectedBody(vp, body);
    }

    private static Visual3D? HitTestBody(Viewport3D viewport, Point pt)
    {
        Visual3D? body = null;
        VisualTreeHelper.HitTest(
            viewport,
            filterCallback: null,
            resultCallback: r =>
            {
                if (r is RayMeshGeometry3DHitTestResult mr)
                {
                    body = WalkUpToBody(mr.VisualHit);
                    if (body != null) return HitTestResultBehavior.Stop;
                }
                return HitTestResultBehavior.Continue;
            },
            hitTestParameters: new PointHitTestParameters(pt));
        return body;
    }

    private static Visual3D? WalkUpToBody(DependencyObject? d)
    {
        for (var cur = d; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is Visual3D v && Visual3DHelpers.GetIsBody(v))
                return v;
        }
        return null;
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (sender is not HelixViewport3D vp) return;
        vp.SetValue(MouseDownPosProperty, e.GetPosition(vp.Viewport));
    }

    private static void OnPreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (sender is not HelixViewport3D vp) return;
        var down = vp.GetValue(MouseDownPosProperty) as Point?;
        vp.ClearValue(MouseDownPosProperty);
        if (down is null) return;

        var up = e.GetPosition(vp.Viewport);
        var dx = up.X - down.Value.X;
        var dy = up.Y - down.Value.Y;
        if (dx * dx + dy * dy > ClickPixelThreshold * ClickPixelThreshold) return;

        // Body-Selektion: persistentes Highlight auf den Body unter dem
        // Cursor. Klick ins Leere clear't die Selektion. Wirkt parallel
        // zum Component-ClickCommand — beide Mechanismen sind unabhaengig.
        var body = HitTestBody(vp.Viewport, up);
        UpdateSelectedBody(vp, body);

        var cmd = GetClickCommand(vp);
        if (cmd is null) return;

        var component = HitTestComponent(vp.Viewport, up);
        if (component != null && cmd.CanExecute(component))
            cmd.Execute(component);
    }

    private static void OnMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not HelixViewport3D vp) return;

        var pt = e.GetPosition(vp.Viewport);
        var component = HitTestComponent(vp.Viewport, pt);

        var state = vp.GetValue(StateProperty) as HoverState;
        if (state?.Component == component) return; // unchanged

        ClearHover(vp);
        if (component != null) ApplyHover(vp, component);
        NotifyHoverCommand(vp, component);
    }

    private static void OnMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not HelixViewport3D vp) return;
        bool hadHover = (vp.GetValue(StateProperty) as HoverState)?.Component != null;
        ClearHover(vp);
        if (hadHover) NotifyHoverCommand(vp, null);
    }

    private static void NotifyHoverCommand(HelixViewport3D vp, ModelVisual3D? component)
    {
        var cmd = GetHoverCommand(vp);
        if (cmd != null && cmd.CanExecute(component)) cmd.Execute(component);
    }

    private static ModelVisual3D? HitTestComponent(Viewport3D viewport, Point pt)
    {
        ModelVisual3D? component = null;
        VisualTreeHelper.HitTest(
            viewport,
            filterCallback: null,
            resultCallback: r =>
            {
                if (r is RayMeshGeometry3DHitTestResult mr)
                {
                    component = WalkUpToBodyRoot(mr.VisualHit);
                    if (component != null) return HitTestResultBehavior.Stop;
                }
                return HitTestResultBehavior.Continue;
            },
            hitTestParameters: new PointHitTestParameters(pt));
        return component;
    }

    private static ModelVisual3D? WalkUpToBodyRoot(DependencyObject? d)
    {
        for (var cur = d; cur != null; cur = VisualTreeHelper.GetParent(cur))
        {
            if (cur is ModelVisual3D mv && Visual3DHelpers.GetIsBodyRoot(mv))
                return mv;
        }
        return null;
    }

    private static void ApplyHover(HelixViewport3D vp, ModelVisual3D component)
    {
        var state = new HoverState { Component = component };
        AddEmissiveRecursive(component, state.Added);
        vp.SetValue(StateProperty, state);
    }

    private static void AddEmissiveRecursive(Visual3D v, List<(MaterialGroup, EmissiveMaterial)> added)
    {
        if (v is not ModelVisual3D mv) return;

        // Mesh-Edges (LinesVisual3D mit IsMeshEdge=true) ueberspringen:
        // Helix MeshElement3D rebuildet sein Material bei Color-Updates und
        // wuerde unseren Emissive-Layer ueberschreiben. Body-Glow reicht
        // optisch.
        if (!Visual3DHelpers.GetIsMeshEdge(mv) && mv.Content is GeometryModel3D gm)
        {
            AddEmissiveTo(gm, added, frontFace: true);
            AddEmissiveTo(gm, added, frontFace: false);
        }
        foreach (var child in mv.Children) AddEmissiveRecursive(child, added);
    }

    private static void AddEmissiveTo(GeometryModel3D gm,
                                      List<(MaterialGroup, EmissiveMaterial)> added,
                                      bool frontFace)
    {
        var src = frontFace ? gm.Material : gm.BackMaterial;
        if (src == null) return;

        MaterialGroup group;
        if (src is MaterialGroup mg)
        {
            group = mg;
        }
        else
        {
            // Source-Material in eine frische Gruppe wrappen, damit der
            // Hover-Glow als saubere Layer addiert/entfernt werden kann
            // ohne das Original zu mutieren.
            group = new MaterialGroup();
            group.Children.Add(src);
            if (frontFace) gm.Material = group;
            else gm.BackMaterial = group;
        }

        var em = new EmissiveMaterial(new SolidColorBrush(HighlightColor));
        group.Children.Add(em);
        added.Add((group, em));
    }

    private static void ClearHover(HelixViewport3D vp)
    {
        if (vp.GetValue(StateProperty) is not HoverState state) return;
        foreach (var (group, em) in state.Added)
        {
            // No-op-safe wenn em zwischenzeitlich aus der Group flog
            // (z.B. nach Item-Reload, der die ganze MaterialGroup detached).
            group.Children.Remove(em);
        }
        vp.ClearValue(StateProperty);
    }
}
