// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// How much of the source a conversion carried across, in the IG's three-valued vocabulary.
/// </summary>
public enum Fidelity
{
    /// <summary>A value was produced and nothing was dropped; the result has no issues.</summary>
    Lossless,

    /// <summary>A value was produced, and each piece of information that was not carried has a warning issue.</summary>
    Lossy,

    /// <summary>No value was produced; at least one issue is fatal.</summary>
    Unmapped,
}
