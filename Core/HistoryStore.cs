using System.Diagnostics;
using System.Text.Json;
using System.IO;
using Avalonia.Media.Imaging;
using SkiaSharp;

namespace CopyPasta;

internal sealed class HistoryStore(string? directory = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true
    };

    public const int MaxItems = 50;

    private readonly string _directory = directory ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CopyPasta");

    public string FilePath => Path.Combine(_directory, "history.json");

    public IReadOnlyList<HistoryEntry> Load()
    {
        if (!File.Exists(FilePath))
        {
            return [];
        }

        try
        {
            var json = File.ReadAllText(FilePath);
            var entries = JsonSerializer.Deserialize<List<HistoryEntry>>(json, JsonOptions) ?? [];
            return entries
                .Where(entry => entry.HasContent)
                .OrderByDescending(entry => entry.CapturedAt)
                .Take(MaxItems)
                .ToList();
        }
        catch
        {
            return [];
        }
    }

    public void Save(IEnumerable<HistoryEntry> entries)
    {
        Directory.CreateDirectory(_directory);
        var pendingPath = Path.Combine(_directory, $"history-{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = File.Create(pendingPath))
            {
                JsonSerializer.Serialize(stream, entries.Take(MaxItems).ToArray(), JsonOptions);
            }

            File.Move(pendingPath, FilePath, overwrite: true);
        }
        finally
        {
            TryDelete(pendingPath);
        }
    }

    public string ImagePath(Guid id, string? extension = null)
    {
        var safeExtension = extension is { Length: >= 2 and <= 8 } &&
            extension[0] == '.' && extension.Skip(1).All(char.IsAsciiLetterOrDigit)
            ? extension
            : ".png";
        return Path.Combine(_directory, "images", $"Copy-Pasta-{id:N}{safeExtension}");
    }

    public Guid SaveImage(Bitmap bitmap)
    {
        var id = Guid.NewGuid();
        var path = ImagePath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try
        {
            bitmap.Save(path);
            return id;
        }
        catch
        {
            TryDelete(path);
            throw;
        }
    }

    public async Task<HistoryEntry> SaveOriginalImageAsync(Stream source, string name)
    {
        var id = Guid.NewGuid();
        var pendingPath = ImagePath(id, ".tmp");
        Directory.CreateDirectory(Path.GetDirectoryName(pendingPath)!);
        try
        {
            await using (var destination = File.Create(pendingPath))
            {
                await source.CopyToAsync(destination);
            }

            var extension = ReadImageExtension(pendingPath);
            // Check that Avalonia can decode the file before it becomes a history entry.
            new Bitmap(pendingPath).Dispose();
            File.Move(pendingPath, ImagePath(id, extension));

            return new HistoryEntry { ImageId = id, ImageName = name, ImageExtension = extension };
        }
        finally
        {
            TryDelete(pendingPath);
        }
    }

    private static string ReadImageExtension(string path)
    {
        using var codec = SKCodec.Create(path);
        return codec?.EncodedFormat switch
        {
            SKEncodedImageFormat.Png => ".png",
            SKEncodedImageFormat.Jpeg => ".jpg",
            SKEncodedImageFormat.Webp => ".webp",
            SKEncodedImageFormat.Gif => ".gif",
            SKEncodedImageFormat.Bmp => ".bmp",
            SKEncodedImageFormat.Ico => ".ico",
            SKEncodedImageFormat.Heif => ".heic",
            SKEncodedImageFormat.Avif => ".avif",
            SKEncodedImageFormat.Jpegxl => ".jxl",
            _ => throw new InvalidDataException("This file is not a supported raster image.")
        };
    }

    public void DeleteImage(Guid id, string? extension = null) => TryDelete(ImagePath(id, extension));

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Could not remove a history file: {error.Message}");
        }
    }
}
