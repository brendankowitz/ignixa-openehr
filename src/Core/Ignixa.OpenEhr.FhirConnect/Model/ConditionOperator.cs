// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
namespace Ignixa.OpenEhr.FhirConnect.Model;

/// <summary>A condition <c>operator</c>.</summary>
public enum ConditionOperator
{
    /// <summary><c>one of</c>: the path contains one of the criteria.</summary>
    OneOf,

    /// <summary><c>not of</c>: the path contains none of the criteria.</summary>
    NotOf,

    /// <summary><c>empty</c>: the path is empty; takes no criteria.</summary>
    Empty,

    /// <summary><c>not empty</c>: the path is not empty; takes no criteria.</summary>
    NotEmpty,

    /// <summary><c>type</c>: the element is one of the criteria types.</summary>
    Type,
}
