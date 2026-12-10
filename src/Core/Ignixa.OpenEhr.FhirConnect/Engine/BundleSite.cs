// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>The Bundle positions a mapping can address.</summary>
internal enum BundleSite
{
    /// <summary>The Bundle (<c>$resource</c> of a Bundle start model).</summary>
    Bundle,

    /// <summary><c>Bundle.entry</c>: each source occurrence gets its own entry.</summary>
    Entry,

    /// <summary><c>Bundle.entry.resource</c>: a <c>reference</c> mapping adds the entry's resource here.</summary>
    EntryResource,
}
