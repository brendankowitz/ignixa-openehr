// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// How a FHIR <c>Coding.version</c> travels in CODE_PHRASE.terminology_id, which has no version slot of its own
/// (IG row <c>code-phrase-to-coding#fhir:coding.version</c>).
/// </summary>
/// <remarks>
/// A joined format is applied in both directions: inbound a version is appended to the system, outbound a
/// terminology_id that matches the format is split back into system and version.
/// </remarks>
public enum TerminologyIdVersionFormat
{
    /// <summary>The version is dropped and reported; terminology_id is the system, read back verbatim.</summary>
    None,

    /// <summary><c>system|version</c>.</summary>
    Pipe,

    /// <summary><c>system (version)</c>.</summary>
    Parenthetical,

    /// <summary><c>system#version</c>.</summary>
    Hash,
}
