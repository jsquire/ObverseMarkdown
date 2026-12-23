---
name: obverse-architecture
description: Obverse Markdown project structure, dependency rules, key types, and security invariants. Load when working on project structure, the preview, or cross-cutting changes.
---

# Obverse Markdown Architecture

## Solution layout

```
ObverseMarkdown.slnx
├── src/
│   ├── Markdown/  (Obverse.Markdown.csproj)  Rendering, URL policy, highlighting, file I/O. No UI, no project dependencies
│   └── App/       (Obverse.App.csproj)       WinUI 3 unpackaged app with Native AOT. Depends on Markdown
├── tests/         (Obverse.Tests.csproj)     NUnit and NSubstitute tests for Markdown
├── licenses/                                 Verbatim license and notice files shipped with the app
├── THIRD-PARTY-NOTICES.md                    Licenses for every bundled third-party component
├── docs/future-enhancements.md
├── eng/                                      Vendored npm asset manifest, its verification script, and the icon generator
└── build.ps1                                 Portable publish for win-x64 and win-arm64
```

## Dependency rules

- `Markdown` has zero project dependencies and is `IsAotCompatible`.
- `Markdown` uses Markdig and HtmlSanitizer (with AngleSharp). `App` depends only on `Markdown`, Microsoft.WindowsAppSDK, and Microsoft.Web.WebView2.
- Every bundled third-party component is listed in `THIRD-PARTY-NOTICES.md`, with verbatim files in `licenses/`. Update both when a dependency is added or its version changes. Content file names must not contain extra dots, because the Windows App SDK resource indexer rejects them (PRI249).
- Every third-party package, stylesheet, script, or data file needs the owner's explicit approval before it is added. Package versions live only in `Directory.Packages.props`.
- npm assets are vendored, never installed. They are pinned to exact versions more than 7 days old and recorded in `eng/web-assets.json`, which `eng/Test-WebAssets.ps1` verifies. See the supply chain rules in `AGENTS.md`.
- Shared build settings live in `Directory.Build.props` (latest .NET release, nullable, warnings as errors, analyzers).
- Native AOT publish must stay free of warnings for both runtimes.

## Key types

- `IMarkdownRenderer` turns Markdown into sanitized HTML plus a link table (`RenderResult`). `MarkdownRenderer` parses GFM with Markdig and passes the output through `PreviewSanitizer`, which is built on HtmlSanitizer.
- `ImportedTheme` holds editor and code colors by `ThemeRole`. Colors are kept as parsed numbers and only written out as `#rrggbbaa`, so theme text can never reach CSS. `ThemeImporter` finds and reads the active VS Code or Zed theme (user-installed themes only) and maps it to roles. `ThemeImporter.FromFile` reads any theme file, importing every variant of a Zed family. `ImportedThemeStore` keeps one file per theme in `themes\<id>.json` under the data folder. Ids come from `ImportedTheme.ToFileId` and are checked with `IsValidFileId`, so a theme name can never become a path. The setting value is `Imported:<id>`, and the legacy `Imported` value maps to `Imported:imported`.
- `UrlPolicy` decides which links and resources are allowed and how link targets are displayed.
- `MarkdownHighlighter` tokenizes source for editor coloring (`MarkdownTokenKind`).
- `TextFile` reads and writes documents while keeping encoding and line endings (`TextFormat`).
- `DocumentStatistics` counts words and reading time at 265 words per minute.
- `MainWindow` is split into partial files by concern. `MainWindow.xaml.cs` holds window state and shortcuts. `.Themes` holds the built-in and imported themes. `.Editor` holds the RichEditBox, highlighting, and editing commands. `.Files` holds open, save, recent files, and the file watcher. `.Preview` holds the WebView2 host. `.Find` holds find and replace for both views. `.Help` holds the Help menu and the file association toggle.
- `AppSettings` is JSON under `%LOCALAPPDATA%\ObverseMarkdown`, serialized with source generation. `OBVERSE_DATA_DIR` overrides the folder for testing.
- `EditHistory` is the app's own undo stack, because highlight formatting would otherwise fill the RichEditBox undo history.
- `DocumentBuffer` keeps unsaved text under `buffers` in the data folder so it survives closing and crashes. A window owns a buffer through an exclusive lock file. Opening a saved file restores only that file's buffer. `App.OpenNewDocument` (launch without a file, Ctrl+N) restores unowned untitled buffers automatically and offers unowned saved-file buffers through `OfferKeptBuffersAsync`. A window never overwrites a buffer it didn't restore. The document file is written only by an explicit save. `MainWindow.Buffer` holds the window side. Writes happen on a background thread 250 ms after typing pauses, at most 500 ms apart during continuous typing, and on window deactivation. Closing, saving, and an unhandled UI exception write synchronously. Every write and delete takes a sequence number on the UI thread, and `DocumentBuffer` drops any operation older than the last one applied, so a slow background write can never overwrite newer text or undo a delete. Each write is flushed to disk before an atomic rename.
- The title bar uses the default drag region from `ExtendsContentIntoTitleBar` without `SetTitleBar`. `UpdateTitleBarLayout` marks the menu bar and the centered `TitleBarButtons` as `NonClientRegionKind.Passthrough` on every layout change. Any new interactive title bar control needs a pass-through rect, or clicks will drag the window.
- `EditorPalette` holds the Primer-based editor colors for light and dark dimmed. Keep it in step with the dark variables in `Web/style.css` and the brushes in `App.xaml`. An imported theme replaces the palette and the editor's `TextControl*` brushes, and `RefreshTheme` restores the originals when it is turned off.
- `JumpList` puts recent files in the taskbar jump list. `FileAssociation` adds Obverse Markdown to the Open with list for `.md` under `HKCU\Software\Classes` only, removes only what it wrote, and repairs a stale exe path on launch.

## Preview invariants

- WebView2 renders the preview only. The shell and editor are native WinUI.
- The page and its assets are served from `https://app.obverse.invalid` through `WebResourceRequested`. Document-relative files come from `https://doc.obverse.invalid` and must resolve inside the document folder.
- Rendered HTML is pushed with `PostWebMessageAsJson`, and messages from the page are accepted only when `Source` is the app URL.
- Document scripts never run. Disallowed HTML is encoded and shown as text. Documents can't supply CSS. An imported theme's code colors are served as `/theme.css` after `style.css`. The owner's own `preview.css` in the settings folder is served as `/user.css` after that. It is local configuration, not document content, and the CSP still blocks remote loads from it.
- Remote images load only from allowed hosts over `https`, plus `localhost` and `127.0.0.1`.
- Every link click is cancelled in WebView2 and handled by the app, using the link table so the status bar shows what will open.
- Browser accelerator keys are off, so the page forwards Ctrl and function keys to the app as messages.
- The page theme comes from the `theme` field of every host message, not from `prefers-color-scheme`. The InPrivate profile ignores `CoreWebView2Profile.PreferredColorScheme` (observed on 2026-12-11), so media queries follow Windows. `preview.js` sets `data-theme`, switches the dark stylesheet's `media`, and rewrites theme-aware `picture > source` media. Scope dark CSS with `:root[data-theme="dark"]`.
