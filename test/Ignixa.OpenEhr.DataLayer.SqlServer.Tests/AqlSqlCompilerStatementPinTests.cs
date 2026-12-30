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
        ["oracle: agg-magnitude-count-min-max"] = "1EE2FE69B09AF75C",
        ["oracle: agg-magnitude-one-ehr"] = "D25AD2D976A30CE5",
        ["oracle: agg-magnitude-real-range"] = "B6383C67FA303A78",
        ["oracle: agg-magnitude-sum-filtered"] = "7FB6C53127DC0846",
        ["oracle: agg-min-text-probe"] = "074797D19EC11122",
        ["oracle: agg-ordinal-all"] = "34886E92206B68A8",
        ["oracle: agg-over-no-rows"] = "A0538010AB14C499",
        ["oracle: agg-proportion"] = "E2AAF620C208B710",
        ["oracle: comp-composer-distinct"] = "E3A8C0704A401BC1",
        ["oracle: comp-composer-object"] = "91229BB231E96166",
        ["oracle: comp-context-object"] = "30FC6D55F0616DE3",
        ["oracle: comp-count-distinct-name"] = "2BFF3C86BD513F8E",
        ["oracle: comp-count-star"] = "F741FEBAE69060BE",
        ["oracle: comp-count"] = "92365B61D75E3952",
        ["oracle: comp-distinct-composer-prefix-page"] = "62AEF8EC9CE63272",
        ["oracle: comp-distinct-name-template"] = "2D8995449A8146DA",
        ["oracle: comp-distinct-names"] = "C34893FF9E6192AD",
        ["oracle: comp-distinct-start-desc"] = "646B33DAEECB9FB5",
        ["oracle: comp-end-time-null"] = "FD43FA37DC85F210",
        ["oracle: comp-feeder-audit-null"] = "58EC5C85A5D6E2D8",
        ["oracle: comp-header"] = "1020D571932FFB3F",
        ["oracle: comp-metadata-codes-distinct"] = "21F1DAB47C4F687B",
        ["oracle: comp-metadata-mixed-predicate"] = "8192374B50E07C67",
        ["oracle: comp-min-max-ordinal-exclusion"] = "2FF83EE8ED2A5681",
        ["oracle: comp-name-max-probe"] = "35640313B89C3554",
        ["oracle: comp-names-start"] = "396FCF271A2267DD",
        ["oracle: comp-start-time-min-max"] = "13FD782A02225195",
        ["oracle: comp-template-where"] = "E7D94CFDECA54669",
        ["oracle: comp-temporal-aggregate-for-composer"] = "264737C3715939E9",
        ["oracle: comp-uid-for-ehr"] = "B7B207B81BB88A15",
        ["oracle: comp-uid-old-version"] = "8E401E3BD08001A3",
        ["oracle: comp-uid-where"] = "A3382D171A5AE29C",
        ["oracle: contains-action"] = "6DBABEC3F4C824F0",
        ["oracle: contains-admin"] = "6D54593866556C2C",
        ["oracle: contains-and-empty"] = "7562C580AA0C54C8",
        ["oracle: contains-ehr-and-or"] = "0F0C1B4A5F475793",
        ["oracle: contains-ehr-and"] = "8EB6ABB3139E030C",
        ["oracle: contains-ehr-versioned-object-probe"] = "A9A710891B36107B",
        ["oracle: contains-eval"] = "3A35C1BCD6501C52",
        ["oracle: contains-instruction"] = "058A63527533B650",
        ["oracle: contains-nested-where"] = "A666478C8C61B196",
        ["oracle: contains-obs"] = "F4BD0751E5A1A0F4",
        ["oracle: contains-observation-times"] = "5F82A3FB6C584194",
        ["oracle: contains-or-nested-and"] = "C43C9D9D871408B2",
        ["oracle: contains-or"] = "44B760356A633A00",
        ["oracle: contains-section-empty"] = "8A124244E1E29A19",
        ["oracle: contains-versioned-object-probe"] = "F1A13987930F1C08",
        ["oracle: ehr-count"] = "6345FDDF8FE0A954",
        ["oracle: ehr-empty-subject"] = "889BDF841B3425C9",
        ["oracle: ehr-id-not-equal-count"] = "08DAB035AF5E5525",
        ["oracle: ehr-observation-ehr-count"] = "E994EB5FC7CF482E",
        ["oracle: ehr-order-by-unselected"] = "C1D712A32B7E2AF4",
        ["oracle: ehr-predicate-by-id"] = "E86AB86EE67E42C4",
        ["oracle: ehr-status-distinct-scalars"] = "C6FED3983C187269",
        ["oracle: ehr-status-fields"] = "95F4AE37201CFCB0",
        ["oracle: ehr-status-not-matches-count"] = "C9BDFD7DE48FB3F7",
        ["oracle: ehr-status-scalar-filter"] = "8BDCD545FF790473",
        ["oracle: ehr-status-subject-matches"] = "F737E7E84D2F5BAA",
        ["oracle: ehr-subjects"] = "7262AA0196E49666",
        ["oracle: ehr-system-id"] = "9FDEF2089AE3C308",
        ["oracle: ehr-time-created-order"] = "E22509D2665210F8",
        ["oracle: ehr-where-id"] = "922060C1E6E398DD",
        ["oracle: eval-count-distinct-ehrs-by-units"] = "EB4423488A8ECD57",
        ["oracle: fn-abs"] = "1DCD06FCE1B542B3",
        ["oracle: fn-ceil-floor"] = "7A8528C5551C3E3C",
        ["oracle: fn-concat"] = "A19355C004F09138",
        ["oracle: fn-contains"] = "B1F42A5D76088489",
        ["oracle: fn-current-date-time-where"] = "15961173DA59D464",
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
        ["oracle: like-multi-wildcard"] = "72883A91BCE5F237",
        ["oracle: like-name-suffix-and-not"] = "FFB4168110752F7D",
        ["oracle: like-not-template-count-probe"] = "EC1F17CF56E8DE30",
        ["oracle: like-observation-text-not"] = "13A4B65CBA0808C1",
        ["oracle: like-on-element-text"] = "8C45C1501996EC9C",
        ["oracle: like-percent-literal"] = "FF8D921C9731E057",
        ["oracle: like-single-char"] = "635E0FBA50D825F0",
        ["oracle: like-template-pattern-probe"] = "CEC572BAAC0EE3C8",
        ["oracle: limit-desc"] = "4E162A47378DB78B",
        ["oracle: limit-distinct"] = "E02EE7599729166F",
        ["oracle: limit-multi-order"] = "5EBCDE03F644F873",
        ["oracle: limit-offset-beyond"] = "9D51A5C45E77C791",
        ["oracle: limit-offset"] = "9D51A5C45E77C791",
        ["oracle: limit-page-1"] = "FC40522BB2262F02",
        ["oracle: limit-page-3"] = "FC40522BB2262F02",
        ["oracle: limit-page-last"] = "FC40522BB2262F02",
        ["oracle: limit-subjects"] = "395DE124CC7CA59D",
        ["oracle: matches-integers"] = "D3DD0C8123BA1BBD",
        ["oracle: matches-not-template"] = "213FC4F542F0F5E5",
        ["oracle: matches-not"] = "62A14F3AF6F07C5A",
        ["oracle: matches-reals"] = "0D7D7AED5633BD1B",
        ["oracle: matches-strings"] = "E0EBBBD5CDCB5855",
        ["oracle: matches-template-ids"] = "704D6AD4A81BF8AF",
        ["oracle: order-magnitude-desc-limit"] = "F6010AFB6C1C3F1D",
        ["oracle: order-magnitude-desc-offset"] = "B334C478E27B7420",
        ["oracle: order-template-desc-name-asc"] = "CC960B8444A166D7",
        ["oracle: select-date-literals"] = "3D1E6F5968651B16",
        ["oracle: select-dv-duration-object"] = "1DD607959CE5C798",
        ["oracle: select-dv-ordinal-object"] = "59B00EBEA2B426CF",
        ["oracle: select-dv-proportion-object"] = "352313F55D96E397",
        ["oracle: select-dv-quantity-object"] = "F20F8C9FB716DCC0",
        ["oracle: select-literal-alias"] = "662B024A29BFF94A",
        ["oracle: select-literals-limit"] = "D1D0E5342F86FD10",
        ["oracle: select-negative-literals"] = "3C0A4EF2A34761D3",
        ["oracle: select-null-literals"] = "1E7F6BEF3B412FCF",
        ["oracle: select-null-only"] = "3FCA5E82F52E563E",
        ["oracle: select-typed-literals-with-path"] = "71C2A0406F502A1B",
        ["oracle: top-backward-magnitude-probe"] = "E015F86DB251CFD4",
        ["oracle: top-backward-probe"] = "B346CA52A5F088B2",
        ["oracle: top-forward-desc-probe"] = "4E162A47378DB78B",
        ["oracle: top-probe"] = "9D51A5C45E77C791",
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
        ["oracle: version-latest-predicate"] = "662EA882A8604CCE",
        ["oracle: version-order-by-probe"] = "0D6237FADF92837D",
        ["oracle: version-preceding-probe"] = "3244C0D7EB296810",
        ["oracle: version-updated-record"] = "874BD6C4BB74D188",
        ["oracle: version-where-time"] = "B5B5889310CBDB23",
        ["oracle: where-and-or-precedence"] = "CE51890A7BA13F0A",
        ["oracle: where-and-range"] = "BC47D3EC2A51028E",
        ["oracle: where-boolean-false"] = "3A7D5E9271D72929",
        ["oracle: where-boolean"] = "6367BD977D41C80E",
        ["oracle: where-datetime-same-offset"] = "0019D75B8B300F96",
        ["oracle: where-duration-string-compare"] = "E0C9BD1A372E9E35",
        ["oracle: where-exists-and-probe"] = "508E9AC98561DD3B",
        ["oracle: where-exists-probe"] = "17FC4BD70AF5038A",
        ["oracle: where-integer-ordinal-distinct"] = "26D40AB47E9C4A57",
        ["oracle: where-integer-vs-real-numerator"] = "084E2B1E3C64763C",
        ["oracle: where-not-and-or"] = "6FD657CA0AB2AA91",
        ["oracle: where-not-equal-op"] = "5B9C9CB0A89A992D",
        ["oracle: where-not-equals"] = "AFD6422EF5AFF88F",
        ["oracle: where-not-exists-probe"] = "DC80FC5CCA7F2609",
        ["oracle: where-not-like"] = "E70C20040DBD8369",
        ["oracle: where-numeric-gt"] = "65427BF6B4B5A7A0",
        ["oracle: where-or-without-parens"] = "0AB4E1542C39BD9B",
        ["oracle: where-or"] = "08F505C238D7EE33",
        ["oracle: where-ordinal-equals"] = "3398377CB6E3B0B3",
        ["oracle: where-real-equals"] = "5EEC3C21FAD40A6A",
        ["oracle: where-temporal-gt"] = "B3BB2185B770F6D5",
        ["oracle: where-temporal-range"] = "A5B16B68C25F3C14",
        ["oracle: where-temporal-utc-equivalent"] = "AEB30E5624485355",
        ["oracle: where-text-equals"] = "4C599F0CAD12FC3E",
        ["oracle: where-text-no-match"] = "D245123BA20ACB9A",
        ["scoped: named composition"] = "665D2D72B7842AAB",
        ["scoped: projected optional chains"] = "BA0BA55E7060A2F2",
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
        ["unscoped: projected optional chains"] = "6001CC1FB9274582",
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
        ["extra: legacy EHR time"] = "69B6A733A331DC83",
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
