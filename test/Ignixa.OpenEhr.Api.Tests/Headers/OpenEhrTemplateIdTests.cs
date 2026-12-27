// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Headers;
using Ignixa.OpenEhr.Application;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace Ignixa.OpenEhr.Api.Tests.Headers;

public sealed class OpenEhrTemplateIdTests
{
    [Theory]
    [InlineData("openehr-template-id")]
    [InlineData("openEHR-TEMPLATE_ID")]
    public void GivenExactlyOneTemplateHeader_WhenRead_ThenTheIdRemainsUnchanged(string header)
    {
        HttpRequest request = new DefaultHttpContext().Request;
        request.Headers[header] = "Example.Id MixedCase";

        OpenEhrTemplateId.From(request, new OpenEhrApplicationOptions()).Value.ShouldBe("Example.Id MixedCase");
    }

    [Theory]
    [InlineData(" ")]
    [InlineData("..")]
    [InlineData("private/id")]
    [InlineData("private\\id")]
    [InlineData("private\u0000id")]
    [InlineData("\u00e9\u00e9\u00e9")]
    public void GivenInvalidTemplateHeaderValue_WhenRead_ThenTheFixedProblemDoesNotExposeIt(string value)
    {
        HttpRequest request = new DefaultHttpContext().Request;
        request.Headers["openehr-template-id"] = value;

        OpenEhrResult<string> result = OpenEhrTemplateId.From(
            request, new OpenEhrApplicationOptions { TemplateIdMaxUtf8Bytes = 5 });

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["Supply exactly one valid openehr-template-id header value."]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivenRepeatedOrConflictingTemplateHeaders_WhenRead_ThenTheRequestIsInvalid(bool useAlias)
    {
        HttpRequest request = new DefaultHttpContext().Request;
        request.Headers["openehr-template-id"] = useAlias ? new StringValues("first") : new StringValues(["first", "second"]);
        if (useAlias)
        {
            request.Headers["openEHR-TEMPLATE_ID"] = "second";
        }

        OpenEhrResult<string> result = OpenEhrTemplateId.From(request, new OpenEhrApplicationOptions());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>();
    }
}
