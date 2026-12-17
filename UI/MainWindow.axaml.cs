using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Velopack;
using Velopack.Sources;

namespace CopyPasta;

public partial class MainWindow : Window
{
    private const int DefaultTypingDelayMs = 12;

    private readonly HistoryStore _historyStore = new();
    private readonly ObservableCollection<HistoryEntry> _history = [];
    private readonly IGlobalHotkeyService _hotkeys = PlatformServices.CreateHotkeyService();
    private readonly ISelectionCaptureService _selectionCapture = PlatformServices.CreateSelectionCaptureService();
    private readonly ITextOutputService _textOutput = PlatformServices.CreateTextOutputService();

    private bool _isTyping;
    private CancellationTokenSource? _typingCancellation;
    private UpdateManager? _updates;
    private UpdateInfo? _availableUpdate;
    private bool _installingUpdate;
    private bool _closed;

    public MainWindow()
    {
        InitializeComponent();
        DragDrop.AddDragOverHandler(this, Images_DragOver);
        DragDrop.AddDropHandler(this, Images_Drop);

        HistoryList.ItemsSource = _history;
#if WINDOWS
        CaptureImageMenuItem.IsVisible = true;
#endif
        LoadHistory();

        Opened += MainWindow_Opened;
        Closed += MainWindow_Closed;
    }

    private void MainWindow_Opened(object? sender, EventArgs e)
    {
        _hotkeys.HotkeyPressed += Hotkeys_HotkeyPressed;

        if (!_hotkeys.Register(this, out var error))
        {
            SetStatus(error ?? "Global hotkeys are not available on this platform.");
        }

        _ = CheckForUpdatesOnStartupAsync();
    }

    private void MainWindow_Closed(object? sender, EventArgs e)
    {
        _closed = true;
        StopTyping();
        ClearImagePreview();
        _hotkeys.HotkeyPressed -= Hotkeys_HotkeyPressed;
        _hotkeys.Dispose();
    }

    private async Task CheckForUpdatesOnStartupAsync()
    {
        try
        {
            var updates = new UpdateManager(new GithubSource("https://github.com/RejectKid/copy-pasta", null, prerelease: false));
            if (!updates.IsInstalled)
            {
                return;
            }

            _updates = updates;
            UpdateButton.IsVisible = true;
            await CheckForUpdatesAsync(updates, showResult: false);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Startup update check failed: {ex.Message}");
        }
    }

