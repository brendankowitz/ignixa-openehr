// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain.Queries;

namespace Ignixa.OpenEhr.Domain.Tests;

public sealed class QualifiedQueryNameTests
{
    [Theory]
    [InlineData("compositions", null, "compositions")]
    [InlineData("org.openehr::compositions", "org.openehr", "compositions")]
    [InlineData("A_b-c.9", null, "A_b-c.9")]
    [InlineData("com.Example-1::My_Query.v2", "com.Example-1", "My_Query.v2")]
    [InlineData("ns::aqlx", "ns", "aqlx")]
    [InlineData("aql::name", "aql", "name")]
    public void GivenAValidName_WhenParsed_ThenNamespaceAndNameAreSplitAndTheTextIsKeptExactly(
        string text, string? expectedNamespace, string expectedName)
    {
        QualifiedQueryName.TryParse(text, out QualifiedQueryName? parsed).ShouldBeTrue();

        parsed.ShouldNotBeNull();
        parsed.Namespace.ShouldBe(expectedNamespace);
        parsed.Name.ShouldBe(expectedName);
        parsed.Value.ShouldBe(text);
        parsed.ToString().ShouldBe(text);
        QualifiedQueryName.Parse(text).ShouldBe(parsed);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a b")]
    [InlineData("a/b")]
    [InlineData("a:b")]
    [InlineData("::name")]
    [InlineData("ns::")]
    [InlineData("::")]
    [InlineData("a::b::c")]
    [InlineData("a:::b")]
    [InlineData("a::b:")]
    [InlineData("ns::a b")]
    [InlineData("n s::name")]
    [InlineData("caf\u00E9")]
    [InlineData("na\U0001F600me")]
    [InlineData("name\n")]
    [InlineData("aql")]
    [InlineData("AQL")]
    [InlineData("Aql")]
    [InlineData("org.openehr::aql")]
    [InlineData("org.openehr::AQL")]
    public void GivenAnInvalidName_WhenParsed_ThenItIsRefused(string? text)
    {
        QualifiedQueryName.TryParse(text, out QualifiedQueryName? parsed).ShouldBeFalse();

        parsed.ShouldBeNull();
        Should.Throw<FormatException>(() => QualifiedQueryName.Parse(text));
    }

    [Fact]
    public void GivenANameOfTheMaximumLength_WhenParsed_ThenItIsAcceptedAndOneLongerIsNot()
    {
        QualifiedQueryName.MaxLength.ShouldBe(255);
        string longest = new('a', QualifiedQueryName.MaxLength);
        string longestQualified = new string('n', 100) + "::" + new string('a', QualifiedQueryName.MaxLength - 102);

        QualifiedQueryName.TryParse(longest, out _).ShouldBeTrue();
        QualifiedQueryName.TryParse(longestQualified, out _).ShouldBeTrue();
        QualifiedQueryName.TryParse(longest + "a", out _).ShouldBeFalse();
        QualifiedQueryName.TryParse(longestQualified + "a", out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenNamesDifferingOnlyInCase_WhenCompared_ThenTheyAreDifferent()
    {
        var lower = QualifiedQueryName.Parse("org.openehr::compositions");
        var upper = QualifiedQueryName.Parse("org.openehr::Compositions");
        var same = QualifiedQueryName.Parse("org.openehr::compositions");

        lower.ShouldNotBe(upper);
        lower.ShouldBe(same);
        lower.GetHashCode().ShouldBe(same.GetHashCode());
        lower.Equals(null).ShouldBeFalse();
        upper.Value.ShouldBe("org.openehr::Compositions");
    }
}
