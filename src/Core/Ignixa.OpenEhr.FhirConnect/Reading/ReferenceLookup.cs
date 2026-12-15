// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>The resource a reference names, or why it names none. A hit through the Bundle-local no-base index
/// carries its relative key: the origin's REST base is not evidence of that target's identity. A failed candidate
/// lookup in either index also carries a Bundle-scoped name: it cannot establish a global subject identity.
/// A REST/URN hit or ordinary miss carries the index's canonical, version-independent URI key instead.</summary>
internal readonly record struct ReferenceLookup(SourceResource? Target, ReferenceFailure Failure, string? BundleAlias, string? UriKey)
{
    public SourceResource? WithheldBy { get; private init; }

    public static ReferenceLookup Withheld(SourceResource protecting) =>
        new(null, ReferenceFailure.Withheld, null, null) { WithheldBy = protecting };

    public static ReferenceLookup Hit(SourceResource target, string? bundleAlias = null, string? uriKey = null) => new(target, ReferenceFailure.None, bundleAlias, uriKey);

    public static ReferenceLookup Fail(ReferenceFailure failure, string? bundleAlias = null, string? uriKey = null) => new(null, failure, bundleAlias, uriKey);
}
