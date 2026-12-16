using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace WacUI.Themes;

/// <summary>
/// Press anywhere on a slider and keep the button down to drag, as on macOS and Windows 11: the
/// value jumps to the pointer, then the thumb follows it. (A WPF slider with
/// IsMoveToPointEnabled only jumps; the drag needs a press on the thumb itself.)
/// </summary>
public static class SliderDrag
{
    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(SliderDrag), new PropertyMetadata(false, OnIsEnabledChanged));

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    private static readonly MouseButtonEventHandler Handler = OnPreviewMouseLeftButtonDown;

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not Slider slider)
        {
            return;
        }

        slider.RemoveHandler(UIElement.PreviewMouseLeftButtonDownEvent, Handler);
        if ((bool)e.NewValue)
        {
            // handledEventsToo: with IsMoveToPointEnabled, the slider itself handles the press on its
            // track first (it moves the value there and marks the event handled).
            slider.AddHandler(UIElement.PreviewMouseLeftButtonDownEvent, Handler, handledEventsToo: true);
        }
    }

    private static void OnPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var slider = (Slider)sender;
        // A press on the thumb itself already drags. (IsMouseOver is still the state before the
        // press: the slider has not laid the thumb out at its new place yet.)
        if (slider.Template?.FindName("PART_Track", slider) is not Track { Thumb: { } thumb } track || thumb.IsMouseOver || thumb.IsDragging)
        {
            return;
        }

        slider.Value = track.ValueFromPoint(e.GetPosition(track));
        // Put the thumb under the pointer, then hand it the press: it captures the mouse and drags.
        thumb.UpdateLayout();
        thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent,
            Source = thumb,
        });
        e.Handled = true;
    }
}
