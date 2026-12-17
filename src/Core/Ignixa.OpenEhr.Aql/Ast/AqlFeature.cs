// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A syntactic construct a query uses, as reported by <see cref="AqlQuery.Features"/>. Each value names one
/// construct so a translator can allow-list exactly what it executes; a query without a construct never reports it.
/// </summary>
public enum AqlFeature
{
    /// <summary><c>SELECT DISTINCT</c>.</summary>
    SelectDistinct,

    /// <summary>A column with <c>AS alias</c>.</summary>
    ColumnAlias,

    /// <summary>A column that is an identified path or bare variable.</summary>
    PathColumn,

    /// <summary><c>COUNT(*)</c>.</summary>
    CountStar,

    /// <summary><c>COUNT(path)</c> without DISTINCT, including <c>COUNT(e)</c> on an EHR variable.</summary>
    CountPath,

    /// <summary><c>COUNT(DISTINCT path)</c>.</summary>
    CountDistinct,

    /// <summary><c>MIN(path)</c>.</summary>
    Min,

    /// <summary><c>MAX(path)</c>.</summary>
    Max,

    /// <summary>A class with <c>CONTAINS</c>.</summary>
    Contains,

    /// <summary><c>AND</c> between contained classes.</summary>
    ContainmentAnd,

    /// <summary><c>OR</c> between contained classes.</summary>
    ContainmentOr,

    /// <summary>A FROM class archetype id or parameter predicate, such as <c>COMPOSITION c[openEHR-EHR-COMPOSITION.x.v1]</c>.</summary>
    ArchetypePredicate,

    /// <summary>An EHR <c>[ehr_id/value=...]</c> predicate, written or bound implicitly.</summary>
    EhrIdPredicate,

    /// <summary><c>AND</c> in WHERE.</summary>
    WhereAnd,

    /// <summary><c>OR</c> in WHERE.</summary>
    WhereOr,

    /// <summary><c>NOT</c> in WHERE.</summary>
    WhereNot,

    /// <summary><c>EXISTS path</c>.</summary>
    Exists,

    /// <summary>A path compared with a literal or parameter (<see cref="AqlComparison"/>).</summary>
    Comparison,

    /// <summary>A path compared with another path (<see cref="AqlComparison"/>).</summary>
    PathComparison,

    /// <summary><c>LIKE</c>.</summary>
    Like,

    /// <summary><c>MATCHES {value, ...}</c> of literals and parameters only (<see cref="AqlMatches"/>).</summary>
    MatchesValues,

    /// <summary><c>ORDER BY</c>.</summary>
    OrderBy,

    /// <summary><c>LIMIT</c>.</summary>
    Limit,

    /// <summary><c>OFFSET</c>.</summary>
    Offset,

    /// <summary>
    /// The EHR id path exactly: an EHR variable with no predicate followed by <c>/ehr_id/value</c>. Any other path on
    /// an EHR variable is <see cref="EhrMetadataPath"/>.
    /// </summary>
    EhrIdPath,

    /// <summary><c>SUM(path)</c>.</summary>
    Sum,

    /// <summary><c>AVG(path)</c>.</summary>
    Avg,

    /// <summary>LENGTH, CONTAINS, POSITION, SUBSTRING, CONCAT, or CONCAT_WS anywhere.</summary>
    StringFunction,

    /// <summary>ABS, MOD, CEIL, FLOOR, or ROUND anywhere.</summary>
    NumericFunction,

    /// <summary>CURRENT_DATE, CURRENT_TIME, CURRENT_DATE_TIME, NOW, or CURRENT_TIMEZONE anywhere.</summary>
    TemporalFunction,

    /// <summary>TERMINOLOGY() anywhere.</summary>
    TerminologyFunction,

    /// <summary>A column that is a function call.</summary>
    FunctionColumn,

    /// <summary>A comparison with a function call on either side (<see cref="AqlFunctionComparison"/>).</summary>
    FunctionComparison,

    /// <summary>A column that is a literal, including NULL.</summary>
    LiteralColumn,

    /// <summary>The NULL literal anywhere, including predicates and function arguments.</summary>
    NullLiteral,

    /// <summary><c>SELECT TOP n</c>, with or without a direction.</summary>
    Top,

    /// <summary><c>MATCHES {uri}</c> (<see cref="AqlMatchesUri"/>).</summary>
    MatchesUri,

    /// <summary><c>MATCHES</c> with a TERMINOLOGY() call (<see cref="AqlMatchesTerminology"/>).</summary>
    MatchesTerminology,

    /// <summary>A standard predicate on a non-VERSION FROM class, such as <c>COMPOSITION c[uid/value=$uid]</c>.</summary>
    ClassPredicate,

    /// <summary>A standard predicate on a VERSION class, such as <c>VERSION v[commit_audit/time_committed/value &gt; $t]</c>.</summary>
    VersionPredicate,

    /// <summary>A <c>VERSION</c> class in FROM.</summary>
    Version,

    /// <summary>A <c>VERSIONED_OBJECT</c> class in FROM.</summary>
    VersionedObject,

    /// <summary><c>VERSION v[LATEST_VERSION]</c>.</summary>
    LatestVersion,

    /// <summary><c>VERSION v[ALL_VERSIONS]</c>.</summary>
    AllVersions,

    /// <summary>
    /// A path on an EHR variable other than <see cref="EhrIdPath"/>, such as <c>e/time_created/value</c>, a bare
    /// <c>e</c> column, or a path through a predicate on <c>e</c>. A bare EHR variable directly in COUNT is not one.
    /// </summary>
    EhrMetadataPath,
}
