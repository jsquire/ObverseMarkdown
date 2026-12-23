using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;

namespace Squire.Obverse.App;

/// <summary>
///   Editor behavior. The editor text is mirrored in <see cref="_lastText" /> with <c>\n</c> line breaks.
///   RichEdit stores each break as one <c>\r</c>, so offsets in both are the same.
/// </summary>
///
public sealed partial class MainWindow
{
    private const int IndentSize = 4;
    private const float LineSpacing = 1.45f;
    private static readonly TimeSpan HighlightDelay = TimeSpan.FromMilliseconds(150);
    private readonly EditHistory _history = new();
    private readonly Microsoft.UI.Dispatching.DispatcherQueueTimer _highlightTimer = Microsoft.UI.Dispatching.DispatcherQueue.GetForCurrentThread().CreateTimer();
    private string _lastText = string.Empty;
    private bool _isComposing;

    private bool IsDirty => !string.Equals(_lastText, _savedText, StringComparison.Ordinal);

    private void InitializeEditor()
    {
        var document = Editor.Document;
        document.UndoLimit = 0;

        var paragraph = document.GetDefaultParagraphFormat();
        paragraph.SetLineSpacing(LineSpacingRule.Multiple, LineSpacing);
        document.SetDefaultParagraphFormat(paragraph);

        _highlightTimer.Interval = HighlightDelay;
        _highlightTimer.IsRepeating = false;
        _highlightTimer.Tick += (_, _) => RequestHighlight(immediate: true);

        // The control repaints every character with its Foreground brush when that brush changes, such as after a theme switch.
        Editor.RegisterPropertyChangedCallback(Control.ForegroundProperty, (_, _) => RequestHighlight(immediate: false));

        ApplyEditorSettings();
        UpdateWordCount();
    }

    private void ApplyEditorSettings()
    {
        Editor.TextWrapping = _settings.WordWrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        ScrollViewer.SetHorizontalScrollBarVisibility(Editor, _settings.WordWrap ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto);
        Editor.IsSpellCheckEnabled = _settings.SpellCheck;
        Editor.FontSize = _settings.FontSize * _zoom;
    }

    private string GetEditorText()
    {
        Editor.Document.GetText(TextGetOptions.None, out var text);

        if (text.EndsWith('\r'))
        {
            text = text[..^1];
        }

        return text.Replace('\r', '\n');
    }

    private void SetEditorText(string text)
    {
        _lastText = text;
        Editor.Document.SetText(TextSetOptions.None, ToEditor(text));
        Editor.Document.Selection.SetRange(0, 0);
        _history.Clear();
        OnTextEdited();
    }

    private void OnEditorTextChanged(object sender, RoutedEventArgs args)
    {
        var text = GetEditorText();

        // Formatting changes from highlighting also raise this event, so compare the text.
        if (string.Equals(text, _lastText, StringComparison.Ordinal))
        {
            return;
        }

        _history.Record(_lastText, text);
        _lastText = text;
        OnTextEdited();
    }

    private void OnTextEdited()
    {
        UpdateTitle();
        UpdateStatus();
        RequestHighlight(immediate: false);
        ScheduleBufferWrite();
    }

    private void ReplaceRange(int start, int end, string text, int selectionStart, int selectionEnd, bool record = true)
    {
        var updated = string.Concat(_lastText.AsSpan(0, start), text, _lastText.AsSpan(end));

        if (record)
        {
            _history.Record(_lastText, updated);
        }

        // Updating the mirror first lets the resulting TextChanged event see no difference.
        _lastText = updated;
        Editor.Document.GetRange(start, end).SetText(TextSetOptions.None, ToEditor(text));
        Editor.Document.Selection.SetRange(selectionStart, selectionEnd);
        Editor.Document.Selection.ScrollIntoView(PointOptions.None);
        OnTextEdited();
    }

    private void ReplaceSelection(string text)
    {
        var (start, end) = GetSelection();
        ReplaceRange(start, end, text, start + text.Length, start + text.Length);
    }

