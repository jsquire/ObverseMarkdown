# Obverse Markdown

### Summary

Obverse Markdown is a simple, native Windows editor for creating and editing GitHub-flavored Markdown documents. Each window focuses on one document and provides a single view that can be flipped between the Markdown source and a rendered preview. Documents remain ordinary Markdown files, so they can be opened and edited with other tools. The editor includes syntax highlighting and spell checking, while light and dark themes and imports from VS Code or Zed allow the appearance to be adapted to your preferences.

> [!WARNING]
> This project is fully vibe-coded. It has received multiple rounds of agentic code review and some high-level human review, but not deep, low-level human review. Use it at your own risk. It is provided as-is, with no guarantees.

![Obverse Markdown editing a Markdown document](docs/images/editor.png)

### Getting started

Open a Markdown file in Obverse Markdown and use Ctrl+P to switch between editing and preview. Portable packages contain the app and per-user install and uninstall scripts, while the app can also be run directly from the extracted package. The [engineering tools guide](eng/README.md) describes how to build a package and use the installation scripts.

### Configuration and environment variables

By default, the app stores its configuration under `%LOCALAPPDATA%\ObverseMarkdown`. This includes `settings.json`, imported themes in `themes`, recovery buffers in `buffers`, an optional `preview.css`, and the WebView2 profile. Recovery buffers contain unsaved document text and are stored as plain text. These files are separate from the installed application.

Set `OBVERSE_DATA_DIR` before starting the app to use a different data directory. This is useful for keeping development and test data separate from an existing installation.

### Rendering and security

The preview accepts a subset of HTML rather than arbitrary web content. Document-provided scripts and styles are not allowed, unsupported tags are shown as text, and unsupported attributes are removed. A content security policy and WebView2 request filtering provide additional restrictions, so some content can render differently from GitHub.

Local images and media must resolve inside the document folder, and paths through links or junctions inside that folder are rejected. Remote media loading is enabled by default for built-in GitHub hosts and permitted paths; other eligible remote hosts require approval, and remote loading can be turned off. Localhost and `127.0.0.1` remain allowed when remote loading is off. An allowed remote host receives the resulting network request.

The preview shows link destinations in the status bar on hover or focus. Web and email links open in their default handlers without a confirmation prompt, while local file links open only supported Markdown and text files inside the document folder. Math and Mermaid diagrams are not rendered, and code highlighting is limited to the bundled languages. Other known differences from GitHub are tracked in [future enhancements](docs/future-enhancements.md).

### Implementation

Obverse Markdown is implemented in C# using WinUI for the window and editor, with WebView2 used only for the preview. Markdown parsing, sanitization, and URL policy live in a separate library built on Markdig and HtmlSanitizer. The application depends on that library, but the library has no dependency on the application. Published builds use Native AOT for x64 and ARM64.

### Repository structure

- **src/App**  
  _The native Windows application and its preview assets._

- **src/Markdown**  
  _The Markdown rendering and document library._

- **tests**  
  _The NUnit test project._

- **eng**  
  _The build, test, packaging, and maintenance scripts._

- **docs**  
  _Future enhancement ideas._

- **ObverseMarkdown.slnx**  
  _The solution file for the application, library, and tests._

### Build, test, and package

Build on Windows with the .NET SDK selected by `global.json` and the C++ build tools required for [Native AOT](https://learn.microsoft.com/dotnet/core/deploying/native-aot/). Running the app also requires the [WebView2 Runtime](https://learn.microsoft.com/microsoft-edge/webview2/concepts/distribution). From the repository root, restore and build the solution, then run the test script.

```powershell
dotnet restore ObverseMarkdown.slnx
dotnet build ObverseMarkdown.slnx --no-restore
.\eng\test.ps1 -NoBuild
```

Restore downloads missing packages. The test script runs the NUnit suite and verifies vendored web assets against the npm registry. To create portable x64 and ARM64 ZIPs in `dist`, run `.\eng\package.ps1` after restoring dependencies. The [engineering tools guide](eng/README.md) covers package options, publishing, and asset maintenance.

### Contributing

We're not ready for external contributors yet.

### Origin of the name

The obverse is the front face of a coin. The name reflects flipping the same document between editing and preview.

### Resources

- [Engineering tools](eng/README.md)
- [Future enhancements](docs/future-enhancements.md)
- [Third-party notices](THIRD-PARTY-NOTICES.md)
