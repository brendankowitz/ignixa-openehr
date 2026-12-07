// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Fhir.DataTypes;

/// <summary>
/// What to do with a FHIR Coding that has a code but no system, when CODE_PHRASE.terminology_id is mandatory
/// (IG row <c>code-phrase-to-coding#fhir:coding.system.absent</c>).
/// </summary>
public enum AbsentCodingSystemPolicy
{
    /// <summary>Write the terminology_id <c>unknown</c> and report it.</summary>
    Placeholder,

    /// <summary>Refuse the coding: the conversion is unmapped.</summary>
    Refuse,
}
