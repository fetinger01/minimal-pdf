# Minimal PDF

A PDF viewer for Windows where the window is the page.

There is no title bar, toolbar, menu, scrollbar or settings screen. The only frame is the one Windows draws around every window: on Windows 11 a thin border, rounded corners and a shadow. You zoom with Ctrl and the wheel and turn pages with the arrow keys. Pages are drawn by the PDF engine built into Windows at the exact pixel size of your screen, so text stays sharp at any zoom. Where ClearType is on, edges are smoothed by the red, green and blue stripes of each pixel, as the type in Windows is.

Minimal PDF is free and open source under the MIT license. Website: [minimalsoftware.org/pdf](https://minimalsoftware.org/pdf).

## Install

Minimal PDF is made for Windows 11, on x64 and Arm64 PCs. Every change is installed, opened and uninstalled on both by an automated test; the Arm64 build has not been used by hand yet. It should also run on Windows 10 version 2004 or later, but that has not been tested, and neither has a taskbar that hides itself. On a second display, at another scaling and turned upside down, the drawing and maximizing have been tested and nothing else. It needs the Microsoft .NET Desktop Runtime 10; the installer adds it for you.

**Installer.** Download `MinimalPdf-Setup-x64.exe` from [Releases](https://github.com/fetinger01/minimal-pdf/releases/latest), or `MinimalPdf-Setup-arm64.exe` on an Arm PC such as a Snapdragon laptop. It installs for your user account without admin rights and adds Minimal PDF to the Start menu and to *Open with* for PDF files. If the .NET Desktop Runtime 10 is missing, it downloads Microsoft's installer for it and runs it, and Windows asks for administrator approval for that one step, because Microsoft installs the runtime for all users. Uninstall Minimal PDF from Settings → Apps; the runtime stays.

**Portable.** Download `MinimalPdf-portable-x64.zip` or `MinimalPdf-portable-arm64.zip`, unzip it anywhere and run `MinimalPdf.exe`. Install the runtime first with `winget install Microsoft.DotNet.DesktopRuntime.10` or from [dotnet.microsoft.com](https://dotnet.microsoft.com/download/dotnet/10.0); without it, `MinimalPdf.exe` shows Microsoft's prompt to download it.

**Package managers.** winget, Scoop and Chocolatey packages follow the first release.

Every release lists SHA-256 hashes in `SHA256SUMS.txt`. Early releases are not code-signed yet, so you are warned twice, by your browser and then by Windows. If your browser holds the download back as uncommon, choose **Keep**; in Edge, open the download's menu, then **Keep**, **Show more** and **Keep anyway**. Windows SmartScreen then shows "Windows protected your PC" the first time you run the file: choose **More info**, then **Run anyway**. If Smart App Control is on (Windows Security → App & browser control), Windows blocks unsigned apps and offers no way past it; Minimal PDF will run there once releases are signed.

**Make it your default PDF app.** Windows lets only you change the default. Right-click a PDF, choose **Open with** → **Choose another app**, pick **Minimal PDF** and select **Always**. With the installer version you can also go to Settings → Apps → Default apps → Minimal PDF. After a first install the window opens with a card in its top left corner that shows these steps: click it, or press `Enter`, and Windows opens that page. The card leaves when you open a PDF, press `Esc` or make the choice, and nothing is stored to remember it.

## Controls

| To | Do this |
|---|---|
| Open a PDF | Drag it onto the window, press `Ctrl+O`, or use *Open with* in File Explorer |
| Zoom | `Ctrl` + mouse wheel or a touchpad pinch, which zooms around the pointer; `Ctrl` + `+` or `Ctrl` + `-` |
| Fit the width | `Ctrl+0`; every file opens this way |
| Actual size | `Ctrl+1` |
| Scroll | Mouse wheel, or drag the paper; `Up`, `Down`, `Page Up`, `Page Down`, `Space`, `Shift+Space`; `Backspace` scrolls up |
| Scroll sideways | `Shift` + wheel, a sideways swipe on a touchpad or a tilt wheel; `Left` and `Right` when zoomed in past the width |
| Next or previous page | `Right` or `Left` when the page fits the width |
| First or last page | `Home` or `End`, with or without `Ctrl` |
| Move the window | Drag the grey area around and between the pages, or hold `Ctrl` and drag anywhere, while the window is not maximized; `Alt+Space`, then `M` |
| Resize | Drag any edge or corner |
| Maximize or restore | Double-click anywhere, or press `F11`; `Win+Up` and `Win+Down` |
| Minimize | `Win+Down` when not maximized, `Alt+Space` then `N`, or the taskbar button |
| Snap | `Win+Left`, `Win+Right`, `Win+Z` on Windows 11, or drag to a screen edge |
| Close | `Esc`, `Ctrl+W` or `Alt+F4`. `Esc` restores a maximized window first |
| Window menu | `Alt+Space` |

The only things drawn on top of the page are a small badge in the bottom-right corner, which shows the page number or the zoom level, and a thin mark along the right edge that shows where you are while you scroll. Both fade out after about a second. The pointer turns into a hand while you drag the page.

## What it doesn't do

- No search.
- No highlights or text copy yet (coming in 1.1).
- No notes, drawing, forms, signatures or editing.
- No printing.
- No clickable links. Contents entries and web links in a PDF are drawn but do nothing.
- No outline, bookmarks, thumbnails or tabs. Opening a file replaces the one on screen; start Minimal PDF again for a second window.
- No password-protected PDFs, and no PDFs encrypted with 256-bit AES, even ones that other viewers open without a password.
- No files larger than 2 GB or of more than 50,000 pages, and a file of tens of thousands of pages zooms slowly.
- No dark mode.
- It doesn't remember the window position or the last file.
- No settings.
- No updates, telemetry or network access of any kind.
- Windows only.

## Privacy

- **No network code.** Minimal PDF never connects to anything: no telemetry, no update checks, no crash reports. The installer contacts Microsoft once, and only to download the .NET Desktop Runtime when it is missing.
- **It opens PDFs read-only and never writes to them.** Minimal PDF's own code writes no settings files, caches or registry entries. Windows keeps its usual records, as it does for every app: the Open dialog (`Ctrl+O`) is Windows' own and stores its state, such as the last folder and the dialog's size, in your user registry, and a PDF you open from File Explorer appears in Windows' Recent list. A file you pick with `Ctrl+O` or drop on the window is not added to the Recent list. The installer registers the *Open with* entries and removes them when you uninstall.
- **Everything stays on your PC.** PDFs are read by the PDF engine built into Windows, which Windows Update keeps patched.

## Build from source

You need Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```
dotnet publish MinimalPdf.csproj -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -o dist
```

Use `-r win-arm64` for Arm64. To build exactly what a release ships, including the portable zip and the installer, install [Inno Setup 6](https://jrsoftware.org/isdl.php) and run:

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1 -Arch x64 -Version 1.0.0
```

With PowerShell 7, `pwsh -File scripts\build.ps1` with the same switches does the same.

The files land in `dist/release`. [docs/RELEASING.md](docs/RELEASING.md) covers tagging, signing and the package managers.

## License

MIT. Copyright © 2026 Federico Etinger. See [LICENSE](LICENSE), and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) for the Microsoft code inside `MinimalPdf.exe`.

Bug reports and proposals are welcome in [Issues](https://github.com/fetinger01/minimal-pdf/issues); read [CONTRIBUTING.md](CONTRIBUTING.md) first. Report security problems privately, as described in [SECURITY.md](SECURITY.md).
