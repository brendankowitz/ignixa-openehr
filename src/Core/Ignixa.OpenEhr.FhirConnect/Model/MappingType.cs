// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>The mapping <c>type</c> (or <c>with.type</c>), read case-insensitively.</summary>
public enum MappingType
{
    /// <summary><c>NONE</c>: iterate only; the mapping itself converts nothing.</summary>
    None,

    /// <summary><c>QUANTITY</c>.</summary>
    Quantity,

    /// <summary><c>DATETIME</c>.</summary>
    DateTime,

    /// <summary><c>CODEABLECONCEPT</c>.</summary>
    CodeableConcept,

    /// <summary><c>CODING</c>.</summary>
    Coding,

    /// <summary><c>STRING</c>.</summary>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "The FHIR Connect STRING mapping type.")]
    String,

    /// <summary><c>DOSAGE</c>; rejected at load time in v0.1 (<see cref="FhirConnectFeatures.TypeDosage"/>).</summary>
    Dosage,

    /// <summary><c>ID</c>.</summary>
    Id,

    /// <summary><c>IDENTIFIER</c>.</summary>
    Identifier,

    /// <summary><c>PROPORTION</c>.</summary>
    Proportion,
}
