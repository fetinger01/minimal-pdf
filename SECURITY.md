# Security policy

## Reporting a vulnerability

Please report security problems privately through GitHub's private vulnerability reporting at <https://github.com/fetinger01/minimal-pdf/security/advisories/new>, which is **Report a vulnerability** under this repository's security tab. Don't open a public issue.

Include the Minimal PDF version, your Windows version and architecture, what an attacker could do, and the steps or file that reproduce it. If the file is private, describe how it was made and we will ask for what we need.

You will get a reply within 7 days. Confirmed problems are fixed in a new release, the advisory is published once that release is out, and reporters are credited unless they prefer not to be.

## Supported versions

Only the latest release receives security fixes.

## Scope

In scope:

- `MinimalPdf.exe`, which reads the PDF you open into memory and hands it to the PDF engine in Windows.
- The installer, `MinimalPdf-Setup-*.exe`, including its per-user registry entries and the download of the .NET Desktop Runtime.
- The release workflow and the package manifests in this repository.

Out of scope, and best reported to Microsoft through the [Microsoft Security Response Center](https://msrc.microsoft.com/report):

- The PDF engine in Windows, `Windows.Data.Pdf`, which parses and draws every page.
- The .NET runtime.

## What the app does and does not do

Minimal PDF has no network code and never asks for administrator rights. It opens PDFs read-only and never writes to them, and its own code writes nothing else: no settings, no caches, no registry entries.

Windows keeps the records it keeps for every app. The Open dialog shown by `Ctrl+O` is Windows' own and stores its state, such as the last folder and the dialog's size, in your user registry, and a PDF opened from File Explorer is added to Windows' Recent list. Uninstalling Minimal PDF does not remove those.

The installer downloads Microsoft's .NET Desktop Runtime over HTTPS from Microsoft's `aka.ms` link when the runtime is missing, and runs it without a further signature or hash check. Microsoft's installer then asks Windows for administrator approval, and that prompt names Microsoft Corporation as the publisher.

Minimal PDF is not sandboxed. The PDF engine parses the file inside the app's own process, with your normal user rights. For a file you do not trust, a browser's built-in viewer isolates the parser better.
