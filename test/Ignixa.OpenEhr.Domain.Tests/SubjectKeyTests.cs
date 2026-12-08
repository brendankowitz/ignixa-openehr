// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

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

    [Fact]
    public void GivenEhrStatusNamingASubject_WhenItsSubjectIsRead_ThenItIsTheExternalRefNamespaceAndIdValue()
    {
        SubjectKey.TryFromEhrStatus(Status("patients", "p-1"), out SubjectKey? subject).ShouldBeTrue();

        subject.ShouldBe(new SubjectKey("patients", "p-1"));
    }

    [Fact]
    public void GivenEhrStatusWithoutAnExternalRef_WhenItsSubjectIsRead_ThenThereIsNoSubject()
    {
        SubjectKey.TryFromEhrStatus(new EhrStatus { Subject = new PartySelf() }, out SubjectKey? subject).ShouldBeTrue();

        subject.ShouldBeNull();
    }

    [Theory]
    [InlineData("patients", null)]
    [InlineData(null, "p-1")]
    [InlineData("patients", "")]
    [InlineData("", "p-1")]
    public void GivenEhrStatusWithAHalfSpecifiedExternalRef_WhenItsSubjectIsRead_ThenItIsRejected(string? @namespace, string? id)
    {
        SubjectKey.TryFromEhrStatus(Status(@namespace, id), out SubjectKey? subject).ShouldBeFalse();

        subject.ShouldBeNull();
    }

    private static EhrStatus Status(string? @namespace, string? id) =>
        new()
        {
            Subject = new PartySelf
            {
                ExternalRef = new PartyRef { Namespace = @namespace, Type = "PERSON", Id = new GenericId { Value = id, Scheme = "test" } },
            },
        };
}
