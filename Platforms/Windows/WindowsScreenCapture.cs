using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using DrawingBitmap = System.Drawing.Bitmap;
using DrawingGraphics = System.Drawing.Graphics;
using DrawingRectangle = System.Drawing.Rectangle;
using DrawingSize = System.Drawing.Size;
using DrawingImageLockMode = System.Drawing.Imaging.ImageLockMode;
using DrawingPixelFormat = System.Drawing.Imaging.PixelFormat;

namespace CopyPasta;

internal static class WindowsScreenCapture
{
    public static async Task<Bitmap?> CaptureAsync(Window owner)
    {
        var screen = owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary
            ?? throw new InvalidOperationException("No display is available.");
        var bounds = screen.Bounds;

        owner.Hide();
        try
        {
            // Give the desktop compositor time to uncover the windows beneath Copy Pasta.
            await Task.Delay(120);
            using var screenshot = new DrawingBitmap(bounds.Width, bounds.Height, DrawingPixelFormat.Format32bppRgb);
            using (var graphics = DrawingGraphics.FromImage(screenshot))
            {
                graphics.CopyFromScreen(bounds.X, bounds.Y, 0, 0, new DrawingSize(bounds.Width, bounds.Height));
            }

            using var preview = ToAvaloniaBitmap(screenshot);
            var picker = new RegionPicker(preview, screen);
            var region = await picker.PickAsync();
            if (region is null)
            {
                return null;
            }

            using var cropped = screenshot.Clone(region.Value, DrawingPixelFormat.Format32bppRgb);
            return ToAvaloniaBitmap(cropped);
        }
        finally
        {
            owner.Show();
            owner.Activate();
        }
    }

    private static Bitmap ToAvaloniaBitmap(DrawingBitmap bitmap)
    {
        var rect = new DrawingRectangle(0, 0, bitmap.Width, bitmap.Height);
        var data = bitmap.LockBits(rect, DrawingImageLockMode.ReadOnly, DrawingPixelFormat.Format32bppRgb);
        try
        {
            return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Opaque, data.Scan0,
                new PixelSize(bitmap.Width, bitmap.Height), new Vector(96, 96), data.Stride);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }

    private sealed class RegionPicker : Window
    {
        private readonly Bitmap _screenshot;
        private readonly Canvas _surface;
        private readonly Border _selection;
        private readonly TaskCompletionSource<DrawingRectangle?> _result =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
        private IPointer? _pointer;
        private Point _start;

        public RegionPicker(Bitmap screenshot, Screen screen)
        {
            _screenshot = screenshot;
            Position = screen.Bounds.Position;
            Width = screen.Bounds.Width / screen.Scaling;
            Height = screen.Bounds.Height / screen.Scaling;
            WindowDecorations = WindowDecorations.None;
            CanResize = false;
            ShowInTaskbar = false;
            Topmost = true;
            Cursor = new Cursor(StandardCursorType.Cross);
            Background = new ImageBrush(screenshot) { Stretch = Stretch.Fill };

            _selection = new Border
            {
                BorderBrush = Brushes.White,
                BorderThickness = new Thickness(2),
                Background = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                IsHitTestVisible = false,
                IsVisible = false
            };
            _surface = new Canvas
            {
                Background = new SolidColorBrush(Color.FromArgb(80, 0, 0, 0)),
                Children = { _selection }
            };
            var hint = new TextBlock
            {
                Text = "Drag to capture a region · Esc to cancel",
                Foreground = Brushes.White
            };
            Content = new Panel
            {
                Children =
                {
                    _surface,
                    new Border
                    {
                        HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
                        Margin = new Thickness(12),
                        Padding = new Thickness(12, 8),
                        CornerRadius = new CornerRadius(6),
                        Background = Brushes.Black,
                        Child = hint,
                        IsHitTestVisible = false
                    }
                }
            };

            _surface.PointerPressed += BeginSelection;
            _surface.PointerMoved += UpdateSelection;
            _surface.PointerReleased += CompleteSelection;
            _surface.PointerCaptureLost += (_, _) =>
            {
                _pointer = null;
                _selection.IsVisible = false;
            };
            KeyDown += (_, e) =>
            {
                if (e.Key == Key.Escape)
                {
                    Close();
                }
            };
            Closed += (_, _) => _result.TrySetResult(null);
        }

        public Task<DrawingRectangle?> PickAsync()
        {
            Show();
            Activate();
            return _result.Task;
        }

        private void BeginSelection(object? sender, PointerPressedEventArgs e)
        {
            if (_pointer is not null || !e.GetCurrentPoint(_surface).Properties.IsLeftButtonPressed)
            {
                return;
            }

            _pointer = e.Pointer;
            _start = e.GetPosition(_surface);
            e.Pointer.Capture(_surface);
            UpdateSelection(sender, e);
        }

        private void UpdateSelection(object? sender, PointerEventArgs e)
        {
            if (e.Pointer != _pointer)
            {
                return;
            }

            var rect = SelectionRect(e);
            Canvas.SetLeft(_selection, rect.X);
            Canvas.SetTop(_selection, rect.Y);
            _selection.Width = rect.Width;
            _selection.Height = rect.Height;
            _selection.IsVisible = true;
        }

        private void CompleteSelection(object? sender, PointerReleasedEventArgs e)
        {
            if (e.Pointer != _pointer)
            {
                return;
            }

            var rect = SelectionRect(e);
            e.Pointer.Capture(null);
            if (rect.Width < 1 || rect.Height < 1)
            {
                return;
            }

            var scaleX = _screenshot.PixelSize.Width / _surface.Bounds.Width;
            var scaleY = _screenshot.PixelSize.Height / _surface.Bounds.Height;
            _result.TrySetResult(DrawingRectangle.FromLTRB(
                (int)Math.Floor(rect.X * scaleX),
                (int)Math.Floor(rect.Y * scaleY),
                Math.Min((int)Math.Ceiling(rect.Right * scaleX), _screenshot.PixelSize.Width),
                Math.Min((int)Math.Ceiling(rect.Bottom * scaleY), _screenshot.PixelSize.Height)));
            Close();
        }

        private Rect SelectionRect(PointerEventArgs e)
        {
            var end = e.GetPosition(_surface);
            var clampedEnd = new Point(
                Math.Clamp(end.X, 0, _surface.Bounds.Width),
                Math.Clamp(end.Y, 0, _surface.Bounds.Height));
            return new Rect(_start, clampedEnd).Normalize();
        }
    }
}
