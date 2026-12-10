// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>Severity of a FHIR Connect load, write or mapping issue.</summary>
public enum FhirConnectIssueSeverity
{
    /// <summary>Loading: the file is rejected; it is not registered and yields no document. Writing: the resource cannot be produced. Mapping: the conversion produces no value.</summary>
    Fatal,

    /// <summary>Loading: the file is accepted; the issue records something tolerated or ignored. Writing and mapping: one write or one mapped value was not made, so it is absent from the output.</summary>
    Warning,

    /// <summary>Writing: all entries were withheld; the builder returns an empty Bundle, not a fatal null conversion result.</summary>
    Error,
}
