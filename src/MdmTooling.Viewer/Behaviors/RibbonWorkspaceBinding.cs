using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Fluent;

namespace MdmTooling.Viewer.Behaviors;

/// Attached behavior: keeps a Fluent Ribbon's <see cref="Ribbon.SelectedTabItem"/>
/// in sync with a string workspace token (TwoWay).
///
/// Each <see cref="RibbonTabItem"/> declares its workspace key via the
/// <c>TabKey</c> attached property. When the bound <c>Workspace</c> changes,
/// the matching tab is selected (deferred to <see cref="DispatcherPriority.ApplicationIdle"/>
/// so any Visibility bindings have a chance to apply first). When the user
/// clicks a tab, its <c>TabKey</c> is pushed back into <c>Workspace</c>.
///
/// XAML:
///     &lt;Fluent:Ribbon b:RibbonWorkspaceBinding.Workspace="{Binding CurrentWorkspace, Mode=TwoWay}"&gt;
///         &lt;Fluent:RibbonTabItem b:RibbonWorkspaceBinding.TabKey="browser" .../&gt;
///         &lt;Fluent:RibbonTabItem b:RibbonWorkspaceBinding.TabKey="cam" .../&gt;
///         ...
public static class RibbonWorkspaceBinding
{
    public static readonly DependencyProperty WorkspaceProperty =
        DependencyProperty.RegisterAttached(
            "Workspace",
            typeof(string),
            typeof(RibbonWorkspaceBinding),
            new FrameworkPropertyMetadata(
                null,
                FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
                OnWorkspaceChanged));

    public static string? GetWorkspace(DependencyObject d) =>
        (string?)d.GetValue(WorkspaceProperty);

    public static void SetWorkspace(DependencyObject d, string? value) =>
        d.SetValue(WorkspaceProperty, value);

    public static readonly DependencyProperty TabKeyProperty =
        DependencyProperty.RegisterAttached(
            "TabKey",
            typeof(string),
            typeof(RibbonWorkspaceBinding),
            new PropertyMetadata(null));

    public static string? GetTabKey(DependencyObject d) =>
        (string?)d.GetValue(TabKeyProperty);

    public static void SetTabKey(DependencyObject d, string? value) =>
        d.SetValue(TabKeyProperty, value);

    /// One-time wiring marker: a Ribbon's SelectedTabChanged handler is
    /// attached exactly once when WorkspaceProperty is first set.
    private static readonly DependencyProperty IsWiredProperty =
        DependencyProperty.RegisterAttached(
            "IsWired",
            typeof(bool),
            typeof(RibbonWorkspaceBinding),
            new PropertyMetadata(false));

    /// Re-entry guard. Prevents a feedback loop:
    /// VM → Workspace setter → Ribbon.SelectedTabItem assignment → SelectedTabChanged → VM.
    private static bool _suppress;

    private static void OnWorkspaceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Ribbon ribbon) return;

        EnsureWired(ribbon);

        if (_suppress) return;
        ApplyWorkspaceToRibbon(ribbon, e.NewValue as string);
    }

    private static void EnsureWired(Ribbon ribbon)
    {
        if ((bool)ribbon.GetValue(IsWiredProperty)) return;
        ribbon.SetValue(IsWiredProperty, true);

        ribbon.SelectedTabChanged += OnRibbonSelectedTabChanged;

        if (!ribbon.IsLoaded)
        {
            RoutedEventHandler? loadedHandler = null;
            loadedHandler = (s, _) =>
            {
                ribbon.Loaded -= loadedHandler!;
                ApplyWorkspaceToRibbon(ribbon, GetWorkspace(ribbon));
            };
            ribbon.Loaded += loadedHandler;
        }
    }

    private static void OnRibbonSelectedTabChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppress) return;
        if (sender is not Ribbon ribbon) return;
        if (e.AddedItems.Count == 0) return;
        if (e.AddedItems[0] is not DependencyObject tab) return;

        var key = GetTabKey(tab);
        if (string.IsNullOrEmpty(key)) return;

        _suppress = true;
        try { SetWorkspace(ribbon, key); }
        finally { _suppress = false; }
    }

    private static void ApplyWorkspaceToRibbon(Ribbon ribbon, string? workspace)
    {
        if (string.IsNullOrEmpty(workspace)) return;

        // Defer to ApplicationIdle so Visibility/IsEnabled bindings on the
        // tab items have a chance to propagate before we try to select.
        // Without this the Ribbon may refuse the selection (or render the
        // group area empty) because the target tab is still collapsed.
        ribbon.Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (var t in ribbon.Tabs)
            {
                if (t is not DependencyObject d) continue;
                if (GetTabKey(d) != workspace) continue;
                if (t.Visibility != Visibility.Visible) return;

                if (ReferenceEquals(ribbon.SelectedTabItem, t)) return;

                _suppress = true;
                try { ribbon.SelectedTabItem = t; }
                finally { _suppress = false; }
                return;
            }
        }), DispatcherPriority.ApplicationIdle);
    }
}
