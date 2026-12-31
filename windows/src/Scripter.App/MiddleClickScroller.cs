using Microsoft.UI.Dispatching;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace Scripter.App;

/// <summary>Scrolling with the mouse wheel pressed, as elsewhere in Windows: the distance from where it was pressed sets
/// the speed. Held and dragged, it stops at the release. A short click keeps it going until the next click.</summary>
internal sealed class MiddleClickScroller
{
    /// <summary>A pointer closer than this to the mark does not scroll.</summary>
    private const double DeadZone = 10;
    /// <summary>Pixels a second, for each pixel away from the mark.</summary>
    private const double Speed = 7;
    private const double MaxSpeed = 5000;
    /// <summary>A press and release in less time than this, without moving, is a click.</summary>
    private static readonly TimeSpan ClickTime = TimeSpan.FromMilliseconds(300);

    private readonly FrameworkElement surface;
    private readonly Func<ScrollViewer?> scroller;
    private readonly Border mark;
    private readonly TranslateTransform markPlace = new();
    private readonly DispatcherQueueTimer timer;
    private Point anchor, pointer;
    private DateTime pressedAt, lastTick;
    private bool active, sticky, moved;
    private double offsetX, offsetY;

    public MiddleClickScroller(FrameworkElement surface, Panel overlay, Func<ScrollViewer?> scroller)
    {
        this.surface = surface;
        this.scroller = scroller;
        mark = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(15),
            BorderThickness = new Thickness(1),
            Background = (Brush)Application.Current.Resources["AcrylicInAppFillColorDefaultBrush"],
            BorderBrush = (Brush)Application.Current.Resources["SurfaceStrokeColorFlyoutBrush"],
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
            RenderTransform = markPlace,
            Child = new FontIcon { Glyph = "", FontSize = 14, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform { Angle = 90 } },
        };
        Canvas.SetZIndex(mark, 100);
        overlay.Children.Add(mark);

        timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(16);
        timer.Tick += (_, _) => Tick();

        surface.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(OnPressed), true);
        surface.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(OnReleased), true);
        surface.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(OnMoved), true);
        surface.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => { if (active && !surfaceHasCapture) Stop(); }), true);
    }

    private bool surfaceHasCapture;

    public bool IsActive => active;

    private void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        var point = e.GetCurrentPoint(surface);
        if (active)
        {
            // Any button ends a scroll that was going on by itself.
            if (sticky)
            {
                Stop();
                e.Handled = true;
            }
            return;
        }
        if (!point.Properties.IsMiddleButtonPressed || e.Pointer.PointerDeviceType != PointerDeviceType.Mouse) return;
        var view = scroller();
        if (view == null || (view.ScrollableHeight <= 0 && view.ScrollableWidth <= 0)) return;
        active = true;
        sticky = false;
        moved = false;
        anchor = pointer = point.Position;
        pressedAt = lastTick = DateTime.UtcNow;
        offsetX = view.HorizontalOffset;
        offsetY = view.VerticalOffset;
        markPlace.X = anchor.X - mark.Width / 2;
        markPlace.Y = anchor.Y - mark.Height / 2;
        mark.Visibility = Visibility.Visible;
        surfaceHasCapture = surface.CapturePointer(e.Pointer);
        timer.Start();
        e.Handled = true;
    }

    private void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!active) return;
        pointer = e.GetCurrentPoint(surface).Position;
        if (Math.Abs(pointer.X - anchor.X) > DeadZone || Math.Abs(pointer.Y - anchor.Y) > DeadZone) moved = true;
    }

    private void OnReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!active || e.GetCurrentPoint(surface).Properties.IsMiddleButtonPressed) return;
        if (!sticky && !moved && DateTime.UtcNow - pressedAt < ClickTime)
        {
            sticky = true;
            return;
        }
        Stop();
    }

    private void Tick()
    {
        var view = scroller();
        if (view == null)
        {
            Stop();
            return;
        }
        var now = DateTime.UtcNow;
        double seconds = (now - lastTick).TotalSeconds;
        lastTick = now;
        offsetX = Math.Clamp(offsetX + Step(pointer.X - anchor.X) * seconds, 0, view.ScrollableWidth);
        offsetY = Math.Clamp(offsetY + Step(pointer.Y - anchor.Y) * seconds, 0, view.ScrollableHeight);
        view.ChangeView(offsetX, offsetY, null, true);
    }

    private static double Step(double distance)
    {
        double beyond = Math.Abs(distance) - DeadZone;
        return beyond <= 0 ? 0 : Math.Sign(distance) * Math.Min(beyond * Speed, MaxSpeed);
    }

    private void Stop()
    {
        active = false;
        sticky = false;
        surfaceHasCapture = false;
        timer.Stop();
        mark.Visibility = Visibility.Collapsed;
        surface.ReleasePointerCaptures();
    }
}
