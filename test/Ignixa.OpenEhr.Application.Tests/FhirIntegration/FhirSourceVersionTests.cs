// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

public sealed class FhirSourceVersionTests
{
    private static readonly DateTimeOffset Instant = new(2026, 12, 15, 4, 2, 0, TimeSpan.Zero);

    // Seconds after Instant, or -1 for a version without an instant.
    [Theory]

    // Both have an instant: the instant decides, whatever the ids say.
    [InlineData("9", 0, "2", 1, true)]
    [InlineData("2", 1, "9", 0, false)]
    [InlineData("b", 0, "a", 1, true)]

    // Same instant: the walker's id order (numbers, digits before other ids, then ordinal).
    [InlineData("2", 0, "10", 0, true)]
    [InlineData("10", 0, "a", 0, true)]
    [InlineData("a", 0, "b", 0, true)]
    [InlineData("a", 0, "a", 0, false)]

    // Not both with an instant: integers by value, anything else not ordered.
    [InlineData("9", -1, "10", 0, true)]
    [InlineData("10", 1, "9", -1, false)]
    [InlineData("3", -1, "3", -1, false)]
    [InlineData("a", -1, "b", 0, null)]
    [InlineData("1", 0, "b", -1, null)]
    [InlineData("99999999999999999999", -1, "1", -1, null)]
    public void GivenTwoVersionsOfAResource_WhenOrdered_ThenTheInstantDecidesFirstAndIntegerIdsWithoutOne(
        string versionId, int seconds, string otherVersionId, int otherSeconds, bool? older)
    {
        var version = new FhirSourceVersion(versionId, At(seconds));

        version.IsOlderThan(new FhirSourceVersion(otherVersionId, At(otherSeconds))).ShouldBe(older);
    }

    private static DateTimeOffset? At(int seconds) => seconds < 0 ? null : Instant.AddSeconds(seconds);
}
