# CLAUDE.md

Minimal PDF is a PDF viewer for Windows whose window is just the page. It is C# and WPF on .NET 10 and draws pages with the PDF engine inside Windows. This repository holds the app, the installer, the release workflows and the package manifests. README.md describes the app. `docs/RELEASING.md` is the release procedure.

## The seven rules

Every change is checked against all seven. A request that would break one is answered with its number and does not ship.

1. Zero chrome. No caption, toolbar, menu bar, status bar, sidebar or scrollbars.
2. Native frame only. Windows draws the one-pixel border, the rounded corners and the shadow.
3. Every action is a gesture or a key. There isn't a button anywhere.
4. Feedback is transient. The badge and the scroll mark fade about a second after a change.
5. No configuration. No settings, no preferences file, no registry keys from the app.
6. No dependencies and no network of its own. The engine inside Windows does the work.
7. Crisp by construction. Content is drawn at the exact device-pixel size it fills.

## Keep the app honest

- No third-party packages and no network code. The only other code is Microsoft's: the .NET application host and the Windows bridge, bundled by the build.
- Version 1.0 opens PDFs read-only and writes nothing to disk. Highlighting arrives in 1.1.
- The program must stay a single file: `scripts\build.ps1` stops if the publish step produces anything besides `MinimalPdf.exe`.
- Every change comes with test steps and a line for the changelog.

## Who decides

- Federico Etinger decides names, launches and anything public. Bring a decision with a recommended default and one sentence of reason.
- Do not publish a release, change the repository's visibility, submit a package or post anywhere. Tag, draft and prepare; Federico publishes.

## Working here

- The app is six files at the root: `MinimalPdf.csproj`, `app.manifest`, `app.ico`, `Program.cs`, `ViewerWindow.cs` and `Guide.cs`, the card about the default PDF viewer that the window shows when Setup opens it with `--welcome` after a first install.
- Build what a release ships with `powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1 -Arch x64 -Version 0.0.0-dev`, or `pwsh -File` where PowerShell 7 is installed. It needs the .NET 10 SDK and Inno Setup 6, and writes to `dist\release`. Without Inno Setup, add `-Stage Publish` to get `MinimalPdf.exe` alone in `dist\publish\x64`.
- Test on real Windows and report exactly what happened: what was built, what was run, what was seen, and what was not checked. `tests\harness\run.ps1` drives the real window through its checks in about three minutes, and `scripts\test-install.ps1` installs, opens and uninstalls a built installer; CI runs the second, for x64, on every push that touches the code.
- The names are fixed: product Minimal PDF, program `MinimalPdf.exe`, winget id and ProgId `MinimalSoftware.MinimalPDF`, Scoop and Chocolatey id `minimal-pdf`. The Inno Setup AppId never changes. The reference table at the end of `docs/RELEASING.md` lists them all.
- CI builds x64 and Arm64 on every push that touches the code. A tag such as `v1.0.0` drafts a release; it does not publish it.
- Commit messages are one line, imperative and plain.
- The website is a separate repository, `fetinger01/MinimalSoftware-site`.
