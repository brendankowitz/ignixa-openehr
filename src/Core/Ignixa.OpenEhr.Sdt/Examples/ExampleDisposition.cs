// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Examples;

/// <summary>What an example does with a child node of a web template.</summary>
internal enum ExampleDisposition
{
    /// <summary>Never part of an example: prohibited, or a node that takes no field (an event's offset).</summary>
    Skip,

    /// <summary>Filled by the reading pipeline's context resolution once its owner exists (an entry's language, an event's time).</summary>
    Reader,

    /// <summary>Written by the example when required.</summary>
    Emit,
}
