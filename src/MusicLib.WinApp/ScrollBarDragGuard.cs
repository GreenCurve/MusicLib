using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace MusicLib.WinApp;

/// <summary>
/// Keeps a ListView's vertical scrollbar expanded for as long as its thumb is being dragged, so the
/// (short) collapse countdown from App.xaml only starts once the user lets go. Without this, the stock
/// ScrollBar starts collapsing mid-drag whenever the pointer wanders off the bar sideways.
/// </summary>
internal sealed class ScrollBarDragGuard
{
    private readonly FrameworkElement _host;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private ScrollBar? _bar;

    public static void Attach(FrameworkElement host) => _ = new ScrollBarDragGuard(host);

    private ScrollBarDragGuard(FrameworkElement host)
    {
        _host = host;
        _timer.Tick += (_, _) => VisualStateManager.GoToState(_bar, "Expanded", true);
        host.LayoutUpdated += OnLayoutUpdated;   // the template parts may not exist yet; retry until found
    }

    private void OnLayoutUpdated(object? sender, object e)
    {
        if (!TryHook()) return;
        _host.LayoutUpdated -= OnLayoutUpdated;
    }

    private bool TryHook()
    {
        var bar = Descendants<ScrollBar>(_host).FirstOrDefault(b => b.Orientation == Orientation.Vertical);
        if (bar is null) return false;

        bar.ApplyTemplate();
        var thumb = Descendants<Thumb>(bar).FirstOrDefault(t => t.Name == "VerticalThumb");
        if (thumb is null) return false;

        thumb.DragStarted += (_, _) => _timer.Start();
        thumb.DragCompleted += (_, _) => _timer.Stop();   // native logic then collapses with the normal delay
        thumb.Unloaded += (_, _) => _timer.Stop();
        _bar = bar;
        return true;
    }

    private static IEnumerable<T> Descendants<T>(DependencyObject root) where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match) yield return match;
            foreach (var nested in Descendants<T>(child)) yield return nested;
        }
    }
}