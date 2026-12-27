// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The decision for one corpus capture: what is asserted and why. The table of these in <see cref="OracleCases"/> is the
/// test's explicit accounting; nothing about a capture is inferred at run time.
/// </summary>
internal sealed record OracleCase
{
    private OracleCase(string id, OracleDisposition disposition, string reason)
    {
        Id = id;
        Disposition = disposition;
        Reason = reason;
    }

    /// <summary>Gets the capture id (the corpus file name without <c>.json</c>).</summary>
    public string Id { get; }

    /// <summary>Gets what the test asserts.</summary>
    public OracleDisposition Disposition { get; }

    /// <summary>Gets why the disposition is not a plain comparison; empty for a plain comparison.</summary>
    public string Reason { get; }

    /// <summary>
    /// Gets the query to run on Ignixa when it differs from the capture's (a <em>derived</em> case); null runs the capture's
    /// query. A derived case is for a shared result that the capture reaches through a feature Ignixa does not support (for
    /// example, exponent notation in a literal). The derived query must select the same data, and the test also
    /// asserts that the capture's own query is NotSupported, so the derivation cannot outlive the gap.
    /// </summary>
    public string? IgnixaAql { get; private init; }

    /// <summary>Gets the capture columns that the Ignixa query selects, in order; null means all of them.</summary>
    public IReadOnlyList<int>? CaptureColumns { get; private init; }

    /// <summary>
    /// Gets the Ignixa column names to require, for a query that aliases columns; null does not compare names (EHRbase's
    /// <c>#n</c> naming for unaliased columns is not a shared contract).
    /// </summary>
    public IReadOnlyList<string>? ColumnNames { get; private init; }

    /// <summary>
    /// Gets the result columns (after <see cref="CaptureColumns"/>) that EHRbase and Ignixa both render as date-times, but
    /// possibly in different offsets; they are compared as instants. Null compares none as instants.
    /// </summary>
    public IReadOnlyList<int>? InstantColumns { get; private init; }

    /// <summary>
    /// Gets the columns that determine row order for an ordered query (after <see cref="CaptureColumns"/>); rows sharing
    /// them may appear in either order, since neither engine defines a tie order. Null means all columns, that is, a fully
    /// determined order.
    /// </summary>
    public IReadOnlyList<int>? OrderKeyColumns { get; private init; }

    /// <summary>Gets the rows Ignixa is expected to return, as a JSON array of arrays, for <see cref="OracleDisposition.KnownDifference"/>.</summary>
    public string? ExpectedIgnixaRowsJson { get; private init; }

    /// <summary>
    /// Gets the <c>_type</c> members EHRbase omits from the object in the first column, for a
    /// <see cref="OracleDisposition.KnownDifference"/> that is nothing else: the path of each owning object (property names
    /// and array indexes separated by <c>/</c>) and the type Ignixa states. Ignixa must return the capture's rows with
    /// exactly these members added.
    /// </summary>
    public IReadOnlyList<(string Path, string Type)> OmittedTypes { get; private init; } = [];

    /// <summary>
    /// Gets the phrases of which the NotSupported reason must contain at least one, for
    /// <see cref="OracleDisposition.IgnixaNotSupported"/>. A query with two independent gaps lists both phrases, because which
    /// one the compiler reports first is not part of the contract.
    /// </summary>
    public IReadOnlyList<string> UnsupportedFragments { get; private init; } = [];

    /// <summary>
    /// Gets the phrase EHRbase's HTTP 400 message must contain, for <see cref="OracleDisposition.OracleRefused"/>; null does
    /// not check the message. It pins which category of refusal the capture is, so a refresh that changes the error is noticed.
    /// </summary>
    public string? ErrorFragment { get; private init; }

    /// <summary>A capture whose rows Ignixa must reproduce.</summary>
    public static OracleCase Compare(
        string id, int[]? orderKeys = null, int[]? instants = null, string[]? columnNames = null) =>
        new(id, OracleDisposition.Compare, string.Empty)
        {
            OrderKeyColumns = orderKeys,
            InstantColumns = instants,
            ColumnNames = columnNames,
        };

    /// <summary>A shared result that Ignixa reaches through <paramref name="ignixaAql"/>; see <see cref="IgnixaAql"/>.</summary>
    public static OracleCase Derived(
        string id, string reason, string ignixaAql, int[]? captureColumns = null, int[]? instants = null) =>
        new(id, OracleDisposition.Compare, reason)
        {
            IgnixaAql = ignixaAql,
            CaptureColumns = captureColumns,
            InstantColumns = instants,
        };

    /// <summary>A shared feature on which Ignixa deliberately returns <paramref name="ignixaRowsJson"/> instead of the capture's rows.</summary>
    public static OracleCase KnownDifference(string id, string reason, string ignixaRowsJson) =>
        new(id, OracleDisposition.KnownDifference, reason) { ExpectedIgnixaRowsJson = ignixaRowsJson };

    /// <summary>A capture Ignixa reproduces except for the <c>_type</c> members EHRbase omits; see <see cref="OmittedTypes"/>.</summary>
    public static OracleCase KnownOmittedTypes(string id, string reason, params (string Path, string Type)[] omitted) =>
        new(id, OracleDisposition.KnownDifference, reason) { OmittedTypes = omitted };

    /// <summary>A query Ignixa does not support, with the key phrase(s) of its refusal; see <see cref="UnsupportedFragments"/>.</summary>
    public static OracleCase NotSupported(string id, string reason, params string[] fragments) =>
        new(id, OracleDisposition.IgnixaNotSupported, reason) { UnsupportedFragments = fragments };

    /// <summary>An EHRbase error probe: the capture is not a result. <paramref name="errorFragment"/> categorizes the error.</summary>
    public static OracleCase Refused(string id, string reason, string? errorFragment = null) =>
        new(id, OracleDisposition.OracleRefused, reason) { ErrorFragment = errorFragment };

    /// <inheritdoc/>
    public override string ToString() => Id;
}
