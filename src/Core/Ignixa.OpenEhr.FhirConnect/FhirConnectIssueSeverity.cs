// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>Severity of a FHIR Connect load or write issue.</summary>
public enum FhirConnectIssueSeverity
{
    /// <summary>Loading: the file is rejected; it is not registered and yields no document. Writing: the resource cannot be produced.</summary>
    Fatal,

    /// <summary>Loading: the file is accepted; the issue records something tolerated or ignored. Writing: one write was refused, so its value is absent from the output.</summary>
    Warning,
}
