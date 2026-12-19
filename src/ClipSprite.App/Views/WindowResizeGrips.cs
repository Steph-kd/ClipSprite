using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace ClipSprite.App.Views;

/// <summary>
/// Adds crisp, borderless 8-direction resize grips (4 edges + 4 corners) onto
/// a layered transparent rounded window (<c>AllowsTransparency="True"</c>)
/// using screen-space cursor deltas anchored at drag start, so shrinking AND
/// enlarging work smoothly at any DPI without Thumb coordinate drift.
/// </summary>
internal static class WindowResizeGrips
{
    private const double EdgeThickness = 8;
    private const double CornerSize = 16;

    private static readonly Brush HitBrush = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));

    static WindowResizeGrips() => HitBrush.Freeze();

    /// <summary>
    /// Populates <paramref name="host"/> with 8 invisible hit-testable resize
    /// thumbs aligned precisely to the visible window border inset by
    /// <paramref name="frameMargin"/>.
    /// </summary>
    public static void Install(Window window, Grid host, Thickness frameMargin)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(host);

        var inset = new Thickness(
            Math.Max(0, frameMargin.Left - 2),
            Math.Max(0, frameMargin.Top - 2),
            Math.Max(0, frameMargin.Right - 2),
            Math.Max(0, frameMargin.Bottom - 2));

        var layer = new Grid
        {
            Margin = inset,
            IsHitTestVisible = true,
        };
        Panel.SetZIndex(layer, 1000);

        AddThumb(layer, window, HorizontalAlignment.Stretch, VerticalAlignment.Top, double.NaN, EdgeThickness, Cursors.SizeNS, ResizeEdge.Top);
        AddThumb(layer, window, HorizontalAlignment.Stretch, VerticalAlignment.Bottom, double.NaN, EdgeThickness, Cursors.SizeNS, ResizeEdge.Bottom);
        AddThumb(layer, window, HorizontalAlignment.Left, VerticalAlignment.Stretch, EdgeThickness, double.NaN, Cursors.SizeWE, ResizeEdge.Left);
        AddThumb(layer, window, HorizontalAlignment.Right, VerticalAlignment.Stretch, EdgeThickness, double.NaN, Cursors.SizeWE, ResizeEdge.Right);

        AddThumb(layer, window, HorizontalAlignment.Left, VerticalAlignment.Top, CornerSize, CornerSize, Cursors.SizeNWSE, ResizeEdge.Left | ResizeEdge.Top);
        AddThumb(layer, window, HorizontalAlignment.Right, VerticalAlignment.Top, CornerSize, CornerSize, Cursors.SizeNESW, ResizeEdge.Right | ResizeEdge.Top);
        AddThumb(layer, window, HorizontalAlignment.Left, VerticalAlignment.Bottom, CornerSize, CornerSize, Cursors.SizeNESW, ResizeEdge.Left | ResizeEdge.Bottom);
        AddThumb(layer, window, HorizontalAlignment.Right, VerticalAlignment.Bottom, CornerSize, CornerSize, Cursors.SizeNWSE, ResizeEdge.Right | ResizeEdge.Bottom);

        host.Children.Add(layer);
    }

    [Flags]
    private enum ResizeEdge
    {
        Left = 1,
        Right = 2,
        Top = 4,
        Bottom = 8,
    }

    private sealed class DragState
    {
        public NativePoint StartCursor;
        public double StartLeft;
        public double StartTop;
        public double StartWidth;
        public double StartHeight;
        public double ScaleX = 1.0;
        public double ScaleY = 1.0;
    }

    private static void AddThumb(
        Grid layer,
        Window window,
        HorizontalAlignment hAlign,
        VerticalAlignment vAlign,
        double width,
        double height,
        Cursor cursor,
        ResizeEdge edge)
    {
        var thumb = new Thumb
        {
            HorizontalAlignment = hAlign,
            VerticalAlignment = vAlign,
            Cursor = cursor,
            Background = HitBrush,
            BorderThickness = new Thickness(0),
            Focusable = false,
            Template = BuildEmptyTemplate(),
        };

        if (!double.IsNaN(width))
        {
            thumb.Width = width;
        }

        if (!double.IsNaN(height))
        {
            thumb.Height = height;
        }

        DragState? state = null;

        thumb.DragStarted += (_, _) =>
        {
            if (!GetCursorPos(out var pt))
            {
                state = null;
                return;
            }

            var dpi = VisualTreeHelper.GetDpi(window);
            state = new DragState
            {
                StartCursor = pt,
                StartLeft = window.Left,
                StartTop = window.Top,
                StartWidth = window.ActualWidth,
                StartHeight = window.ActualHeight,
                ScaleX = dpi.DpiScaleX <= 0 ? 1.0 : dpi.DpiScaleX,
                ScaleY = dpi.DpiScaleY <= 0 ? 1.0 : dpi.DpiScaleY,
            };
        };

        thumb.DragDelta += (_, _) =>
        {
            if (state is null || !GetCursorPos(out var now))
            {
                return;
            }

            var dx = (now.X - state.StartCursor.X) / state.ScaleX;
            var dy = (now.Y - state.StartCursor.Y) / state.ScaleY;
            ApplyResize(window, edge, state, dx, dy);
        };

        thumb.DragCompleted += (_, _) => state = null;

        layer.Children.Add(thumb);
    }

    private static ControlTemplate BuildEmptyTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.BackgroundProperty, HitBrush);
        return new ControlTemplate(typeof(Thumb)) { VisualTree = border };
    }

    private static void ApplyResize(Window window, ResizeEdge edge, DragState state, double dx, double dy)
    {
        var minW = Math.Max(200, window.MinWidth);
        var minH = Math.Max(160, window.MinHeight);
        var maxW = double.IsInfinity(window.MaxWidth) ? double.MaxValue : window.MaxWidth;
        var maxH = double.IsInfinity(window.MaxHeight) ? double.MaxValue : window.MaxHeight;

        if (edge.HasFlag(ResizeEdge.Right))
        {
            window.Width = Math.Clamp(state.StartWidth + dx, minW, maxW);
        }
        else if (edge.HasFlag(ResizeEdge.Left))
        {
            var nextW = Math.Clamp(state.StartWidth - dx, minW, maxW);
            var right = state.StartLeft + state.StartWidth;
            window.Left = right - nextW;
            window.Width = nextW;
        }

        if (edge.HasFlag(ResizeEdge.Bottom))
        {
            window.Height = Math.Clamp(state.StartHeight + dy, minH, maxH);
        }
        else if (edge.HasFlag(ResizeEdge.Top))
        {
            var nextH = Math.Clamp(state.StartHeight - dy, minH, maxH);
            var bottom = state.StartTop + state.StartHeight;
            window.Top = bottom - nextH;
            window.Height = nextH;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint lpPoint);
}
