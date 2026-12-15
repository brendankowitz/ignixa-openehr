// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>How a resource is part of the resource around it.</summary>
internal enum SourceResourceRole
{
    /// <summary>A <c>Bundle.entry.resource</c>.</summary>
    Entry,

    /// <summary>A <c>contained</c> resource.</summary>
    Contained,

    /// <summary>A resource in another resource-typed element, such as <c>Parameters.parameter.resource</c>.</summary>
    Embedded,
}
