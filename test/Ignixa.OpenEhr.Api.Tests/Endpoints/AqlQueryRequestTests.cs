// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Api.Endpoints;
using Ignixa.OpenEhr.Application;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// The <c>POST /query/aql</c> body reader on its own: a string is bounded by its decoded length, never by its escaped
/// form, and is refused over the bound before it is materialised; the parameter count is checked before the next
/// parameter is decoded.
/// </summary>
public sealed class AqlQueryRequestTests
{
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";
    private const string NotJsonObject = "The request body is not a JSON object.";

    [Fact]
    public void GivenAQueryOfTheBoundPlusOneCharactersWrittenAsEscapes_WhenRead_ThenRefusedNamingTheBound()
    {
        OpenEhrResult<AqlQueryRequest> result = Read($$"""{"q":"{{Escape(Query + " ")}}"}""", MaxQueryLength(Query.Length));

        Errors(result).ShouldBe([$"q is longer than {Query.Length} characters."]);
    }

    // The escaped form is six times the bound; only the decoded length counts, so there is no false refusal.
    [Fact]
    public void GivenAQueryOfExactlyTheBoundWrittenAsEscapes_WhenRead_ThenAccepted()
    {
        OpenEhrResult<AqlQueryRequest> result = Read($$"""{"q":"{{Escape(Query)}}"}""", MaxQueryLength(Query.Length));

        result.IsSuccess.ShouldBeTrue();
        result.Value.Q.ShouldBe(Query);
    }

    [Theory]
    [InlineData("Zq7Secret", true)]
    [InlineData("Zq7Secret1", false)]
    public void GivenAStringParameterValueWrittenAsEscapes_WhenRead_ThenBoundedByItsDecodedLength(string value, bool accepted)
    {
        OpenEhrResult<AqlQueryRequest> result = Read(
            $$$"""{"q":"{{{Query}}}","query_parameters":{"a":"{{{Escape(value)}}}"}}""",
            new OpenEhrAqlOptions { MaxQueryParameterValueLength = 9 });

        if (accepted)
        {
            result.Value.Parameters["a"].ShouldBe(value);
        }
        else
        {
            Errors(result).ShouldBe(["A query_parameters value is longer than 9 characters."]);
        }
    }

    // Each value decodes to exactly the bound of nine UTF-16 characters from more than nine bytes: an escaped surrogate
    // pair or a four-byte sequence is two, any other escape or sequence one. One character more is over the bound.
    [Theory]
    [InlineData("a\\uD83D\\uDE00\\uD83D\\uDE00\\uD83D\\uDE00\\uD83D\\uDE00")]
    [InlineData("a\U0001F600\U0001F600\U0001F600\U0001F600")]
    [InlineData("\\n\\t\\\\\\\"\\/\\b\\f\\r\\u00E9")]
    [InlineData("\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9\u00E9")]
    [InlineData("\u20AC\\u20AC\u20AC\\u20AC\u20AC\\u20AC\u20AC\\u20AC\u20AC")]
    public void GivenAValueOfExactlyTheBoundInMoreBytes_WhenRead_ThenAcceptedAndOneMoreIsRefused(string json)
    {
        var options = new OpenEhrAqlOptions { MaxQueryParameterValueLength = 9 };
        string expected = JsonSerializer.Deserialize<string>($"\"{json}\"")!;

        OpenEhrResult<AqlQueryRequest> atBound = Read($$$"""{"q":"{{{Query}}}","query_parameters":{"a":"{{{json}}}"}}""", options);
        OpenEhrResult<AqlQueryRequest> over = Read($$$"""{"q":"{{{Query}}}","query_parameters":{"a":"{{{json}}}x"}}""", options);

        expected.Length.ShouldBe(9);
        atBound.Value.Parameters["a"].ShouldBe(expected);
        Errors(over).ShouldBe(["A query_parameters value is longer than 9 characters."]);
    }

