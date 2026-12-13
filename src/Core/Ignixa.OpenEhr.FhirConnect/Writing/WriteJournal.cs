// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Undo log of one writer: every change to its occurrences is recorded, and each public operation ends by committing
/// (forgetting the log) or rolling back (undoing in reverse order). A refused write or failed resolve therefore leaves
/// no partial change behind.
/// </summary>
/// <remarks>Owned by one <see cref="FhirTargetWriter"/>; not thread-safe.</remarks>
internal sealed class WriteJournal
{
    private readonly List<Action> _undo = [];
    private readonly SortedSet<int> _literalOrdinals = [];

    // A numeric literal makes the current populated-reference order observable. Like the primitive
    // write itself, an observation made while importing a detached value must roll back on refusal.
    public void Observe(string reference)
    {
        if (reference.Length > 1 && reference[0] == '#' && reference[1] != '0'
            && int.TryParse(reference.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var ordinal)
            && !_literalOrdinals.Contains(ordinal))
        {
            Record(() => _literalOrdinals.Remove(ordinal));
            _literalOrdinals.Add(ordinal);
        }
    }

    public bool HasReachableOrdinal(int lastOrdinal, long remaining)
    {
        while (_literalOrdinals.Count > 0 && _literalOrdinals.Min <= lastOrdinal)
        {
            _literalOrdinals.Remove(_literalOrdinals.Min);
        }

        return _literalOrdinals.Count > 0 && _literalOrdinals.Min <= (long)lastOrdinal + remaining;
    }

    /// <summary>Gets or sets a test seam called before each change is recorded; a test injects a fault by throwing from it.</summary>
    internal Action? BeforeRecord { get; set; }

    public void Record(Action undo)
    {
        BeforeRecord?.Invoke();
        _undo.Add(undo);
    }

    public void Commit() => _undo.Clear();

    public int Mark() => _undo.Count;

    public void Rollback(int mark = 0)
    {
        for (var index = _undo.Count - 1; index >= mark; index--)
        {
            _undo[index]();
        }

        _undo.RemoveRange(mark, _undo.Count - mark);
    }
}
