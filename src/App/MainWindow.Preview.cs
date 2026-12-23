using System.Buffers;
using System.Collections.Frozen;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.ApplicationModel.DataTransfer;
using Windows.Foundation;
using Windows.Storage.Streams;
using Windows.System;

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Web.WebView2.Core;

namespace Squire.Obverse.App;

/// <summary>
///   The rendered preview. Every request from the page passes through <see cref="OnWebResourceRequested" />,
///   which serves bundled assets and document images and blocks everything that is not allowed.
/// </summary>
///
public sealed partial class MainWindow
{
    private const string AppHost = "app.obverse.invalid";
    private const string AppUrl = "https://" + AppHost + "/index.html";
    private const string UserStylesheetPath = "/user.css";
    private const string AttachmentRedirectHost = "github-production-user-asset-6210df.s3.amazonaws.com";
    private const long MaximumImageBytes = 64L * 1024 * 1024;
    private const long MaximumMediaBytes = 4L * 1024 * 1024 * 1024;
    private const long MaximumStylesheetBytes = 1024 * 1024;

    private const string UserStylesheetTemplate = """
        /*
          Obverse Markdown preview stylesheet.

          This file loads after the built-in GitHub styles, so its rules extend or override them.
          Changes apply the next time you switch back to Obverse Markdown.
          Scope dark theme rules with :root[data-theme="dark"]. Remote resources such as
          @import and url() to other sites are blocked by the preview's Content Security Policy.

          Examples:

          .markdown-body { font-size: 20px; max-width: 1100px; }
          :root[data-theme="dark"] .markdown-body { color: #adbac7; }
        */

        """;

