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

            await ImportImageFileAsync(file);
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

    private void Images_DragOver(object? sender, DragEventArgs e)
    {
        if (_addingImage || _draggingImageId.HasValue ||
            (!e.DataTransfer.Contains(DataFormat.File) && !e.DataTransfer.Contains(DataFormat.Bitmap)))
        {
            e.DragEffects = DragDropEffects.None;
        }
        else
        {
            e.DragEffects &= DragDropEffects.Copy;
        }

        e.Handled = true;
    }

    private async void Images_Drop(object? sender, DragEventArgs e)
    {
        Images_DragOver(sender, e);
        if (e.DragEffects == DragDropEffects.None)
        {
            return;
        }

        _addingImage = true;
        IStorageItem[] items = [];
        try
        {
            items = e.DataTransfer.TryGetFiles() ?? [];
            var files = items.OfType<IStorageFile>().ToArray();
            if (files.Length > 0)
            {
                await ImportDroppedFilesAsync(files);
            }
            else
            {
                using var bitmap = e.DataTransfer.TryGetBitmap();
                if (bitmap is null)
                {
                    e.DragEffects = DragDropEffects.None;
                    SetStatus("Drop a supported image file or bitmap.");
                }
                else if (!AddImage(bitmap, "Dropped image", "a drop", "Imported"))
                {
                    e.DragEffects = DragDropEffects.None;
                }
            }
        }
        catch (Exception error)
        {
            e.DragEffects = DragDropEffects.None;
            SetStatus($"Could not import the drop: {error.Message}");
        }
        finally
        {
            foreach (var item in items)
            {
                item.Dispose();
            }

            _addingImage = false;
        }
    }

    private async Task ImportDroppedFilesAsync(IReadOnlyList<IStorageFile> files)
    {
        var imported = 0;
        foreach (var file in files)
        {
            if (_closed)
            {
                return;
            }

            try
            {
                if (await ImportImageFileAsync(file))
                {
                    imported++;
                }
            }
            catch (Exception error) when (files.Count > 1)
            {
                System.Diagnostics.Trace.TraceWarning($"Could not import {file.Name}: {error.Message}");
            }
        }

        if (files.Count > 1)
        {
            SetStatus($"Imported {imported} of {files.Count} dropped files.");
        }
    }

    private async Task<bool> ImportImageFileAsync(IStorageFile file)
    {
        await using var stream = await file.OpenReadAsync();
        var entry = await _historyStore.SaveOriginalImageAsync(stream, file.Name);
        return AddSavedImage(entry, "a file", "Imported");
    }

    private bool AddImage(Bitmap bitmap, string name, string source, string action)
    {
        var id = _historyStore.SaveImage(bitmap);
        return AddSavedImage(new HistoryEntry { ImageId = id, ImageName = name }, source, action);
    }

    private bool AddSavedImage(HistoryEntry entry, string source, string action)
    {
        if (!_closed && AddOrPromoteHistoryEntry(entry, source, action))
        {
            return true;
        }

        if (entry.ImageId is Guid id)
        {
            _historyStore.DeleteImage(id, entry.ImageExtension);
        }
        return false;
    }

    private void ShowImagePreview(Guid id, string? extension)
    {
        PreviewHeading.Text = "Selected image";
        PreviewText.IsVisible = false;
        try
        {
            _previewBitmap = new Bitmap(_historyStore.ImagePath(id, extension));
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
            SelectedEntry() is not { ImageId: Guid id } entry ||
            Math.Max(Math.Abs(offset.X), Math.Abs(offset.Y)) < 4)
        {
            return;
        }

        _imagePress = null;
        e.Pointer.Capture(null);
        _draggingImageId = id;
        try
        {
            var path = _historyStore.ImagePath(id, entry.ImageExtension);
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
                _historyStore.DeleteImage(id, entry.ImageExtension);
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
