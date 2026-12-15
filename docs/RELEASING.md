# Releasing Minimal PDF

The whole path from an empty repository to a merged winget package. Sections 1 and 2 are all an unsigned early-access release needs. Section 5 turns on code signing later without touching the workflows.

## 1. One-time setup

### 1.1 The app source

The app is six files in the repository root: `MinimalPdf.csproj`, `app.manifest`, `app.ico`, `Program.cs`, `ViewerWindow.cs` and `Guide.cs`. Release 1.0.0 ships this read-only viewer: it shows PDFs and never writes to them. Highlighting follows in 1.1.

The build passes the assembly name and the product details, so the program comes out as `MinimalPdf.exe` whatever the project file says, and `app.ico` also becomes the installer's icon. `make-icon.ps1` regenerates `app.ico`, a red page with a darker folded corner, and the same picture for package managers, `assets\minimal-pdf.png`; the build doesn't use it.

The project sits at the root and compiles every `.cs` file below it. `MinimalPdf.csproj` therefore excludes `tests/`, where the harness lives, and any other folder of code needs the same.

On a PC that still has a build from before the installer existed, delete `%LOCALAPPDATA%\Programs\MinimalPdf` and the `MinimalPdf` Start menu shortcut before testing the installer. Both builds are called `MinimalPdf.exe`, and Windows keeps one *Open with* entry per program name.

The layout:

```
minimal-pdf/
  .github/                 CI and release workflows, issue templates
  assets/minimal-pdf.png   icon shown by package managers
  docs/RELEASING.md        this file
  installer/MinimalPdf.iss Inno Setup script
  packaging/               winget, Scoop and Chocolatey templates
  scripts/                 build.ps1, test-install.ps1, fill-manifests.ps1
  tests/harness/           the test harness; run.ps1 builds and runs it
  MinimalPdf.csproj        <- app
  app.manifest             <- app
  app.ico                  <- app
  Program.cs               <- app
  ViewerWindow.cs          <- app
  Guide.cs                 <- app
  make-icon.ps1            regenerates app.ico and assets/minimal-pdf.png
  LICENSE  THIRD-PARTY-NOTICES.md  README.md  CONTRIBUTING.md  SECURITY.md
```