    private (int Start, int End) GetSelection()
    {
        var selection = Editor.Document.Selection;
        var start = Math.Clamp(selection.StartPosition, 0, _lastText.Length);
        var end = Math.Clamp(selection.EndPosition, start, _lastText.Length);
        return (start, end);
    }

    private (int Line, int Column) GetCaretPosition()
    {
        var position = GetSelection().Start;
        var line = 1;

        foreach (var character in _lastText.AsSpan(0, position))
        {
            if (character == '\n')
            {
                line++;
            }
        }

        return (line, position - LineStartOf(position) + 1);
    }

    private int LineStartOf(int position) => position == 0 ? 0 : _lastText.LastIndexOf('\n', position - 1) + 1;

    private int LineEndOf(int position)
    {
        var index = _lastText.IndexOf('\n', position);
        return index < 0 ? _lastText.Length : index;
    }

    private void Undo()
    {
        if (_history.TryUndo(out var edit))
        {
            var end = edit.Start + edit.Removed.Length;
            ReplaceRange(edit.Start, edit.Start + edit.Inserted.Length, edit.Removed, end, end, record: false);
        }
    }

    private void Redo()
    {
        if (_history.TryRedo(out var edit))
        {
            var end = edit.Start + edit.Inserted.Length;
            ReplaceRange(edit.Start, edit.Start + edit.Removed.Length, edit.Inserted, end, end, record: false);
        }
    }

    private void RequestHighlight(bool immediate)
    {
        _highlightTimer.Stop();

        if (!immediate)
        {
            _highlightTimer.Start();
            return;
        }

        ApplyHighlighting();
        UpdateWordCount();
    }

    private void ApplyHighlighting()
    {
        if (_isComposing)
        {
            return;
        }

        var palette = GetEditorPalette();
        var document = Editor.Document;
        var tokens = MarkdownHighlighter.Tokenize(_lastText);

        document.BatchDisplayUpdates();

        try
        {
            var all = document.GetRange(0, _lastText.Length + 1).CharacterFormat;
            all.ForegroundColor = palette.Foreground;
            all.Bold = FormatEffect.Off;
            all.Italic = FormatEffect.Off;
            all.Strikethrough = FormatEffect.Off;

            foreach (var token in tokens)
            {
                var format = document.GetRange(token.Start, token.Start + token.Length).CharacterFormat;

                switch (token.Kind)
                {
                    case MarkdownTokenKind.Heading:
                        format.ForegroundColor = palette.Heading;
                        format.Bold = FormatEffect.On;
                        break;

                    case MarkdownTokenKind.Strong:
                        format.Bold = FormatEffect.On;
                        break;

                    case MarkdownTokenKind.Emphasis:
                        format.Italic = FormatEffect.On;
                        break;

                    case MarkdownTokenKind.Strikethrough:
                        format.ForegroundColor = palette.Muted;
                        format.Strikethrough = FormatEffect.On;
                        break;

                    case MarkdownTokenKind.Code:
                        format.ForegroundColor = palette.Code;
                        break;

                    case MarkdownTokenKind.LinkText:
                        format.ForegroundColor = palette.LinkText;
                        break;

                    case MarkdownTokenKind.ListMarker:
                        format.ForegroundColor = palette.ListMarker;
                        break;

                    case MarkdownTokenKind.Quote:
                        format.ForegroundColor = palette.Quote;
                        break;

                    case MarkdownTokenKind.Html:
                        format.ForegroundColor = palette.Html;
                        break;

                    case MarkdownTokenKind.CodeFence or MarkdownTokenKind.LinkUrl or MarkdownTokenKind.Rule:
                        format.ForegroundColor = palette.Muted;
                        break;
                }
            }
        }
        finally
        {
            document.ApplyDisplayUpdates();
        }
    }

