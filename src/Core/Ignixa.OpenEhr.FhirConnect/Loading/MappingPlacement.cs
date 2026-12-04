// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>Where a mapping sits, which decides whether its extension keys (<c>extension</c>, <c>appendTo</c>) can act.</summary>
internal enum MappingPlacement
{
    /// <summary>A top-level mapping of an extension file: the only place an extension method and <c>appendTo</c> act.</summary>
    ExtensionTopLevel,

    /// <summary>A top-level mapping of a model file.</summary>
    ModelTopLevel,

    /// <summary>A mapping inside <c>followedBy</c> or <c>reference</c>, in any file.</summary>
    Nested,
}
