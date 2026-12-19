// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Formats.Binding;

/// <summary>What RM object a <see cref="SdtStagedObject"/> stands for.</summary>
internal enum SdtStagedObjectRole
{
    /// <summary>The composition, the template's root node.</summary>
    Root,

    /// <summary>A level the web template does not retain (a history, an item structure, a removed event), shared by every field below it.</summary>
    Level,

    /// <summary>One occurrence of a retained web template node.</summary>
    Occurrence,

    /// <summary>The value of an element-value node, under the element that is that node's occurrence.</summary>
    Value,
}
