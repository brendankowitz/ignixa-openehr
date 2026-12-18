// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>Where the binder is in a composition key.</summary>
internal enum SdtBindingPhase
{
    /// <summary>Resolving web template nodes.</summary>
    Nodes,

    /// <summary>An allowlisted RM attribute has been bound; later segments are its descriptor-owned sub-path.</summary>
    Attribute,

    /// <summary>Inside a value's descriptor-owned sub-path.</summary>
    Tail,
}
