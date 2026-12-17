using Avalonia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;

namespace CopyPasta;

public partial class MainWindow
{
    private Bitmap? _previewBitmap;
    private PointerPressedEventArgs? _imagePress;
    private Point _imagePressPosition;
    private Guid? _draggingImageId;
    private bool _addingImage;

    private void CaptureImageMenuItem_Click(object? sender, RoutedEventArgs e)
    {
#if WINDOWS
        _ = CaptureImageAsync();
#endif
    }

#if WINDOWS
    private async Task CaptureImageAsync()
    {
        if (_addingImage)
        {
            return;
        }

        _addingImage = true;
        try
        {
            using var bitmap = await WindowsScreenCapture.CaptureAsync(this);
            if (bitmap is not null && !_closed)
            {
                AddImage(bitmap, "Screen capture", "the screen", "Captured");
            }
        }
        catch (Exception error)
        {
            SetStatus($"Could not capture the screen: {error.Message}");
        }
        finally
        {
            _addingImage = false;
        }
    }
#endif

    private async void ImportImageMenuItem_Click(object? sender, RoutedEventArgs e)
    {
        if (_addingImage)
        {
            return;
        }

        _addingImage = true;
        try
        {
            var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = "Import image",
                FileTypeFilter = [FilePickerFileTypes.ImageAll]
            });
            using var file = files.FirstOrDefault();
            if (file is null || _closed)
            {
                return;
            }

            await using var stream = await file.OpenReadAsync();
            using var bitmap = new Bitmap(stream);
            if (!_closed)
            {
                AddImage(bitmap, file.Name, "a file", "Imported");
            }
        }
        catch (Exception error)
        {
            SetStatus($"Could not import the image: {error.Message}");
        }
        finally
        {
            _addingImage = false;
        }
    }

    private void AddImage(Bitmap bitmap, string name, string source, string action)
    {
        var id = _historyStore.SaveImage(bitmap);
        if (!AddOrPromoteHistoryEntry(new HistoryEntry { ImageId = id, ImageName = name }, source, action))
        {
            _historyStore.DeleteImage(id);
        }
    }

    private void ShowImagePreview(Guid id)
    {
        PreviewHeading.Text = "Selected image";
        PreviewText.IsVisible = false;
        try
        {
            _previewBitmap = new Bitmap(_historyStore.ImagePath(id));
            PreviewImage.Source = _previewBitmap;
            ImagePreview.IsVisible = true;
            var size = _previewBitmap.PixelSize;
            DetailsText.Text = $"{size.Width:N0} × {size.Height:N0} px · Drag the preview into another app.";
        }
        catch (Exception error)
        {
            DetailsText.Text = $"Could not open the saved image: {error.Message}";
        }
    }

    private void ClearImagePreview()
    {
        ImagePreview.IsVisible = false;
        PreviewImage.Source = null;
        _previewBitmap?.Dispose();
        _previewBitmap = null;
        _imagePress = null;
    }

    private void PreviewImage_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_draggingImageId.HasValue || !e.GetCurrentPoint(PreviewImage).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _imagePress = e;
        _imagePressPosition = e.GetPosition(PreviewImage);
        e.Pointer.Capture(PreviewImage);
        e.Handled = true;
    }

    private async void PreviewImage_PointerMoved(object? sender, PointerEventArgs e)
    {
        var offset = e.GetPosition(PreviewImage) - _imagePressPosition;
        if (_imagePress is not { } press || press.Pointer != e.Pointer ||
            SelectedEntry()?.ImageId is not Guid id ||
            Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) < 4)
        {
            return;
        }

        _imagePress = null;
        e.Pointer.Capture(null);
        _draggingImageId = id;
        try
        {
            var path = _historyStore.ImagePath(id);
            using var file = await StorageProvider.TryGetFileFromPathAsync(path);
            using var bitmap = new Bitmap(path);
            var item = new DataTransferItem();
            item.SetBitmap(bitmap);
            if (file is not null)
            {
                item.SetFile(file);
            }

            var data = new DataTransfer();
            data.Add(item);
            await DragDrop.DoDragDropAsync(press, data, DragDropEffects.Copy);
        }
        catch (Exception error)
        {
            SetStatus($"Could not drag the image: {error.Message}");
        }
        finally
        {
            _draggingImageId = null;
            if (!_history.Any(entry => entry.ImageId == id))
            {
                _historyStore.DeleteImage(id);
            }
        }
    }

    private void PreviewImage_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_imagePress?.Pointer == e.Pointer)
        {
            _imagePress = null;
            e.Pointer.Capture(null);
        }
    }

    private void PreviewImage_PointerCaptureLost(object? sender, PointerCaptureLostEventArgs e)
    {
        _imagePress = null;
    }
}
