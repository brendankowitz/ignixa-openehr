// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.Aql.Ast;

/// <summary>
/// A built-in function call such as <c>LENGTH(c/name/value)</c> or <c>TERMINOLOGY('expand', 'hl7.org/fhir/4.0', $url)</c>.
/// Arguments are literals (including <c>NULL</c>), parameters, identified paths, or nested calls, and their number
/// fits the function's arity; <c>TERMINOLOGY</c> takes exactly three strings or parameters. Aggregates are
/// <see cref="AqlAggregate"/>, never a call, and cannot be an argument.
/// </summary>
public sealed class AqlFunctionCall : AqlOperand, IAqlColumnExpression
{
    private static readonly FrozenDictionary<string, AqlFunction> ByName =
        Enum.GetValues<AqlFunction>().ToFrozenDictionary(NameOf, StringComparer.OrdinalIgnoreCase);

    public AqlFunctionCall(AqlFunction function, ImmutableArray<AqlOperand> arguments, AqlPosition position)
        : base(position)
    {
        AqlSyntax.ThrowIfUndefined(function, nameof(function));
        if (arguments.IsDefault)
        {
            throw new ArgumentException("Arguments must be initialized; use an empty array for none.", nameof(arguments));
        }

        if (arguments.Any(argument => argument is not (AqlLiteral or AqlParameter or AqlIdentifiedPath or AqlFunctionCall)))
        {
            throw new ArgumentException("A function argument is a literal, parameter, identified path, or function call.", nameof(arguments));
        }

        if (DescribeArityMismatch(function, arguments.Length) is { } mismatch)
        {
            throw new ArgumentException(mismatch, nameof(arguments));
        }

        if (function == AqlFunction.Terminology && arguments.Any(argument => argument is not (AqlStringLiteral or AqlParameter)))
        {
            throw new ArgumentException("TERMINOLOGY arguments are strings or parameters.", nameof(arguments));
        }

        Function = function;
        Arguments = arguments;
    }

    public AqlFunction Function { get; }

    public ImmutableArray<AqlOperand> Arguments { get; }

    /// <summary>The function's AQL name, upper case with underscores, such as <c>CURRENT_DATE_TIME</c>.</summary>
    public static string NameOf(AqlFunction function) => function switch
    {
        AqlFunction.Length => "LENGTH",
        AqlFunction.Contains => "CONTAINS",
        AqlFunction.Position => "POSITION",
        AqlFunction.Substring => "SUBSTRING",
        AqlFunction.Concat => "CONCAT",
        AqlFunction.ConcatWs => "CONCAT_WS",
        AqlFunction.Abs => "ABS",
        AqlFunction.Mod => "MOD",
        AqlFunction.Ceil => "CEIL",
        AqlFunction.Floor => "FLOOR",
        AqlFunction.Round => "ROUND",
        AqlFunction.CurrentDate => "CURRENT_DATE",
        AqlFunction.CurrentTime => "CURRENT_TIME",
        AqlFunction.CurrentDateTime => "CURRENT_DATE_TIME",
        AqlFunction.Now => "NOW",
        AqlFunction.CurrentTimezone => "CURRENT_TIMEZONE",
        AqlFunction.Terminology => "TERMINOLOGY",
        _ => throw new ArgumentOutOfRangeException(nameof(function), function, "Undefined function."),
    };

    /// <summary>Resolves a built-in function name case-insensitively; aggregates and unknown names are not found.</summary>
    internal static bool TryParseName(string name, out AqlFunction function) => ByName.TryGetValue(name, out function);

    /// <summary>The arity error for <paramref name="count"/> arguments, or <see langword="null"/> when it fits.</summary>
    internal static string? DescribeArityMismatch(AqlFunction function, int count)
    {
        (int minimum, int? maximum) = function switch
        {
            AqlFunction.Length or AqlFunction.Abs or AqlFunction.Ceil or AqlFunction.Floor => (1, 1),
            AqlFunction.Contains or AqlFunction.Position or AqlFunction.Mod => (2, 2),
            AqlFunction.Substring => (2, 3),
            AqlFunction.Concat => (1, (int?)null),
            AqlFunction.ConcatWs => (2, null),
            AqlFunction.Round => (1, 2),
            AqlFunction.Terminology => (3, 3),
            _ => (0, 0),
        };
        if (count >= minimum && (maximum is null || count <= maximum))
        {
            return null;
        }

        string expected = maximum is null ? $"at least {minimum}" : minimum == maximum ? $"{minimum}" : $"{minimum} to {maximum}";
        return $"{NameOf(function)} takes {expected} argument(s), found {count}.";
    }

    public override TOutput Accept<TContext, TOutput>(IAqlExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitFunctionCall(this, context);

    public override string ToString() => NameOf(Function) + "(" + string.Join(", ", Arguments) + ")";
}
