using System.Globalization;
using System.Text.RegularExpressions;
using Windows.System;

using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Squire.Obverse.App;

/// <summary>
///   Find and replace. The editor searches its own text. The preview uses the WebView2 find API.
/// </summary>
///
public sealed partial class MainWindow
{
    private const int MaximumPrefillLength = 200;
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromSeconds(1);
    private string? _previewFindKey;

    private void ShowFindBar(bool replace)
    {
        var showReplace = replace && !_isPreview;
        ReplaceBox.Visibility = showReplace ? Visibility.Visible : Visibility.Collapsed;
        ReplaceButtons.Visibility = ReplaceBox.Visibility;
        RegexBox.IsEnabled = !_isPreview;
        FindBar.Visibility = Visibility.Visible;

        if (!_isPreview)
        {
            var (start, end) = GetSelection();

            if (end > start && end - start <= MaximumPrefillLength && !_lastText.AsSpan(start, end - start).Contains('\n'))
            {
                FindBox.Text = _lastText[start..end];
            }
        }

        FindBox.Focus(FocusState.Keyboard);
        FindBox.SelectAll();
    }

    private void CloseFindBar()
    {
        if (FindBar.Visibility == Visibility.Collapsed)
        {
            return;
        }

        FindBar.Visibility = Visibility.Collapsed;
        FindStatusText.Text = string.Empty;
        _previewFindKey = null;
        _preview.CoreWebView2?.Find.Stop();

        if (_isPreview)
        {
            _preview.Focus(FocusState.Programmatic);
        }
        else
        {
            Editor.Focus(FocusState.Programmatic);
        }
    }

    private void FindAgain(bool forward)
    {
        if (FindBox.Text.Length == 0)
        {
            ShowFindBar(replace: false);
            return;
        }

        if (_isPreview)
        {
            _ = FindInPreviewAsync(forward);
        }
        else
        {
            FindInEditor(forward, includeCurrent: false);
        }
    }

    private async Task FindInPreviewAsync(bool forward)
    {
        if (_preview.CoreWebView2 is not { } core)
        {
            return;
        }

        var term = FindBox.Text;

        if (term.Length == 0)
        {
            core.Find.Stop();
            _previewFindKey = null;
            FindStatusText.Text = string.Empty;
            return;
        }

        var key = string.Create(CultureInfo.InvariantCulture, $"{MatchCaseBox.IsChecked}|{WholeWordBox.IsChecked}|{term}");

        if (key != _previewFindKey)
        {
            var options = core.Environment.CreateFindOptions();
            options.FindTerm = term;
            options.IsCaseSensitive = MatchCaseBox.IsChecked == true;
            options.ShouldMatchWord = WholeWordBox.IsChecked == true;
            options.ShouldHighlightAllMatches = true;
            options.SuppressDefaultFindDialog = true;
            _previewFindKey = key;
            await core.Find.StartAsync(options);
        }
        else if (forward)
        {
            core.Find.FindNext();
        }
        else
        {
            core.Find.FindPrevious();
        }

        UpdatePreviewFindStatus();
    }

    private void UpdatePreviewFindStatus()
    {
        if (!_isPreview || _preview.CoreWebView2 is not { } core || _previewFindKey is null)
        {
            return;
        }

        var count = core.Find.MatchCount;
        var active = core.Find.ActiveMatchIndex;
        FindStatusText.Text = count == 0
            ? "No results"
            : string.Create(CultureInfo.CurrentCulture, $"{Math.Max(active, 1)} of {count}");
    }

    private Regex? CreateFindPattern()
    {
        var term = FindBox.Text;

        if (term.Length == 0)
        {
            FindStatusText.Text = string.Empty;
            return null;
        }

        var pattern = RegexBox.IsChecked == true ? term : Regex.Escape(term);

        if (WholeWordBox.IsChecked == true)
        {
            pattern = $@"(?<!\w)(?:{pattern})(?!\w)";
        }

        var options = RegexOptions.CultureInvariant | RegexOptions.Multiline;

        if (MatchCaseBox.IsChecked != true)
        {
            options |= RegexOptions.IgnoreCase;
        }

        try
        {
            return new Regex(pattern, options, RegexTimeout);
        }
        catch (ArgumentException)
        {
            FindStatusText.Text = "Invalid regular expression";
            return null;
        }
    }