    private async void UpdateButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_updates is not { } updates || !UpdateButton.IsEnabled)
        {
            return;
        }

        if (_availableUpdate is not { } update)
        {
            await CheckForUpdatesAsync(updates, showResult: true);
            return;
        }

        if (_isTyping)
        {
            SetStatus("Finish or stop typing before installing the update.");
            return;
        }

        _installingUpdate = true;
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Downloading update…";
        try
        {
            await updates.DownloadUpdatesAsync(update);
            if (!_closed)
            {
                updates.WaitExitThenApplyUpdates(update.TargetFullRelease);
                Close();
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Update installation failed: {ex.Message}");
            if (!_closed)
            {
                SetStatus("Could not install the update. Try again.");
            }
        }
        finally
        {
            _installingUpdate = false;
            RestoreUpdateButton();
        }
    }

    private async Task CheckForUpdatesAsync(UpdateManager updates, bool showResult)
    {
        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking for updates…";
        try
        {
            _availableUpdate = await updates.CheckForUpdatesAsync();
            if (showResult && !_closed && _availableUpdate is null)
            {
                SetStatus("Copy Pasta is up to date.");
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Update check failed: {ex.Message}");
            if (showResult && !_closed)
            {
                SetStatus("Could not check for updates. Try again.");
            }
        }
        finally
        {
            RestoreUpdateButton();
        }
    }

    private void RestoreUpdateButton()
    {
        if (!_closed)
        {
            UpdateButton.Content = _availableUpdate is { } update
                ? $"Install {update.TargetFullRelease.Version} and restart"
                : "Check for updates";
            UpdateButton.IsEnabled = true;
        }
    }

    private void Hotkeys_HotkeyPressed(object? sender, CopyPastaHotkey hotkey)
    {
        switch (hotkey)
        {
            case CopyPastaHotkey.Capture:
                CaptureTextSelection();
                break;
            case CopyPastaHotkey.Type:
                _ = TypeSelectedAsync();
                break;
            case CopyPastaHotkey.Stop:
                StopTyping();
                break;
        }
    }

    private void RemoveButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        RemoveSelected();
    }

    private void ClearButton_Click(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        ClearHistory();
    }

    private void HistoryList_SelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ShowSelectedPreview();
    }

    private void LoadHistory()
    {
        foreach (var entry in _historyStore.Load())
        {
            _history.Add(entry);
        }

        if (_history.Count > 0)
        {
            HistoryList.SelectedIndex = 0;
        }
        else
        {
            ShowSelectedPreview();
        }
    }

    private void CaptureTextSelection()
    {
        var result = _selectionCapture.TryCapture(out var error);
        if (result is null)
        {
            SetStatus(error ?? "No supported selection found.");
            return;
        }

        AddOrPromoteHistoryEntry(
            new HistoryEntry
            {
                Text = result.Text,
                Style = result.Style,
                CapturedAt = DateTimeOffset.Now
            },
            result.Source,
            "Captured");
    }

    private bool AddOrPromoteHistoryEntry(HistoryEntry newEntry, string source, string action)
    {
        if (!newEntry.HasContent)
        {
            SetStatus("Selection was empty.");
            return false;
        }

        var existing = _history.FirstOrDefault(entry => HasSameContent(entry, newEntry));
        var next = _history
            .Where(entry => entry != existing)
            .Prepend(newEntry)
            .Take(HistoryStore.MaxItems)
            .ToArray();
        if (!SaveHistory(next, 0))
        {
            return false;
        }
        SetStatus($"{action} {DescribeEntry(newEntry)} from {source}.");
        return true;
    }

    private async Task TypeSelectedAsync()
    {
        if (_isTyping || _installingUpdate)
        {
            return;
        }

        var entry = SelectedEntry();
        if (entry is null)
        {
            SetStatus("No history item selected.");
            return;
        }

        if (entry.IsImage)
        {
            SetStatus("Drag the image preview into an app that accepts image drops.");
            return;
        }

        _typingCancellation = new CancellationTokenSource();
        _isTyping = true;

        try
        {
            SetStatus("Release Ctrl+Alt+V to continue.");
            await _textOutput.WaitForTypeHotkeyReleaseAsync(_typingCancellation.Token);

            var lastProgress = 0;
            var progress = new Progress<int>(count =>
            {
                if (count - lastProgress >= 25 || count == entry.Text.Length)
                {
                    lastProgress = count;
                    SetStatus($"Typing {count:N0}/{entry.Text.Length:N0} characters...");
                }
            });

            await _textOutput.TypeTextAsync(entry.Text, DefaultTypingDelayMs, _typingCancellation.Token, progress);
            SetStatus($"Typed {entry.Text.Length:N0} characters.");
        }
        catch (OperationCanceledException)
        {
            SetStatus("Typing stopped.");
        }
        catch (Exception ex)
        {
            SetStatus($"Typing failed: {ex.Message}");
        }
        finally
        {
            _typingCancellation?.Dispose();
            _typingCancellation = null;
            _isTyping = false;
        }
    }

    private void StopTyping()
    {
        _typingCancellation?.Cancel();
    }

    private void RemoveSelected()
    {
        var index = HistoryList.SelectedIndex;
        if (index < 0 || index >= _history.Count)
        {
            return;
        }

        var next = _history.Where((_, entryIndex) => entryIndex != index).ToArray();
        if (SaveHistory(next, Math.Min(index, next.Length - 1)))
        {
            SetStatus("Removed history item.");
        }
    }

    private void ClearHistory()
    {
        if (_history.Count == 0)
        {
            return;
        }

        if (SaveHistory([], -1))
        {
            SetStatus("History cleared.");
        }
    }

    private bool SaveHistory(IReadOnlyList<HistoryEntry> entries, int selectedIndex)
    {
        try
        {
            _historyStore.Save(entries);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            SetStatus($"Could not save history: {error.Message}");
            return false;
        }

        var retainedIds = entries.Select(entry => entry.ImageId).ToHashSet();
        var removedImages = _history
            .Where(entry => entry.IsImage && !retainedIds.Contains(entry.ImageId))
            .ToArray();

        _history.Clear();
        foreach (var entry in entries)
        {
            _history.Add(entry);
        }

        HistoryList.SelectedIndex = selectedIndex;
        foreach (var entry in removedImages)
        {
            if (entry.ImageId is Guid id && id != _draggingImageId)
            {
                _historyStore.DeleteImage(id, entry.ImageExtension);
            }
        }
        return true;
    }

    private void ShowSelectedPreview()
    {
        var entry = SelectedEntry();
        ClearImagePreview();
        if (entry?.ImageId is Guid imageId)
        {
            ShowImagePreview(imageId, entry.ImageExtension);
            return;
        }

        PreviewHeading.Text = "Selected text";
        PreviewText.IsVisible = true;
        if (entry is null)
        {
            PreviewText.Text = string.Empty;
            DetailsText.Text = "0 characters";
            return;
        }

        PreviewText.Text = entry.Text;
        ApplyPreviewStyle(entry.Style);

        var styleDetails = FormatStyleDetails(entry.Style);
        DetailsText.Text = $"{entry.Text.Length:N0} characters captured {entry.CapturedAt.LocalDateTime:g}{styleDetails}";
    }

    private HistoryEntry? SelectedEntry()
    {
        return HistoryList.SelectedItem as HistoryEntry;
    }

    private static string DescribeEntry(HistoryEntry entry)
    {
        return entry.IsImage ? "image" : $"{entry.Text.Length:N0} character {(entry.HasStyle ? "rich text" : "text")} item";
    }

    private static bool HasSameContent(HistoryEntry left, HistoryEntry right)
    {
        return !left.IsImage && !right.IsImage &&
            left.Text == right.Text &&
            StyleValue(left.Style?.FontName) == StyleValue(right.Style?.FontName) &&
            left.Style?.FontSize == right.Style?.FontSize &&
            left.Style?.FontWeight == right.Style?.FontWeight &&
            left.Style?.IsItalic == right.Style?.IsItalic &&
            left.Style?.ForegroundColor == right.Style?.ForegroundColor &&
            left.Style?.BackgroundColor == right.Style?.BackgroundColor;
    }

    private static string StyleValue(string? value) => value ?? string.Empty;

    private void ApplyPreviewStyle(TextStyleSnapshot? style)
    {
        PreviewText.FontFamily = new FontFamily("Consolas");
        PreviewText.FontSize = 13;
        PreviewText.FontWeight = FontWeight.Normal;
        PreviewText.FontStyle = FontStyle.Normal;

        if (style is null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(style.FontName))
        {
            PreviewText.FontFamily = new FontFamily(style.FontName);
        }

        if (style.FontSize is > 0)
        {
            PreviewText.FontSize = style.FontSize.Value;
        }

        if (style.FontWeight.HasValue)
        {
            PreviewText.FontWeight = style.FontWeight.Value >= 700 ? FontWeight.Bold : FontWeight.Normal;
        }

        if (style.IsItalic.HasValue)
        {
            PreviewText.FontStyle = style.IsItalic.Value ? FontStyle.Italic : FontStyle.Normal;
        }
    }

    private static string FormatStyleDetails(TextStyleSnapshot? style)
    {
        if (style is null)
        {
            return string.Empty;
        }

        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(style.FontName))
        {
            parts.Add(style.FontName);
        }

        if (style.FontSize is > 0)
        {
            parts.Add($"{style.FontSize.Value:N0} pt");
        }

        if (style.FontWeight is >= 700)
        {
            parts.Add("bold");
        }

        if (style.IsItalic == true)
        {
            parts.Add("italic");
        }

        return parts.Count == 0 ? string.Empty : $" | {string.Join(", ", parts)}";
    }

    private void SetStatus(string text)
    {
        StatusText.Text = text;
    }
}
