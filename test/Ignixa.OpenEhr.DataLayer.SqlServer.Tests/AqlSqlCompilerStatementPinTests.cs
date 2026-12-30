// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The exact statement, bindings, columns and reader layouts of every query the compiler already supported before it
/// returned canonical objects, as digests taken from commit 9c342ed0. Object support must not move any of them: a
/// changed digest is a changed plan-cache key and possibly a changed answer, so it needs its own explanation.
/// </summary>
/// <remarks>
/// "legacy EHR time" was retaken because ORDER BY now sorts by the DV_DATE_TIME's value, not its JSON, giving the same
/// order for the fixed-width UTC text of an EHR's creation time. Nine oracle digests were retaken solely for the
/// <c>value/value</c> sort guard: contains-admin, contains-instruction, contains-obs, like-observation-text-not,
/// like-on-element-text, matches-integers, select-dv-ordinal-object, where-integer-ordinal-distinct and where-not-and-or.
/// Three were retaken because DISTINCT now keys a possible number by its value, not its spelling (F91): agg-count-distinct-magnitude,
/// like-observation-text-not and where-integer-ordinal-distinct.
/// The 82 that compare, order or take the extreme of a possible date-time were retaken because its conversion now drops
/// zeros past the seventh fractional digit (F103). With that one fragment mapped back, every earlier digest still matched.
/// where-duration-string-compare, where-text-equals and where-text-no-match were retaken because a string on a path of several
/// types no longer compares with a DV_DATE_TIME as text (F246). They were
/// retaken again because such a path compares a DV_DATE, DV_TIME or DV_DURATION by value and never as text (F247).
/// The 94 that can refuse a value were retaken because the refusal now runs only for rows the query may see (F255); without
/// that guard every earlier digest still matched.
/// Ordering by a whole data value of unknown type and comparing a whole object were pinned here and are now refused; see
/// <see cref="AqlSqlCompilerStructuredValueTests"/>.
/// </remarks>
public sealed partial class AqlSqlCompilerStatementPinTests
{
    private const string Pair = "FROM EHR e CONTAINS COMPOSITION c CONTAINS OBSERVATION o";

    private static readonly string Item = "o/" + ItemPath("at0004");

    /// <summary>Supported shapes the shared corpora do not reach, above all scalars whose stored value is an object.</summary>
    private static readonly Dictionary<string, string> Extra = new(StringComparer.Ordinal)
    {
        ["legacy data value"] = $"SELECT {Item}/value {Pair}",
        ["legacy distinct data value"] = $"SELECT DISTINCT {Item}/value {Pair}",
        ["legacy composition objects"] = $"SELECT c/name, c/composer, c/context, c/language {Pair}",
        ["legacy EHR time"] = "SELECT e/time_created FROM EHR e ORDER BY e/time_created",
        ["legacy audit object"] = "SELECT v/commit_audit/committer FROM EHR e CONTAINS VERSION v",
        ["count nodes"] = $"SELECT COUNT(c), COUNT(DISTINCT o), COUNT({Item}) {Pair}",
        ["exists nodes"] = $"SELECT c/name/value {Pair} WHERE EXISTS o AND EXISTS o/data AND NOT EXISTS {Item} AND EXISTS c/content",
        ["repeated attribute comparison"] = $"SELECT c/name/value {Pair} WHERE c/content = 'x'",
        ["status row"] = "SELECT s/uid/value, s/name/value, e/ehr_status/is_queryable FROM EHR e CONTAINS EHR_STATUS s",
        ["status version"] = "SELECT s/subject/external_ref/id/value FROM EHR e CONTAINS VERSION v[ALL_VERSIONS] CONTAINS EHR_STATUS s",
    };

