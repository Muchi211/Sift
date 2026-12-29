<div align="center">

<img src="Sift/SiftMark.png" alt="" width="58">

# Sift for Windows

A quiet place to search, read and switch between spaces.  
Windows 10 and 11 · x64 · Preview 0.9.3 · No Sift account required

**[Download for Windows](https://github.com/Muchi211/Sift/releases/latest)** &nbsp; · &nbsp; [Quick start](Start-here.txt) &nbsp; · &nbsp; [What’s new](#whats-new)

</div>

![Sift’s new tab with a single address field and the tab column on the left](Screenshots/new.png)

**Already using Sift?** Open **⋯ → Check for updates** to download and restart. Your local profiles stay in place.

**First install** · Review the [Microsoft component terms](Notices/WinAppSDK-License.txt) before downloading. Choose **Setup** for an installed copy or **Portable** to run from a folder. The portable 7z and ZIP have identical contents. Choose 7z for the smallest download if your extractor supports it. The Windows binaries are unsigned. Sift checks a separately signed manifest for updates.

**Size on Windows** · The portable 7z download is about 21.6 MB and the setup ZIP is about 27.5 MB. Each version contains about 89 MB of application files, including .NET and WinUI. Sift uses the shared Evergreen WebView2 runtime. Personal profiles, cache and optional extension downloads use additional space.

For a smaller footprint on NTFS, close Sift, right-click the extracted portable folder and choose **Properties → Advanced → Compress contents to save disk space**. Apply to the folder, subfolders and files. Windows can compress these files in place. Actual space varies by drive. Clear the same checkbox to undo it.

**Upgrading an extracted portable 0.9.2 folder?** The optional portable patch contains only changed files. Close Sift, including Quick Start, and extract the patch into a copy of your complete 0.9.2 portable folder. Let Windows replace matching files. Keep the original folder until you verify the new copy. For an MSI installation, use **Check for updates** instead.

## What’s new

**Make Sift your own.** Open **⋯ → Customize layout** or press **Ctrl+Alt+L**. Drag a button into the preview. A blue line shows where it will land. On a full row, drop onto the item you want to replace. Drag a button back down to remove it.

![The layout editor with toolbar presets and available actions](Screenshots/layout.png)

- **Toolbar** — Start from Automatic, Minimal or Workspace. Choose up to 13 items including the address field. Place New tab, Private tab, NoMusic, HaramBlur and Downloads where you want them. The menu stays on the right.
- **[Tabs & sidebar](Screenshots/layout-tabs.png)** — Choose the left or [right sidebar](Screenshots/layout-right.png), compact icons or top tabs. Move **+ New tab** before or after your tabs or pin it to the bottom or far right. Right-click **+ New tab** for the same choices. Pick up to four sidebar shortcuts.
- **[New tab page](Screenshots/layout-start.png)** — Choose a search position and up to six actions. Switch to icons or keep only search. Drag saved website shortcuts onto one another to reorder them.
- **Without dragging** — Click an available tool to add it. Select a preview item and use the arrows, **Ctrl+Left/Right** or **Delete**. On a full row, select an item and click its replacement. Use **Ctrl+Z**, **Ctrl+Y**, Reset row or Restore defaults before saving.

**Save layout** applies all three areas to this profile. **Esc** or **Cancel** discards the draft. Changes to website shortcut order and the placement menu on **+ New tab** apply immediately.

### Other recent changes

- **A new Sift icon and start page.** Click the pencil to choose Ribbons or Gradient. Plain and Search only keep the page clear. Sift draws the ribbons below your shortcuts without network requests or animation loops.
- **Faster feedback.** Quick uses 96 ms transitions. Smooth adds a short spring. Windows can turn effects off.
- **Jump back.** Press **Ctrl+K** to see your last used tab in this Space and privacy mode first. Press Enter to switch. Type to find another tab, a Space or a browser command. **Alt+D** focuses the address bar.
- **Keyboard navigation.** Type the first letters of a menu item to focus it, then press Enter. **Alt+1–9** switches Spaces. **Ctrl+Shift+S** moves your tabs between the sidebar and the top. Use **Ctrl+Alt+←/→** between split panes.
- **Tab audio.** Click the speaker on a playing tab to mute it without switching. For pinned or compact tabs, use **⋯ → Tabs and layout → Tab audio**. The list is limited to the current Space and privacy mode.

[Dark start page](Screenshots/new-dark.png) · [Quick switcher](Screenshots/switch.png) · [Menu shortcuts](Screenshots/menu.png)

### Also included

- **Quicker access to the address field.** The first blank tab skips page-specific navigation state. When you start typing immediately, delayed focus no longer selects the new text. New installations can read the first few kilobytes of several local Windows libraries in parallel while the app starts. Sift exits on last close by default.
- **Optional Quick Start.** Enable **Settings → General → Quick Start** to keep a process in the notification area for up to ten minutes. Closing the last window disposes its web views and private tabs. Click the tray icon to open Sift, or right-click it for **Exit Sift**. When the tray is unavailable, Sift exits. This setting applies across profiles and does not start Sift at Windows login.
- **Prepare while typing.** Inspired by [Search’s blank tab](https://github.com/driceroland/Search/blob/92ae8dfb771c00b4b7eb3764d0001888b1a53f38/Sources/Search/Browser.swift#L4733-L4754) and [window reopening](https://github.com/driceroland/Search/blob/92ae8dfb771c00b4b7eb3764d0001888b1a53f38/Sources/Search/Links.swift#L334-L349), Sift prepares WebView2 and local blocking rules on the first web input. It sends no query during preparation. Blank tabs, text-only mode and calculations can skip it.

- **Offline calculations.** Type `= 240 × 15%` in the address field, then select **36** to copy the result. Expressions starting with `=` stay on your device.
- **Share a page.** Right-click the address and choose **QR code for this page**. Scan it or save a PNG. **Copy clean link** appears when Sift recognizes removable tracking tags. Ordinary copies keep the original address. Treat private links like passwords.
- **A better reading view.** Sift uses Mozilla Readability on a copy of the loaded page. Choose **Aa** for the font, column width and line spacing. See reading time and word count beside the controls when space allows.
- **Tab shortcuts.** Under **⋯ → Tabs and layout**, go back to the last tab you used in the same Space and privacy mode, or copy the distinct regular web addresses in this Space. Local files and private tabs are excluded from the list.
- **Less space on disk.** Sift loads two compressed PdfPig libraries when you search PDF text. The full domain list uses a smaller lossless format. Both .NET and WinUI are still included.

### More ways to use Sift

- **Faster startup.** A blank tab opens without loading the web engine or unpacking the domain list. On a regular launch, Sift can reuse a small local .NET startup cache. It validates your session as it builds the window.
- **Motion you can tune.** Try **Settings → General → Animations → Smooth, Quick or Off**. Tab highlights, panels and presses use timing adapted from [Search](https://github.com/driceroland/Search/blob/92ae8dfb771c00b4b7eb3764d0001888b1a53f38/Sources/Search/Design.swift). Battery saver switches Smooth to Quick. Windows can turn effects off.
- **A new tab with useful shortcuts.** Open bookmarks, history, downloads or a file below the search field. Click the magnifier to change providers. Choose **Search only** with the pencil to hide the shortcuts. Private tabs leave out saved sites.
- **Tab controls where you use them.** Right-click a tab and choose **Move tab** to reorder it or move it to another space. Press **Ctrl+K** to search tabs and tools, or **Ctrl+S** to hide the sidebar. **Ctrl+H** lists recently closed regular sites for this window, even with saved history off. Private tabs and files stay out of this in-memory list.
- **Small confirmations.** Click the copy icon next to the address or right-click for the title and URL or a Markdown link. Open **Ctrl+J** to see transfer speed while a file downloads.

<details>
<summary><strong>Screenshots and shortcuts</strong></summary>

| Pinned tabs | Settings |
| --- | --- |
| [![Five pinned tabs](Screenshots/pins.png)](Screenshots/pins.png) | [![Settings in dark mode](Screenshots/settings.png)](Screenshots/settings.png) |
| **Address tools** | **Download progress** |
| [![Address tools](Screenshots/page-tools.png)](Screenshots/page-tools.png) | [![Download progress](Screenshots/downloads.png)](Screenshots/downloads.png) |
| **Offline QR sharing** | **Reader in dark mode** |
| [![QR for a sample page](Screenshots/page-qr.png)](Screenshots/page-qr.png) | [![Reader and its controls](Screenshots/reader.png)](Screenshots/reader.png) |
| **Extension manager** | **Media controls** |
| [![Manage extensions](Screenshots/addons.png)](Screenshots/addons.png) | [![HaramBlur and all-media controls](Screenshots/media-options.png)](Screenshots/media-options.png) |
| **Search within PDFs** | **English and Arabic documents** |
| [![Local PDF search](Screenshots/pdf-find.png)](Screenshots/pdf-find.png) | [![Offline document reader](Screenshots/document.png)](Screenshots/document.png) |

[See the NoMusic controls in dark mode](Screenshots/nomusic.png). These screenshots use example documents and a clean test profile.

- **Ctrl+Shift+E** opens Extensions. Review a local Manifest V3 ZIP or folder before adding it to this profile. The same panel opens individual controls for HaramBlur, NoMusic and uBlock Origin.
- **Ctrl+Alt+B** opens the two media controls. Use **Detected items → Block** for a solid cover over items flagged by HaramBlur. **All media → Block** stops new image and media requests independently.
- **Ctrl+O** opens the continuous PDF and image viewer. **Ctrl+F** searches embedded PDF text. The page icon opens a selectable text view for the current page. Word and EPUB text previews support headings, zoom and search.
- Open **Settings → General → Customize start page**. Choose a background, keep up to six local shortcuts or switch to Search only. Regular and private start pages share the layout. Private tabs omit all saved sites.

</details>

## Using Sift

<details>
<summary><strong>Installation, sign-ins and preview limitations</strong></summary>

The setup ZIP contains the per-user Windows installer. Close Sift, extract the files, run the MSI and open Sift from Start. The portable version runs from its own extracted folder. Windows binaries are unsigned. The app separately verifies its update packages.

**Windows components.** To download, use or distribute the bundled Microsoft Windows App SDK components, you must agree to the [Microsoft terms](Notices/WinAppSDK-License.txt). If you do not agree, do not download or use the packaged runtime. Other components retain their own licenses. No separate license to redistribute newly written Sift code is implied by public access.

**Website sign-ins.** Regular tabs are the default. They use the same local website profile after a tab closes. Persistent cookies can survive browser restarts until the site expires or revokes them. Sift never copies temporary cookies into permanent storage. Press Ctrl+Shift+N for a private tab. Sift history and tab restore start off.

This is a preview. The 0.9.2 [Windows engine check](https://github.com/Muchi211/Sift/actions/runs/52546203270) ran using disposable profiles, synthetic pages and a sample Manifest V3 extension. It covered article extraction, media requests, extension options and popups, private isolation and reopening a regular tab with session data. Live HTTPS and search were tested in text view. Real-world sign-ins, YouTube ad coverage and individual third-party extensions can behave differently.

</details>

<details>
<summary><strong>Menus, appearance and Windows defaults</strong></summary>

Open **⋯** or press **Alt+F** or **F10**. Click a group to see its actions in place, use Back to return, or press Escape to close. The keyboard also supports the arrow keys and Enter. You can switch directly from a panel to a tab or another toolbar action. Settings search spans General, Tabs, Browsing, Privacy, Extensions and About.

**Default browser.** Install the MSI or upgrade the installed version. Open **Settings → General → Default browser** or search for `default browser` with **Ctrl+K**. In Windows Default apps, choose **Sift** and **Set default**. If Windows lists individual protocols, choose Sift for HTTP and HTTPS. You can also select it for .htm and .html files, which open in the restricted local viewer. The MSI registers Sift as an option for the current user. Windows keeps your current choices until you change them. A portable copy cannot register itself. Links open in your startup profile and use that profile’s default privacy mode.

**System theme.** New profiles follow Windows. Existing profiles keep their saved preference. Choose **⋯ → Appearance → System** to follow Windows again. With the full toolbar enabled, right-click the moon or sun to see all three choices.

</details>

<details>
<summary><strong>Tabs, search and media controls</strong></summary>

Press **Ctrl+K** to search tabs and tools. Type `dark`, `bookmarks` or `updates` to jump to a control. The new-tab field searches the web and shows matching bookmarks or history locally. Change the search provider in **Settings → General** and text view in **Settings → Browsing**. Use **Ctrl+L** for the address, **Ctrl+S** to fold the sidebar and **Ctrl+,** for Settings.

- **Appearance.** Press **Ctrl+Shift+U**, or choose Light, Dark or System at the top of Settings. The choice is per profile. Compatible sites receive the preference. Some websites use their own colors.
- **Tabs.** Use the × on the active tab, middle-click, **Ctrl+W** or **Ctrl+F4** to close a tab. **Ctrl+Shift+T** reopens a regular website. Right-click a tab for pinning, duplication and bulk close actions. Bulk close keeps pinned tabs, tabs in the other browsing mode and tabs with active website downloads. **Ctrl+T** keeps private tabs private. **Ctrl+N** always opens a regular tab.
- **Navigation.** **Alt+Home** uses the page selected in Settings. The default opens a blank tab. Right-click the address for copy or paste and go. **Ctrl+Shift+L** copies the page address. **Ctrl+D** toggles a bookmark. **Ctrl+Shift+D** bookmarks the regular web tabs in this Space.
- **Page tools.** Use **Ctrl+F** to find text, **F3** and **Shift+F3** to move between matches, **Ctrl+P** for web print preview, and **Ctrl+plus**, **Ctrl+minus** or **Ctrl+0** for zoom. Full-page keyboard zoom adjusts document scale independently of WebView2's native wheel zoom. Reader, PDF and text-file searches run locally. PDFs and images have dedicated zoom controls.
- **Performance.** Sift reuses toolbar elements, tab controls, color brushes and the current single-pane layout. The app skips unchanged session writes and reuses the active site's hostname during request filtering. Choose Smooth, Quick or Off under General. Windows animation settings take priority. The WebView2 engine starts on demand.

**Ctrl+Alt+B** opens HaramBlur. It uses the original project's 0.2.6 sources from [this revision](https://github.com/alganzory/HaramBlur/tree/f47000ef21d2c067e0c0290e96c14968b56d459c). The locally built content script is accompanied by its complete source and build instructions in [AddOns/HaramBlur](AddOns/HaramBlur/BUILD.txt). Sift checks the remaining runtime files on download before requesting registration in the regular profile. Chrome offscreen APIs and the settings popup might be unavailable. Use **Open detection settings** to reach the developer’s popup when supported. Detected items uses the extension’s markers in regular tabs. Original leaves its behavior alone, Blur applies a selected strength, and Block covers tagged items in black. Detection can miss content. Visual coverage leaves media requests and audio intact.

**All media** works without the extension on regular and private webpages. Blur and Hide are display modes. Block also cancels new HTTP(S) requests classified by WebView2 as images or media, including audio, even when ad protection is paused. Streams fetched as other resource types, already buffered media and some backgrounds can escape this control. Reload open tabs when changing modes.

</details>

<details>
<summary><strong>Profiles and privacy</strong></summary>

Ctrl+Shift+M opens profiles. Each uses a stable identifier, its own WebView2 data directory, a separate session store and its own settings. Regular tabs use the profile's persistent site data. Private tabs share a separate InPrivate session within the same profile. A failed private controller is never retried as a regular controller. Text mode uses cookie-free HTTP requests and a static reader with no script execution. The app does not sync browsing data or use an analytics service.

Profiles separate browser state for one Windows user. They offer no password lock or protection from someone who can access that user's files. Private browsing cannot prevent a website, search provider or network operator from observing requests. Bookmarks and files saved intentionally can remain on disk.

</details>

<details>
<summary><strong>Files and downloads</strong></summary>

**Ctrl+O** opens a multi-file picker. The sidebar and new-tab page accept Explorer drops. Each file gets an independent local viewer. Windows handles PDF pages, images and playback. WinUI displays plain text. The HTML viewer rebuilds a restricted static document and denies external requests, with a text fallback. File tabs never have web URLs and do not enter Sift history, restore, bookmarks or closed tabs. Filesystem links, network drives and device paths are excluded.

Sift also opens DOCX and EPUB files as searchable text. Paragraphs can switch between Arabic and English. Use **Contents** to filter and jump to a heading, or **Ctrl+F** to search the whole book. Only a small section is typeset at a time. Sift reads the document locally and ignores macros, scripts, pictures and web resources. Layout and styling can differ from the original. Encrypted documents and archives over 128 MiB are unsupported. Other limits include 4,096 entries, 32 MiB of parsed XML and about four million characters.

The continuous PDF viewer keeps nearby pages in memory, with page jumps, panning, rotation and fit options. The percentage button also exposes commands that collapse in narrow panes. **Ctrl+F** starts the local Sift.PdfText helper for the open PDF only. Use **Enter** or **Shift+Enter** to jump between results. Text is highlighted in a selectable excerpt above the page. The helper reads the existing document through a pipe. Closing search releases the text. It does no OCR. Content order and glyph accuracy depend on the PDF. Search limits are 128 MiB, 10,000 pages, 200,000 characters per page, 8 million characters in total and the first 10,000 results.

Text files have a line wrap toggle. HTML can switch between preview and selectable source. Audio and video tabs have speed, skip and repeat controls. Available formats depend on Windows codecs.

**Ctrl+J** opens a searchable download manager. WebView2 handles site downloads and their normal safety checks. Private and regular lists are separate and kept in memory. Users can pause, resume supported downloads, cancel, open a supported file in Sift or show it in Explorer. A separate public HTTPS link option streams supported file types to disk without cookies, marks them as Internet downloads and avoids overwriting existing files. It is also available on supported links in text view. See Start-here.txt for file types and limits.

The distribution contains a public update verification key. The Windows account's protected signing key stays outside the source archive. Use Packaging/SignUpdate.ps1 with the same local key and MSI for later releases, then include Sift-update.json and Sift-Windows-x64.msi at the ZIP root. The metadata signature is separate from Windows Authenticode. An independent fork needs a new key pair and a new initial installation. Test a finished setup ZIP with `dotnet run --project Checks -c Release -- --update <zip-path>`. The checks stage the MSI in a temporary directory and never run it.

**Ctrl+Shift+P** opens the installed Apple iCloud Passwords app. Apple handles authentication and access. This is a manual handoff. The browser never requests Apple credentials or reads passwords from the app. [Apple's Windows guide](https://support.apple.com/guide/icloud-windows/icw2babf5e03/icloud) explains the supported autofill extensions.

**Ctrl+Alt+F** opens NoMusic. Use **Get NoMusic and turn on** once per profile to download the upstream archive. Sift checks all 22 runtime files, including the original license, against the embedded SHA-256 index for [revision f1a346a8d](https://github.com/mohamedsadiqaguenaou/NoMusic/tree/f1a346a8d3f6d467c44598f031c2cb1d6d2a536f). No unsigned third-party extension mirror is used. Choose one of the following modes.

- The local player control uses NoMusic’s FastEnhancer and RNNoise modules in a mono, 48 kHz Web Audio graph. After setup it automatically follows one active top-level audio or video player per web tab, including private tabs. Select Lite for lower CPU use or Standard for stronger processing. Turn off restores the original audio and persists across restarts. Switching models or opening a new video can briefly play unfiltered audio while the processors start. It cannot process every player. Site security policy, cross-origin media, other audio processing or protected playback may prevent activation.
- The original Manifest V3 extension can be registered separately with the regular WebView2 profile. Its original popup can be opened if the runtime supports the necessary extension APIs. Registration does not guarantee a working tab-capture permission. Removing this extension leaves the verified files for the local filter.

The YouTube controls use first-party ad request paths, sponsored placement selectors, and the player's ad marker. The page script temporarily mutes detected ads and uses an enabled, visible Skip button. It does not seek past video segments or modify media streams. Unknown ad formats may play. Private tabs stay private. Use Ctrl+N for the regular profile’s uBlock Origin installation. The shield’s request count includes only Sift’s own network blocks.

The source folder Filters contains an unmodified text copy of HaGeZi Multi Normal with its GPL license under Notices. Its hash is verified before reading it into a local lookup table. See [component provenance](Notices/Filter-sources.txt). The independent [NoMusic project](https://github.com/mohamedsadiqaguenaou/NoMusic) is ISC-licensed.

</details>

<details>
<summary><strong>Update verification and offline setup</strong></summary>

Open **⋯ → Check for updates**. The check and progress stay in the panel. The public update client uses HTTPS without GitHub credentials, browser cookies or a running WebView. Choose **Download Sift** and then **Install and restart**. The per-user Windows installer updates the installed copy and reopens it. Existing 0.2.x builds use **Check GitHub** and **Close Sift and install**. The 0.1.0 build needs a one-time MSI upgrade.

The public channel requires a stable release tagged vMAJOR.MINOR.PATCH with a matching Sift-Setup-MAJOR.MINOR.PATCH-x64.zip. The client verifies its signature, size, version and SHA-256 before staging a new MSI. The small restart helper is compiled with the Windows .NET Framework C# compiler and embedded in the app. It waits for the old process to exit, checks the signed installer digest again, then starts Windows Setup and reopens the installed copy. The portable folder stays unchanged. The local ZIP option works offline.

</details>

## Development

Sift is an independent Windows adaptation of Search by Office Commun. It uses C#, WinUI 3 and Microsoft Edge WebView2. The new window layout ports the [MIT-licensed Search interface](https://github.com/driceroland/Search/tree/92ae8dfb771c00b4b7eb3764d0001888b1a53f38/Sources/Search). See [the source credits](Notices/Sift.txt) for the design, tab grid, address field and settings code. Sift keeps its own name, icon and Windows controls.

<details>
<summary><strong>Build from source</strong></summary>

Use a recent x64 Windows installation with .NET SDK 10 and 64-bit PowerShell 7. Use SDK 10.0.403 to match the locked ILLink tools. Extract the source somewhere with a short, writable path. Run these commands in that directory. NuGet restores the locked packages on the first build.

```powershell
./Packaging/Build.ps1
```

The script runs the local checks, publishes the self-contained app to `artifacts/runtime` and writes a portable ZIP. Add `-SevenZip "C:\Program Files\7-Zip\7z.exe"` to also produce the solid 7z archive. The release uses partial trimming for framework code and keeps the three Sift assemblies, WebView2 projection and WinRT runtime rooted. JSON reflection remains enabled for saved profiles, extension data and signed updates. Packaging keeps the raw publish output for developers, omits optional CLR debugging and dump utilities from the distribution and stores the domain list as four Brotli streams. Sift checks the reconstructed list against the pinned SHA-256. The separate PDF helper checks the length and checksum of its two packed libraries before loading them in memory. It leaves any existing output folder untouched. Use `-Destination` with a fresh folder for another build. The app contains the .NET and WinUI components. Sift shares the Windows web engine across applications. It does not bundle a copy of Chromium. Full browsing requires a current [Evergreen WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/).

For an MSI as well, use WiX Toolset 5.0.2. These commands install a build tool into a local tools directory and build the setup package. They do not run the installer.

```powershell
dotnet tool install wix --tool-path ./tools --version 5.0.2 --allow-roll-forward
./Packaging/Build.ps1 -Destination ./artifacts-setup -Wix ./tools/wix.exe
```

The unsigned MSI targets the current Windows user. It installs under `%LOCALAPPDATA%\SiftBrowserApp`, adds a Start menu shortcut and registers Sift as an available browser for the current Windows user. App data under `%LOCALAPPDATA%\SiftBrowser` is separate. Both portable and installed builds use the same local profile collection.

</details>

<details>
<summary><strong>Tests and performance measurements</strong></summary>

Run the checks without the optional network operations using the first command. The second command makes real HTTPS requests to DuckDuckGo Lite, example.com, IANA, W3C (including a test PDF downloaded twice) and the two official uBlock releases and the NoMusic and HaramBlur source archives. It verifies the downloads and tests rejection of altered packages. It does not install extensions.

```powershell
dotnet run --project Checks -c Release
dotnet run --project Checks -c Release -- --network --extensions
```

Use `-LiveChecks` with the build script to run those checks as part of a build. Every run exercises 2,500 tab operations and 25 saved-session reloads. Network tests depend on the current public responses.

For the deterministic YouTube tests, run `node Checks/Media.mjs`. To run the local audio tests too, supply the directory containing NoMusic's verified assets as its first argument. The tests use Node.js 22 or later, a simulated player, pinned worklet code and generated non-musical noise. They never open audio hardware, play a recording or fetch media. These checks are distinct from live YouTube playback.

Use `dotnet run --project Checks -c Release -- --live-release` to test the latest published public update without an account. This verifies and stages it in a temporary directory without installation.

Set `SIFT_TEST_SWITCHES=1` with `--self-test` for three runs of 128 selections across 64 warmed private start tabs. Each measurement includes the selection handler and synchronous WinUI layout. The 32 ms pause between samples lets the dispatcher run and is excluded. The log reports mean, median, 95th percentile and managed allocations on the UI thread. This measures work in the browser shell. Network load, WebView2 rendering and frame presentation are outside the measurement. Leave this variable unset for normal tests.

Set `SIFT_TEST_NOMUSIC=1` with `--self-test` to fetch the pinned models in a disposable test profile, then test Standard and Lite on a generated noise signal in regular and private WebView2 tabs. The fixture exercises player replacement, switching, stopping and reloading.

Set `SIFT_TEST_WEBVIEW=1` with `--self-test` for the isolated engine check using only generated pages and a test extension. Leave the variable unset for the full self-test.

The optional Windows self-test below opens off-screen windows with synthetic profiles. It saves its own results, layouts and disposable profile files under `Sift-Diagnostics` beside the executable. Run it only on an extracted test copy. It uses the public examples, DuckDuckGo, IANA and W3C and does not sign in anywhere. The test also creates a tiny offline Manifest V3 fixture in its disposable profile. When WebView2 starts, it exercises registration, options and popup navigation, enable, disable and removal. The exit codes are 0 for success, 1 for failed assertions and 2 for unavailable WebView2 checks. Read the final count in the log as well.

```powershell
$test = Start-Process -FilePath ./artifacts/runtime/Sift.exe -ArgumentList '--self-test' -WindowStyle Hidden -Wait -PassThru
$test.ExitCode
Get-Content ./artifacts/runtime/Sift-Diagnostics/result.log -Tail 12
```

In the app, **Settings → Connection check** shows separate outcomes for the WebView2 Runtime, page rendering with JavaScript and HTTPS text retrieval. A successful text fetch only verifies the reader's connection.

</details>

<details>
<summary><strong>Source guide</strong></summary>

| Folder | Responsibilities |
| --- | --- |
| Sift | Window, address field, sidebar, tabs, split panes, profiles, settings, WebView2 and diagnostics |
| Core | Session storage, URL handling, local blocking, text extraction, NoMusic player scripts and extension checks |
| Article extraction | Unmodified [Mozilla Readability 0.6.0](https://github.com/mozilla/readability/tree/0.6.0), [Apache 2.0](Notices/Readability.txt). Used only when opening Reader on a rendered page. Sift converts the result to native text and links. |
| Offline QR codes | [QrCodeGenerator 3.2.1](https://www.nuget.org/packages/Net.Codecrete.QrCodeGenerator/3.2.1), [MIT](Notices/QrCodeGenerator.txt) |
| PdfText | On-demand, pipe-based PDF extraction with [PdfPig 0.1.16](https://github.com/UglyToad/PdfPig/tree/a7bb35662bbbf405efddad50aedc9bcdcf515afc) under [Apache 2.0](Notices/PdfPig.txt) |
| Filters | Separate, unmodified source list used by Sift’s built-in protection |
| Checks | Repeatable model and network tests |
| Packaging | Icon master and Windows icon generator, release build and per-user MSI generation |
| Notices | Privacy note, components, licenses and acknowledgments |

</details>

## Extensions and licenses

Open the puzzle piece or **Ctrl+Shift+E → Choose ZIP / Choose folder**. Use a developer-provided, built Manifest V3 extension you trust and are permitted to use. Review required and optional permissions, site access and content script matches. Sift stages a profile-local copy, verifies the snapshot before registration and asks WebView2 to load it only after approval. A digest does not establish publisher identity. Extensions may read or modify sites and share the data they access.

Select a listed extension for options, popup, access details, enable, disable or removal. Only pages declared in the reviewed manifest are offered. A popup runs in a separate extension view and may lack a Chrome active tab. The runtime supports a subset of Chrome APIs and may reject an extension. There is no direct Web Store or CRX installation, native messaging import or automatic extension updating. Remove the previous copy before reviewing an update. Imports accept ordinary single-disk ZIPs or folders with up to 4,096 entries, 128 MiB total, 32 MiB per file and a 512 KiB manifest. Sift keeps a copy under ChromeImports in the selected profile. Removal leaves the source ZIP or folder alone.

**Extensions → uBlock Origin** requests a specific upstream build only after the user selects it. The application checks the byte count, SHA-256, archive paths, manifest, version, dashboard and license before asking the regular WebView2 profile to load the unmodified extension. The extension ID and enabled status come from WebView2. A regular-tab extension is separate from the built-in domain rules and does not cover the text reader. Do not assume it operates in private tabs. Removal unregisters the extension. Its extracted files can remain in the profile's Extensions directory. This preview does not update extension versions automatically.

- [Classic uBlock Origin 1.78.2](https://github.com/gorhill/uBlock/releases/tag/1.78.2) uses Manifest V2. Current consumer Edge has [retired Manifest V2](https://learn.microsoft.com/microsoft-edge/extensions-chromium/developer-guide/manifest-v3). Runtime rejection is possible.
- [uBlock Origin Lite 2026.1223.54](https://github.com/uBlockOrigin/uBOL-home/releases/tag/2026.1223.54) is the developers' separate Manifest V3 release. The user must select it explicitly. Sift never switches editions automatically.

See [Sift's notices](Notices/Sift.txt) for the precise upstream revision, privacy details, extension source links and third-party terms. Search's [MIT license](LICENSE-Search.txt) is preserved. This build uses a distinct name and original icon, in line with [the upstream project's guidance](https://github.com/driceroland/Search#license). No extension archive, private profile or original Search branding is included. This preview has no legal certification or trademark clearance.
