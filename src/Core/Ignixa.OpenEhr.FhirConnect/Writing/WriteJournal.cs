// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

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

    /// <summary>Gets or sets a test seam called before each change is recorded; a test injects a fault by throwing from it.</summary>
    internal Action? BeforeRecord { get; set; }

    public void Record(Action undo)
    {
        BeforeRecord?.Invoke();
        _undo.Add(undo);
    }

    public void Commit() => _undo.Clear();

    public void Rollback()
    {
        for (var index = _undo.Count - 1; index >= 0; index--)
        {
            _undo[index]();
        }

        _undo.Clear();
    }
}
