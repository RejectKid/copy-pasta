using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Velopack;
using Velopack.Sources;

namespace CopyPasta;

public partial class MainWindow
{
    private const string RepositoryUrl = "https://github.com/RejectKid/copy-pasta";
    private const string LatestReleaseApi = "https://api.github.com/repos/RejectKid/copy-pasta/releases/latest";

    private static readonly string? BuildVersion = typeof(MainWindow).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
    private static readonly HttpClient ReleaseClient = new() { Timeout = TimeSpan.FromSeconds(10) };

    private async void UpdateButton_Click(object? sender, RoutedEventArgs e)
    {
        await CheckForUpdatesAsync(manual: true);
    }

    private async Task CheckForUpdatesAsync(bool manual)
    {
        if (!UpdateButton.IsEnabled)
        {
            return;
        }

        UpdateButton.IsEnabled = false;
        UpdateButton.Content = "Checking for updates…";
        try
        {
            var updates = new UpdateManager(new GithubSource(RepositoryUrl, null, prerelease: false));
            if (updates.IsInstalled)
            {
                var update = await updates.CheckForUpdatesAsync();
                if (!_closed && update is not null)
                {
                    var version = update.TargetFullRelease.Version;
                    if (await ConfirmUpdateAsync($"Copy Pasta v{version} is available. Install it and restart now?", "Install and restart") && !_closed)
                    {
                        await InstallUpdateAsync(updates, update);
                    }

                    return;
                }
            }
            else
            {
                var release = await FindZipUpdateAsync();
                if (!_closed && release is { } zipUpdate)
                {
                    var action = zipUpdate.IsZip ? "Download ZIP" : "View release";
                    var message = zipUpdate.IsZip
                        ? $"Copy Pasta {zipUpdate.Tag} is available. Download the new ZIP and extract it before launching the new version."
                        : $"Copy Pasta {zipUpdate.Tag} is available. Open the GitHub release to see the available packages?";
                    if (await ConfirmUpdateAsync(message, action) && !_closed && !await Launcher.LaunchUriAsync(zipUpdate.Url))
                    {
                        SetStatus("Could not open the update link. Try again.");
                    }

                    return;
                }
            }

            if (manual && !_closed)
            {
                SetStatus("Copy Pasta is up to date.");
            }
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Update check failed: {ex.Message}");
            if (manual && !_closed)
            {
                SetStatus("Could not check for updates. Try again.");
            }
        }
        finally
        {
            if (!_closed)
            {
                UpdateButton.Content = "Check for updates";
                UpdateButton.IsEnabled = true;
            }
        }
    }

    private async Task InstallUpdateAsync(UpdateManager updates, UpdateInfo update)
    {
        if (_isTyping)
        {
            SetStatus("Finish or stop typing before installing the update.");
            return;
        }

        _installingUpdate = true;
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
        }
    }

    private Task<bool> ConfirmUpdateAsync(string message, string action)
    {
        var laterButton = new Button { Content = "Later", IsCancel = true };
        var updateButton = new Button { Content = action };
        var dialog = new Window
        {
            Title = "Update available",
            Width = 400,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(20),
                Spacing = 16,
                Children =
                {
                    new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        HorizontalAlignment = HorizontalAlignment.Right,
                        Spacing = 8,
                        Children = { laterButton, updateButton },
                    },
                },
            },
        };
        laterButton.Click += (_, _) => dialog.Close(false);
        updateButton.Click += (_, _) => dialog.Close(true);
        return dialog.ShowDialog<bool>(this);
    }

    private static async Task<(string Tag, Uri Url, bool IsZip)?> FindZipUpdateAsync()
    {
        var version = SemanticVersion.Parse(BuildVersion ?? "0.0.0");
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestReleaseApi);
        request.Headers.UserAgent.ParseAdd("CopyPasta");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");

        using var response = await ReleaseClient.SendAsync(request);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        using var release = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var tag = release.RootElement.GetProperty("tag_name").GetString() ?? string.Empty;
        if (!tag.StartsWith('v') || !SemanticVersion.TryParse(tag[1..], out var latest) || latest.IsPrerelease)
        {
            throw new InvalidOperationException("The latest release has an invalid version tag.");
        }

        if (latest <= version)
        {
            return null;
        }

        var assetName = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 when OperatingSystem.IsWindows() => "CopyPasta-win-x64.zip",
            Architecture.X64 when OperatingSystem.IsLinux() => "CopyPasta-linux-x64.zip",
            Architecture.X64 when OperatingSystem.IsMacOS() => "CopyPasta-osx-x64.zip",
            Architecture.Arm64 when OperatingSystem.IsMacOS() => "CopyPasta-osx-arm64.zip",
            _ => null,
        };
        var tagPath = Uri.EscapeDataString(tag);
        if (assetName is not null && release.RootElement.GetProperty("assets").EnumerateArray().Any(asset =>
            asset.GetProperty("name").GetString() == assetName && asset.GetProperty("state").GetString() == "uploaded"))
        {
            return (tag, new Uri($"{RepositoryUrl}/releases/download/{tagPath}/{assetName}"), true);
        }

        return (tag, new Uri($"{RepositoryUrl}/releases/tag/{tagPath}"), false);
    }
}
