# Contributing to Minimal PDF

Minimal PDF stays small on purpose, so the most useful contributions are bug reports, sharper behavior and faster code. Please open an issue before writing code for anything bigger than a bug fix.

## The proposal test

Every proposal starts with one question: **does this add anything to the window?**

If the answer is yes, whether a button, a bar, a panel, a menu or anything else that stays on screen, the proposal will almost certainly be declined. If the answer is no, because it is a new gesture, a better key, a clearer transient message or simply faster rendering, it is very welcome.

## The seven rules

1. **Zero chrome.** No title bar, toolbar, menu, status bar, sidebar, tabs or scrollbars. The edge of the window is the edge of the document.
2. **Native frame only.** Windows draws the one-pixel border, the rounded corners and the shadow. The app draws nothing around the page.
3. **Every action is a gesture or a key.** Never a button.
4. **Feedback is transient.** Anything shown on top of the page fades within a second or so.
5. **No configuration.** No settings, no preferences file. The app remembers nothing between runs.
6. **No dependencies, no network of its own.** No third-party packages, and the app never opens a connection.
7. **Crisp by construction.** Pages are rendered at the exact device pixels they occupy, at every zoom level and display scale.

## Reporting a bug

Use the **Bug report** template. Say which version you run, how you installed it, your Windows version and whether the PC is x64 or Arm64. Don't attach private documents: describe the PDF instead, such as its page count, whether it is scanned or encrypted, and which app made it. If a public PDF shows the problem, link it.

Security problems go through private reporting instead; see [SECURITY.md](SECURITY.md).

## Proposing a change

Use the **Proposal** template. It asks the proposal test first and lists the seven rules so you can check your idea against them. Describe the problem before the solution; the best fix is often a different gesture rather than a new feature.

## Pull requests

- Keep each pull request to one change, and link the issue it closes.
- Add no NuGet packages and no network calls. Anything the app needs comes from .NET or Windows.
- Follow the style of the surrounding code: WPF built in code without XAML, all tuning numbers as named constants at the top of the class.
- Build locally with `dotnet build MinimalPdf.csproj -c Release`. CI builds the x64 and Arm64 releases and the installer on every pull request.
- Run the harness: `powershell -NoProfile -ExecutionPolicy Bypass -File tests\harness\run.ps1`. It opens the real window, sends it keys and wheel turns and compares the screen with the engine's own render, pixel for pixel, so leave the PC alone for the three minutes it takes. Every check should pass; a change in behavior comes with a change to its check.
- Before you submit, open a few kinds of PDF: long, rotated, scanned, encrypted and read-only. Zoom in and out, and check that memory settles after scrolling through a long file.
- By submitting a pull request you agree that your contribution is licensed under the MIT License, like the rest of the project.