    private void OnEditorCompositionStarted(RichEditBox sender, TextCompositionStartedEventArgs args) => _isComposing = true;

    private void OnEditorCompositionEnded(RichEditBox sender, TextCompositionEndedEventArgs args)
    {
        _isComposing = false;
        RequestHighlight(immediate: false);
    }

    private void OnEditorSelectionChanged(object sender, RoutedEventArgs args) => UpdateStatus();

    private void OnEditorPaste(object sender, TextControlPasteEventArgs args)
    {
        // Only plain text is accepted, so pasted formatting, images, and objects never enter the document.
        args.Handled = true;
        _ = PastePlainTextAsync();
    }

    private async Task PastePlainTextAsync()
    {
        var content = Clipboard.GetContent();

        if (!content.Contains(StandardDataFormats.Text))
        {
            return;
        }

        string text;

        try
        {
            text = await content.GetTextAsync();
        }
        catch (COMException)
        {
            return;
        }

        ReplaceSelection(TextFile.NormalizeLineEndings(text));
    }

    private void OnEditorPreviewKeyDown(object sender, KeyRoutedEventArgs args)
    {
        var control = IsKeyDown(VirtualKey.Control);
        var shift = IsKeyDown(VirtualKey.Shift);

        if (IsKeyDown(VirtualKey.Menu))
        {
            return;
        }

        if (control)
        {
            args.Handled = HandleEditorControlKey(args.Key, shift);
            return;
        }

        switch (args.Key)
        {
            case VirtualKey.Tab:
                Indent(increase: !shift);
                args.Handled = true;
                break;

            case VirtualKey.Enter when !shift:
                args.Handled = TryContinueList();
                break;
        }
    }

    private bool HandleEditorControlKey(VirtualKey key, bool shift)
    {
        switch (key)
        {
            case VirtualKey.Z:
                if (shift)
                {
                    Redo();
                }
                else
                {
                    Undo();
                }

                return true;

            case VirtualKey.Y:
                Redo();
                return true;

            case VirtualKey.B:
                WrapSelection("**");
                return true;

            case VirtualKey.I:
                WrapSelection("*");
                return true;

            case VirtualKey.K:
                InsertLink();
                return true;

            case VirtualKey.A or VirtualKey.C or VirtualKey.V or VirtualKey.X:
                return false;
        }

        // RichEdit maps other Control combinations to rich formatting, which a plain text document must not get.
        var code = (int)key;
        return code is >= (int)VirtualKey.A and <= (int)VirtualKey.Z
            or >= (int)VirtualKey.Number0 and <= (int)VirtualKey.Number9
            or >= 186 and <= 223;
    }

    private void WrapSelection(string marker)
    {
        var (start, end) = GetSelection();
        var selected = _lastText[start..end];
        ReplaceRange(start, end, marker + selected + marker, start + marker.Length, start + marker.Length + selected.Length);
    }

    private void InsertLink()
    {
        var (start, end) = GetSelection();
        var selected = _lastText[start..end];
        var text = "[" + selected + "](url)";

        if (selected.Length == 0)
        {
            ReplaceRange(start, end, text, start + 1, start + 1);
        }
        else
        {
            var url = start + selected.Length + 3;
            ReplaceRange(start, end, text, url, url + 3);
        }
    }