    // A string that is both over its bound and not decodable keeps the answer it had before the bound was applied
    // without decoding: the body is not a JSON object.
    public static TheoryData<byte[]> UndecodableStringsOverTheBound => new()
    {
        Bytes("{\"q\":\"", Repeat("a", 40), new byte[] { 0xFF }, "\"}"),
        Bytes("{\"q\":\"", Repeat("a", 40), new byte[] { 0xED, 0xA0, 0x80 }, "\"}"),
        Bytes("{\"q\":\"\\uD800", Repeat("a", 40), "\"}"),
        Bytes("{\"q\":\"", Repeat("\\u0041", 40), "\\uDC00\"}"),
        Bytes("{\"q\":\"", Repeat("a", 40), "\\uD83D\"}"),
        Bytes("{\"q\":\"\\uD83D\\u0041", Repeat("a", 40), "\"}"),
        Bytes("{\"q\":\"\\uD83D\\n", Repeat("a", 40), "\"}"),
        Bytes("{\"q\":\"x\",\"query_parameters\":{\"a\":\"", Repeat("a", 40), new byte[] { 0xC3, 0x28 }, "\"}}"),
        Bytes("{\"q\":\"x\",\"query_parameters\":{\"a\":\"", Repeat("\\u0041", 40), "\\uD800\"}}"),
        Bytes("{\"", Repeat("a", 40), new byte[] { 0xFF }, "\":1}"),
        Bytes("{\"", Repeat("\\u0041", 40), "\\uDC00\":1}"),
    };

    [Theory]
    [MemberData(nameof(UndecodableStringsOverTheBound))]
    public void GivenAStringOverItsBoundThatIsNotDecodable_WhenRead_ThenTheBodyIsNotAJsonObject(byte[] body)
    {
        OpenEhrResult<AqlQueryRequest> result = AqlQueryRequest.FromBody(
            body, new OpenEhrAqlOptions { MaxQueryLength = 9, MaxQueryParameterValueLength = 9 });

        Errors(result).ShouldBe([NotJsonObject]);
    }

    // An unknown attribute name of any length is refused as unknown, its escapes decoded as for a known one.
    [Fact]
    public void GivenALongEscapedAttributeName_WhenRead_ThenItIsAnUnknownAttribute()
    {
        OpenEhrResult<AqlQueryRequest> result = Read($$"""{"{{Escape(new string('q', 4096))}}":"x"}""", new OpenEhrAqlOptions());

        Errors(result).ShouldBe(["The request body has an attribute other than q, offset, fetch and query_parameters."]);
    }

    [Fact]
    public void GivenAnEscapedKnownAttributeName_WhenRead_ThenItIsThatAttribute()
    {
        OpenEhrResult<AqlQueryRequest> result = Read($$"""{"{{Escape("q")}}":"{{Query}}"}""", new OpenEhrAqlOptions());

        result.Value.Q.ShouldBe(Query);
    }

    // Each third parameter would be refused for something else were it decoded: its value or name is not decodable,
    // or its number is over the value bound. The count answers first, so the third is never decoded.
    [Theory]
    [InlineData("\"c\":\"\\uD800\"")]
    [InlineData("\"\\uDC00\":1")]
    [InlineData("\"c\":12345678901234567890")]
    [InlineData("\"c\":[1]")]
    [InlineData("\"a\":3")]
    [InlineData("\"\":1")]
    public void GivenOneParameterMoreThanTheBound_WhenRead_ThenTheCountIsTheAnswerBeforeTheExtraParameterIsDecoded(string third)
    {
        OpenEhrResult<AqlQueryRequest> result = Read(
            $$$"""{"q":"{{{Query}}}","query_parameters":{"a":1,"b":2,{{{third}}}}}""",
            new OpenEhrAqlOptions { MaxQueryParameters = 2, MaxQueryParameterValueLength = 9 });

        Errors(result).ShouldBe(["query_parameters has more than 2 items."]);
    }

    [Fact]
    public void GivenNoParametersAllowed_WhenTheBodyHasOne_ThenTheCountIsTheAnswer()
    {
        OpenEhrResult<AqlQueryRequest> result = Read(
            $$$"""{"q":"{{{Query}}}","query_parameters":{"\uD800":1}}""", new OpenEhrAqlOptions { MaxQueryParameters = 0 });

        Errors(result).ShouldBe(["query_parameters has more than 0 items."]);
    }

