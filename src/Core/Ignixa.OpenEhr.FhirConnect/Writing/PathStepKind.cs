// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>The kinds of step in the writer's FHIR path subset.</summary>
internal enum PathStepKind
{
    /// <summary>An element name, for example <c>component</c>.</summary>
    Element,

    /// <summary><c>ofType(T)</c> or <c>as(T)</c>: selects a choice branch or asserts the element's type.</summary>
    Type,

    /// <summary><c>where(path='literal')</c>: selects the first matching occurrence or creates one carrying the literal.</summary>
    Where,
}
