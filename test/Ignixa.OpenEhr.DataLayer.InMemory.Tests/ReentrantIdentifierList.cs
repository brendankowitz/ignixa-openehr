// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using Ignixa.OpenEhr.Rm;
using Action = System.Action;

namespace Ignixa.OpenEhr.DataLayer.InMemory.Tests;

/// <summary>
/// An identifier list that runs a callback the first time it is enumerated through either enumerable interface, as the
/// serialiser enumerates it. The in-memory store's lock is reentrant on its thread, so a callback that commits to the
/// same store runs inside the outer commit: that shows when the store reads the caller's object.
/// </summary>
internal sealed class ReentrantIdentifierList : List<DvIdentifier>, IEnumerable<DvIdentifier>, IEnumerable
{
    private Action? _onFirstEnumeration;

    public ReentrantIdentifierList(IEnumerable<DvIdentifier> identifiers, Action onFirstEnumeration)
        : base(identifiers)
    {
        _onFirstEnumeration = onFirstEnumeration;
    }

    /// <summary>Gets how many times the list was enumerated through its interfaces.</summary>
    public int Enumerations { get; private set; }

    IEnumerator<DvIdentifier> IEnumerable<DvIdentifier>.GetEnumerator()
    {
        OnEnumerating();
        return GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        OnEnumerating();
        return GetEnumerator();
    }

    private void OnEnumerating()
    {
        Enumerations++;
        Action? callback = _onFirstEnumeration;
        _onFirstEnumeration = null;
        callback?.Invoke();
    }
}
