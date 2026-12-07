// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.FhirConnect.Loading;
using YamlDotNet.Core;

namespace Ignixa.OpenEhr.FhirConnect.Tests;

/// <summary>Only the YamlDotNet failure sites shown to be input-driven are classified; anything else must propagate.</summary>
public class YamlLibraryFailuresTests
{
    [Fact]
    public void GivenEscapeConversionFailure_WhenClassifying_ThenInvalidEscape()
    {
        var exception = Capture(() => char.ConvertFromUtf32(-1));

        YamlLibraryFailures.Classify(exception).ShouldBe(YamlLibraryFailure.InvalidEscape);
    }

    [Fact]
    public void GivenTagNameFailure_WhenClassifying_ThenInvalidTag()
    {
        var exception = Capture(() => new TagName(string.Empty));

        YamlLibraryFailures.Classify(exception).ShouldBe(YamlLibraryFailure.InvalidTag);
    }

    [Fact]
    public void GivenArgumentExceptionsFromAnyOtherSite_WhenClassifying_ThenNotClassifiedSoTheyPropagate()
    {
        // Same types and parameter names as the YamlDotNet failures, thrown from elsewhere: a defect, not bad YAML.
        YamlLibraryFailures.Classify(Capture(() => throw new ArgumentException("Tag value must not be empty.", "value"))).ShouldBeNull();
        YamlLibraryFailures.Classify(Capture(() => throw new ArgumentOutOfRangeException("utf32"))).ShouldBeNull();
        YamlLibraryFailures.Classify(Capture(() => Path.Combine("a", null!))).ShouldBeNull();
    }

    private static ArgumentException Capture(Func<object> action) => Should.Throw<ArgumentException>(action);

    private static ArgumentException Capture(Action action) => Should.Throw<ArgumentException>(action);
}
