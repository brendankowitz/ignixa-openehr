// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrIfMatchTests
{
    private const string Uid = "8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2";

    [Theory]
    [InlineData("\"" + Uid + "\"")]
    [InlineData("W/\"" + Uid + "\"")]
    [InlineData(Uid)]
    [InlineData("  \"" + Uid + "\"  ")]
    public void GivenAVersionUidInAnAcceptedForm_WhenParsed_ThenItIsTheObjectVersionId(string header)
    {
        OpenEhrResult<ObjectVersionId> result = OpenEhrIfMatch.Parse(header);

        result.IsSuccess.ShouldBeTrue();
        result.Value.ToString().ShouldBe(Uid);
    }

    [Fact]
    public void GivenNoIfMatchHeader_WhenParsed_ThenInvalidSaysItIsRequired()
    {
        OpenEhrResult<ObjectVersionId> result = OpenEhrIfMatch.Parse(StringValues.Empty);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The If-Match header is required."]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("*")]
    [InlineData("\"not-a-version-uid\"")]
    [InlineData("\"" + Uid)]
    [InlineData(Uid + "\"")]
    [InlineData("w/\"" + Uid + "\"")]
    [InlineData("W/" + Uid)]
    [InlineData("\"" + Uid + "\", \"" + Uid + "\"")]
    [InlineData("\"a\"b\"")]
    public void GivenAMalformedIfMatchHeader_WhenParsed_ThenInvalidWithAFixedMessage(string header)
    {
        OpenEhrResult<ObjectVersionId> result = OpenEhrIfMatch.Parse(header);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["The If-Match header is not a single version uid."]);
    }

    [Fact]
    public void GivenTwoIfMatchHeaderLines_WhenParsed_ThenInvalid()
    {
        OpenEhrResult<ObjectVersionId> result = OpenEhrIfMatch.Parse(new StringValues(["\"" + Uid + "\"", "\"" + Uid + "\""]));

        result.IsSuccess.ShouldBeFalse();
    }
}
