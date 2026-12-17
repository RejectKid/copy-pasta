# Copy Pasta

Copy Pasta is a small Avalonia desktop utility for saving selected text and images to a local history without using the system clipboard. It reads text selections through native platform services and types saved text back into the active app one character at a time.

The app is intentionally hotkey-driven and does not auto-capture.

## Features

- App-local history for text and images, capped at 50 entries
- No clipboard dependency for capture or typing
- Character-by-character output through simulated keyboard input
- Optional text styling metadata capture when the source app exposes it through UI Automation
- Persistent history under the current user's application data folder

## Platform Support

| Platform | UI | Global hotkeys | Selection capture | Text output |
| --- | --- | --- | --- | --- |
| Windows | Supported | Supported | Supported through UI Automation and native edit controls | Supported through `SendInput` |
| macOS | Supported | Supported through a keyboard event tap | Supported through Accessibility selected text | Supported through Core Graphics keyboard events |
| Linux | Supported on X11 | Supported through XGrabKey | Supported through the X11 PRIMARY selection | Supported through XTest keyboard events |

Linux support currently targets X11. Wayland does not expose a general global hotkey, selected-text, or synthetic-keyboard API that this app can use without desktop-environment-specific portals or extensions.

## Install and update

Download the Windows x64 setup executable or the Linux x64 AppImage from [GitHub Releases](https://github.com/RejectKid/copy-pasta/releases). On Linux, mark the AppImage executable and run it from a directory you can write to. These packages include the .NET runtime.

Copy Pasta checks for a new stable release at startup. You can also select **Check for updates**. When one is available, select **Install and restart** to apply it. History is stored in your application data directory and carries over when you switch from a ZIP build.

ZIP builds are available for manual updates on Windows, Linux, and macOS. The in-app updater works with the Windows installer and Linux AppImage.

## Hotkeys

- `Ctrl+Alt+C`: capture the current selection
- `Ctrl+Alt+V`: type the selected history item
- `Ctrl+Alt+X`: stop typing

Copy Pasta does not auto-capture. Text capture runs when you press `Ctrl+Alt+C`.

## Images

Drag an image file into Copy Pasta or choose **Add image → Import image file**. Copy Pasta keeps the original file bytes, including the original resolution and format. Apps that offer only bitmap data on a drop can still add an image as PNG.

Use **Add image → Capture screen region** on Windows, then drag to select an area of the monitor containing Copy Pasta. Press `Esc` to cancel. Screen captures are saved as PNG.

Select an image entry to preview it, then drag the preview into an app that accepts image or file drops. Copy Pasta uses native drag-and-drop for both directions without touching the system clipboard. The text hotkeys still work on text entries.

## Notes

- Selection capture depends on the target app exposing selected text through the host OS accessibility or selection APIs. Some apps, games, terminals, remote desktops, elevated/admin windows, and sandboxed apps may not expose it.
- The clipboard is not used for capture or typing.
- Rich text capture is limited to styling metadata exposed by the platform. To capture an image, use the separate image tools.
- macOS requires Accessibility permission. It may also require Input Monitoring permission depending on OS version and security settings.
- Linux requires X11 plus `libX11` and `libXtst`. Text output currently supports common ASCII characters.
- App icon: [Spaghetti icon](https://www.flaticon.com/free-icon/spaghetti_4465494) by Freepik from Flaticon. Free for personal and commercial use with attribution.

## Code Layout

- `Core`: shared history models and platform service contracts
- `UI`: Avalonia app and main window
- `Platforms/Windows`: Windows UI Automation, Win32 hotkey, and `SendInput` services
- `Platforms/MacOS`: Accessibility and Core Graphics services
- `Platforms/Linux`: X11 and XTest services
- `Platforms/Unsupported`: fallback services for unsupported desktop environments

## Requirements

- Windows, macOS, or Linux
- .NET SDK 10 or later

## Build and Run

```powershell
dotnet build .\CopyPasta.slnx
dotnet run --project .\CopyPasta.csproj -f net10.0-windows
```

## Publish

```powershell
dotnet publish .\CopyPasta.csproj -c Release -f net10.0-windows -r win-x64 --self-contained false
dotnet publish .\CopyPasta.csproj -c Release -f net10.0 -r linux-x64 --self-contained false
dotnet publish .\CopyPasta.csproj -c Release -f net10.0 -r osx-arm64 --self-contained false
```

Published apps will be under `bin\Release\<target-framework>\<runtime>\publish`.
