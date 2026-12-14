// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The resource a reference names, or why it names none. A hit through the Bundle-local no-base index
/// carries its relative key: the origin's REST base is not evidence of that target's identity. So does a failure answered
/// from that index (several entries, one not read, another version): the literal names that Bundle's entries.</summary>
internal readonly record struct ReferenceLookup(SourceResource? Target, ReferenceFailure Failure, string? BundleAlias)
{
    public static ReferenceLookup Hit(SourceResource target, string? bundleAlias = null) => new(target, ReferenceFailure.None, bundleAlias);

    public static ReferenceLookup Fail(ReferenceFailure failure, string? bundleAlias = null) => new(null, failure, bundleAlias);
}