    private static readonly FrozenDictionary<string, string> WebContentTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".html"] = "text/html; charset=utf-8",
        [".js"] = "text/javascript; charset=utf-8",
        [".css"] = "text/css; charset=utf-8",
        [".svg"] = "image/svg+xml",
        [".wasm"] = "application/wasm",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    // Only files that ship in the Web folder are served, keyed by their exact request path.
    private static readonly Lazy<FrozenDictionary<string, string>> WebAssets = new(LoadWebAssets);

    private static readonly FrozenDictionary<string, string> ImageContentTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".gif"] = "image/gif",
        [".webp"] = "image/webp",
        [".avif"] = "image/avif",
        [".bmp"] = "image/bmp",
        [".ico"] = "image/x-icon",
        [".svg"] = "image/svg+xml",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenDictionary<string, string> MediaContentTypes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        [".mp4"] = "video/mp4",
        [".webm"] = "video/webm",
        [".mov"] = "video/quicktime",
        [".mp3"] = "audio/mpeg",
        [".ogg"] = "audio/ogg",
        [".wav"] = "audio/wav",
        [".m4a"] = "audio/mp4",
    }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly WebView2 _preview = new() { AllowDrop = false, Visibility = Visibility.Collapsed };
    private readonly MarkdownRenderer _renderer = new();
    private readonly HashSet<string> _sessionHosts = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dismissedHosts = new(StringComparer.Ordinal);
    private IReadOnlyList<LinkTarget> _links = [];
    private IReadOnlyCollection<string> _blockedHosts = [];
    private bool _isPreviewReady;
    private int _revision;
    private DateTime _userStylesheetStamp;

    private async void InitializePreview()
    {
        ContentGrid.Children.Add(_preview);

        try
        {
            var environment = await CoreWebView2Environment.CreateWithOptionsAsync(
                browserExecutableFolder: null,
                userDataFolder: Path.Combine(AppSettings.DataDirectory, "WebView2"),
                options: new CoreWebView2EnvironmentOptions());

            var controllerOptions = environment.CreateCoreWebView2ControllerOptions();
            controllerOptions.IsInPrivateModeEnabled = true;
            await _preview.EnsureCoreWebView2Async(environment, controllerOptions);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            SetStatusMessage($"Preview unavailable. {ex.Message}", isWarning: true);
            return;
        }

        var core = _preview.CoreWebView2;
        core.Profile.PreferredColorScheme = GetPreferredColorScheme();
        var settings = core.Settings;
        settings.AreBrowserAcceleratorKeysEnabled = false;
        settings.AreDefaultContextMenusEnabled = false;
        settings.AreDefaultScriptDialogsEnabled = false;
        settings.AreDevToolsEnabled = true;
        settings.AreHostObjectsAllowed = false;
        settings.IsGeneralAutofillEnabled = false;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsReputationCheckingRequired = false;
        settings.IsStatusBarEnabled = false;
        settings.IsSwipeNavigationEnabled = false;
        settings.IsZoomControlEnabled = false;
        settings.IsWebMessageEnabled = true;

        core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        core.WebResourceRequested += OnWebResourceRequested;
        core.WebMessageReceived += OnWebMessageReceived;
        core.NavigationStarting += (_, args) => args.Cancel = !string.Equals(args.Uri, AppUrl, StringComparison.Ordinal);
        core.FrameNavigationStarting += (_, args) => args.Cancel = true;
        core.NewWindowRequested += (_, args) => args.Handled = true;
        core.DownloadStarting += (_, args) => args.Cancel = true;
        core.LaunchingExternalUriScheme += (_, args) => args.Cancel = true;
        core.BasicAuthenticationRequested += (_, args) => args.Cancel = true;
        core.ClientCertificateRequested += (_, args) =>
        {
            args.Cancel = true;
            args.Handled = true;
        };
        core.ScreenCaptureStarting += (_, args) => args.Cancel = true;
        core.SaveAsUIShowing += (_, args) => args.Cancel = true;
        core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
        core.ServerCertificateErrorDetected += (_, args) => args.Action = CoreWebView2ServerCertificateErrorAction.Cancel;
        core.Find.MatchCountChanged += (_, _) => UpdatePreviewFindStatus();
        core.Find.ActiveMatchIndexChanged += (_, _) => UpdatePreviewFindStatus();
        core.NavigationCompleted += (_, args) =>
        {
            if (!args.IsSuccess)
            {
                SetStatusMessage($"Preview failed to load ({args.WebErrorStatus}).", isWarning: true);
            }
        };

        core.Navigate(AppUrl);
    }

    private void ReloadPreview()
    {
        // The page's Content Security Policy lists the allowed image hosts, so approvals need a fresh page.
        if (_preview.CoreWebView2 is { } core && _isPreviewReady)
        {
            _isPreviewReady = false;
            core.Navigate(AppUrl);
        }
    }

    private void RenderPreview()
    {
        if (!_isPreview || !_isPreviewReady)
        {
            return;
        }

        var result = _renderer.Render(_lastText, new RenderOptions(_settings.LoadRemoteImages, IsImageHostAllowed));
        _links = result.Links;
        _blockedHosts = result.BlockedHosts;

        PostToPreview(writer =>
        {
            writer.WriteString("kind", "render");
            writer.WriteNumber("revision", ++_revision);
            writer.WriteString("html", result.Html);
        });

        UpdateImageInfoBar();
    }

    private void PostToPreview(Action<Utf8JsonWriter> write)
    {
        if (!_isPreviewReady || _preview.CoreWebView2 is not { } core || !string.Equals(core.Source, AppUrl, StringComparison.Ordinal))
        {
            return;
        }

        // The page picks its stylesheets from the message theme, because the InPrivate profile ignores this preference.
        core.Profile.PreferredColorScheme = GetPreferredColorScheme();
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("theme", Root.ActualTheme == ElementTheme.Dark ? "dark" : "light");
            writer.WriteNumber("zoom", _zoom);
            write(writer);
            writer.WriteEndObject();
        }

        core.PostWebMessageAsJson(Encoding.UTF8.GetString(buffer.WrittenSpan));
    }

    private CoreWebView2PreferredColorScheme GetPreferredColorScheme() =>
        Root.ActualTheme == ElementTheme.Dark ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;

    private bool IsImageHostAllowed(string host) =>
        _sessionHosts.Contains(host) || _settings.IsImageHostAllowed(host, _filePath);

    private void OnWebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (!string.Equals(args.Source, AppUrl, StringComparison.Ordinal))
        {
            return;
        }

        JsonDocument message;

        try
        {
            message = JsonDocument.Parse(args.WebMessageAsJson);
        }
        catch (JsonException)
        {
            return;
        }

        using (message)
        {
            var root = message.RootElement;

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("kind", out var kind)
                || kind.ValueKind != JsonValueKind.String)
            {
                return;
            }

            switch (kind.GetString())
            {
                case "ready":
                    _isPreviewReady = true;
                    RenderPreview();
                    break;

                case "rendered":
                    sender.CookieManager.DeleteAllCookies();
                    break;

                case "hover":
                    ShowLinkTarget(GetLinkIndex(root));
                    break;

                case "open":
                    _ = OpenLinkAsync(GetLinkIndex(root));
                    break;

                case "key":
                    HandlePreviewKey(root);
                    break;

                case "copy" when root.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String:
                    CopyToClipboard(text.GetString()!);
                    break;

                case "menu":
                    ShowPreviewMenu(root);
                    break;
            }
        }
    }

    private void CopyPreviewSelection() => PostToPreview(writer => writer.WriteString("kind", "copy"));

    private void SelectAllPreview() => PostToPreview(writer => writer.WriteString("kind", "selectAll"));

    private static void CopyToClipboard(string text)
    {
        if (text.Length == 0)
        {
            return;
        }

        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
    }

    private void ShowPreviewMenu(JsonElement root)
    {
        if (!root.TryGetProperty("x", out var xElement) || !xElement.TryGetDouble(out var x)
            || !root.TryGetProperty("y", out var yElement) || !yElement.TryGetDouble(out var y)
            || !double.IsFinite(x) || !double.IsFinite(y))
        {
            return;
        }

        var hasSelection = root.TryGetProperty("selection", out var selection) && selection.ValueKind == JsonValueKind.True;
        var copy = new MenuFlyoutItem { Text = "Copy", KeyboardAcceleratorTextOverride = "Ctrl+C", IsEnabled = hasSelection };
        copy.Click += (_, _) => CopyPreviewSelection();
        var selectAll = new MenuFlyoutItem { Text = "Select all", KeyboardAcceleratorTextOverride = "Ctrl+A" };
        selectAll.Click += (_, _) => SelectAllPreview();

        var menu = new MenuFlyout();
        menu.Items.Add(copy);
        menu.Items.Add(selectAll);

        // Page coordinates are CSS pixels, which match XAML units because the WebView2 zoom factor stays at 1.
        var position = new Point(Math.Clamp(x, 0, _preview.ActualWidth), Math.Clamp(y, 0, _preview.ActualHeight));
        menu.ShowAt(_preview, new FlyoutShowOptions { Position = position });
    }

    private int GetLinkIndex(JsonElement root) =>
        root.TryGetProperty("index", out var index) && index.TryGetInt32(out var value) && value >= 0 && value < _links.Count
            ? value
            : -1;

    private void ShowLinkTarget(int index)
    {
        if (index < 0)
        {
            SetStatusMessage(string.Empty, isWarning: false);
            return;
        }

        var (text, isWarning) = UrlPolicy.Describe(_links[index]);
        SetStatusMessage(text, isWarning);
    }

    private async Task OpenLinkAsync(int index)
    {
        if (index < 0)
        {
            return;
        }

        var target = _links[index];

        switch (target.Kind)
        {
            case LinkKind.Web or LinkKind.Mail:
                await Launcher.LaunchUriAsync(new Uri(target.Url));
                break;

            case LinkKind.LocalFile when TryResolveDocumentFile(target.Value, out var path)
                && MarkdownExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase)
                && File.Exists(path):
                App.Current.OpenWindow(path);
                break;

            case LinkKind.LocalFile:
                SetStatusMessage($"Only Markdown files inside the document folder can be opened. {target.Value}", isWarning: true);
                break;
        }
    }

    private void HandlePreviewKey(JsonElement root)
    {
        var code = root.TryGetProperty("code", out var codeElement) && codeElement.ValueKind == JsonValueKind.String ? codeElement.GetString()! : string.Empty;

        // Synthesized input can arrive without a physical key code, so the character is used instead.
        if (code.Length == 0 && root.TryGetProperty("key", out var keyElement) && keyElement.ValueKind == JsonValueKind.String)
        {
            code = keyElement.GetString() switch
            {
                [var letter] when char.IsAsciiLetter(letter) => "Key" + char.ToUpperInvariant(letter),
                [var digit] when char.IsAsciiDigit(digit) => "Digit" + digit,
                "=" or "+" => "Equal",
                "-" => "Minus",
                var other => other ?? string.Empty,
            };
        }

        var control = root.TryGetProperty("ctrl", out var ctrl) && ctrl.ValueKind == JsonValueKind.True;
        var shift = root.TryGetProperty("shift", out var shiftElement) && shiftElement.ValueKind == JsonValueKind.True;
        var key = code switch
        {
            ['K', 'e', 'y', var letter] when letter is >= 'A' and <= 'Z' => VirtualKey.A + (letter - 'A'),
            ['D', 'i', 'g', 'i', 't', var digit] when digit is >= '0' and <= '9' => VirtualKey.Number0 + (digit - '0'),
            "Equal" or "NumpadAdd" => VirtualKey.Add,
            "Minus" or "NumpadSubtract" => VirtualKey.Subtract,
            "Numpad0" => VirtualKey.NumberPad0,
            "Escape" => VirtualKey.Escape,
            ['F', .. var number] when int.TryParse(number, out var function) && function is >= 1 and <= 24 => VirtualKey.F1 + (function - 1),
            _ => VirtualKey.None,
        };

        if (key != VirtualKey.None)
        {
            TryHandleShortcut(key, control, shift, alt: false);
        }
    }

    private async void OnWebResourceRequested(CoreWebView2 sender, CoreWebView2WebResourceRequestedEventArgs args)
    {
        var request = args.Request;
        request.Headers.RemoveHeader("Cookie");

        if (!Uri.TryCreate(request.Uri, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            args.Response = CreateEmptyResponse(sender, 403, "Forbidden");
            return;
        }

        var isApp = IsHttpsHost(uri, AppHost);
        var isDocument = IsHttpsHost(uri, UrlPolicy.DocumentHost);

        if (!isApp && !isDocument)
        {
            // Leaving the response unset lets an allowed image or media request continue to the network.
            if (!IsRemoteResourceAllowed(uri, args.ResourceContext))
            {
                args.Response = CreateEmptyResponse(sender, 403, "Forbidden");
            }

            return;
        }

        var deferral = args.GetDeferral();

        try
        {
            args.Response = isApp
                ? await CreateAssetResponseAsync(sender, uri.AbsolutePath)
                : await CreateDocumentResponseAsync(sender, uri, args.ResourceContext);
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static bool IsHttpsHost(Uri uri, string host) =>
        uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.Equals(uri.Host, host, StringComparison.OrdinalIgnoreCase);

    private bool IsRemoteResourceAllowed(Uri uri, CoreWebView2WebResourceContext context)
    {
        if (context is not (CoreWebView2WebResourceContext.Image or CoreWebView2WebResourceContext.Media))
        {
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !IsLoopback(uri))
        {
            return false;
        }

        if (!_settings.LoadRemoteImages && !IsLoopback(uri))
        {
            return false;
        }

        if (uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort && string.Equals(uri.Host, AttachmentRedirectHost, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var decision = context == CoreWebView2WebResourceContext.Media
            ? UrlPolicy.ParseMedia(uri.OriginalString, IsImageHostAllowed)
            : UrlPolicy.ParseImage(uri.OriginalString, IsImageHostAllowed);

        return decision.IsAllowed && !string.Equals(new Uri(decision.Url!).Host, UrlPolicy.DocumentHost, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsLoopback(Uri uri) => uri.Host is "localhost" or "127.0.0.1";

    private async Task<CoreWebView2WebResourceResponse> CreateAssetResponseAsync(CoreWebView2 core, string path)
    {
        if (path == UserStylesheetPath)
        {
            return await CreateUserStylesheetResponseAsync(core);
        }

        if (path == ThemeStylesheetPath)
        {
            return await CreateResponseAsync(core, Encoding.UTF8.GetBytes(GetThemeStylesheet()), "text/css; charset=utf-8");
        }

        if (!WebAssets.Value.TryGetValue(path, out var contentType))
        {
            return CreateEmptyResponse(core, 404, "Not Found");
        }

        byte[] body;

        try
        {
            body = await File.ReadAllBytesAsync(Path.Combine(AppContext.BaseDirectory, "Web", path.TrimStart('/')));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CreateEmptyResponse(core, 404, "Not Found");
        }

        var headers = path == "/index.html" ? "Content-Security-Policy: " + BuildContentSecurityPolicy(GetImportMapHash(body)) : null;
        return await CreateResponseAsync(core, body, contentType, headers);
    }

    private static FrozenDictionary<string, string> LoadWebAssets()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Web");
        var assets = new Dictionary<string, string>(StringComparer.Ordinal);

        if (Directory.Exists(root))
        {
            foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            {
                if (WebContentTypes.TryGetValue(Path.GetExtension(file), out var contentType))
                {
                    assets["/" + Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/')] = contentType;
                }
            }
        }

        return assets.ToFrozenDictionary(StringComparer.Ordinal);
    }

    // The inline import map is the page's only inline script, so the policy allows exactly its hash.
    private static string? GetImportMapHash(byte[] page)
    {
        var match = ImportMapPattern().Match(Encoding.UTF8.GetString(page));
        return match.Success ? Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(match.Groups[1].Value))) : null;
    }

    [GeneratedRegex("""<script type="importmap">(.*?)</script>""", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex ImportMapPattern();

    private async Task<CoreWebView2WebResourceResponse> CreateDocumentResponseAsync(CoreWebView2 core, Uri uri, CoreWebView2WebResourceContext context)
    {
        var (contentTypes, maximumBytes) = context switch
        {
            CoreWebView2WebResourceContext.Image => (ImageContentTypes, MaximumImageBytes),
            CoreWebView2WebResourceContext.Media => (MediaContentTypes, MaximumMediaBytes),
            _ => (null, 0L),
        };

        if (contentTypes is null
            || !UrlPolicy.TryNormalizeRelativePath(uri.AbsolutePath.TrimStart('/'), out var relative)
            || !TryResolveDocumentFile(relative, out var path)
            || !contentTypes.TryGetValue(Path.GetExtension(path), out var contentType))
        {
            return CreateEmptyResponse(core, 404, "Not Found");
        }

        try
        {
            var info = new FileInfo(path);

            if (!info.Exists || info.Length > maximumBytes)
            {
                return CreateEmptyResponse(core, 404, "Not Found");
            }

            if (context == CoreWebView2WebResourceContext.Media)
            {
                // Media streams from disk rather than being read into memory.
                var stream = await FileRandomAccessStream.OpenAsync(path, Windows.Storage.FileAccessMode.Read);
                return core.Environment.CreateWebResourceResponse(stream, 200, "OK", $"Content-Type: {contentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff");
            }

            return await CreateResponseAsync(core, await File.ReadAllBytesAsync(path), contentType);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return CreateEmptyResponse(core, 404, "Not Found");
        }
    }

    private bool TryResolveDocumentFile(string relative, out string path)
    {
        path = string.Empty;

        if (_filePath is null || Path.GetDirectoryName(_filePath) is not { } folder)
        {
            return false;
        }

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        var candidate = Path.GetFullPath(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));

        if (!candidate.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // A link or junction inside the folder could point anywhere, so none are followed.
        var current = root;

        foreach (var segment in candidate[(root.Length + 1)..].Split(Path.DirectorySeparatorChar))
        {
            current = Path.Combine(current, segment);

            try
            {
                if (File.Exists(current) || Directory.Exists(current))
                {
                    if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    {
                        return false;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
        }

        path = candidate;
        return true;
    }

    private static string GetUserStylesheetFile() => Path.Combine(AppSettings.DataDirectory, "preview.css");

    private static DateTime GetUserStylesheetStamp()
    {
        var info = new FileInfo(GetUserStylesheetFile());
        return info.Exists ? info.LastWriteTimeUtc : DateTime.MinValue;
    }

    private async Task<CoreWebView2WebResourceResponse> CreateUserStylesheetResponseAsync(CoreWebView2 core)
    {
        // The stylesheet is the owner's own file, not document content. The page CSP still limits what it can load.
        _userStylesheetStamp = GetUserStylesheetStamp();
        var body = Array.Empty<byte>();

        try
        {
            var info = new FileInfo(GetUserStylesheetFile());

            if (info.Exists && info.Length <= MaximumStylesheetBytes)
            {
                body = await File.ReadAllBytesAsync(info.FullName);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            body = [];
        }

        return await CreateResponseAsync(core, body, "text/css; charset=utf-8");
    }

    private async Task EditPreviewStylesheetAsync()
    {
        var path = GetUserStylesheetFile();
        bool launched;

        try
        {
            Directory.CreateDirectory(AppSettings.DataDirectory);

            if (!File.Exists(path))
            {
                await File.WriteAllTextAsync(path, UserStylesheetTemplate.ReplaceLineEndings("\r\n"));
            }

            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(path);
            launched = await Launcher.LaunchFileAsync(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            SetStatusMessage("Could not open the preview stylesheet. " + ex.Message, isWarning: true);
            return;
        }

        if (!launched)
        {
            SetStatusMessage("No app opened the preview stylesheet. It is at " + path, isWarning: true);
        }
    }

    private void OnActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            FlushPendingBuffer(inBackground: true);
        }

        if (args.WindowActivationState == WindowActivationState.Deactivated)
        {
            return;
        }

        if (GetThemeKey() != _appliedThemeKey)
        {
            RefreshTheme();
        }
        else if (_isPreviewReady && GetUserStylesheetStamp() != _userStylesheetStamp)
        {
            ReloadPreview();
        }
    }

    private string BuildContentSecurityPolicy(string? importMapHash)
    {
        const string Loopback = " http://localhost:* https://localhost:* http://127.0.0.1:* https://127.0.0.1:*";
        var images = new StringBuilder("https://" + AppHost + " https://" + UrlPolicy.DocumentHost + Loopback);
        var media = new StringBuilder("https://" + UrlPolicy.DocumentHost + Loopback);

        if (_settings.LoadRemoteImages)
        {
            var hosts = new SortedSet<string>(UrlPolicy.BuiltInImageHosts, StringComparer.Ordinal) { AttachmentRedirectHost };
            hosts.UnionWith(_sessionHosts);
            hosts.UnionWith(_settings.AlwaysAllowedImageHosts);

            if (_filePath is not null && _settings.DocumentImageHosts.TryGetValue(_filePath, out var documentHosts))
            {
                hosts.UnionWith(documentHosts);
            }

            foreach (var host in hosts)
            {
                images.Append(" https://").Append(host);
                media.Append(" https://").Append(host);
            }
        }

        // 'wasm-unsafe-eval' lets the bundled code highlighter compile its WebAssembly regular expression engine.
        var scripts = "https://" + AppHost + " 'wasm-unsafe-eval'" + (importMapHash is null ? string.Empty : " 'sha256-" + importMapHash + "'");

        return "default-src 'none'; script-src " + scripts + "; style-src https://" + AppHost + "; connect-src https://" + AppHost
            + "; img-src " + images + "; media-src " + media
            + "; object-src 'none'; frame-src 'none'; worker-src 'none'; base-uri 'none'; form-action 'none'"
            + "; require-trusted-types-for 'script'; trusted-types obverse";
    }

    private static CoreWebView2WebResourceResponse CreateEmptyResponse(CoreWebView2 core, int status, string reason) =>
        core.Environment.CreateWebResourceResponse(new InMemoryRandomAccessStream(), status, reason, "Content-Type: text/plain\r\nCache-Control: no-store");

    private static async Task<CoreWebView2WebResourceResponse> CreateResponseAsync(CoreWebView2 core, byte[] body, string contentType, string? extraHeader = null)
    {
        var stream = new InMemoryRandomAccessStream();

        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(body);
            await writer.StoreAsync();
            writer.DetachStream();
        }

        var headers = $"Content-Type: {contentType}\r\nCache-Control: no-store\r\nX-Content-Type-Options: nosniff";

        if (extraHeader is not null)
        {
            headers += "\r\n" + extraHeader;
        }

        return core.Environment.CreateWebResourceResponse(stream, 200, "OK", headers);
    }

    private void UpdateImageInfoBar()
    {
        var pending = _blockedHosts.Where(host => !_dismissedHosts.Contains(host)).Order(StringComparer.Ordinal).ToList();

        if (!_isPreview || pending.Count == 0)
        {
            ImageInfoBar.IsOpen = false;
            return;
        }

        ImageInfoBar.Message = "Images from these sites were not loaded. " + string.Join(", ", pending);
        AllowDocumentImagesButton.Visibility = _filePath is null ? Visibility.Collapsed : Visibility.Visible;
        ImageInfoBar.IsOpen = true;
    }

    private void ApproveBlockedHosts(Action<string> approve)
    {
        foreach (var host in _blockedHosts)
        {
            approve(host);
        }

        _settings.Save();
        ImageInfoBar.IsOpen = false;
        ReloadPreview();
    }

    private void OnAllowImagesForDocumentClicked(object sender, RoutedEventArgs args)
    {
        if (_filePath is not { } path)
        {
            return;
        }

        if (!_settings.DocumentImageHosts.TryGetValue(path, out var hosts))
        {
            hosts = [];
            _settings.DocumentImageHosts[path] = hosts;
        }

        ApproveBlockedHosts(host =>
        {
            if (!hosts.Contains(host))
            {
                hosts.Add(host);
            }
        });
    }

    private void OnAllowImagesAlwaysClicked(object sender, RoutedEventArgs args) =>
        ApproveBlockedHosts(host =>
        {
            if (!_settings.AlwaysAllowedImageHosts.Contains(host))
            {
                _settings.AlwaysAllowedImageHosts.Add(host);
            }
        });

    private void OnAllowImagesSessionClicked(object sender, RoutedEventArgs args) =>
        ApproveBlockedHosts(host => _sessionHosts.Add(host));

    private void OnImageInfoBarClosed(InfoBar sender, InfoBarClosedEventArgs args)
    {
        if (args.Reason == InfoBarCloseReason.CloseButton)
        {
            _dismissedHosts.UnionWith(_blockedHosts);
        }
    }

    private void OnDevToolsClicked(object sender, RoutedEventArgs args) => _preview.CoreWebView2?.OpenDevToolsWindow();
}
