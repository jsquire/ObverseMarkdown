namespace Squire.Obverse.App;

/// <summary>
///   Undo and redo history for the editor, recorded as text diffs. The editor keeps its own
///   history because syntax coloring changes would otherwise fill the control's undo stack.
/// </summary>
///
internal sealed class EditHistory
{
    private const int MaximumEntries = 1000;
    private static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(1);
    private readonly List<Edit> _undo = [];
    private readonly Stack<Edit> _redo = new();

    /// <summary>Gets whether an undo is available.</summary>
    public bool CanUndo => _undo.Count > 0;

    /// <summary>Gets whether a redo is available.</summary>
    public bool CanRedo => _redo.Count > 0;

    /// <summary>
    ///   Records the change between two versions of the text.
    /// </summary>
    ///
    /// <param name="before">The text before the change.</param>
    /// <param name="after">The text after the change.</param>
    ///
    public void Record(string before, string after)
    {
        var prefix = 0;
        var limit = Math.Min(before.Length, after.Length);

        while (prefix < limit && before[prefix] == after[prefix])
        {
            prefix++;
        }

        var suffix = 0;

        while (suffix < limit - prefix && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix])
        {
            suffix++;
        }

        var edit = new Edit(
            prefix,
            before[prefix..(before.Length - suffix)],
            after[prefix..(after.Length - suffix)],
            DateTime.UtcNow);

        _redo.Clear();

        if (_undo.Count > 0 && TryMerge(_undo[^1], edit, out var merged))
        {
            _undo[^1] = merged;
            return;
        }

        _undo.Add(edit);

        if (_undo.Count > MaximumEntries)
        {
            _undo.RemoveAt(0);
        }
    }

    /// <summary>
    ///   Takes the most recent edit for undo.
    /// </summary>
    ///
    /// <param name="edit">The edit to reverse.</param>
    ///
    /// <returns><c>true</c> if an edit was available.</returns>
    ///
    public bool TryUndo(out Edit edit)
    {
        if (_undo.Count == 0)
        {
            edit = default;
            return false;
        }

        edit = _undo[^1];
        _undo.RemoveAt(_undo.Count - 1);
        _redo.Push(edit);
        return true;
    }

    /// <summary>
    ///   Takes the most recently undone edit for redo.
    /// </summary>
    ///
    /// <param name="edit">The edit to reapply.</param>
    ///
    /// <returns><c>true</c> if an edit was available.</returns>
    ///
    public bool TryRedo(out Edit edit)
    {
        if (!_redo.TryPop(out edit))
        {
            return false;
        }

        _undo.Add(edit);
        return true;
    }

    /// <summary>Clears all history.</summary>
    public void Clear()
    {
        _undo.Clear();
        _redo.Clear();
    }

    private static bool TryMerge(Edit previous, Edit next, out Edit merged)
    {
        merged = previous;

        if (next.Time - previous.Time > MergeWindow || next.Inserted.Contains('\r', StringComparison.Ordinal) || next.Inserted.Contains('\n', StringComparison.Ordinal))
        {
            return false;
        }

        // Continued typing.
        if (next.Removed.Length == 0 && next.Inserted.Length == 1 && next.Start == previous.Start + previous.Inserted.Length
            && previous.Inserted.Length > 0 && !(char.IsWhiteSpace(next.Inserted[0]) && !char.IsWhiteSpace(previous.Inserted[^1])))
        {
            merged = previous with { Inserted = previous.Inserted + next.Inserted, Time = next.Time };
            return true;
        }

        // Continued backspacing.
        if (next.Inserted.Length == 0 && previous.Inserted.Length == 0 && next.Removed.Length == 1 && next.Start + 1 == previous.Start)
        {
            merged = previous with { Start = next.Start, Removed = next.Removed + previous.Removed, Time = next.Time };
            return true;
        }

        return false;
    }

    /// <summary>
    ///   A single text change.
    /// </summary>
    ///
    /// <param name="Start">The offset of the change.</param>
    /// <param name="Removed">The text that was replaced.</param>
    /// <param name="Inserted">The text that replaced it.</param>
    /// <param name="Time">When the change happened.</param>
    ///
    public readonly record struct Edit(int Start, string Removed, string Inserted, DateTime Time);
}
