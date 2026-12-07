// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class SubjectKeyTests
{
    [Fact]
    public void GivenEmptyNamespace_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new SubjectKey(string.Empty, "id-1"));
    }

    [Fact]
    public void GivenEmptyId_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentException>(() => new SubjectKey("ns", string.Empty));
    }

    [Fact]
    public void GivenNullNamespace_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentNullException>(() => new SubjectKey(null!, "id-1"));
    }

    [Fact]
    public void GivenNullId_WhenConstructed_ThenThrows()
    {
        Should.Throw<ArgumentNullException>(() => new SubjectKey("ns", null!));
    }

    [Fact]
    public void GivenSameValues_WhenCompared_ThenEqual()
    {
        new SubjectKey("ns", "id-1").ShouldBe(new SubjectKey("ns", "id-1"));
    }

    [Fact]
    public void GivenIdsDifferingOnlyByCase_WhenCompared_ThenNotEqualBecauseComparisonIsOrdinal()
    {
        new SubjectKey("ns", "ID").ShouldNotBe(new SubjectKey("ns", "id"));
    }
}