Check that it builds on your PC. With the .NET 10 SDK and [Inno Setup 6](https://jrsoftware.org/isdl.php) installed:

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build.ps1 -Arch x64 -Version 1.0.0
```

`dist\release` should then hold `MinimalPdf-portable-x64.zip` and `MinimalPdf-Setup-x64.exe`. Where PowerShell 7 is installed, `pwsh -File scripts\build.ps1` with the same switches does the same. The script finds an SDK that Microsoft's `dotnet-install` script put in `%LOCALAPPDATA%\Microsoft\dotnet` even when the `dotnet` on PATH is a runtime-only install. Without Inno Setup, `-Stage Publish` builds `MinimalPdf.exe` alone into `dist\publish\x64`.

### 1.2 Create the repository and push

Create `fetinger01/minimal-pdf` on GitHub, empty and without a README. This folder already carries its history, so:

```
git remote add origin https://github.com/fetinger01/minimal-pdf.git
git push -u origin main
```

The **CI** workflow in the Actions tab builds MinimalPdf.exe, the zip and the installer for x64 and Arm64. It also checks that the test harness still compiles, and then runs `scripts\test-install.ps1` on a fresh runner, for x64 and for Arm64: a silent install, a check of the files, the shortcut and the registry entries Setup wrote, a PDF opened with the installed program, and an uninstall with that window still open, after which nothing may be left. One more job runs the x64 installer in a Windows container that never had the .NET Desktop Runtime, so that it has to fetch and run Microsoft's. All jobs should turn green.

### 1.3 Repository settings

- **Visibility.** Make the repository public before you share any download link. Release files in a private repository need a GitHub sign-in, so browsers, winget, Scoop and Chocolatey cannot fetch them.
- **Private vulnerability reporting.** GitHub offers this only on public repositories, so it is switched on in step 2.5, right after the repository becomes public. `SECURITY.md` points reporters there.
- **Labels.** `bug` exists already. Add the one the proposal template uses: `gh label create proposal --color 5319E7 --description "Change to how Minimal PDF behaves"`.
- **Actions permissions.** Nothing to change: each workflow asks for exactly the token permissions it needs.

## 2. Cut a release

### 2.1 Before tagging

- CI is green on `main`, the install test included.
- The harness passes on the commit you will tag: `powershell -NoProfile -ExecutionPolicy Bypass -File tests\harness\run.ps1`. CI compiles it but does not run it. Leave the PC alone for the three minutes it takes.
- The first time, rehearse the Release workflow with a throwaway tag while the repository is still private: `git tag -a v0.0.1-rc.1 -m "Release rehearsal"`, `git push origin v0.0.1-rc.1`. Check the draft as in 2.4, press **Re-run all jobs** once to exercise the path that replaces a draft, then remove it: `gh release delete v0.0.1-rc.1 --repo fetinger01/minimal-pdf --yes`, `git push --delete origin v0.0.1-rc.1`, `git tag -d v0.0.1-rc.1`. Never publish the rehearsal.
- Open <https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe> in a browser once. It should download `windowsdesktop-runtime-10.0.x-win-x64.exe`. The installer uses this link, and its `win-arm64` twin, when a PC lacks the runtime.
- The tag is the version, so there is nothing to edit. Use `vMAJOR.MINOR.PATCH`; a suffix such as `-rc.1` marks the release as a prerelease.

### 2.2 Tag and push

```
git switch main
git pull
git tag -a v1.0.0 -m "Minimal PDF 1.0.0"
git push origin v1.0.0
```

### 2.3 What the Release workflow does

1. **preflight** reads the version from the tag and checks the six signing settings from section 5. With none of them set, it notes that the release is unsigned early access.
2. **build** runs once for x64 and once for Arm64 on `windows-latest`. It publishes `MinimalPdf.exe` as one framework-dependent file, zips it with the license texts, and compiles `MinimalPdf-Setup-<arch>.exe` with the Inno Setup 6 preinstalled on the runner. When signing is configured, the **build-signed** job runs the same steps in the `release` environment and signs `MinimalPdf.exe` before packaging and the installer after.
3. **release** checks that exactly the four expected files arrived, writes `SHA256SUMS.txt` and creates a **draft** release with all five files, install notes and the hashes. Unsigned drafts are titled "Minimal PDF 1.0.0 · unsigned early access". Re-running the workflow while the release is still a draft replaces its files; once published, the workflow refuses to touch it.

The run takes about ten minutes.

### 2.4 Check the draft

1. Releases → the draft shows `MinimalPdf-Setup-x64.exe`, `MinimalPdf-Setup-arm64.exe`, `MinimalPdf-portable-x64.zip`, `MinimalPdf-portable-arm64.zip` and `SHA256SUMS.txt`.
2. Download them on Windows and compare each hash with `SHA256SUMS.txt`:

   ```
   Get-FileHash .\MinimalPdf-Setup-x64.exe -Algorithm SHA256
   ```

3. Test on a PC without the .NET Desktop Runtime 10, so that the download runs: Windows Sandbox, which Windows 11 Pro and Enterprise have and Home does not, a clean Windows 11 VM, or a second PC. On a PC that has the runtime, uninstall "Microsoft Windows Desktop Runtime - 10.0.x (x64)" in Settings → Apps first and let the installer put it back; that works only where the runtime came from its own installer, not where Visual Studio or the .NET SDK brought it. CI's install test covers the silent paths on a server image; this step is for what only a person sees.
   - Run `MinimalPdf-Setup-x64.exe`. Get past SmartScreen with **More info** → **Run anyway**. The Ready page lists the runtime, Windows asks for permission to install it, and Minimal PDF opens at the end.
   - Run it again on a fresh snapshot, press **Stop download** and answer **Yes**: Setup returns to the Ready page with nothing installed. Press **Install** again and the download starts over.
   - On this first install the window opens with the card about the default PDF viewer in its top left corner, and its drawing plays. Click the card: Windows Settings opens on Minimal PDF's page, or on Default apps on Windows 10. Choose **.pdf**, **Minimal PDF** and **Set default**, come back to the window, and the card leaves with the badge "Now your PDF viewer". Run Setup once more over the install: the window opens without the card.
   - Right-click a PDF → **Open with** lists Minimal PDF.
   - The icon is a red page with a darker folded corner: on Setup's window, in the Start menu, on the taskbar while the window is open, in Installed apps and, once Minimal PDF is the default viewer, on PDFs in File Explorer. On a PC that had an earlier build, Windows can go on showing the old icon until you sign out and in again.
   - Open a PDF, zoom and scroll through it, and close it. Its modified date in File Explorer stays the same.
   - Settings → Apps → Installed apps → Minimal PDF → Uninstall, once with a PDF still open in Minimal PDF: the window closes, and the Start menu entry, the *Open with* entry and the program folder disappear.
   - Silent install and uninstall, in PowerShell, from a prompt that is not elevated. Without the runtime, expect one permission prompt from Microsoft's installer; decline it on a second run, and Setup still ends with exit code 0 while its log says the runtime was not installed:

     ```
     $setup = Start-Process .\MinimalPdf-Setup-x64.exe -ArgumentList '/SP-','/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART','/LOG=silent.log' -Wait -PassThru
     $setup.ExitCode
     $remove = Start-Process "$env:LOCALAPPDATA\Programs\Minimal PDF\unins000.exe" -ArgumentList '/VERYSILENT','/SUPPRESSMSGBOXES','/NORESTART' -Wait -PassThru
     $remove.ExitCode
     ```

   - Unzip `MinimalPdf-portable-x64.zip` and run `MinimalPdf.exe`.
   - Record which of these were done, and on what, in a dated status note in the website repository, `docs/status/` in `fetinger01/MinimalSoftware-site`.
4. If something is wrong, delete the draft and the tag, fix the problem and tag again. This is safe only while the release is a draft.

   ```
   git push --delete origin v1.0.0
   git tag -d v1.0.0
   ```

### 2.5 Publish

The order matters, because the website builds its download buttons from whatever release it can see, and a release in a private repository gives links that nobody else can open.

1. Make the repository public: Settings → General → Danger Zone → Change visibility.
2. At once, switch on private vulnerability reporting: Settings → Advanced Security → Private vulnerability reporting → Enable. Check it with `gh api repos/fetinger01/minimal-pdf/private-vulnerability-reporting --jq .enabled`, which prints `true` when it is on.
3. In the website's `site.json` set `"repoPublic": true` and push. The pages now link to the source and the advisory form. They read as on release day, but carry no files, sizes or hashes until the draft is published.
4. Open the draft, edit the notes if you like, leave **Set as a pre-release** unticked, and choose **Publish release**. From then on its files are permanent: winget, Scoop and Chocolatey pin them by SHA-256, and SmartScreen reputation attaches to them. Fix problems with a new version, never by replacing files.
5. In the website's `site.json` set `"requireRelease": true`, give the 1.0.0 entry of `changelog` its `date`, the first ten characters of what `gh release view v1.0.0 --repo fetinger01/minimal-pdf --json publishedAt --jq .publishedAt` prints, and set `site.updated` to the same date. That push rebuilds the site; read the Cloudflare build log for `release: v1.0.0 (5 assets)`.

A release whose tag has a suffix such as `-rc.1` is drafted as a prerelease; leave that mark on. Publish one only once the website's build skips prereleases, which it does from its change of 5 October 2026 on. Before that change the site takes a published prerelease for the current version.

Publishing also runs the **notify-site** job, which asks minimalsoftware.org to rebuild when `SITE_DEPLOY_HOOK` is set; see section 6. Without that secret, the push in step 5 does the rebuild.

### 2.6 Before you announce it

Submit the two installers and the two zips to Microsoft at <https://www.microsoft.com/wdsi/filesubmission>, as a software developer, so Defender knows them. A false positive on a new unsigned app blocks the winget review and scares users.

## 3. SmartScreen: what users will see

**Unsigned early access**

- Browsers may call the download uncommon. In Edge, open the download's **…** menu → **Keep** → **Show more** → **Keep anyway**.
- On first run Windows shows "Windows protected your PC" with an unknown publisher. Users choose **More info**, then **Run anyway**. `MinimalPdf.exe` from the portable zip gets the same prompt, because Windows marks files unzipped from a download.
- Once installed, Minimal PDF starts without prompts: SmartScreen checks downloaded files, and the copy the installer puts in place is not one.
- Reputation belongs to each file while it is unsigned, so every new version starts from zero. Keep the download URLs stable and the published files unchanged.
- On a PC with Smart App Control on, which is the state of many new Windows 11 PCs, Windows blocks an unsigned program outright and offers no **Run anyway**. Nothing but a signed release runs there. Never advise anyone to switch Smart App Control off; say that signed releases are coming, and treat section 5 as the fix.

**Signed**

- The prompts name Federico Etinger as the publisher instead of an unknown one.
- Warnings still appear for the first weeks. Signing does not grant reputation at once, and EV certificates no longer skip the check. Reputation then builds on the certificate and carries over to later versions.

## 4. Package managers

Do this after the release is published and the repository is public.

### 4.1 Fill the manifests

```
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\fill-manifests.ps1 -Version 1.0.0
```

The script reads the published release from the GitHub API and takes each file's SHA-256 from the `digest` field GitHub computes for release assets, such as `sha256:4e1f…`. When a file has no digest it downloads and hashes it; `-VerifyDownloads` does that for every file. It cross-checks all four hashes against `SHA256SUMS.txt`, then fills these tokens in copies of the templates: `__VERSION__`, `__RELEASE_DATE__`, `__RELEASE_URL__`, the four `__URL_*__` and the four `__SHA256_*__`. The templates in `packaging/` stay untouched. The output lands in `dist\packaging\1.0.0`:

```
winget\manifests\m\MinimalSoftware\MinimalPDF\1.0.0\   MinimalSoftware.MinimalPDF.yaml, MinimalSoftware.MinimalPDF.installer.yaml, MinimalSoftware.MinimalPDF.locale.en-US.yaml
scoop\minimal-pdf.json
chocolatey\minimal-pdf\                 minimal-pdf.nuspec, tools\chocolateyInstall.ps1, tools\chocolateyUninstall.ps1
```

### 4.2 winget

1. Validate:

   ```
   winget validate --manifest dist\packaging\1.0.0\winget\manifests\m\MinimalSoftware\MinimalPDF\1.0.0
   ```

2. Test on a clean VM, once from a terminal that is not elevated and once from an administrator terminal. Once, in an administrator terminal: `winget settings --enable LocalManifestFiles`. Then:

   ```
   winget install --manifest dist\packaging\1.0.0\winget\manifests\m\MinimalSoftware\MinimalPDF\1.0.0
   winget uninstall MinimalSoftware.MinimalPDF
   ```

3. Submit, either way:
   - With wingetcreate: `winget install Microsoft.WingetCreate`, then `wingetcreate submit --token <token> dist\packaging\1.0.0\winget\manifests\m\MinimalSoftware\MinimalPDF\1.0.0`. The token is a classic GitHub token with the `public_repo` scope; wingetcreate forks `microsoft/winget-pkgs` and opens the pull request for you.
   - By hand: fork <https://github.com/microsoft/winget-pkgs>, copy the three files to `manifests/m/MinimalSoftware/MinimalPDF/1.0.0/`, commit them as "New package: MinimalSoftware.MinimalPDF version 1.0.0", open a pull request and complete the checklist in its template.
4. A bot validates the manifests, installs the package in a test machine and scans the files with Defender, then a moderator merges. Expect anything from hours to a week. Answer the bot by pushing to the same branch.
5. When the pull request is merged, put the winget command back into `README.md` under Install and set `"winget": true` in the website's `site.json`. The two move together.
6. For later versions, run `fill-manifests.ps1` with the new version and submit the new folder the same way.

The manifests use schema 1.12.0, the version the winget-pkgs authoring guide documents. They list both installers with `Scope: user`, both zips as portable installs with the command alias `minimalpdf`, and `Microsoft.DotNet.DesktopRuntime.10` as a dependency.

### 4.3 Scoop

1. Test: `scoop install dist\packaging\1.0.0\scoop\minimal-pdf.json`, run `MinimalPdf`, then `scoop uninstall minimal-pdf`.
2. Submit a pull request that adds `bucket/minimal-pdf.json` to <https://github.com/ScoopInstaller/Extras>.
3. Extras takes apps that are reasonably well known. If the pull request is declined as too new, publish your own bucket: a public repository `fetinger01/scoop-bucket` holding `bucket/minimal-pdf.json`, which users add with `scoop bucket add minimal https://github.com/fetinger01/scoop-bucket` and install with `scoop install minimal/minimal-pdf`.
4. Updates need nothing from you: the Extras bot follows `checkver` to the newest GitHub release and takes the hashes from its `SHA256SUMS.txt`.

### 4.4 Chocolatey

1. Create a chocolatey.org account. `<owners>` in `packaging/chocolatey/minimal-pdf.nuspec` names the maintainer, Federico Etinger; change it if the account uses another name.
2. Pack and test in an administrator terminal:

   ```
   choco pack dist\packaging\1.0.0\chocolatey\minimal-pdf\minimal-pdf.nuspec --outputdirectory dist\packaging\1.0.0\chocolatey
   choco install minimal-pdf --source="'dist\packaging\1.0.0\chocolatey;https://community.chocolatey.org/api/v2/'" -y
   choco uninstall minimal-pdf -y
   ```

3. Push:

   ```
   choco apikey add --source https://push.chocolatey.org/ --api-key <your API key>
   choco push dist\packaging\1.0.0\chocolatey\minimal-pdf.1.0.0.nupkg --source https://push.chocolatey.org/
   ```

4. The first moderation takes days to weeks. The automated validator and verifier post their results on the package page. The verifier installs on Windows Server 2019, which is older than the Windows 10 version 2004 the installer asks for, so its install is expected to fail: comment on the package page and ask the site admins for a verifier exemption, giving that reason.

The package pulls the .NET Desktop Runtime 10 through the `dotnet-10.0-desktopruntime` dependency and runs the matching installer silently, so Minimal PDF lands in the profile of the account that runs Chocolatey.

## 5. Turn on signing later

The workflow signs with Azure Artifact Signing, formerly Trusted Signing, as soon as six repository settings exist. Nothing in the workflow changes.

1. **Azure.** In a pay-as-you-go subscription, create an Artifact Signing account on the Basic plan, $9.99 a month, and note its endpoint, for example `https://eus.codesigning.azure.net/` for East US. Complete identity validation as an individual, Federico Etinger, then create a certificate profile of type Public Trust.
2. **App registration.** Microsoft Entra ID → App registrations → New registration, named for example `minimal-pdf-signing`. Note its Application (client) ID and Directory (tenant) ID.
3. **Federated credential.** In that app: Certificates & secrets → Federated credentials → Add credential → Other issuer:
   - Issuer: `https://token.actions.githubusercontent.com`
   - Subject identifier: `repo:fetinger01@<OWNER_ID>/minimal-pdf@<REPO_ID>:environment:release`
   - Audience: `api://AzureADTokenExchange`

   GitHub repositories created after 15 July 2026 carry immutable owner and repository IDs in this subject. Print the exact value with:

   ```
   gh api repos/fetinger01/minimal-pdf --jq '"repo:\(.owner.login)@\(.owner.id)/\(.name)@\(.id):environment:release"'
   ```

   If sign-in still fails, the error from the Azure sign-in step quotes the subject GitHub actually sent; use that.
4. **Permission to sign.** On the certificate profile: Access control (IAM) → Add role assignment → **Artifact Signing Certificate Profile Signer** → the app registration.
5. **Environment.** GitHub → Settings → Environments → New environment `release`. Add yourself as a required reviewer, and limit deployments to tags matching `v*`.
6. **Settings.** GitHub → Settings → Secrets and variables → Actions, at repository level rather than inside the environment, because the workflow checks them before it enters the environment:
   - Secrets: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID`
   - Variables: `AZURE_ARTIFACT_SIGNING_ENDPOINT`, `AZURE_ARTIFACT_SIGNING_ACCOUNT`, `AZURE_ARTIFACT_SIGNING_PROFILE`
7. **Tag the next version.** The signed build waits for your approval, signs and timestamps `MinimalPdf.exe` and both installers, and the draft's title drops "unsigned early access". Check a file with `Get-AuthenticodeSignature .\MinimalPdf-Setup-x64.exe`: the status should be `Valid` and the signer Federico Etinger.

If only some of the six settings exist, the workflow warns and builds unsigned rather than failing. The zips themselves are not signed, but the `MinimalPdf.exe` inside them is. The Inno Setup uninstaller, `unins000.exe`, stays unsigned; it runs from the user's own folder, where SmartScreen does not check it.

## 6. Rebuild the website on publish

The website is built by Cloudflare Pages from `fetinger01/MinimalSoftware-site`. Each build reads the latest release here and fills in the download buttons, sizes and SHA-256 hashes. When a release is published, the **notify-site** job asks Pages for a fresh build by calling a deploy hook.

1. In the Cloudflare dashboard, open the Pages project for minimalsoftware.org: Settings, Builds, Deploy hooks. Add a hook for the `main` branch and copy its URL. Anyone holding the URL can start a build, so treat it as a secret.
2. In `fetinger01/minimal-pdf`, add it as the repository secret `SITE_DEPLOY_HOOK`.
3. Add the same secret to `fetinger01/MinimalSoftware-site`, whose daily workflow calls the hook as a fallback.
4. After the first release is published, set `pdf.requireRelease` to `true` in the site's `site.json`, as step 2.5 says. From then on a build that cannot read the release stops, and Pages keeps the last good deploy.
5. The site's Cloudflare token for GitHub is there to stay clear of GitHub's limit on anonymous requests. Do not use it to let the site read this repository while it is private.

Without the secret, the job logs a notice and does nothing. Use Retry deployment in the Pages dashboard instead.

## Reference

| Name | Value |
|---|---|
| Product | Minimal PDF |
| Program | `MinimalPdf.exe` |
| Publisher | Federico Etinger |
| Repository | `fetinger01/minimal-pdf` |
| Website | <https://minimalsoftware.org> |
| winget id | `MinimalSoftware.MinimalPDF` |
| Scoop and Chocolatey id | `minimal-pdf` |
| Inno Setup AppId, shared by both architectures | `{5361DD15-1105-41BF-8FE2-C65D8DE5349B}`; winget ProductCode `{5361DD15-1105-41BF-8FE2-C65D8DE5349B}_is1` |
| Install folder | `%LOCALAPPDATA%\Programs\Minimal PDF` |
| ProgId | `MinimalSoftware.MinimalPDF` |

| Release file | Contents |
|---|---|
| `MinimalPdf-Setup-x64.exe` | Installer for x64 PCs; also installs on Arm64 Windows 11 |
| `MinimalPdf-Setup-arm64.exe` | Installer for Arm64 PCs |
| `MinimalPdf-portable-x64.zip` | `MinimalPdf.exe`, `LICENSE.txt`, `THIRD-PARTY-NOTICES.txt` |
| `MinimalPdf-portable-arm64.zip` | The same, for Arm64 |
| `SHA256SUMS.txt` | SHA-256 of the four files above, in `sha256sum` format |

**Every later release, in short:** merge to `main` with CI green; run the harness; tag `vX.Y.Z` and push the tag; check the draft and publish it; run `fill-manifests.ps1 -Version X.Y.Z`; submit the winget folder; pack and push the Chocolatey package. Scoop Extras updates itself.
