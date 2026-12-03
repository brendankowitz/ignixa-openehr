// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect;

/// <summary>Severity of a FHIR Connect load issue.</summary>
public enum FhirConnectIssueSeverity
{
    /// <summary>The file is rejected: it is not registered and yields no document.</summary>
    Fatal,

    /// <summary>The file is accepted; the issue records something tolerated or ignored.</summary>
    Warning,
}