    private bool FindInEditor(bool forward, bool includeCurrent)
    {
        if (CreateFindPattern() is not { } pattern)
        {
            return false;
        }

        List<Match> matches;

        try
        {
            matches = pattern.Matches(_lastText).Where(match => match.Length > 0).ToList();
        }
        catch (RegexMatchTimeoutException)
        {
            FindStatusText.Text = "Search took too long";
            return false;
        }

        if (matches.Count == 0)
        {
            FindStatusText.Text = "No results";
            return false;
        }

        var (start, end) = GetSelection();
        var index = forward
            ? matches.FindIndex(match => includeCurrent ? match.Index >= start : match.Index >= end && !(match.Index == start && match.Length == end - start))
            : matches.FindLastIndex(match => match.Index < start);

        if (index < 0)
        {
            index = forward ? 0 : matches.Count - 1;
        }

        var found = matches[index];
        Editor.Document.Selection.SetRange(found.Index, found.Index + found.Length);
        Editor.Document.Selection.ScrollIntoView(PointOptions.None);
        FindStatusText.Text = string.Create(CultureInfo.CurrentCulture, $"{index + 1} of {matches.Count}");
        return true;
    }

    private void ReplaceCurrent()
    {
        if (_isPreview || CreateFindPattern() is not { } pattern)
        {
            return;
        }

        var (start, end) = GetSelection();

        try
        {
            var match = pattern.Match(_lastText, start);

            if (match.Success && match.Index == start && match.Length == end - start && match.Length > 0)
            {
                var replacement = RegexBox.IsChecked == true ? match.Result(ReplaceBox.Text) : ReplaceBox.Text;
                ReplaceRange(start, end, replacement, start + replacement.Length, start + replacement.Length);
            }
        }
        catch (RegexMatchTimeoutException)
        {
            FindStatusText.Text = "Search took too long";
            return;
        }

        FindInEditor(forward: true, includeCurrent: true);
    }

    private void ReplaceAll()
    {
        if (_isPreview || CreateFindPattern() is not { } pattern)
        {
            return;
        }

        var count = 0;
        string updated;

        try
        {
            updated = pattern.Replace(_lastText, match =>
            {
                count++;
                return RegexBox.IsChecked == true ? match.Result(ReplaceBox.Text) : ReplaceBox.Text;
            });
        }
        catch (RegexMatchTimeoutException)
        {
            FindStatusText.Text = "Search took too long";
            return;
        }

        if (count > 0)
        {
            ReplaceRange(0, _lastText.Length, updated, 0, 0);
        }

        FindStatusText.Text = string.Create(CultureInfo.CurrentCulture, $"Replaced {count}");
    }

    private void OnFindBoxKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter)
        {
            FindAgain(forward: !IsKeyDown(VirtualKey.Shift));
            args.Handled = true;
        }
    }

    private void OnReplaceBoxKeyDown(object sender, KeyRoutedEventArgs args)
    {
        if (args.Key == VirtualKey.Enter)
        {
            ReplaceCurrent();
            args.Handled = true;
        }
    }

    private void OnFindTextChanged(object sender, TextChangedEventArgs args) => RunIncrementalFind();

    private void OnFindOptionsChanged(object sender, RoutedEventArgs args) => RunIncrementalFind();

    private void RunIncrementalFind()
    {
        if (FindBar.Visibility != Visibility.Visible)
        {
            return;
        }

        if (_isPreview)
        {
            _ = FindInPreviewAsync(forward: true);
        }
        else
        {
            FindInEditor(forward: true, includeCurrent: true);
        }
    }

    private void OnFindClicked(object sender, RoutedEventArgs args) => ShowFindBar(replace: false);

    private void OnReplaceClicked(object sender, RoutedEventArgs args) => ShowFindBar(replace: true);

    private void OnFindNextClicked(object sender, RoutedEventArgs args) => FindAgain(forward: true);

    private void OnFindPreviousClicked(object sender, RoutedEventArgs args) => FindAgain(forward: false);

    private void OnFindCloseClicked(object sender, RoutedEventArgs args) => CloseFindBar();

    private void OnReplaceOneClicked(object sender, RoutedEventArgs args) => ReplaceCurrent();

    private void OnReplaceAllClicked(object sender, RoutedEventArgs args) => ReplaceAll();
}
