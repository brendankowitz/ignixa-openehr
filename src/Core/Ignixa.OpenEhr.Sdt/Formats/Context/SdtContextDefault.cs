// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt.Formats.Fields;

namespace Ignixa.OpenEhr.Sdt.Formats.Context;

/// <summary>
/// One value context resolution assigns to a slot the document leaves empty: registered attribute names from the
/// target object (<c>time</c>; <c>context/start_time</c> through an event context the materializer creates;
/// <c>ism_transition/current_state</c>) and the value. Immutable: the value is a private prototype that
/// <see cref="Create"/> copies, so every target receives its own fresh RM instance and no two share state.
/// </summary>
internal sealed class SdtContextDefault
{
    private readonly object _prototype;
    private readonly RmAttributeInfo? _container;

    /// <summary>Creates a default of one value.</summary>
    public SdtContextDefault(ImmutableArray<string> path, SdtContextSource source, object prototype)
    {
        Path = path;
        Source = source;
        _prototype = prototype;
    }

    /// <summary>Creates a default of a whole list, created as <paramref name="container"/>'s registered container.</summary>
    public SdtContextDefault(ImmutableArray<string> path, SdtContextSource source, IList prototype, RmAttributeInfo container)
        : this(path, source, (object)prototype) => _container = container;

    /// <summary>Gets the registered attributes from the target object to the slot; every step but the last is single-valued.</summary>
    public ImmutableArray<string> Path { get; }

    /// <summary>Gets where the value came from.</summary>
    public SdtContextSource Source { get; }

    /// <summary>Returns a fresh copy of the value (an RM object, a list of them or a string), charged to <paramref name="ledger"/>.</summary>
    public object Create(SdtLedger ledger) =>
        _container is { } container
            ? SdtRmCopy.CloneList((IList)_prototype, (IList)container.CreateContainer(), ledger)
            : SdtRmCopy.Clone(_prototype, ledger);
}