    private static readonly Dictionary<string, string> Pins = new(StringComparer.Ordinal)
    {
        ["oracle: agg-avg-duration-probe"] = "7BA56B084C445A63",
        ["oracle: agg-avg-sum-quantity"] = "4EC59FB0AA78965A",
        ["oracle: agg-count-distinct-magnitude"] = "BD58AF7D8097B737",
        ["oracle: agg-count-version"] = "803C5ED5D15B8FCB",
        ["oracle: agg-magnitude-count-min-max"] = "8E253364F7844555",
        ["oracle: agg-magnitude-one-ehr"] = "16BE15B933CA0E8B",
        ["oracle: agg-magnitude-real-range"] = "D7F2C5D1B3A84739",
        ["oracle: agg-magnitude-sum-filtered"] = "04322F7FF253AB39",
        ["oracle: agg-min-text-probe"] = "B8AD49F1EEDD2224",
        ["oracle: agg-ordinal-all"] = "98D41F263D765D53",
        ["oracle: agg-over-no-rows"] = "FBD0DAF4EDF7478C",
        ["oracle: agg-proportion"] = "0FBB6F243BE24152",
        ["oracle: comp-composer-distinct"] = "8FCD53B0CA0BB7B9",
        ["oracle: comp-composer-object"] = "91229BB231E96166",
        ["oracle: comp-context-object"] = "30FC6D55F0616DE3",
        ["oracle: comp-count-distinct-name"] = "2BFF3C86BD513F8E",
        ["oracle: comp-count-star"] = "F741FEBAE69060BE",
        ["oracle: comp-count"] = "92365B61D75E3952",
        ["oracle: comp-distinct-composer-prefix-page"] = "3F42E52E6A792AB0",
        ["oracle: comp-distinct-name-template"] = "2CCDEE04B0EF2C3E",
        ["oracle: comp-distinct-names"] = "B2F3F99DBFCE4B0B",
        ["oracle: comp-distinct-start-desc"] = "46A5B29F4D4DC7D0",
        ["oracle: comp-end-time-null"] = "FD43FA37DC85F210",
        ["oracle: comp-feeder-audit-null"] = "58EC5C85A5D6E2D8",
        ["oracle: comp-header"] = "1020D571932FFB3F",
        ["oracle: comp-metadata-codes-distinct"] = "2BFF080B5047A387",
        ["oracle: comp-metadata-mixed-predicate"] = "8192374B50E07C67",
        ["oracle: comp-min-max-ordinal-exclusion"] = "5655251EDB6C10F6",
        ["oracle: comp-name-max-probe"] = "24B23AF259B486E7",
        ["oracle: comp-names-start"] = "23420F50B5012631",
        ["oracle: comp-start-time-min-max"] = "3D9DD03628AF95BA",
        ["oracle: comp-template-where"] = "B9AB2AD7B556A7AC",
        ["oracle: comp-temporal-aggregate-for-composer"] = "B344B238371130B9",
        ["oracle: comp-uid-for-ehr"] = "B7B207B81BB88A15",
        ["oracle: comp-uid-old-version"] = "8E401E3BD08001A3",
        ["oracle: comp-uid-where"] = "A3382D171A5AE29C",
        ["oracle: contains-action"] = "0058665791E6675A",
        ["oracle: contains-admin"] = "21B518D8AA96FA85",
        ["oracle: contains-and-empty"] = "7562C580AA0C54C8",
        ["oracle: contains-ehr-and-or"] = "0F0C1B4A5F475793",
        ["oracle: contains-ehr-and"] = "9AC79D654E6193D6",
        ["oracle: contains-ehr-versioned-object-probe"] = "A9A710891B36107B",
        ["oracle: contains-eval"] = "2E906318E4CD0C31",
        ["oracle: contains-instruction"] = "10D35A8FBC64A66A",
        ["oracle: contains-nested-where"] = "A666478C8C61B196",
        ["oracle: contains-obs"] = "B3A7BB7FE226048B",
        ["oracle: contains-observation-times"] = "D78EAE4FB35BFFC4",
        ["oracle: contains-or-nested-and"] = "C43C9D9D871408B2",
        ["oracle: contains-or"] = "DA7FE183F78A2380",
        ["oracle: contains-section-empty"] = "8A124244E1E29A19",
        ["oracle: contains-versioned-object-probe"] = "F1A13987930F1C08",
        ["oracle: ehr-count"] = "6345FDDF8FE0A954",
        ["oracle: ehr-empty-subject"] = "889BDF841B3425C9",
        ["oracle: ehr-id-not-equal-count"] = "08DAB035AF5E5525",
        ["oracle: ehr-observation-ehr-count"] = "E994EB5FC7CF482E",
        ["oracle: ehr-order-by-unselected"] = "58FAA8AF0E8C7395",
        ["oracle: ehr-predicate-by-id"] = "E86AB86EE67E42C4",
        ["oracle: ehr-status-distinct-scalars"] = "C6FED3983C187269",
        ["oracle: ehr-status-fields"] = "95F4AE37201CFCB0",
        ["oracle: ehr-status-not-matches-count"] = "C9BDFD7DE48FB3F7",
        ["oracle: ehr-status-scalar-filter"] = "D2B9F4D87E7A0B9A",
        ["oracle: ehr-status-subject-matches"] = "9FA8261E8CC2E05E",
        ["oracle: ehr-subjects"] = "FD6E1D98601DF2FB",
        ["oracle: ehr-system-id"] = "9FDEF2089AE3C308",
        ["oracle: ehr-time-created-order"] = "836F939638EE7495",
        ["oracle: ehr-where-id"] = "922060C1E6E398DD",
        ["oracle: eval-count-distinct-ehrs-by-units"] = "EB4423488A8ECD57",
        ["oracle: fn-abs"] = "6CC29EBECA9DD04B",
        ["oracle: fn-ceil-floor"] = "24C3E9FCEF3B4A4C",
        ["oracle: fn-concat"] = "A19355C004F09138",
        ["oracle: fn-contains"] = "8CCCA00EF25CDD6E",
        ["oracle: fn-current-date-time-where"] = "897500D9F8D04781",
        ["oracle: fn-current-date-time"] = "7D6F302275915488",
        ["oracle: fn-current-date"] = "7F6E89AC9A5A4BBE",
        ["oracle: fn-current-time-timezone"] = "3DFF49387E0C60FE",
        ["oracle: fn-length-where"] = "D8C7BC5BC89A1D53",
        ["oracle: fn-length"] = "CC623315D28B792D",
        ["oracle: fn-mod-where"] = "6F74DF14531279E6",
        ["oracle: fn-position"] = "19324AE2C88D3DF8",
        ["oracle: fn-round"] = "C238BF2D8269B59B",
        ["oracle: fn-substring"] = "212381A0EB3C27F7",
        ["oracle: like-case"] = "33C0006FBA07DB88",
        ["oracle: like-exact"] = "B851C6AA998DD2E1",
        ["oracle: like-multi-wildcard"] = "515CD1E2C3E32F77",
        ["oracle: like-name-suffix-and-not"] = "0ECA8AA0E1A3F8E7",
        ["oracle: like-not-template-count-probe"] = "EC1F17CF56E8DE30",
        ["oracle: like-observation-text-not"] = "43FAC7D42B63732C",
        ["oracle: like-on-element-text"] = "6322E92CB4427D8E",
        ["oracle: like-percent-literal"] = "FF8D921C9731E057",
        ["oracle: like-single-char"] = "5C97095828DB6E3B",
        ["oracle: like-template-pattern-probe"] = "325D6C66EE6A2159",
        ["oracle: limit-desc"] = "5106215E649C6A74",
        ["oracle: limit-distinct"] = "26F2B49E0F2395AD",
        ["oracle: limit-multi-order"] = "FF0A1E329E6717E2",
        ["oracle: limit-offset-beyond"] = "F51FAA5922964B0D",
        ["oracle: limit-offset"] = "F51FAA5922964B0D",
        ["oracle: limit-page-1"] = "58A5D9D88AC8166E",
        ["oracle: limit-page-3"] = "58A5D9D88AC8166E",
        ["oracle: limit-page-last"] = "58A5D9D88AC8166E",
        ["oracle: limit-subjects"] = "FA882FFD51C0615F",
        ["oracle: matches-integers"] = "0243861045A33670",
        ["oracle: matches-not-template"] = "6A8B0E0DC76102F6",
        ["oracle: matches-not"] = "12413903A906B114",
        ["oracle: matches-reals"] = "47F554D09DC1DD7A",
        ["oracle: matches-strings"] = "2D7DBA2A3AC593A5",
        ["oracle: matches-template-ids"] = "704D6AD4A81BF8AF",
        ["oracle: order-magnitude-desc-limit"] = "A87BCD986693C8E7",
        ["oracle: order-magnitude-desc-offset"] = "F9595787B75DEBEF",
        ["oracle: order-template-desc-name-asc"] = "93B9D293F0CE1A27",
        ["oracle: select-date-literals"] = "3D1E6F5968651B16",
        ["oracle: select-dv-duration-object"] = "1DD607959CE5C798",
        ["oracle: select-dv-ordinal-object"] = "C7CDCC87E19BA745",
        ["oracle: select-dv-proportion-object"] = "8028D051845A3D5A",
        ["oracle: select-dv-quantity-object"] = "D632D1AB3C16D413",
        ["oracle: select-literal-alias"] = "ACCE414FE0DFE9EA",
        ["oracle: select-literals-limit"] = "D1D0E5342F86FD10",
        ["oracle: select-negative-literals"] = "3C0A4EF2A34761D3",
        ["oracle: select-null-literals"] = "45C86B47A8BAED1E",
        ["oracle: select-null-only"] = "3FCA5E82F52E563E",
        ["oracle: select-typed-literals-with-path"] = "5472F4EA1970EDE1",
        ["oracle: top-backward-magnitude-probe"] = "DEEEEC0234CB6EE2",
        ["oracle: top-backward-probe"] = "D0AD7A8EDC1B63CB",
        ["oracle: top-forward-desc-probe"] = "5106215E649C6A74",
        ["oracle: top-probe"] = "F51FAA5922964B0D",
        ["oracle: version-all-versions-count-probe"] = "5506EF2E17B16966",
        ["oracle: version-all-versions-ehr-probe"] = "212E651F319332EA",
        ["oracle: version-all-versions-ehr-status-probe"] = "87572E7BC5E961E3",
        ["oracle: version-all-versions-probe"] = "BAC05BC4A27546B3",
        ["oracle: version-commit-audit"] = "2765480C47B5BDA4",
        ["oracle: version-committer-probe"] = "56E60677C6C7345D",
        ["oracle: version-ehr-status-audit"] = "4A27551BD58102B9",
        ["oracle: version-ehr-status"] = "EF9A9F163EB0C365",
        ["oracle: version-latest-ehr-status-count"] = "3E31CEE14CDACF99",
        ["oracle: version-latest-eval"] = "991219221A157DC6",
        ["oracle: version-latest-predicate"] = "F87EDFCED4902599",
        ["oracle: version-order-by-probe"] = "80584CA3F9F93B79",
        ["oracle: version-preceding-probe"] = "3244C0D7EB296810",
        ["oracle: version-updated-record"] = "874BD6C4BB74D188",
        ["oracle: version-where-time"] = "F5B92A72CF6C241D",
        ["oracle: where-and-or-precedence"] = "22B666E634D03D81",
        ["oracle: where-and-range"] = "F2A0A67B62E888C4",
        ["oracle: where-boolean-false"] = "3A7D5E9271D72929",
        ["oracle: where-boolean"] = "6367BD977D41C80E",
        ["oracle: where-datetime-same-offset"] = "E30C345315454C10",
        ["oracle: where-duration-string-compare"] = "A94764D466DE1712",
        ["oracle: where-exists-and-probe"] = "012A2682098B908A",
        ["oracle: where-exists-probe"] = "17FC4BD70AF5038A",
        ["oracle: where-integer-ordinal-distinct"] = "C5150A7B1A8203C9",
        ["oracle: where-integer-vs-real-numerator"] = "7E0BE583566B6937",
        ["oracle: where-not-and-or"] = "24F2704309693EE0",
        ["oracle: where-not-equal-op"] = "5B9C9CB0A89A992D",
        ["oracle: where-not-equals"] = "20B3F45B46D4A287",
        ["oracle: where-not-exists-probe"] = "DC80FC5CCA7F2609",
        ["oracle: where-not-like"] = "E70C20040DBD8369",
        ["oracle: where-numeric-gt"] = "1AFC12ECFE51DC72",
        ["oracle: where-or-without-parens"] = "0AB4E1542C39BD9B",
        ["oracle: where-or"] = "B5F6E4A73F700370",
        ["oracle: where-ordinal-equals"] = "6BE0D3D41BC2AF6F",
        ["oracle: where-real-equals"] = "FAE6CBF58F742E63",
        ["oracle: where-temporal-gt"] = "E6821427BCFC226A",
        ["oracle: where-temporal-range"] = "39865F4611B353D2",
        ["oracle: where-temporal-utc-equivalent"] = "7775214C0C043C8D",
        ["oracle: where-text-equals"] = "6622697250192806",
        ["oracle: where-text-no-match"] = "AFB9C5C9C0F4B765",
        ["scoped: named composition"] = "665D2D72B7842AAB",
        ["scoped: projected optional chains"] = "6387B6397C41BEF4",
        ["scoped: witness under a node"] = "B08FEE84FC846F18",
        ["scoped: witness at the root"] = "437BF896B8D8A57E",
        ["scoped: anonymous class under a node"] = "D41D12CABFF7913B",
        ["scoped: anonymous class at the root"] = "86DDF26FEE8F86BD",
        ["scoped: containment OR"] = "65EC3728F6562575",
        ["scoped: WHERE-local optional chain"] = "DBF39046C014834E",
        ["scoped: NOT EXISTS optional chain"] = "F9544F52F0A2C398",
        ["scoped: correlated AND"] = "338C3317141FB095",
        ["scoped: COUNT"] = "CC68A35B775818CD",
        ["scoped: DISTINCT"] = "B9AF4B37C857A28D",
        ["scoped: all versions"] = "2AA1BECDE8370881",
        ["scoped: versioned object"] = "54C3B9B90DD891A0",
        ["scoped: anonymous version and uid test"] = "ECD49E7E95B42D4A",
        ["unscoped: named composition"] = "1D1C2C38DCBEE6FD",
        ["unscoped: projected optional chains"] = "FF213A2FED699725",
        ["unscoped: witness under a node"] = "6C2B80E781CC52F9",
        ["unscoped: witness at the root"] = "F7AB3C3E68ED5C33",
        ["unscoped: anonymous class under a node"] = "41514269F40F24AE",
        ["unscoped: anonymous class at the root"] = "1D636F6D4A156225",
        ["unscoped: containment OR"] = "7A5878C947BECE71",
        ["unscoped: WHERE-local optional chain"] = "2A478C07AC9E39A0",
        ["unscoped: NOT EXISTS optional chain"] = "51A062868A4C104C",
        ["unscoped: correlated AND"] = "19C2C983AEE755D9",
        ["unscoped: COUNT"] = "5A217BA432926892",
        ["unscoped: DISTINCT"] = "7A69F7FEF1ED0B5D",
        ["unscoped: all versions"] = "BAC05BC4A27546B3",
        ["unscoped: versioned object"] = "D536FB52F2811AC0",
        ["unscoped: anonymous version and uid test"] = "21ABB9728F254D66",
        ["extra: legacy data value"] = "B79A9C33355FE1DE",
        ["extra: legacy distinct data value"] = "95C3D47A152C8738",
        ["extra: legacy composition objects"] = "5C3DC5D73BBF7718",
        ["extra: legacy EHR time"] = "78D1A6B7C9C2EA04",
        ["extra: legacy audit object"] = "60DC2FD8343B4703",
        ["extra: count nodes"] = "95CCFA3D5CA554D0",
        ["extra: exists nodes"] = "08D4C287BBEC80D1",
        ["extra: repeated attribute comparison"] = "539270B90277E4D9",
        ["extra: status row"] = "BD2062C41F68013A",
        ["extra: status version"] = "DAC71E29DFD62663",
    };

