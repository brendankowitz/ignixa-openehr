// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The resource a reference names, or why it names none.</summary>
internal readonly record struct ReferenceLookup(SourceResource? Target, ReferenceFailure Failure)
{
    public static ReferenceLookup Hit(SourceResource target) => new(target, ReferenceFailure.None);

    public static ReferenceLookup Fail(ReferenceFailure failure) => new(null, failure);
}
