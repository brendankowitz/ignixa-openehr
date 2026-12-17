// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>A MATCHES URI is absolute (it has a scheme) and holds only valid percent escapes; failures never echo the text.</summary>
public class MatchesUriTests
{
    private static readonly AqlPosition At = new(1, 1);

    private static AqlIdentifiedPath Path() =>
        new("c", null, new AqlPath([new AqlPathSegment("a", null, At)], At), At);

    [Theory]
    [InlineData("terminology://x%zz")]
    [InlineData("terminology://x%")]
    [InlineData("terminology://x%2")]
    [InlineData("terminology://x%2g")]
    [InlineData("terminology://x%%41")]
    [InlineData("http://a/b%GG/c")]
    [InlineData("//host/path")]
    [InlineData("/relative/path")]
    [InlineData("1http://x")]
    [InlineData("http:")]
    public void GivenRelativeOrBadlyEscapedUri_WhenConstructed_ThenItIsRejectedWithoutEchoingTheText(string uri)
    {
        ArgumentException error = Should.Throw<ArgumentException>(() => new AqlMatchesUri(Path(), uri, At));

        error.ParamName.ShouldBe("uri");
        error.Message.ShouldNotContain(uri);
    }

    [Theory]
    [InlineData("terminology://x%41")]
    [InlineData("terminology://x%4a%4A")]
    [InlineData("http://snomed.info/id/a%20b?q=%7Bx%7D")]
    [InlineData("urn:oid:2.16.840.1.113883.6.96")]
    public void GivenAbsoluteUriWithValidPercentEscapes_WhenConstructed_ThenItIsAccepted(string uri)
    {
        new AqlMatchesUri(Path(), uri, At).Uri.ShouldBe(uri);
    }

    [Theory]
    [InlineData("terminology://x%zz")]
    [InlineData("terminology://secret%")]
    [InlineData("http://a/b%GG/c")]
    [InlineData("http:")]
    [InlineData("a: 'x'")]
    [InlineData("//host/path")]
    [InlineData("/relative/path")]
    [InlineData("snomed/info")]
    [InlineData("host.example/path?q=1")]
    [InlineData("1http://x")]
    [InlineData("-http://x")]
    [InlineData("+x://y")]
    [InlineData("ht_tp://x")]
    [InlineData("h#ttp://x")]
    [InlineData("ht%tp://x")]
    [InlineData("h@ttp://x/y")]
    [InlineData("$p:x")]
    [InlineData("http//x?q:1")]
    [InlineData("http://a/b%GG,c")]
    [InlineData(":x")]
    public void GivenMalformedUriInQuery_WhenParsed_ThenSingleSyntaxIssueIsFixedPositionedAndDoesNotEchoTheText(string uri)
    {
        AqlIssue issue = Aql.SingleIssue($"SELECT c FROM COMPOSITION c WHERE c/a MATCHES {{ {uri} }}");

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Message.ShouldBe("A MATCHES URI is absolute: a scheme, ':', then text without whitespace or '}', with each '%' starting two hex digits.");
        issue.Position.ShouldBe(new AqlPosition(1, 49));
    }

    [Theory]
    [InlineData("SELECT c FROM COMPOSITION c WHERE c/a MATCHES {other}", "Expected a literal, parameter, URI, or TERMINOLOGY() in MATCHES, found 'other'.")]
    public void GivenNonUriMatchesItem_WhenParsed_ThenItKeepsTheGenericMessage(string text, string message)
    {
        Aql.SingleIssue(text).Message.ShouldBe(message);
    }

    [Theory]
    [InlineData("c/a MATCHES {TERMINOLOGY('a','http://x/y','c')}")]
    [InlineData("c/a MATCHES {'a:b/c', 1}")]
    [InlineData("c/a MATCHES {true, NULL, $p}")]
    [InlineData("c/a MATCHES {1--note: x\n}")]
    [InlineData("c/a MATCHES {1--note:x\n}")]
    [InlineData("c/a MATCHES {$p--note:x\n}")]
    [InlineData("c/a MATCHES {$p--note/x\n}")]
    [InlineData("c/a MATCHES {-1.5--note://x\n}")]
    public void GivenValidListItemsThatContainColonsOrSlashes_WhenParsed_ThenTheyAreNotTakenForMalformedUris(string condition)
    {
        Aql.Where(condition).ShouldNotBeNull();
    }

    [Theory]
    [InlineData("terminology://a--b/c")]
    [InlineData("http://x/y--z")]
    public void GivenValidUriContainingDoubleHyphen_WhenParsed_ThenItIsStillOneUri(string uri)
    {
        Aql.Where($"c/a MATCHES {{{uri}}}").ShouldBeOfType<AqlMatchesUri>().Uri.ShouldBe(uri);
    }

    [Fact]
    public void GivenUriWithValidPercentEscapeInQuery_WhenParsed_ThenItRoundTrips()
    {
        AqlMatchesUri matches = Aql.Where("c/a MATCHES {terminology://x%41?q=%7B}").ShouldBeOfType<AqlMatchesUri>();

        matches.Uri.ShouldBe("terminology://x%41?q=%7B");
        Aql.Where(matches.ToString()).ShouldBeOfType<AqlMatchesUri>().Uri.ShouldBe(matches.Uri);
    }

    [Theory]
    [InlineData("SELECT v FROM VERSION v[data/archetype_node_id='openEHR-EHR-COMPOSITION.encounter.v1']")]
    [InlineData("SELECT v FROM VERSION v[archetype_node_id='openEHR-EHR-COMPOSITION.encounter.v1']")]
    public void GivenArchetypeNodeIdPredicateOnVersion_WhenParsed_ThenItIsStillRefusedAsUnsupported(string text)
    {
        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Unsupported);
        issue.Construct.ShouldBe("VERSION archetype predicate");
        issue.Position.ShouldBe(new AqlPosition(1, 24));
    }
}
