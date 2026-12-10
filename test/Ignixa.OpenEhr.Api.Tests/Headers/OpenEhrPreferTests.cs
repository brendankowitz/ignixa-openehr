// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrPreferTests
{
    [Fact]
    public void GivenNoPreferHeader_WhenParsed_ThenMinimalIsTheDefaultAndNothingWasRequested()
    {
        OpenEhrPrefer prefer = OpenEhrPrefer.Parse(StringValues.Empty);

        prefer.Return.ShouldBe(OpenEhrReturnPreference.Minimal);
        prefer.IsRequested.ShouldBeFalse();
    }

    [Theory]
    [InlineData("return=minimal", OpenEhrReturnPreference.Minimal)]
    [InlineData("return=representation", OpenEhrReturnPreference.Representation)]
    [InlineData("return=identifier", OpenEhrReturnPreference.Identifier)]
    [InlineData("  return = representation  ", OpenEhrReturnPreference.Representation)]
    [InlineData("RETURN=Representation", OpenEhrReturnPreference.Representation)]
    [InlineData("return=\"identifier\"", OpenEhrReturnPreference.Identifier)]
    [InlineData("respond-async, wait=10, return=representation", OpenEhrReturnPreference.Representation)]
    [InlineData("handling=lenient; foo=\"a,return=minimal\", return=identifier", OpenEhrReturnPreference.Identifier)]
    [InlineData("return=representation; charset=utf-8", OpenEhrReturnPreference.Representation)]
    [InlineData("return=identifier, return=representation", OpenEhrReturnPreference.Identifier)]
    public void GivenAReturnPreference_WhenParsed_ThenTheFirstReturnPreferenceIsHonoured(string header, OpenEhrReturnPreference expected)
    {
        OpenEhrPrefer prefer = OpenEhrPrefer.Parse(header);

        prefer.Return.ShouldBe(expected);
        prefer.IsRequested.ShouldBeTrue();
    }

    [Fact]
    public void GivenTheReturnPreferenceInASecondHeaderLine_WhenParsed_ThenItIsHonoured()
    {
        OpenEhrPrefer prefer = OpenEhrPrefer.Parse(new StringValues(["respond-async", "return=identifier"]));

        prefer.Return.ShouldBe(OpenEhrReturnPreference.Identifier);
        prefer.IsRequested.ShouldBeTrue();
    }

    [Theory]
    [InlineData("respond-async")]
    [InlineData("return=everything")]
    [InlineData("return")]
    [InlineData("returns=representation")]
    [InlineData("")]
    [InlineData(",,,")]
    [InlineData("return=\"unterminated")]
    public void GivenNoUsableReturnPreference_WhenParsed_ThenMinimalAndNothingWasRequested(string header)
    {
        OpenEhrPrefer prefer = OpenEhrPrefer.Parse(header);

        prefer.Return.ShouldBe(OpenEhrReturnPreference.Minimal);
        prefer.IsRequested.ShouldBeFalse();
    }

    [Fact]
    public void GivenAnUnknownFirstReturnValue_WhenParsed_ThenALaterReturnIsNotConsidered()
    {
        // RFC 7240 section 2: only the first instance of a preference is considered.
        OpenEhrPrefer prefer = OpenEhrPrefer.Parse("return=everything, return=representation");

        prefer.Return.ShouldBe(OpenEhrReturnPreference.Minimal);
        prefer.IsRequested.ShouldBeFalse();
    }

    [Theory]
    [InlineData("return=minimal", "return=minimal")]
    [InlineData("return=Representation", "return=representation")]
    [InlineData("return=identifier", "return=identifier")]
    public void GivenARequestedPreference_WhenApplied_ThenPreferenceAppliedNamesIt(string header, string applied)
    {
        var response = new DefaultHttpContext().Response;

        OpenEhrPrefer.Parse(header).SetPreferenceApplied(response);

        response.Headers["Preference-Applied"].ToString().ShouldBe(applied);
    }

    [Fact]
    public void GivenNoRequestedPreference_WhenApplied_ThenNoPreferenceAppliedHeader()
    {
        var response = new DefaultHttpContext().Response;

        OpenEhrPrefer.Parse("respond-async").SetPreferenceApplied(response);

        response.Headers.ContainsKey("Preference-Applied").ShouldBeFalse();
    }

    [Fact]
    public void GivenARequest_WhenRead_ThenThePreferHeaderIsParsed()
    {
        var request = new DefaultHttpContext().Request;
        request.Headers["Prefer"] = "return=identifier";

        OpenEhrPrefer.From(request).Return.ShouldBe(OpenEhrReturnPreference.Identifier);
    }
}
