// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Text;
using Ignixa.OpenEhr.Api.Content;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain.Aql;
using Microsoft.AspNetCore.Http;

namespace Ignixa.OpenEhr.Api.Tests.Content;

public sealed class AqlResultSetContentTests
{
    private const string Query = "SELECT e/ehr_id/value AS id FROM EHR e";
    private static readonly DateTimeOffset Created = DateTimeOffset.Parse("2026-12-11T01:02:03.004+00:00", CultureInfo.InvariantCulture);

    // Each row is larger than a pooled segment, so the body after the meta spans several segments.
    [Fact]
    public async Task GivenAResultLargerThanABufferSegment_WhenExecuted_ThenTheWholeBodyIsSentWithItsLength()
    {
        string a = new('a', 70_000);
        string b = new('b', 70_000);
        HttpContext context = Context();

        await AqlResultSetContent.Result(ResultSet(a, b), href: "/openehr/v1/query/aql?q=x").ExecuteAsync(context);

        string expected =
            $$$"""{"meta":{"_type":"RESULT_SET","_created":"2026-12-11T01:02:03.004Z","_generator":"Ignixa openEHR","resultsize":2,"_href":"/openehr/v1/query/aql?q=x","_schema_version":"1.1.0"},"q":"{{{Query}}}","columns":[{"name":"id","path":"/ehr_id/value"}],"rows":[["{{{a}}}"],["{{{b}}}"]]}""";
        context.Response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        context.Response.ContentType.ShouldBe("application/json; charset=utf-8");
        context.Response.ContentLength.ShouldBe(Encoding.UTF8.GetByteCount(expected));
        Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray()).ShouldBe(expected);
    }

    // One raw value needs one contiguous span, so it is written into a segment of its own.
    [Theory]
    [InlineData(70_000, 3)]
    [InlineData(4 * 1024 * 1024, 1)]
    public async Task GivenWholeObjectsLargerThanABufferSegment_WhenExecuted_ThenTheWholeBodyIsSentWithItsLength(int size, int count)
    {
        string raw = "{\"a\":\"" + new string('v', size - 8) + "\"}";
        AqlJsonObject cell = AqlJsonObject.Create(Encoding.UTF8.GetBytes(raw));
        HttpContext context = Context();

        await AqlResultSetContent.Result(ResultSet([.. Enumerable.Repeat(cell, count)]), href: null).ExecuteAsync(context);

        string body = Encoding.UTF8.GetString(((MemoryStream)context.Response.Body).ToArray());
        (body.EndsWith("\"rows\":[" + string.Join(',', Enumerable.Repeat("[" + raw + "]", count)) + "]}", StringComparison.Ordinal)).ShouldBeTrue();
        context.Response.ContentLength.ShouldBe(body.Length);
    }

    [Fact]
    public async Task GivenACellThatCannotBeWritten_WhenExecuted_ThenThrowsBeforeAnythingIsSent()
    {
        HttpContext context = Context();

        await Should.ThrowAsync<InvalidOperationException>(
            () => AqlResultSetContent.Result(ResultSet("a", double.NaN), href: null).ExecuteAsync(context));

        context.Response.ContentLength.ShouldBeNull();
        context.Response.Body.Length.ShouldBe(0);
    }

    private static AqlResultSet ResultSet(params object?[] values) =>
        new(Query, [new AqlResultColumn("id", "/ehr_id/value")], [.. values.Select(value => (IReadOnlyList<object?>)[value])], Offset: null, Fetch: null, Created);

    private static DefaultHttpContext Context()
    {
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        return context;
    }
}
