// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt;

/// <summary>Where a web template node came from.</summary>
internal enum WebTemplateNodeKind
{
    /// <summary>A node generated from a constraint object of the operational template.</summary>
    Archetyped,

    /// <summary>An element and its single value merged into one node.</summary>
    ElementValue,

    /// <summary>One value alternative of an element that offers several.</summary>
    ElementChoice,

    /// <summary>A node for an RM attribute the template does not constrain.</summary>
    SyntheticAttribute,
}
