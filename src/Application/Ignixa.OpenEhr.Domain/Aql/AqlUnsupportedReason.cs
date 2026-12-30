// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Domain.Aql;

/// <summary>
/// The kind of construct or value a query was refused for. A closed set that holds nothing from the query or the stored
/// data, so unlike the free-text reason it can be reported to the caller, as one fixed sentence per member.
/// </summary>
public enum AqlUnsupportedReason
{
    /// <summary>The store names no kind; also the kind of a refusal that is a result limit.</summary>
    Unspecified = 0,

    /// <summary>A language feature the store does not support at all.</summary>
    Feature,

    /// <summary>A class expression, containment or version selector in FROM.</summary>
    Containment,

    /// <summary>A predicate in square brackets.</summary>
    Predicate,

    /// <summary>A path, or a variable that no path can start from.</summary>
    Path,

    /// <summary>A path that reaches several values where the store needs one.</summary>
    RepeatedPath,

    /// <summary>An operation on a whole object or structured value.</summary>
    StructuredValue,

    /// <summary>A comparison: its operator, or the types of its operands.</summary>
    Comparison,

    /// <summary>A literal or parameter value, a missing parameter included.</summary>
    Value,

    /// <summary>A LIKE pattern, or what LIKE is applied to.</summary>
    LikePattern,

    /// <summary>A function or its arguments.</summary>
    Function,

    /// <summary>An aggregate function, what it is applied to, or what it is combined with.</summary>
    Aggregate,

    /// <summary>ORDER BY or TOP.</summary>
    Ordering,

    /// <summary>A NOT whose scope over a repeated element is ambiguous.</summary>
    Negation,

    /// <summary>A query with too many parts for the store to evaluate.</summary>
    Complexity,

    /// <summary>A stored value the query reached that cannot be compared, ordered or aggregated exactly.</summary>
    StoredValue,

    /// <summary>A calculated result that is undefined or cannot be returned exactly.</summary>
    Calculation,
}
