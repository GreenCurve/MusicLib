using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace MusicLib.WinApp;

/// <summary>
/// Gives a stock WinUI <see cref="Slider"/> VLC-style pointer behaviour:
/// pressing anywhere on the bar jumps the thumb there immediately and keeps dragging from that
/// point, and the drag keeps tracking even when the pointer leaves the control.
///
/// The stock Slider only reacts to the thumb or to a click that it then treats as a separate
/// gesture, and it marks its pointer events as handled, so ordinary XAML PointerPressed handlers
/// never see them. That is why the old code could not tell when the user was dragging and the
/// progress timer kept fighting the thumb. Here we listen with handledEventsToo and take pointer
/// capture, which also makes the built-in thumb drag stop so the two don't fight each other.
/// </summary>
internal sealed class JumpDragSlider
{
    // Half of the default WinUI thumb width: the thumb centre travels between these insets.
    private const double ThumbInset = 9;

    private readonly Slider _slider;
    private readonly bool _roundToStep;

    /// <summary>True from press until release/cancel.</summary>
    public bool IsDragging { get; private set; }

    /// <summary>Raised on press and on every move while dragging, with the new slider value.</summary>
    public event Action<double>? Dragged;

    /// <summary>Raised once when the drag ends, with the final slider value.</summary>
    public event Action<double>? Released;

    public JumpDragSlider(Slider slider, bool roundToStep = false)
    {
        _slider = slider;
        _roundToStep = roundToStep;
        slider.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        slider.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        slider.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        slider.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler(OnCaptureLost), true);
    }

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(_slider).Properties.IsLeftButtonPressed) return;
        if (!_slider.CapturePointer(e.Pointer)) return;

        IsDragging = true;
        Apply(e);
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!IsDragging) return;
        Apply(e);
        e.Handled = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!IsDragging) return;
        _slider.ReleasePointerCapture(e.Pointer);   // raises PointerCaptureLost -> Finish()
        e.Handled = true;
    }

    private void OnCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        // The built-in thumb also loses its capture when we take it over; that event bubbles up
        // here too and must not end our drag.
        if (!ReferenceEquals(e.OriginalSource, _slider)) return;
        Finish();
    }

    private void Finish()
    {
        if (!IsDragging) return;
        IsDragging = false;
        Released?.Invoke(_slider.Value);
    }

    private void Apply(PointerRoutedEventArgs e)
    {
        var x = e.GetCurrentPoint(_slider).Position.X;
        var span = _slider.ActualWidth - 2 * ThumbInset;
        if (span <= 0) return;

        var fraction = Math.Clamp((x - ThumbInset) / span, 0, 1);
        var value = _slider.Minimum + fraction * (_slider.Maximum - _slider.Minimum);
        if (_roundToStep && _slider.StepFrequency > 0)
            value = Math.Round(value / _slider.StepFrequency) * _slider.StepFrequency;

        _slider.Value = Math.Clamp(value, _slider.Minimum, _slider.Maximum);
        Dragged?.Invoke(_slider.Value);
    }
}