    private static IEnumerable<(string Name, string Aql)> Corpus =>
        OracleCorpus.LoadCaptures().Select(c => ("oracle: " + c.Id, Fill(c.Query)))
            .Concat(EhrScopedAqlCases.All.Select(c => ("scoped: " + c.Name, c.Scoped)))
            .Concat(EhrScopedAqlCases.All.Select(c => ("unscoped: " + c.Name, c.Unscoped)))
            .Concat(Extra.Select(c => ("extra: " + c.Key, c.Value)));

    public static TheoryData<string> PinnedNames => [.. Pins.Keys];

    [Theory]
    [MemberData(nameof(PinnedNames))]
    public void GivenAQuerySupportedBeforeObjects_WhenCompiling_ThenItsStatementAndBindingsAreUnchanged(string name) =>
        Digest(Corpus.Single(c => c.Name == name).Aql).ShouldBe(Pins[name]);

    /// <summary>The count over stored numbers cannot refuse a value; only its fallback over the documents reads them.</summary>
    [Fact]
    public void GivenAPopulationCount_WhenCompiling_ThenItsStatementAroundTheFallbackIsUnchanged()
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(
            Parse($"SELECT COUNT(*) {Pair}[{BloodPressure}] WHERE {Item}/value/magnitude >= 140"), new Dictionary<string, object?>(), tenantId: 7, skip: 0, take: 10);
        string fallback = compiled.JsonControl.ShouldNotBeNull().Sql;
        compiled.Sql.ShouldContain(fallback);
        string stored = compiled.Sql.Replace(fallback, "<fallback>", StringComparison.Ordinal).ReplaceLineEndings("\n");

