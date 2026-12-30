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
/// types no longer compares with a DV_DATE_TIME as text (F246). Without that one test, their earlier digests still matched.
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
        ["oracle: agg-avg-duration-probe"] = "4E22A65F64A971B2",
        ["oracle: agg-avg-sum-quantity"] = "5FC55B4FEB512D22",
        ["oracle: agg-count-distinct-magnitude"] = "825D99A5F729871D",
        ["oracle: agg-count-version"] = "803C5ED5D15B8FCB",
        ["oracle: agg-magnitude-count-min-max"] = "9882BAF4D616DD99",
        ["oracle: agg-magnitude-one-ehr"] = "13E5D4CCF54596E7",
        ["oracle: agg-magnitude-real-range"] = "3C291D0D87524F59",
        ["oracle: agg-magnitude-sum-filtered"] = "7FB6C53127DC0846",
        ["oracle: agg-min-text-probe"] = "590A7D6B4AF19123",
        ["oracle: agg-ordinal-all"] = "64C44722591E5803",
        ["oracle: agg-over-no-rows"] = "EBEFB9A3EEECC832",
        ["oracle: agg-proportion"] = "C2B13EF398A995CC",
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
        ["oracle: comp-min-max-ordinal-exclusion"] = "383C0EF9AA57B217",
        ["oracle: comp-name-max-probe"] = "76FC46FBFFBBEC0B",
        ["oracle: comp-names-start"] = "0A29BEA2652AAE56",
        ["oracle: comp-start-time-min-max"] = "109E38229CAF8FB6",
        ["oracle: comp-template-where"] = "7A6648059F0BE63F",
        ["oracle: comp-temporal-aggregate-for-composer"] = "02337F0D396024F6",
        ["oracle: comp-uid-for-ehr"] = "B7B207B81BB88A15",
        ["oracle: comp-uid-old-version"] = "8E401E3BD08001A3",
        ["oracle: comp-uid-where"] = "A3382D171A5AE29C",
        ["oracle: contains-action"] = "47DB0B958BFBDCD8",
        ["oracle: contains-admin"] = "67E5626C647B2657",
        ["oracle: contains-and-empty"] = "7562C580AA0C54C8",
        ["oracle: contains-ehr-and-or"] = "0F0C1B4A5F475793",
        ["oracle: contains-ehr-and"] = "34BD944DAC4AF4A8",
        ["oracle: contains-ehr-versioned-object-probe"] = "A9A710891B36107B",
        ["oracle: contains-eval"] = "A86E701CBC9AA3F0",
        ["oracle: contains-instruction"] = "84882DBC585C9BC7",
        ["oracle: contains-nested-where"] = "A666478C8C61B196",
        ["oracle: contains-obs"] = "6E0B357E93AE247C",
        ["oracle: contains-observation-times"] = "18EA8EEC2B5947B4",
        ["oracle: contains-or-nested-and"] = "C43C9D9D871408B2",
        ["oracle: contains-or"] = "FD71B4144497224C",
        ["oracle: contains-section-empty"] = "8A124244E1E29A19",
        ["oracle: contains-versioned-object-probe"] = "F1A13987930F1C08",
        ["oracle: ehr-count"] = "6345FDDF8FE0A954",
        ["oracle: ehr-empty-subject"] = "889BDF841B3425C9",
        ["oracle: ehr-id-not-equal-count"] = "08DAB035AF5E5525",
        ["oracle: ehr-observation-ehr-count"] = "E994EB5FC7CF482E",
        ["oracle: ehr-order-by-unselected"] = "7C3198795069957D",
        ["oracle: ehr-predicate-by-id"] = "E86AB86EE67E42C4",
        ["oracle: ehr-status-distinct-scalars"] = "C6FED3983C187269",
        ["oracle: ehr-status-fields"] = "95F4AE37201CFCB0",
        ["oracle: ehr-status-not-matches-count"] = "C9BDFD7DE48FB3F7",
        ["oracle: ehr-status-scalar-filter"] = "605E529E2AE38A8B",
        ["oracle: ehr-status-subject-matches"] = "B1900CDC81DEC272",
        ["oracle: ehr-subjects"] = "27776598A071BFBD",
        ["oracle: ehr-system-id"] = "9FDEF2089AE3C308",
        ["oracle: ehr-time-created-order"] = "EE530C2F29CAFABE",
        ["oracle: ehr-where-id"] = "922060C1E6E398DD",
        ["oracle: eval-count-distinct-ehrs-by-units"] = "EB4423488A8ECD57",
        ["oracle: fn-abs"] = "1DCD06FCE1B542B3",
        ["oracle: fn-ceil-floor"] = "7A8528C5551C3E3C",
        ["oracle: fn-concat"] = "A19355C004F09138",
        ["oracle: fn-contains"] = "B1F42A5D76088489",
        ["oracle: fn-current-date-time-where"] = "C342FC6895571B3F",
        ["oracle: fn-current-date-time"] = "7D6F302275915488",
        ["oracle: fn-current-date"] = "7F6E89AC9A5A4BBE",
        ["oracle: fn-current-time-timezone"] = "3DFF49387E0C60FE",
        ["oracle: fn-length-where"] = "D8C7BC5BC89A1D53",
        ["oracle: fn-length"] = "CC623315D28B792D",
        ["oracle: fn-mod-where"] = "C6984410D69EDE5F",
        ["oracle: fn-position"] = "405FD325215CE132",
        ["oracle: fn-round"] = "380354771997052C",
        ["oracle: fn-substring"] = "27C138268AB9AFC1",
        ["oracle: like-case"] = "33C0006FBA07DB88",
        ["oracle: like-exact"] = "B851C6AA998DD2E1",
        ["oracle: like-multi-wildcard"] = "D8377EC1D0C8B426",
        ["oracle: like-name-suffix-and-not"] = "0ECA8AA0E1A3F8E7",
        ["oracle: like-not-template-count-probe"] = "EC1F17CF56E8DE30",
        ["oracle: like-observation-text-not"] = "C2D52386279C8FB7",
        ["oracle: like-on-element-text"] = "A8C15EEA2A9787A0",
        ["oracle: like-percent-literal"] = "FF8D921C9731E057",
        ["oracle: like-single-char"] = "3754B961FEAEFE9E",
        ["oracle: like-template-pattern-probe"] = "325D6C66EE6A2159",
        ["oracle: limit-desc"] = "F1743282DDE303B8",
        ["oracle: limit-distinct"] = "26F2B49E0F2395AD",
        ["oracle: limit-multi-order"] = "5A48B175BDA71444",
        ["oracle: limit-offset-beyond"] = "7E9D334827FF2A3F",
        ["oracle: limit-offset"] = "7E9D334827FF2A3F",
        ["oracle: limit-page-1"] = "7BF97382AF96116A",
        ["oracle: limit-page-3"] = "7BF97382AF96116A",
        ["oracle: limit-page-last"] = "7BF97382AF96116A",
        ["oracle: limit-subjects"] = "AE824B64D19AE3E4",
        ["oracle: matches-integers"] = "C712E1EC7DF95C83",
        ["oracle: matches-not-template"] = "4C3CA76485B962F7",
        ["oracle: matches-not"] = "12413903A906B114",
        ["oracle: matches-reals"] = "08BA9EBD48E8A439",
        ["oracle: matches-strings"] = "5CB3C66B8858BF41",
        ["oracle: matches-template-ids"] = "704D6AD4A81BF8AF",
        ["oracle: order-magnitude-desc-limit"] = "817209C8AACE48EE",
        ["oracle: order-magnitude-desc-offset"] = "F06ECCDB04054304",
        ["oracle: order-template-desc-name-asc"] = "B84CACC5F069F740",
        ["oracle: select-date-literals"] = "3D1E6F5968651B16",
        ["oracle: select-dv-duration-object"] = "1DD607959CE5C798",
        ["oracle: select-dv-ordinal-object"] = "6BA56BCE5919A650",
        ["oracle: select-dv-proportion-object"] = "A9C4EEEE551F7B87",
        ["oracle: select-dv-quantity-object"] = "751F021D06B42316",
        ["oracle: select-literal-alias"] = "0CFCA8ECBCFC532C",
        ["oracle: select-literals-limit"] = "D1D0E5342F86FD10",
        ["oracle: select-negative-literals"] = "3C0A4EF2A34761D3",
        ["oracle: select-null-literals"] = "89C7A796D1B4F90D",
        ["oracle: select-null-only"] = "3FCA5E82F52E563E",
        ["oracle: select-typed-literals-with-path"] = "938B22CC1FED7458",
        ["oracle: top-backward-magnitude-probe"] = "55CF646E1ED6D27E",
        ["oracle: top-backward-probe"] = "B2E155100887A7E8",
        ["oracle: top-forward-desc-probe"] = "F1743282DDE303B8",
        ["oracle: top-probe"] = "7E9D334827FF2A3F",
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
        ["oracle: version-latest-predicate"] = "647F86CD8BDB4B16",
        ["oracle: version-order-by-probe"] = "9836D82A2E1519CA",
        ["oracle: version-preceding-probe"] = "3244C0D7EB296810",
        ["oracle: version-updated-record"] = "874BD6C4BB74D188",
        ["oracle: version-where-time"] = "9535F5136BA35274",
        ["oracle: where-and-or-precedence"] = "16CE7E1C9FFC3A6A",
        ["oracle: where-and-range"] = "BC47D3EC2A51028E",
        ["oracle: where-boolean-false"] = "3A7D5E9271D72929",
        ["oracle: where-boolean"] = "6367BD977D41C80E",
        ["oracle: where-datetime-same-offset"] = "93CA5E3520DC97CC",
        ["oracle: where-duration-string-compare"] = "10A0E77373979502",
        ["oracle: where-exists-and-probe"] = "508E9AC98561DD3B",
        ["oracle: where-exists-probe"] = "17FC4BD70AF5038A",
        ["oracle: where-integer-ordinal-distinct"] = "5B003962D0259A22",
        ["oracle: where-integer-vs-real-numerator"] = "084E2B1E3C64763C",
        ["oracle: where-not-and-or"] = "DDD45921665DC159",
        ["oracle: where-not-equal-op"] = "5B9C9CB0A89A992D",
        ["oracle: where-not-equals"] = "E8858812C53D7D8E",
        ["oracle: where-not-exists-probe"] = "DC80FC5CCA7F2609",
        ["oracle: where-not-like"] = "E70C20040DBD8369",
        ["oracle: where-numeric-gt"] = "FD5BF4CA5EFF25F6",
        ["oracle: where-or-without-parens"] = "0AB4E1542C39BD9B",
        ["oracle: where-or"] = "3F5A29A82EF06238",
        ["oracle: where-ordinal-equals"] = "3398377CB6E3B0B3",
        ["oracle: where-real-equals"] = "5EEC3C21FAD40A6A",
        ["oracle: where-temporal-gt"] = "084BB443F8BFAA3E",
        ["oracle: where-temporal-range"] = "559B148AD49CFD63",
        ["oracle: where-temporal-utc-equivalent"] = "480D38E6409AD114",
        ["oracle: where-text-equals"] = "154B0B40A75DAC03",
        ["oracle: where-text-no-match"] = "2682067F00E1CCCD",
        ["scoped: named composition"] = "665D2D72B7842AAB",
        ["scoped: projected optional chains"] = "A4A01412063187D4",
        ["scoped: witness under a node"] = "B08FEE84FC846F18",
        ["scoped: witness at the root"] = "437BF896B8D8A57E",
        ["scoped: anonymous class under a node"] = "D41D12CABFF7913B",
        ["scoped: anonymous class at the root"] = "86DDF26FEE8F86BD",
        ["scoped: containment OR"] = "65EC3728F6562575",
        ["scoped: WHERE-local optional chain"] = "7E7AF95C38583D56",
        ["scoped: NOT EXISTS optional chain"] = "F9544F52F0A2C398",
        ["scoped: correlated AND"] = "9665361C94DC1E7F",
        ["scoped: COUNT"] = "288658F3D888ED0E",
        ["scoped: DISTINCT"] = "B9AF4B37C857A28D",
        ["scoped: all versions"] = "2AA1BECDE8370881",
        ["scoped: versioned object"] = "54C3B9B90DD891A0",
        ["scoped: anonymous version and uid test"] = "ECD49E7E95B42D4A",
        ["unscoped: named composition"] = "1D1C2C38DCBEE6FD",
        ["unscoped: projected optional chains"] = "C812831144406847",
        ["unscoped: witness under a node"] = "6C2B80E781CC52F9",
        ["unscoped: witness at the root"] = "F7AB3C3E68ED5C33",
        ["unscoped: anonymous class under a node"] = "41514269F40F24AE",
        ["unscoped: anonymous class at the root"] = "1D636F6D4A156225",
        ["unscoped: containment OR"] = "7A5878C947BECE71",
        ["unscoped: WHERE-local optional chain"] = "5F8A14DA82352B9A",
        ["unscoped: NOT EXISTS optional chain"] = "51A062868A4C104C",
        ["unscoped: correlated AND"] = "BBC2498A4610D767",
        ["unscoped: COUNT"] = "D0209F481FDB91F7",
        ["unscoped: DISTINCT"] = "7A69F7FEF1ED0B5D",
        ["unscoped: all versions"] = "BAC05BC4A27546B3",
        ["unscoped: versioned object"] = "D536FB52F2811AC0",
        ["unscoped: anonymous version and uid test"] = "21ABB9728F254D66",
        ["extra: legacy data value"] = "B79A9C33355FE1DE",
        ["extra: legacy distinct data value"] = "95C3D47A152C8738",
        ["extra: legacy composition objects"] = "5C3DC5D73BBF7718",
        ["extra: legacy EHR time"] = "38364150201FFFE5",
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