    // About 1 MB of escapes decoding to some 175,000 characters, over a 16-character bound: refusing it must not build
    // the 350 KB string.
    [Fact]
    public void GivenAMegabyteOfEscapesOverASmallQueryBound_WhenRead_ThenTheQueryIsNotMaterialised()
    {
        byte[] body = Bytes("{\"q\":\"", Repeat("\\u0041", 1024 * 1024 / 6), "\"}");

        long allocated = AllocatedReading(body, new OpenEhrAqlOptions { MaxQueryLength = 16 }, out OpenEhrResult<AqlQueryRequest> result);

        Errors(result).ShouldBe(["q is longer than 16 characters."]);
        allocated.ShouldBeLessThan(64 * 1024);
    }

    // About 1 MB of surrogate pairs, raw or escaped, over a bound one character short of their decoded length: each pair
    // is two characters. Were it measured as one, the query would be under the bound, built whole (1 MB or 350 KB) and
    // only then refused.
    [Theory]
    [InlineData("\U0001F600")]
    [InlineData("\\uD83D\\uDE00")]
    public void GivenAMegabyteOfSurrogatePairsOneCharacterOverTheQueryBound_WhenRead_ThenTheQueryIsNotMaterialised(string pair)
    {
        int pairs = 1024 * 1024 / Encoding.UTF8.GetByteCount(pair);
        int bound = (2 * pairs) - 1;
        byte[] body = Bytes("{\"q\":\"", Repeat(pair, pairs), "\"}");

        long allocated = AllocatedReading(body, new OpenEhrAqlOptions { MaxQueryLength = bound }, out OpenEhrResult<AqlQueryRequest> result);

        Errors(result).ShouldBe([string.Create(CultureInfo.InvariantCulture, $"q is longer than {bound} characters.")]);
        allocated.ShouldBeLessThan(64 * 1024);
    }

    // About 1 MB of escapes decoding to some 175,000 characters as a top-level attribute name: a name longer than every
    // attribute's is refused as unknown without building the 350 KB string.
    [Fact]
    public void GivenAMegabyteOfEscapesAsAnAttributeName_WhenRead_ThenItIsAnUnknownAttributeThatIsNotMaterialised()
    {
        byte[] body = Bytes("{\"", Repeat("\\u0071", 1024 * 1024 / 6), "\":\"x\"}");

        long allocated = AllocatedReading(body, new OpenEhrAqlOptions(), out OpenEhrResult<AqlQueryRequest> result);

        Errors(result).ShouldBe(["The request body has an attribute other than q, offset, fetch and query_parameters."]);
        allocated.ShouldBeLessThan(64 * 1024);
    }

    // The bytes allocated by the second of two reads of the body: the first warms up the JIT and the shared array pool
    // the reader unescapes into.
    private static long AllocatedReading(byte[] body, OpenEhrAqlOptions options, out OpenEhrResult<AqlQueryRequest> result)
    {
        _ = AqlQueryRequest.FromBody(body, options);

        long before = GC.GetAllocatedBytesForCurrentThread();
        result = AqlQueryRequest.FromBody(body, options);

        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static OpenEhrResult<AqlQueryRequest> Read(string body, OpenEhrAqlOptions options) =>
        AqlQueryRequest.FromBody(Encoding.UTF8.GetBytes(body), options);

    private static OpenEhrAqlOptions MaxQueryLength(int length) => new() { MaxQueryLength = length };

    private static IReadOnlyList<string> Errors(OpenEhrResult<AqlQueryRequest> result) =>
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors;

    private static string Escape(string text) =>
        string.Concat(text.Select(c => string.Create(CultureInfo.InvariantCulture, $"\\u{(int)c:X4}")));

    private static string Repeat(string text, int count) => string.Concat(Enumerable.Repeat(text, count));

    private static byte[] Bytes(params object[] parts) =>
        [.. parts.SelectMany(part => part as byte[] ?? Encoding.UTF8.GetBytes((string)part))];
}
