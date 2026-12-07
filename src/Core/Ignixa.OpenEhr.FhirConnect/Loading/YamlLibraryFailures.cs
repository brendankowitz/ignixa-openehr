// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using YamlDotNet.Core;
using YamlDotNet.Core.Tokens;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Recognizes the ArgumentExceptions YamlDotNet 18.1.0 throws for malformed input while advancing events
/// (demonstrated by tests): an escape such as <c>\UFFFFFFFF</c> reaches <see cref="char.ConvertFromUtf32(int)"/>,
/// an invalid tag (<c>!&lt;&gt;</c>, <c>!&lt;:&gt;</c>) reaches the <see cref="TagName"/> constructor, and a
/// <c>%TAG</c> directive with an empty prefix reaches the <see cref="TagDirective"/> constructor.
/// </summary>
internal static class YamlLibraryFailures
{
    // Matched by the declaring type of the method that threw (TargetSite): the site is what identifies the failure,
    // whereas messages are localizable and parameter names ("value") are generic. When the runtime cannot provide
    // TargetSite, nothing matches and the exception propagates instead of being mislabelled.
    public static YamlLibraryFailure? Classify(ArgumentException exception) =>
        exception.TargetSite?.DeclaringType switch
        {
            { } site when site == typeof(char) && exception is ArgumentOutOfRangeException => YamlLibraryFailure.InvalidEscape,
            { } site when site == typeof(TagName) || site == typeof(TagDirective) => YamlLibraryFailure.InvalidTag,
            _ => null,
        };
}
