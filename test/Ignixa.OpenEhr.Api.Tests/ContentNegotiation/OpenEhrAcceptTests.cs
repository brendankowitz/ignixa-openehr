// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.ContentNegotiation;
using Microsoft.AspNetCore.Http;
using Microsoft.Net.Http.Headers;

namespace Ignixa.OpenEhr.Api.Tests.ContentNegotiation;

public sealed class OpenEhrAcceptTests
{
    private const string Json = "application/json";
    private const string Xml = "application/xml";

    [Theory]
    [InlineData("broken application/json")]
    [InlineData("""broken "quote\", application/json, end" """)]
    [InlineData("application/json;q =0.8")]
    [InlineData("application/json;q= 0.8")]
    [InlineData("application/json;Q\t=\t0.8")]
    [InlineData("application/json;q=bogus")]
    [InlineData("application/json;q")]
    [InlineData("application/json;q=")]
    [InlineData("application/json;q=\"0.8\"")]
    [InlineData("application/json;q=0.8;Q=0.7")]
    [InlineData("application/json;q=0.1234")]
    [InlineData("application/json;q=1.001")]
    [InlineData("application/json;q=2")]
    [InlineData("application/json;q=-0.5")]
    [InlineData("application/json;q=+0.5")]
    [InlineData("application/json;q=.5")]
    [InlineData("application/json;q=00.5")]
    public void GivenNoValidRange_WhenEvaluatingAccept_ThenNeitherHelperAcceptsJson(string header)
    {
        HttpRequest request = new DefaultHttpContext().Request;
        request.Headers.Accept = header;

        OpenEhrAccept.Allows(request, Json).ShouldBeFalse();
        OpenEhrAccept.Select(request, [Json, Xml]).ShouldBeNull();
    }

    [Theory]
    [InlineData(null, null, true, true, Json)]
    [InlineData("", null, true, true, Json)]
    [InlineData("", "application/xml", false, true, Xml)]
    [InlineData("broken application/json, application/xml;q=0.5", null, false, true, Xml)]
    [InlineData("application/json;q = 0.9, application/xml;q=0.5", null, false, true, Xml)]
    [InlineData("""broken "quote\", application/json, end", application/xml;q=0.5""", null, false, true, Xml)]
    [InlineData("""application/xml;q=0.5, broken "unterminated, application/json""", null, false, true, Xml)]
    [InlineData("""application/xml; profile="semi;Q = 0.0, quote\""; q=0.9, application/json;q=0.5""", null, true, true, Xml)]
    [InlineData("application/xml;q=bogus, */*", null, true, true, Json)]
    [InlineData("application/json;q=0;q=0.4, */*", null, true, true, Json)]
    [InlineData("application/xml;q=\"0.8\", application/json;q=0.123", null, true, false, Json)]
    [InlineData("application/json;q=0., */*", null, false, true, Xml)]
    [InlineData("application/json;profile=\"a,b;q=bad\";q=1., application/xml;q=0.999", null, true, true, Json)]
    [InlineData("application/json;q=0.999, application/xml;Q=1.000", null, true, true, Xml)]
    [InlineData("application/json;q=0", "application/xml;q=bogus, */*;q=0.5", false, true, Xml)]
    [InlineData("application/xml;q=bogus", "*/*;q=0.5", true, true, Json)]
    [InlineData("application/json;q=1.000, application/xml;q=1", null, true, true, Json)]
    public void GivenAcceptAlternatives_WhenEvaluatingAccept_ThenOnlyValidRangesDecide(
        string? first,
        string? second,
        bool allowsJson,
        bool allowsXml,
        string expected)
    {
        HttpRequest request = new DefaultHttpContext().Request;
        if (first is not null)
        {
            request.Headers.Accept = first;
        }

        if (second is not null)
        {
            request.Headers.Append(HeaderNames.Accept, second);
        }

        OpenEhrAccept.Allows(request, Json).ShouldBe(allowsJson);
        OpenEhrAccept.Allows(request, Xml).ShouldBe(allowsXml);
        OpenEhrAccept.Select(request, [Json, Xml]).ShouldBe(expected);
    }
}
