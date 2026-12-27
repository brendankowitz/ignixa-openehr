// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Queries;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.Application.Tests.Queries;

public sealed class AqlResultSetJsonTests
{
    private const string Query = "SELECT c/uid/value AS uid FROM EHR e CONTAINS COMPOSITION c";

    // 14:02:03.004 at +13:00 is 01:02:03.004 UTC.
    private static readonly DateTimeOffset Created = new(2026, 12, 11, 14, 2, 3, 4, TimeSpan.FromHours(13));

    [Fact]
    public void GivenAResultSetWithEveryCellTypeAndPaging_WhenWritten_ThenItIsTheResultSetJson()
    {
        using JsonDocument json = JsonDocument.Parse("{\"a\":[1,\"b\"],\"c\":null}");
        var resultSet = new AqlResultSet(
            Query,
            [
                new AqlResultColumn("null", "/n"),
                new AqlResultColumn("string", null),
                new AqlResultColumn("true", "/t"),
                new AqlResultColumn("false", null),
                new AqlResultColumn("long", "/l"),
                new AqlResultColumn("int", null),
                new AqlResultColumn("decimal", "/d"),
                new AqlResultColumn("smallDecimal", null),
                new AqlResultColumn("double", "/f"),
                new AqlResultColumn("object", null),
            ],
            [
                [null, "text", true, false, 42L, 7, 1.50m, -0.000001m, 0.25d, json.RootElement.Clone()],
                ["second", null, null, null, null, null, null, null, null, null],
            ],
            Offset: 1,
            Fetch: 2,
            Created);

        string written = Write(resultSet);

        written.ShouldBe(Json(
            "{'meta':{'_type':'RESULT_SET','_created':'2026-12-11T01:02:03.004Z','_generator':'Ignixa openEHR',"
            + $"'fetch':2,'offset':1,'resultsize':2}},'q':'{Query}',"
            + "'columns':[{'name':'null','path':'/n'},{'name':'string'},{'name':'true','path':'/t'},{'name':'false'},"
            + "{'name':'long','path':'/l'},{'name':'int'},{'name':'decimal','path':'/d'},{'name':'smallDecimal'},"
            + "{'name':'double','path':'/f'},{'name':'object'}],"
            + "'rows':[[null,'text',true,false,42,7,1.50,-0.000001,0.25,{'a':[1,'b'],'c':null}],"
            + "['second',null,null,null,null,null,null,null,null,null]]}"));
    }

    [Fact]
    public void GivenAResultSetWithoutPagingOrRows_WhenWritten_ThenFetchAndOffsetAreOmittedAndTheSizeIsZero()
    {
        var resultSet = new AqlResultSet(Query, [new AqlResultColumn("count", null)], [], Offset: null, Fetch: null, Created);

        string written = Write(resultSet);

        written.ShouldBe(Json(
            "{'meta':{'_type':'RESULT_SET','_created':'2026-12-11T01:02:03.004Z','_generator':'Ignixa openEHR',"
            + $"'resultsize':0}},'q':'{Query}',"
            + "'columns':[{'name':'count'}],'rows':[]}"));
    }

    [Fact]
    public void GivenAResultSetOfAStoredQuery_WhenWritten_ThenTheNameIsATopLevelPropertyBeforeQ()
    {
        var resultSet = new AqlResultSet(Query, [new AqlResultColumn("count", null)], [], Offset: null, Fetch: null, Created)
        {
            Name = "org.openehr::compositions",
        };

        string written = Write(resultSet);

        written.ShouldBe(Json(
            "{'meta':{'_type':'RESULT_SET','_created':'2026-12-11T01:02:03.004Z','_generator':'Ignixa openEHR',"
            + "'resultsize':0},'name':'org.openehr::compositions',"
            + $"'q':'{Query}',"
            + "'columns':[{'name':'count'}],'rows':[]}"));
        using JsonDocument document = JsonDocument.Parse(written);
        document.RootElement.GetProperty("meta").TryGetProperty("name", out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenAnAdHocResultSet_WhenWritten_ThenThereIsNoName()
    {
        var resultSet = new AqlResultSet(Query, [new AqlResultColumn("count", null)], [], Offset: null, Fetch: null, Created);

        using JsonDocument written = JsonDocument.Parse(Write(resultSet));

        resultSet.Name.ShouldBeNull();
        written.RootElement.TryGetProperty("name", out _).ShouldBeFalse();
    }

    [Fact]
    public void GivenAResultSet_WhenWritten_ThenTheMetaHasNoExecutedAqlProperty()
    {
        var resultSet = new AqlResultSet(Query, [new AqlResultColumn("uid", "/c/uid/value")], [["x"]], Offset: null, Fetch: null, Created);

        using JsonDocument written = JsonDocument.Parse(Write(resultSet));

        JsonElement meta = written.RootElement.GetProperty("meta");
        meta.TryGetProperty("_executed_aql", out _).ShouldBeFalse();
        written.RootElement.GetProperty("q").GetString().ShouldBe(Query);
    }

    // Everything here is changed by a parse or by a string writer: exponents, trailing zeros, escapes, whitespace,
    // characters the default encoder escapes, and duplicate names.
    [Fact]
    public void GivenWholeObjectCells_WhenWritten_ThenTheirTextIsUnchangedBesideOtherCells()
    {
        const string Raw =
            "{ \"n\":[1.50e+02,-0,1E400,0.10],\"s\":\"\\u0061\\/<\u00e9\ud83d\ude00\\ud83d\\ude00\",\"a\":1,\"a\":{\"a\":2,\"a\":3} }";
        AqlJsonObject cell = AqlJsonObject.Create(Encoding.UTF8.GetBytes(Raw));
        var resultSet = new AqlResultSet(
            Query, [new AqlResultColumn("c", null), new AqlResultColumn("n", null)], [[cell, 1L], [null, cell], [cell, cell]], null, null, Created);

        string written = Write(resultSet);

        written.ShouldEndWith("\"rows\":[[" + Raw + ",1],[null," + Raw + "],[" + Raw + "," + Raw + "]]}");
        using JsonDocument parsed = JsonDocument.Parse(written);
        parsed.RootElement.GetProperty("rows")[1][1].GetRawText().ShouldBe(Raw);
    }

    [Fact]
    public void GivenACellOfAnUnsupportedType_WhenWritten_ThenItThrowsNamingTheTypeButNotTheValue()
    {
        var resultSet = new AqlResultSet(Query, [new AqlResultColumn("x", "/x")], [[new StringBuilder("zqmarker")]], null, null, Created);

        InvalidOperationException exception = Should.Throw<InvalidOperationException>(() => Write(resultSet));

        exception.Message.ShouldContain("System.Text.StringBuilder");
        exception.Message.ShouldNotContain("zqmarker");
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void GivenANonFiniteDoubleCell_WhenWritten_ThenItThrows(double cell)
    {
        var resultSet = new AqlResultSet(Query, [new AqlResultColumn("x", "/x")], [[cell]], null, null, Created);

        Should.Throw<InvalidOperationException>(() => Write(resultSet));
    }

    // The expectations are written with single quotes for readability; no expected value contains one.
    private static string Json(string singleQuoted) => singleQuoted.Replace('\'', '"');

    private static string Write(AqlResultSet resultSet)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            AqlResultSetJson.Write(writer, resultSet);
        }

        return Encoding.UTF8.GetString(stream.ToArray());
    }
}