    private void Indent(bool increase)
    {
        var (start, end) = GetSelection();
        var selected = _lastText.AsSpan(start, end - start);

        if (increase && !selected.Contains('\n'))
        {
            var column = start - LineStartOf(start);
            ReplaceSelection(new string(' ', IndentSize - (column % IndentSize)));
            return;
        }

        var blockStart = LineStartOf(start);
        var lastPosition = end > start && end == LineStartOf(end) ? end - 1 : end;
        var blockEnd = LineEndOf(lastPosition);
        var lines = _lastText[blockStart..blockEnd].Split('\n');
        var block = new StringBuilder();
        var firstLineChange = 0;

        for (var index = 0; index < lines.Length; index++)
        {
            var line = lines[index];
            var change = 0;

            if (increase)
            {
                if (line.Length > 0)
                {
                    line = new string(' ', IndentSize) + line;
                    change = IndentSize;
                }
            }
            else
            {
                var remove = line.StartsWith('\t') ? 1 : line.TakeWhile(character => character == ' ').Take(IndentSize).Count();
                line = line[remove..];
                change = -remove;
            }

            if (index == 0)
            {
                firstLineChange = change;
            }

            if (index > 0)
            {
                block.Append('\n');
            }

            block.Append(line);
        }

        var text = block.ToString();

        if (start == end)
        {
            var caret = Math.Max(blockStart, start + firstLineChange);
            ReplaceRange(blockStart, blockEnd, text, caret, caret);
        }
        else
        {
            ReplaceRange(blockStart, blockEnd, text, blockStart, blockStart + text.Length);
        }
    }

    private bool TryContinueList()
    {
        var (start, end) = GetSelection();

        if (start != end)
        {
            return false;
        }

        var lineStart = LineStartOf(start);
        var lineEnd = LineEndOf(start);
        var match = ListItemPattern().Match(_lastText, lineStart, lineEnd - lineStart);

        if (!match.Success || start < lineStart + match.Length)
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(_lastText[(lineStart + match.Length)..lineEnd]))
        {
            // Enter on an empty item ends the list.
            ReplaceRange(lineStart, lineEnd, string.Empty, lineStart, lineStart);
            return true;
        }

        var marker = match.Groups["bullet"].Success
            ? match.Groups["bullet"].Value
            : (long.Parse(match.Groups["number"].ValueSpan, System.Globalization.CultureInfo.InvariantCulture) + 1)
                .ToString(System.Globalization.CultureInfo.InvariantCulture) + match.Groups["delimiter"].Value;

        var prefix = "\n" + match.Groups["indent"].Value + marker + match.Groups["space"].Value + (match.Groups["task"].Success ? "[ ] " : string.Empty);
        ReplaceRange(start, end, prefix, start + prefix.Length, start + prefix.Length);
        return true;
    }

    private static string ToEditor(string text) => text.Replace('\n', '\r');

    private void OnUndoClicked(object sender, RoutedEventArgs args) => Undo();

    private void OnRedoClicked(object sender, RoutedEventArgs args) => Redo();

    private void OnCutClicked(object sender, RoutedEventArgs args)
    {
        if (!_isPreview)
        {
            Editor.Document.Selection.Cut();
        }
    }

    private void OnCopyClicked(object sender, RoutedEventArgs args)
    {
        if (_isPreview)
        {
            CopyPreviewSelection();
        }
        else
        {
            Editor.Document.Selection.Copy();
        }
    }

    private void OnPasteClicked(object sender, RoutedEventArgs args)
    {
        if (!_isPreview)
        {
            _ = PastePlainTextAsync();
        }
    }

    private void OnSelectAllClicked(object sender, RoutedEventArgs args)
    {
        if (_isPreview)
        {
            SelectAllPreview();
        }
        else
        {
            Editor.Document.Selection.SetRange(0, _lastText.Length);
        }
    }

    private void OnBoldClicked(object sender, RoutedEventArgs args)
    {
        if (!_isPreview)
        {
            WrapSelection("**");
        }
    }

    private void OnItalicClicked(object sender, RoutedEventArgs args)
    {
        if (!_isPreview)
        {
            WrapSelection("*");
        }
    }

    private void OnLinkClicked(object sender, RoutedEventArgs args)
    {
        if (!_isPreview)
        {
            InsertLink();
        }
    }

    [GeneratedRegex(@"\G(?<indent>[ \t]*)(?:(?<bullet>[-*+])|(?<number>\d{1,9})(?<delimiter>[.)]))(?<space>[ \t]+)(?<task>\[[ xX]\][ \t]+)?")]
    private static partial Regex ListItemPattern();
}
