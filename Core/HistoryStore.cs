using System.Diagnostics;
using System.Text.Json;
using System.IO;
using Avalonia.Media.Imaging;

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

    public string ImagePath(Guid id) => Path.Combine(_directory, "images", $"Copy-Pasta-{id:N}.png");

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

    public void DeleteImage(Guid id) => TryDelete(ImagePath(id));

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