        fallback.ShouldContain("AQL_UNSUPPORTED");
        stored.ShouldNotContain("AQL_UNSUPPORTED");
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(stored)).AsSpan(0, 8)).ShouldBe("4514EFDE6E763EEA");
    }

    private static string Digest(string aql)
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.CompileAt(
            Parse(aql),
            new Dictionary<string, object?> { ["ehrId"] = new Guid(1, 0, 0, new byte[8]), ["uid"] = "uid-1" },
            tenantId: 7,
            skip: 2,
            take: 11,
            jsonOnly: false,
            now: new DateTimeOffset(2025, 4, 3, 2, 1, 0, 123, TimeSpan.FromHours(12)));
        var text = new StringBuilder(compiled.Sql).Append('\n').Append(compiled.IsAggregate);
        foreach (var p in compiled.Parameters)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{p.ParameterName}|{p.SqlDbType}|{p.Size}|{p.Precision}|{p.Scale}|{p.Value}");
        }

        text.AppendJoin('\n', compiled.Columns).AppendJoin('\n', compiled.Projections);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString().ReplaceLineEndings("\n"))).AsSpan(0, 8));
    }

    /// <summary>Stands each corpus placeholder in for a fixed GUID; compilation never looks the ids up.</summary>
    private static string Fill(string text) => Placeholder().Replace(
        text, m => new Guid(SHA256.HashData(Encoding.UTF8.GetBytes(m.Value)).AsSpan(0, 16)).ToString("D"));

    [GeneratedRegex(@"\{\{[^{}]+\}\}")]
    private static partial Regex Placeholder();
}
