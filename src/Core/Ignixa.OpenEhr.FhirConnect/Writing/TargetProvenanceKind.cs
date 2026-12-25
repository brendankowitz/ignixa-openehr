// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>What is proven about the position a refused write target addresses.</summary>
internal enum TargetProvenanceKind
{
    /// <summary>Nothing: it may be the resource's Meta or another resource. The default, so an omitted outcome withholds.</summary>
    Unproven = 0,

    /// <summary>A resource root, whose content includes its Meta.</summary>
    Resource,

    /// <summary>A position inside one resource, at or below an element that is neither its Meta nor a nested resource.</summary>
    Ordinary,
}
