// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Api.Errors;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Rm;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Ignixa.OpenEhr.Api.Tests.Errors;

public sealed class OpenEhrProblemResultsTests
{
    private const string Omitted = "Further errors were omitted.";
    private const string Latest = "8849182c-82ad-4088-a07f-48ead4180515::ignixa-openehr::2";

    public static TheoryData<OpenEhrProblem, int, string> FixedStatusCases => new()
    {
        { new OpenEhrProblem.EhrNotFound(Guid.Parse("347a5490-55ee-4da9-b91a-9bba710f730e")), 404, "The EHR was not found." },
        { new OpenEhrProblem.NotFound("The tenant has no template with this template id."), 404, "The tenant has no template with this template id." },
        { new OpenEhrProblem.AlreadyExists("A template with this template id already exists in the tenant."), 409, "A template with this template id already exists in the tenant." },
        { new OpenEhrProblem.NotSupported("This server's storage does not execute AQL queries."), 501, "This server's storage does not execute AQL queries." },
        { new OpenEhrProblem.QueryTimeout("The query took too long."), 408, "The query took too long." },
    };

    [Fact]
    public void GivenAServiceUnavailableProblem_WhenMappedInAnyContext_Then503WithItsMessageAndARetryAfterOfOneSecond()
    {
        foreach (OpenEhrProblemContext context in Enum.GetValues<OpenEhrProblemContext>())
        {
            OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
                new OpenEhrProblem.ServiceUnavailable("The server cannot run the query now; retry later."), context);

            result.StatusCode.ShouldBe(503);
            result.Body.Message.ShouldBe("The server cannot run the query now; retry later.", $"context {context}");
            result.Body.Code.ShouldBe(503);
            result.Body.Errors.ShouldBeEmpty();
            result.ETag.ShouldBeNull();
            result.RetryAfterSeconds.ShouldBe(1);
        }
    }

    [Fact]
    public async Task GivenAMappedServiceUnavailableProblem_WhenExecuted_ThenWritesTheRetryAfterHeader()
    {
        DefaultHttpContext context = CreateContext();
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(new OpenEhrProblem.ServiceUnavailable("Busy."), OpenEhrProblemContext.None);

        await result.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(503);
        context.Response.Headers.RetryAfter.ToString().ShouldBe("1");
        ReadBody(context).ShouldBe("""{"message":"Busy.","code":503,"errors":[]}""");
    }

    // The mapping is exhaustive over the closed hierarchy: every nested problem record maps without throwing.
    [Fact]
    public void GivenEveryKindOfProblem_WhenMapped_ThenEachHasAnAnswer()
    {
        Type[] kinds = [.. typeof(OpenEhrProblem).GetNestedTypes().Where(type => type.IsSubclassOf(typeof(OpenEhrProblem)))];
        OpenEhrProblem[] samples =
        [
            new OpenEhrProblem.EhrNotFound(Guid.Empty),
            new OpenEhrProblem.NotFound("m"),
            new OpenEhrProblem.AlreadyExists("m"),
            new OpenEhrProblem.VersionConflict(ObjectVersionId.Parse(Latest), "m"),
            new OpenEhrProblem.NotLatest(ObjectVersionId.Parse(Latest), "m"),
            new OpenEhrProblem.NotModifiable(Guid.Empty),
            new OpenEhrProblem.Invalid(["m"]),
            new OpenEhrProblem.Unprocessable(["m"]),
            new OpenEhrProblem.NotSupported("m"),
            new OpenEhrProblem.ServiceUnavailable("m"),
            new OpenEhrProblem.QueryTimeout("m"),
            new OpenEhrProblem.AqlUnsupported(Feature: null),
            new OpenEhrProblem.NotAcceptable("m"),
        ];

        samples.Select(sample => sample.GetType()).ShouldBe(kinds, ignoreOrder: true);
        foreach (OpenEhrProblem sample in samples)
        {
            Should.NotThrow(() => OpenEhrProblemResults.ToResult(sample, OpenEhrProblemContext.None), sample.GetType().Name);
        }
    }

    [Theory]
    [MemberData(nameof(FixedStatusCases))]
    public void GivenAProblem_WhenMappedInAnyContext_ThenItsStatusAndMessageAreFixedAndNoETagIsSet(OpenEhrProblem problem, int status, string message)
    {
        foreach (OpenEhrProblemContext context in Enum.GetValues<OpenEhrProblemContext>())
        {
            OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(problem, context);

            result.StatusCode.ShouldBe(status);
            result.Body.Message.ShouldBe(message, $"context {context}");
            result.Body.Code.ShouldBe(status);
            result.Body.Errors.ShouldBeEmpty();
            result.ETag.ShouldBeNull();
            result.RetryAfterSeconds.ShouldBeNull();
        }
    }

    [Theory]
    [InlineData(OpenEhrProblemContext.None, "The EHR is not modifiable, so its compositions cannot be changed.")]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate, "The EHR is not modifiable, so its compositions cannot be changed.")]
    [InlineData(OpenEhrProblemContext.DirectoryChange | OpenEhrProblemContext.UnprocessableAsBadRequest, "The EHR is not modifiable, so its directory cannot be changed.")]
    [InlineData(OpenEhrProblemContext.DirectoryChange | OpenEhrProblemContext.IfMatchUpdate, "The EHR is not modifiable, so its directory cannot be changed.")]
    public void GivenANotModifiableProblem_WhenMappedForAWrite_Then409WithTheResourceSpecificMessage(OpenEhrProblemContext context, string message)
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(new OpenEhrProblem.NotModifiable(Guid.Empty), context);

        result.StatusCode.ShouldBe(409);
        result.Body.Code.ShouldBe(409);
        result.Body.Message.ShouldBe(message);
        result.Body.Errors.ShouldBeEmpty();
        result.ETag.ShouldBeNull();
        result.RetryAfterSeconds.ShouldBeNull();
    }

    [Fact]
    public void GivenTheEhrIdOfAnEhrNotFound_WhenMapped_ThenTheMessageDoesNotRepeatIt()
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.EhrNotFound(Guid.Parse("347a5490-55ee-4da9-b91a-9bba710f730e")), OpenEhrProblemContext.None);

        result.Body.Message.ShouldNotContain("347a5490");
    }

    [Fact]
    public void GivenAnInvalidProblem_WhenMapped_Then400WithEachErrorAsACodedTextItem()
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.Invalid(["change_type contradicts a create.", "committer: missing name."]), OpenEhrProblemContext.None);

        result.StatusCode.ShouldBe(400);
        result.Body.Message.ShouldBe("The request is not valid.");
        result.Body.Code.ShouldBe(400);
        result.Body.Errors.ShouldBe([
            OpenEhrErrorItem.Local("change_type contradicts a create.", "400"),
            OpenEhrErrorItem.Local("committer: missing name.", "400"),
        ]);
    }

    [Theory]
    [InlineData(OpenEhrProblemContext.None)]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate)]
    [InlineData(OpenEhrProblemContext.DirectDelete)]
    public void GivenAnUnprocessableProblem_WhenMappedWhere422IsListed_Then422WithEachErrorAsACodedTextItem(OpenEhrProblemContext context)
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.Unprocessable(["/content[0]: the value is outside its interval (C_DV_QUANTITY)"]), context);

        result.StatusCode.ShouldBe(422);
        result.Body.Message.ShouldBe("The request content is not acceptable openEHR content.");
        result.Body.Code.ShouldBe(422);
        result.Body.Errors.ShouldBe([OpenEhrErrorItem.Local("/content[0]: the value is outside its interval (C_DV_QUANTITY)", "422")]);
        result.ETag.ShouldBeNull();
    }

    // POST /ehr, PUT /ehr/{ehr_id}, POST .../contribution (UnprocessableAsBadRequest) and PUT .../ehr_status (with
    // IfMatchUpdate) list no 422.
    [Theory]
    [InlineData(OpenEhrProblemContext.UnprocessableAsBadRequest)]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate | OpenEhrProblemContext.UnprocessableAsBadRequest)]
    public void GivenAnUnprocessableProblem_WhenMappedWhereNo422IsListed_Then400WithTheContentMessageAndTheSameErrors(OpenEhrProblemContext context)
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.Unprocessable(
            [
                "EHR_STATUS.subject.external_ref needs both a namespace and an id value.",
                "/subject/external_ref/id: Mandatory attribute 'id' of PARTY_REF is missing.",
            ]),
            context);

        result.StatusCode.ShouldBe(400);
        result.Body.Message.ShouldBe("The request content is not acceptable openEHR content.");
        result.Body.Code.ShouldBe(400);
        result.Body.Errors.ShouldBe(
        [
            OpenEhrErrorItem.Local("EHR_STATUS.subject.external_ref needs both a namespace and an id value.", "400"),
            OpenEhrErrorItem.Local("/subject/external_ref/id: Mandatory attribute 'id' of PARTY_REF is missing.", "400"),
        ]);
        result.ETag.ShouldBeNull();
        result.RetryAfterSeconds.ShouldBeNull();
    }

    [Fact]
    public void GivenManyErrors_WhenAnUnprocessableProblemIsMappedWhereNo422IsListed_ThenTheyAreBoundedAndCodedAs400()
    {
        string[] errors = [.. Enumerable.Range(0, 101).Select(i => $"error {i}")];

        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.Unprocessable(errors), OpenEhrProblemContext.UnprocessableAsBadRequest);

        result.Body.Errors.ShouldBe([.. errors.Take(100).Select(error => OpenEhrErrorItem.Local(error, "400")), OpenEhrErrorItem.Local(Omitted, "400")]);
    }

    [Fact]
    public void GivenAnInvalidProblem_WhenMappedWhereNo422IsListed_ThenItKeepsTheRequestMessage()
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.Invalid(["committer: missing name."]), OpenEhrProblemContext.UnprocessableAsBadRequest);

        result.StatusCode.ShouldBe(400);
        result.Body.Message.ShouldBe("The request is not valid.");
        result.Body.Errors.ShouldBe([OpenEhrErrorItem.Local("committer: missing name.", "400")]);
    }

    [Theory]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate)]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate | OpenEhrProblemContext.UnprocessableAsBadRequest)]
    public void GivenAVersionConflict_WhenMappedForAnIfMatchUpdate_Then412WithTheLatestVersionAsAWeakETag(OpenEhrProblemContext context)
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.VersionConflict(ObjectVersionId.Parse(Latest), "The If-Match version is not the latest."),
            context);

        result.StatusCode.ShouldBe(412);
        result.ETag.ShouldBe($"W/\"{Latest}\"");
        result.Body.Message.ShouldBe("The If-Match version is not the latest.");
        result.Body.Code.ShouldBe(412);
        result.Body.Errors.ShouldBeEmpty();
    }

    [Theory]
    [InlineData(OpenEhrProblemContext.None)]
    [InlineData(OpenEhrProblemContext.DirectDelete)]
    [InlineData(OpenEhrProblemContext.UnprocessableAsBadRequest)]
    public void GivenAVersionConflict_WhenMappedWithoutAnIfMatchPrecondition_Then409WithoutAnETag(OpenEhrProblemContext context)
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.VersionConflict(ObjectVersionId.Parse(Latest), "versions[0]: the preceding version is not the latest."),
            context);

        result.StatusCode.ShouldBe(409);
        result.ETag.ShouldBeNull();
        result.Body.Message.ShouldBe("versions[0]: the preceding version is not the latest.");
    }

    [Fact]
    public void GivenANotLatest_WhenMappedForADirectDelete_Then409WithTheLatestVersionAsAWeakETag()
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.NotLatest(ObjectVersionId.Parse(Latest), "The version is not the latest."),
            OpenEhrProblemContext.DirectDelete);

        result.StatusCode.ShouldBe(409);
        result.ETag.ShouldBe($"W/\"{Latest}\"");
        result.Body.Message.ShouldBe("The version is not the latest.");
        result.Body.Code.ShouldBe(409);
    }

    [Theory]
    [InlineData(OpenEhrProblemContext.None)]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate)]
    [InlineData(OpenEhrProblemContext.IfMatchUpdate | OpenEhrProblemContext.UnprocessableAsBadRequest)]
    public void GivenANotLatest_WhenMappedOutsideADirectDelete_Then409WithoutAnETag(OpenEhrProblemContext context)
    {
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.NotLatest(ObjectVersionId.Parse(Latest), "versions[1]: not the latest."),
            context);

        result.StatusCode.ShouldBe(409);
        result.ETag.ShouldBeNull();
    }

    // The written errors are bounded whatever the request: they grow with it (one per bad version or content node).
    public static TheoryData<int, int, bool> ErrorCountCases => new()
    {
        { 1, 1, false },
        { 100, 100, false },
        { 101, 100, true },
        { 100_000, 100, true },
    };

    [Theory]
    [MemberData(nameof(ErrorCountCases))]
    public void GivenManyErrors_WhenAnInvalidOrUnprocessableProblemIsMapped_ThenTheFirstHundredAreWrittenAndTheRestNoted(int count, int kept, bool omitted)
    {
        string[] errors = [.. Enumerable.Range(0, count).Select(i => $"error {i}")];

        foreach (OpenEhrProblem problem in new OpenEhrProblem[] { new OpenEhrProblem.Invalid(errors), new OpenEhrProblem.Unprocessable(errors) })
        {
            OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(problem, OpenEhrProblemContext.None);

            string code = result.StatusCode.ToString(System.Globalization.CultureInfo.InvariantCulture);
            OpenEhrErrorItem[] expected = [.. errors.Take(kept).Select(error => OpenEhrErrorItem.Local(error, code))];
            result.Body.Errors.ShouldBe(omitted ? [.. expected, OpenEhrErrorItem.Local(Omitted, code)] : expected);
        }
    }

    // 64 KiB of UTF-8: 64 errors of 1,024 bytes fill it exactly; two-byte characters count twice.
    [Theory]
    [InlineData('e', 1024, 64, 64, false)]
    [InlineData('e', 1024, 65, 64, true)]
    [InlineData('\u00e9', 512, 64, 64, false)]
    [InlineData('\u00e9', 512, 65, 64, true)]
    [InlineData('\u00e9', 1024, 33, 32, true)]
    [InlineData('e', 65_536, 1, 1, false)]
    [InlineData('e', 65_537, 1, 0, true)]
    public void GivenLongErrors_WhenMapped_ThenTheWrittenTextIsAtMost64KiBOfUtf8AndTheRestNoted(char character, int length, int count, int kept, bool omitted)
    {
        string[] errors = [.. Enumerable.Range(0, count).Select(i => new string(character, length))];

        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(new OpenEhrProblem.Invalid(errors), OpenEhrProblemContext.None);

        OpenEhrErrorItem[] expected = [.. errors.Take(kept).Select(error => OpenEhrErrorItem.Local(error, "400"))];
        result.Body.Errors.ShouldBe(omitted ? [.. expected, OpenEhrErrorItem.Local(Omitted, "400")] : expected);
    }

    [Fact]
    public async Task GivenAMappedProblemWithAnETag_WhenExecuted_ThenWritesTheStatusTheETagAndTheOpenEhrErrorBody()
    {
        DefaultHttpContext context = CreateContext();
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(
            new OpenEhrProblem.VersionConflict(ObjectVersionId.Parse(Latest), "Stale."),
            OpenEhrProblemContext.IfMatchUpdate);

        await result.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(412);
        context.Response.Headers.ETag.ToString().ShouldBe($"W/\"{Latest}\"");
        context.Response.ContentType.ShouldBe("application/json; charset=utf-8");
        ReadBody(context).ShouldBe("""{"message":"Stale.","code":412,"errors":[]}""");
    }

    [Fact]
    public async Task GivenAMappedProblemWithErrors_WhenExecuted_ThenTheErrorsAreDvCodedTextItems()
    {
        DefaultHttpContext context = CreateContext();
        OpenEhrErrorResult result = OpenEhrProblemResults.ToResult(new OpenEhrProblem.Invalid(["bad"]), OpenEhrProblemContext.None);

        await result.ExecuteAsync(context);

        context.Response.StatusCode.ShouldBe(400);
        context.Response.Headers.ContainsKey("ETag").ShouldBeFalse();
        ReadBody(context).ShouldBe(
            """{"message":"The request is not valid.","code":400,"errors":[{"_type":"DV_CODED_TEXT","value":"bad","defining_code":{"terminology_id":{"value":"local"},"code_string":"400"}}]}""");
    }

    private static DefaultHttpContext CreateContext()
    {
        var context = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        context.Response.Body = new MemoryStream();

        return context;
    }

    private static string ReadBody(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        using var reader = new StreamReader(context.Response.Body);

        return reader.ReadToEnd();
    }
}
