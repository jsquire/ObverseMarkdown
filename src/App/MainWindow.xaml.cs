using System.Globalization;
using Windows.Graphics;
using Windows.System;
using Windows.UI;

using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Squire.Obverse.App;

/// <summary>
///   A window holding one document, shown either as Markdown source or as a rendered preview.
/// </summary>
///
public sealed partial class MainWindow : Window, IDisposable
{
    private const double MinimumZoom = 0.5;
    private const double MaximumZoom = 3;
    private const double ZoomStep = 0.1;
    private const double TitleBarButtonsGap = 16;
    private static readonly int[] FontSizes = [12, 13, 14, 15, 16, 17, 18, 20, 22, 24, 28];
    private readonly AppSettings _settings = AppSettings.Current;
    private readonly string? _initialPath;
    private readonly bool _startInPreview;
    private double _zoom = 1;
    private double _titleBarButtonsWidth;
    private WindowPlacement? _normalPlacement;
    private bool _wasMaximized;
    private bool _isPreview;
    private bool _isCloseConfirmed;
    private bool _isDialogOpen;

    /// <summary>
    ///   Initializes a new instance of the <see cref="MainWindow" /> class.
    /// </summary>
    ///
    /// <param name="path">The full path of a document to open, or <c>null</c> for an empty document.</param>
    /// <param name="buffer">A recovery buffer to restore, already owned by the caller, or <c>null</c> for none.</param>
    /// <param name="offeredBuffers">Kept buffers for saved documents to offer for restoring, already owned by the caller, or <c>null</c> for none.</param>
    /// <param name="startInPreview"><c>true</c> to show the preview once the document loads; otherwise, <c>false</c>.</param>
    ///
    internal MainWindow(string? path, DocumentBuffer? buffer = null, IReadOnlyList<DocumentBuffer>? offeredBuffers = null, bool startInPreview = false)
    {
        InitializeComponent();
        _initialPath = path;
        _startInPreview = startInPreview;
        _pendingBuffer = buffer;
        _offeredBuffers.AddRange(offeredBuffers ?? []);

        ExtendsContentIntoTitleBar = true;
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "Obverse.ico"));
        RestoreWindowPlacement();
        AppWindow.Changed += OnAppWindowChanged;
        AppWindow.Closing += OnAppWindowClosing;
        Closed += OnClosed;
        Root.ActualThemeChanged += (_, _) => OnActualThemeChanged();

        WordWrapMenuItem.IsChecked = _settings.WordWrap;
        SpellCheckMenuItem.IsChecked = _settings.SpellCheck;
        RemoteImagesMenuItem.IsChecked = _settings.LoadRemoteImages;
        AssociationMenuItem.IsChecked = FileAssociation.IsRegistered;
        BuildFontSizeMenu();
        ApplyThemeSetting();
        InitializeEditor();
        InitializeBuffer();
        RebuildRecentFilesMenu();
        UpdateTitle();
        UpdateStatus();

        Root.Loaded += OnRootLoaded;
        Activated += OnActivated;
    }

    private async void OnRootLoaded(object sender, RoutedEventArgs args)
    {
        Root.Loaded -= OnRootLoaded;
        InitializePreview();

        if (_initialPath is not null)
        {
            await LoadDocumentAsync(_initialPath, _pendingBuffer);
        }
        else if (_pendingBuffer is not null)
        {
            await RestoreUntitledBufferAsync(_pendingBuffer);
        }

        _pendingBuffer = null;
        await OfferKeptBuffersAsync();

        if (_startInPreview && !_isPreview)
        {
            TogglePreview();
            return;
        }

        // Loading can precede the first layout pass, so focus is set once the queue is idle.
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () => Editor.Focus(FocusState.Programmatic));
    }

    private void OnRootPreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        // Keys pressed inside the preview arrive through the page script instead.
        if (ReferenceEquals(args.OriginalSource, _preview))
        {
            return;
        }

        if (TryHandleShortcut(args.Key, IsKeyDown(VirtualKey.Control), IsKeyDown(VirtualKey.Shift), IsKeyDown(VirtualKey.Menu)))
        {
            args.Handled = true;
        }
    }

    private bool TryHandleShortcut(VirtualKey key, bool control, bool shift, bool alt)
    {
        if (alt)
        {
            return false;
        }

        switch (key)
        {
            case VirtualKey.F3:
                FindAgain(forward: !shift);
                return true;

            case VirtualKey.F1 when !control && !shift:
                _ = ShowShortcutsAsync();
                return true;

            case VirtualKey.F11 when !control:
                ToggleFullScreen();
                return true;

            case VirtualKey.Escape when !control && FindBar.Visibility == Visibility.Visible:
                CloseFindBar();
                return true;
        }

        if (!control)
        {
            return false;
        }

        switch (key)
        {
            case VirtualKey.N when !shift:
                App.Current.OpenNewDocument();
                return true;

            case VirtualKey.O when !shift:
                _ = OpenWithPickerAsync();
                return true;

            case VirtualKey.S:
                _ = shift ? SaveAsAsync() : SaveAsync();
                return true;

            case VirtualKey.W when !shift:
                _ = CloseWithPromptAsync();
                return true;

            case VirtualKey.P when !shift:
            case VirtualKey.V when shift:
                TogglePreview();
                return true;

            case VirtualKey.F when !shift:
                ShowFindBar(replace: false);
                return true;

            case VirtualKey.H when !shift:
                ShowFindBar(replace: true);
                return true;

            case VirtualKey.Add or (VirtualKey)187:
                SetZoom(_zoom + ZoomStep);
                return true;

            case VirtualKey.Subtract or (VirtualKey)189:
                SetZoom(_zoom - ZoomStep);
                return true;

            case VirtualKey.Number0 or VirtualKey.NumberPad0:
                SetZoom(1);
                return true;
        }

        return false;
    }

    private static bool IsKeyDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void TogglePreview()
    {
        _isPreview = !_isPreview;
        PreviewMenuItem.IsChecked = _isPreview;
        PreviewToggleButton.IsChecked = _isPreview;
        CloseFindBar();

        if (_isPreview)
        {
            Editor.Visibility = Visibility.Collapsed;
            _preview.Visibility = Visibility.Visible;
            RenderPreview();
            _preview.Focus(FocusState.Programmatic);
        }
        else
        {
            ImageInfoBar.IsOpen = false;
            _preview.Visibility = Visibility.Collapsed;
            Editor.Visibility = Visibility.Visible;
            SetStatusMessage(string.Empty, isWarning: false);
            Editor.Focus(FocusState.Programmatic);
        }
    }

    private void SetZoom(double zoom)
    {
        _zoom = Math.Round(Math.Clamp(zoom, MinimumZoom, MaximumZoom), 2);
        Editor.FontSize = _settings.FontSize * _zoom;
        PostToPreview(writer => writer.WriteNumber("zoom", _zoom));
        UpdateStatus();
    }

    private void ToggleFullScreen()
    {
        AppWindow.SetPresenter(AppWindow.Presenter.Kind == AppWindowPresenterKind.FullScreen
            ? AppWindowPresenterKind.Default
            : AppWindowPresenterKind.FullScreen);
    }


    private void OnActualThemeChanged()
    {
        var isDark = Root.ActualTheme == ElementTheme.Dark;
        var titleBar = AppWindow.TitleBar;
        var foreground = isDark ? Colors.White : Colors.Black;
        var hover = isDark ? Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0x00, 0x00, 0x00);

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = foreground;
        titleBar.ButtonHoverForegroundColor = foreground;
        titleBar.ButtonHoverBackgroundColor = hover;
        titleBar.ButtonPressedForegroundColor = foreground;
        titleBar.ButtonPressedBackgroundColor = hover;
        titleBar.ButtonInactiveForegroundColor = isDark ? Color.FromArgb(0xFF, 0x91, 0x98, 0xA1) : Color.FromArgb(0xFF, 0x59, 0x63, 0x6E);

        RequestHighlight(immediate: true);
        PostToPreview(_ => { });
    }

    private void UpdateTitle()
    {
        var name = _filePath is null ? "Untitled" : Path.GetFileName(_filePath);
        var title = (IsDirty ? "*" : string.Empty) + name + " - Obverse Markdown";
        Title = title;
        TitleText.Text = title;
    }

    private void UpdateStatus()
    {
        var (line, column) = GetCaretPosition();
        PositionText.Text = string.Create(CultureInfo.CurrentCulture, $"Ln {line}, Col {column}");
        ZoomText.Text = string.Create(CultureInfo.CurrentCulture, $"{_zoom * 100:0}%");
        LineEndingText.Text = _format.LineEndingName;
        EncodingText.Text = _format.EncodingName;
    }

    private void UpdateWordCount()
    {
        var words = DocumentStatistics.CountWords(_lastText);
        var minutes = DocumentStatistics.GetReadingMinutes(words);
        WordCountText.Text = string.Create(CultureInfo.CurrentCulture, $"{words:N0} {(words == 1 ? "word" : "words")}, {minutes} min read");
    }

    private void SetStatusMessage(string text, bool isWarning)
    {
        StatusMessageText.Text = isWarning ? string.Empty : text;
        StatusWarningText.Text = isWarning ? text : string.Empty;
    }

    private async Task<ContentDialogResult> ShowDialogAsync(string title, object content, string primary, string? secondary, string? close)
    {
        if (_isDialogOpen)
        {
            return ContentDialogResult.None;
        }

        var dialog = new ContentDialog
        {
            XamlRoot = Root.XamlRoot,
            RequestedTheme = Root.ActualTheme,
            Title = title,
            Content = content,
            PrimaryButtonText = primary,
            SecondaryButtonText = secondary ?? string.Empty,
            CloseButtonText = close ?? string.Empty,
            DefaultButton = ContentDialogButton.Primary,
        };

        _isDialogOpen = true;

        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            _isDialogOpen = false;
        }
    }

    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        // Unsaved text kept in the buffer is restored on the next launch, so closing doesn't need to ask.
        if (_isCloseConfirmed || FlushBuffer())
        {
            SaveWindowPlacement();
            return;
        }

        args.Cancel = true;

        if (await ConfirmDiscardAsync())
        {
            _isCloseConfirmed = true;
            SaveWindowPlacement();
            Close();
        }
    }

    private void RestoreWindowPlacement()
    {
        if (_settings.WindowPlacement is { IsValid: true } placement)
        {
            var rectangle = new RectInt32(placement.X, placement.Y, placement.Width, placement.Height);
            var display = DisplayArea.GetFromRect(rectangle, DisplayAreaFallback.Nearest);

            if (display is not null)
            {
                var workArea = display.WorkArea;

                if (workArea.Width > 0 && workArea.Height > 0)
                {
                    placement = placement.FitToWorkArea(workArea.X, workArea.Y, workArea.Width, workArea.Height);
                    AppWindow.MoveAndResize(new RectInt32(placement.X, placement.Y, placement.Width, placement.Height));
                    _normalPlacement = placement;
                    _wasMaximized = placement.Maximized;

                    if (placement.Maximized && AppWindow.Presenter is { Kind: AppWindowPresenterKind.Overlapped } presenter)
                    {
                        WinRT.CastExtensions.As<OverlappedPresenter>(presenter).Maximize();
                    }
                }
            }
        }

        _normalPlacement ??= GetNormalPlacement();
    }

    private WindowPlacement GetNormalPlacement() =>
        new(AppWindow.Position.X, AppWindow.Position.Y, AppWindow.Size.Width, AppWindow.Size.Height, false);

    private void OnAppWindowChanged(AppWindow sender, AppWindowChangedEventArgs args)
    {
        if (sender.Presenter is not { Kind: AppWindowPresenterKind.Overlapped } appPresenter)
        {
            return;
        }

        var presenter = WinRT.CastExtensions.As<OverlappedPresenter>(appPresenter);

        if (presenter.State == OverlappedPresenterState.Restored)
        {
            _wasMaximized = false;
            _normalPlacement = GetNormalPlacement();
        }
        else if (presenter.State == OverlappedPresenterState.Maximized)
        {
            _wasMaximized = true;
        }
    }

    private void SaveWindowPlacement()
    {
        if (AppWindow.Presenter is { Kind: AppWindowPresenterKind.Overlapped } presenter
            && WinRT.CastExtensions.As<OverlappedPresenter>(presenter).State == OverlappedPresenterState.Restored)
        {
            _normalPlacement = GetNormalPlacement();
            _wasMaximized = false;
        }

        if (_normalPlacement is { IsValid: true } placement)
        {
            _settings.WindowPlacement = placement with { Maximized = _wasMaximized };
            _settings.Save();
        }
    }

    private async Task CloseWithPromptAsync()
    {
        if (FlushBuffer() || await ConfirmDiscardAsync())
        {
            _isCloseConfirmed = true;
            SaveWindowPlacement();
            Close();
        }
    }

    private void OnClosed(object sender, WindowEventArgs args)
    {
        _isClosed = true;
        _highlightTimer.Stop();
        ReleaseBuffer();
        _pendingBuffer?.Dispose();
        ReleaseOfferedBuffers();
        StopWatching();
        _preview.Close();
    }

    private void OnNewWindowClicked(object sender, RoutedEventArgs args) => App.Current.OpenNewDocument();

    private void OnOpenClicked(object sender, RoutedEventArgs args) => _ = OpenWithPickerAsync();

    private void OnSaveClicked(object sender, RoutedEventArgs args) => _ = SaveAsync();

    private void OnSaveAsClicked(object sender, RoutedEventArgs args) => _ = SaveAsAsync();

    private void OnCloseClicked(object sender, RoutedEventArgs args) => _ = CloseWithPromptAsync();

    private void OnDiscardChangesClicked(object sender, RoutedEventArgs args) => _ = DiscardChangesAsync();

    private void OnPreviewClicked(object sender, RoutedEventArgs args) => TogglePreview();

    private void OnPreviewToggleButtonChanged(object sender, RoutedEventArgs args)
    {
        // Checked and Unchecked also fire when TogglePreview syncs the button, so only a real change toggles.
        if (PreviewToggleButton.IsChecked != _isPreview)
        {
            TogglePreview();
        }
    }


    private void OnWordWrapClicked(object sender, RoutedEventArgs args)
    {
        _settings.WordWrap = WordWrapMenuItem.IsChecked;
        _settings.Save();
        ApplyEditorSettings();
    }

    private void OnSpellCheckClicked(object sender, RoutedEventArgs args)
    {
        _settings.SpellCheck = SpellCheckMenuItem.IsChecked;
        _settings.Save();
        ApplyEditorSettings();
    }

    private void OnRemoteImagesClicked(object sender, RoutedEventArgs args)
    {
        _settings.LoadRemoteImages = RemoteImagesMenuItem.IsChecked;
        _settings.Save();
        ReloadPreview();
    }

    private void OnZoomInClicked(object sender, RoutedEventArgs args) => SetZoom(_zoom + ZoomStep);

    private void OnZoomOutClicked(object sender, RoutedEventArgs args) => SetZoom(_zoom - ZoomStep);

    private void OnZoomResetClicked(object sender, RoutedEventArgs args) => SetZoom(1);

    private void OnFullScreenClicked(object sender, RoutedEventArgs args) => ToggleFullScreen();

    private void OnTitleBarLayoutChanged(object sender, SizeChangedEventArgs args) => UpdateTitleBarLayout();

    private void UpdateTitleBarLayout()
    {
        // A collapsed panel measures as zero, so the width from the last visible layout is kept.
        if (TitleBarButtons.Visibility == Visibility.Visible && TitleBarButtons.ActualWidth > 0)
        {
            _titleBarButtonsWidth = TitleBarButtons.ActualWidth;
        }

        if (_titleBarButtonsWidth <= 0 || Root.XamlRoot is null)
        {
            return;
        }

        var scale = Root.XamlRoot.RasterizationScale;
        var width = TitleBarArea.ActualWidth;
        var left = (width - _titleBarButtonsWidth) / 2;
        var right = left + _titleBarButtonsWidth;
        var captionButtonsLeft = width - (AppWindow.TitleBar.RightInset / scale);
        var fits = (left >= MainMenu.ActualWidth + TitleBarButtonsGap) && (right <= captionButtonsLeft - TitleBarButtonsGap);

        TitleBarButtons.Visibility = fits ? Visibility.Visible : Visibility.Collapsed;
        var titleRight = fits ? left : captionButtonsLeft;
        TitleText.MaxWidth = Math.Max(0, titleRight - TitleBarButtonsGap - MainMenu.ActualWidth - TitleText.Margin.Left);

        // The default drag region spans the title bar, so interactive controls are marked as pass-through.
        var regions = new List<Windows.Graphics.RectInt32> { GetPhysicalBounds(MainMenu, scale) };

        if (fits)
        {
            var height = TitleBarButtons.ActualHeight > 0 ? TitleBarButtons.ActualHeight : TitleBarArea.ActualHeight;
            var top = (TitleBarArea.ActualHeight - height) / 2;
            regions.Add(ToPhysicalRect(left, top, _titleBarButtonsWidth, height, scale));
        }

        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).SetRegionRects(NonClientRegionKind.Passthrough, [.. regions]);
    }

    private static Windows.Graphics.RectInt32 GetPhysicalBounds(FrameworkElement element, double scale)
    {
        var bounds = element.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
        return ToPhysicalRect(bounds.X, bounds.Y, bounds.Width, bounds.Height, scale);
    }

    private static Windows.Graphics.RectInt32 ToPhysicalRect(double x, double y, double width, double height, double scale) =>
        new((int)Math.Round(x * scale), (int)Math.Round(y * scale), (int)Math.Round(width * scale), (int)Math.Round(height * scale));

    private void BuildFontSizeMenu()
    {
        foreach (var size in FontSizes)
        {
            var item = new RadioMenuFlyoutItem
            {
                Text = size.ToString(CultureInfo.CurrentCulture),
                GroupName = "FontSize",
                Tag = size,
                IsChecked = _settings.FontSize == size,
            };

            item.Click += OnFontSizeClicked;
            FontSizeMenu.Items.Add(item);
        }
    }

    private void OnFontSizeClicked(object sender, RoutedEventArgs args)
    {
        if (sender is FrameworkElement { Tag: int size })
        {
            _settings.FontSize = size;
            _settings.Save();
            ApplyEditorSettings();
        }
    }

    private void OnEditPreviewStylesheetClicked(object sender, RoutedEventArgs args) => _ = EditPreviewStylesheetAsync();
}
