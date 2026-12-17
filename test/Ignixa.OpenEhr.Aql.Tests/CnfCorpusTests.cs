// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.RegularExpressions;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// The openEHR conformance (CNF) robot suite's AQL: the valid-query JSON fixtures, and the queries written inline in
/// its keyword file. The inline set includes one deliberate exception, a TIMEWINDOW query: AQL 1.1 removed
/// TIMEWINDOW, so it stays a syntax error. Every query that parses is also compared node by node with
/// <see cref="LegacyParserStructures.Cnf"/>, which the legacy parser generated.
/// </summary>
public partial class CnfCorpusTests
{
    private const string RobotResources = "vendor/openehr-cnf-robot/robot/_resources";
    private const string Substitute = "7d44b88c-4199-4bad-97dc-d78268e01398";

    public static TheoryData<string> JsonFixtures
    {
        get
        {
            TheoryData<string> data = new TheoryData<string>();
            foreach (string file in Directory.EnumerateFiles(Resource("test_data_sets/query/aql_queries_valid"), "*.json").Order(StringComparer.Ordinal))
            {
                data.Add(Path.GetFileName(file));
            }

            return data;
        }
    }

    public static TheoryData<string> InlineQueries
    {
        get
        {
            TheoryData<string> data = new TheoryData<string>();
            foreach (string query in ReadInlineQueries().Where(q => !IsTimeWindow(q)))
            {
                data.Add(query);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(JsonFixtures))]
    public void GivenValidJsonFixture_WhenParsed_ThenItParsesAndItsRenderingParsesToTheSameText(string file)
    {
        string text = JsonFixtureQuery(file);

        AqlQuery query = Aql.Parse(text);

        Aql.Parse(query.ToString()).ToString().ShouldBe(query.ToString());
        AqlStructure.Canonical(query).ShouldBe(LegacyParserStructures.Cnf[text]);
    }

    [Fact]
    public void GivenValidJsonFixtures_WhenEnumerated_ThenTheVendoredSetIsPresent()
    {
        JsonFixtureFiles().ShouldBe(["get_time_from_ehr.json"]);
    }

    [Theory]
    [MemberData(nameof(InlineQueries))]
    public void GivenInlineKeywordQuery_WhenParsed_ThenItParsesAndItsRenderingParsesToTheSameText(string text)
    {
        AqlQuery query = Aql.Parse(text);

        Aql.Parse(query.ToString()).ToString().ShouldBe(query.ToString());
        AqlStructure.Canonical(query).ShouldBe(LegacyParserStructures.Cnf[text]);
    }

    // The fixtures hold exactly the corpus queries that parse, so none can drop out of the structural comparison.
    [Fact]
    public void GivenLegacyStructureFixtures_WhenListed_ThenTheyCoverExactlyTheCorpusQueriesThatParse()
    {
        string[] parsing = JsonFixtureFiles().Select(JsonFixtureQuery).Concat(ReadInlineQueries().Where(q => !IsTimeWindow(q))).ToArray();

        parsing.Length.ShouldBe(22);
        LegacyParserStructures.Cnf.Keys.Order(StringComparer.Ordinal).ShouldBe(parsing.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void GivenInlineKeywordQueries_WhenExtracted_ThenTheExpectedDistinctSetIsFound()
    {
        IReadOnlyList<string> queries = ReadInlineQueries();

        queries.Count.ShouldBe(22);
        queries.Count(IsTimeWindow).ShouldBe(1);
    }

    [Fact]
    public void GivenInlineTimeWindowQuery_WhenParsed_ThenTimeWindowIsASyntaxErrorBecauseAql11RemovedIt()
    {
        string text = ReadInlineQueries().Single(IsTimeWindow);

        AqlIssue issue = Aql.SingleIssue(text);

        issue.Kind.ShouldBe(AqlIssueKind.Syntax);
        issue.Message.ShouldBe("Unexpected 'TIMEWINDOW'; expected end of query.");
    }

    [Fact]
    public void GivenInlineCompositionUidClassPredicate_WhenParsed_ThenItIsAClassPredicate()
    {
        string text = ReadInlineQueries().Single(q => q.Contains("COMPOSITION c [uid/value=", StringComparison.Ordinal));

        Aql.Parse(text).Features.ShouldContain(AqlFeature.ClassPredicate);
    }

    [Fact]
    public void GivenInlineTopQueriesOverEhrMetadata_WhenParsed_ThenTopAndEhrMetadataAreReported()
    {
        string[] queries = ReadInlineQueries().Where(q => q.Contains("e/time_created", StringComparison.Ordinal)).ToArray();

        queries.Length.ShouldBe(2);
        queries.ShouldAllBe(q => Aql.Parse(q).Features.Contains(AqlFeature.Top) && Aql.Parse(q).Features.Contains(AqlFeature.EhrMetadataPath));
    }

    internal static string[] JsonFixtureFiles() =>
        Directory.EnumerateFiles(Resource("test_data_sets/query/aql_queries_valid"), "*.json").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal).ToArray();

    /// <summary>The <c>q</c> property of a valid-query JSON fixture.</summary>
    internal static string JsonFixtureQuery(string file)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Resource("test_data_sets/query/aql_queries_valid"), file)));
        return document.RootElement.GetProperty("q").GetString().ShouldNotBeNull();
    }

    private static bool IsTimeWindow(string query) => query.Contains("TIMEWINDOW", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Each keyword-file line holding a query, from its first <c>select </c> to the end of the line, without a trailing
    /// literal <c>\n\n</c>, with every <c>${variable}</c> replaced by a fixed id; duplicates removed, in file order.
    /// </summary>
    internal static IReadOnlyList<string> ReadInlineQueries()
    {
        List<string> queries = new List<string>();
        foreach (string line in File.ReadLines(Resource("keywords/aql_query_keywords.robot")))
        {
            int start = line.IndexOf("select ", StringComparison.OrdinalIgnoreCase);
            if (start < 0)
            {
                continue;
            }

            string query = line[start..].Trim();
            if (query.EndsWith(@"\n\n", StringComparison.Ordinal))
            {
                query = query[..^4].TrimEnd();
            }

            query = RobotVariable().Replace(query, Substitute);
            if (!queries.Contains(query))
            {
                queries.Add(query);
            }
        }

        return queries;
    }

    private static string Resource(string relative)
    {
        for (DirectoryInfo? directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, RobotResources);
            if (Directory.Exists(candidate))
            {
                return Path.Combine(candidate, relative);
            }
        }

        throw new DirectoryNotFoundException($"'{RobotResources}' was not found above {AppContext.BaseDirectory}.");
    }

    [GeneratedRegex(@"\$\{[^}]*\}", RegexOptions.CultureInvariant)]
    private static partial Regex RobotVariable();
}
