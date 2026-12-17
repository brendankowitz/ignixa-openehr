// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// One query shape under an EHR-scoped root, <c>FROM EHR e[ehr_id/value = $ehrId]</c>. Between them the cases reach
/// every row source the compiler emits: named, witnessed and anonymous nodes at the root and under a node, projected
/// and WHERE-local optional chains, OR containment, VERSION and VERSIONED_OBJECT rows, anonymous VERSION subtrees and a
/// COMPOSITION uid test. <c>Serial</c> is false for the shapes that never take the terminal <c>MAXDOP 1</c> hint:
/// an aggregate, DISTINCT, and a VERSION chosen across history.
/// </summary>
internal sealed record EhrScopedAqlCase(
    string Name, string Select, string Contains, string? Where = null, string? OrderBy = null, bool Serial = true)
{
    public const string ScopedRoot = "EHR e[ehr_id/value = $ehrId]";

    /// <summary>The query with its root scoped to <c>$ehrId</c>.</summary>
    public string Scoped => Text(ScopedRoot, Where);

    /// <summary>The same query over every EHR.</summary>
    public string Unscoped => Text("EHR e", Where);

    /// <summary>The same rows chosen by a WHERE test on the EHR id instead of the root predicate.</summary>
    public string FilteredInWhere => Text("EHR e", Where is null ? "e/ehr_id/value = $ehrId" : "e/ehr_id/value = $ehrId AND " + Where);

    public override string ToString() => Name;

    private string Text(string root, string? where) =>
        $"{Select} FROM {root} CONTAINS {Contains}{(where is null ? string.Empty : " WHERE " + where)}{(OrderBy is null ? string.Empty : " ORDER BY " + OrderBy)}";
}

/// <summary>The EHR-scoped query corpus shared by the compiled-shape and the executor regression tests.</summary>
internal static class EhrScopedAqlCases
{
    public const string EventTime = "o/" + EventPath + "/time/value";
    public static readonly string Systolic = "o/" + ItemPath("at0004") + "/value/magnitude";
    public static readonly string Diastolic = "o/" + ItemPath("at0005") + "/value/magnitude";

    private const string Bp = "OBSERVATION o[" + BloodPressure + "]";

    public static IReadOnlyList<EhrScopedAqlCase> All { get; } =
    [
        new("named composition", "SELECT c/name/value", "COMPOSITION c"),
        new("projected optional chains", $"SELECT {EventTime}, {Systolic}", "COMPOSITION c CONTAINS " + Bp, OrderBy: EventTime),
        new("witness under a node", "SELECT c/name/value, o/name/value", "COMPOSITION c CONTAINS SECTION CONTAINS " + Bp),
        new("witness at the root", "SELECT o/name/value", "COMPOSITION CONTAINS " + Bp),
        new("anonymous class under a node", "SELECT c/name/value", "COMPOSITION c CONTAINS OBSERVATION[" + BloodPressure + "]"),
        new(
            "anonymous class at the root",
            "SELECT c/name/value",
            "(COMPOSITION c AND COMPOSITION[" + Ignixa.OpenEhr.DataLayer.TestSupport.OpenEhrTestRm.CompositionArchetypeId + "])"),
        new("containment OR", "SELECT c/name/value", "COMPOSITION c CONTAINS (OBSERVATION[" + BloodPressure + "] OR SECTION)"),
        new("WHERE-local optional chain", "SELECT c/name/value", "COMPOSITION c CONTAINS " + Bp, Systolic + " > 100"),
        new("NOT EXISTS optional chain", "SELECT c/name/value", "COMPOSITION c CONTAINS " + Bp, "NOT EXISTS " + Systolic),
        new("correlated AND", "SELECT c/name/value", "COMPOSITION c CONTAINS " + Bp, Systolic + " > 100 AND " + Diastolic + " > 60"),
        new("COUNT", "SELECT COUNT(*)", "COMPOSITION c CONTAINS " + Bp,         Systolic + " >= 100", Serial: false),
                new("DISTINCT", "SELECT DISTINCT c/name/value", "COMPOSITION c", Serial: false),
                new("all versions", "SELECT v/uid/value, c/name/value", "VERSION v[ALL_VERSIONS] CONTAINS COMPOSITION c", Serial: false),
        new("versioned object", "SELECT o/uid/value, v/uid/value", "VERSIONED_OBJECT o CONTAINS VERSION v CONTAINS COMPOSITION c"),
        new(
            "anonymous version and uid test",
            "SELECT c/name/value",
            "(COMPOSITION c AND VERSION[ALL_VERSIONS] CONTAINS COMPOSITION[uid/value = $uid])",
            Serial: false),
    ];

    /// <summary>Case names, so each case is its own discoverable test.</summary>
    public static TheoryData<string> Names => [.. All.Select(c => c.Name)];

    /// <summary>The cases whose scoped statement ends in the serial hint.</summary>
    public static TheoryData<string> SerialNames => [.. All.Where(c => c.Serial).Select(c => c.Name)];

    /// <summary>The cases whose scoped statement never carries a query hint.</summary>
    public static TheoryData<string> ParallelNames => [.. All.Where(c => !c.Serial).Select(c => c.Name)];

    public static EhrScopedAqlCase Get(string name) => All.Single(c => c.Name == name);
}
