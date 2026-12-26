// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Frozen;
using System.Runtime.CompilerServices;
using Ignixa.FhirPath.Expressions;
using Ignixa.FhirPath.Parser;
using Ignixa.FhirPath.Visitors;
using Ignixa.OpenEhr.FhirConnect.Reading;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>
/// Traces where a refused write target lies through the published syntax tree, to decide whether its owner must be
/// withheld. The context is the provenance of the path's receiver; every node returns the provenance of what it selects.
/// </summary>
/// <remarks>
/// It never decides whether a path is accepted. Only navigation, and the calls that select among their focus, carry a
/// provenance forward; everything else, a node kind this visitor does not know included, is unproven. Each node on the
/// navigation chain is visited once, and arguments are not visited, because they do not move the target. Stateless.
/// </remarks>
internal sealed class RefusedTargetVisitor : IFhirPathExpressionVisitor<TargetProvenance, TargetProvenance>
{
    /// <summary>The most characters a refused path may have to be tokenized for its provenance: tokenizing reads all of it.</summary>
    public const int MaxLength = 4096;

    /// <summary>The most significant tokens a refused path may have to be parsed for its provenance.</summary>
    public const int MaxTokens = 512;

    /// <summary>
    /// The most brackets a refused path may have open at once to be parsed for its provenance: the published parser
    /// recurses through its whole operator grammar for each. The derived tier-0 estimate is about 314 KiB
    /// (260 KiB for flat input plus 18 KiB per level); see the README for the measurement scope.
    /// </summary>
    public const int MaxOpenBrackets = 3;

    public static readonly RefusedTargetVisitor Instance = new();

    // The concrete kinds of 0.6.108. A kind outside them, a subclass of one included, may not mean what its base means.
    private static readonly FrozenSet<Type> KnownKinds = new[]
    {
        typeof(ScopeExpression), typeof(PropertyAccessExpression), typeof(ChildExpression), typeof(FunctionCallExpression),
        typeof(IndexerExpression), typeof(ParenthesizedExpression), typeof(VariableRefExpression), typeof(BinaryExpression),
        typeof(UnaryExpression), typeof(ConstantExpression), typeof(TemporalConstantExpression), typeof(IdentifierExpression),
        typeof(QuantityExpression), typeof(EmptyExpression), typeof(InstanceSelectorExpression),
    }.ToFrozenSet();

    private RefusedTargetVisitor()
    {
    }

    /// <summary>Returns whether the refused <paramref name="path"/> provably addresses ordinary content from <paramref name="receiver"/>.</summary>
    public static bool IsOrdinary(string path, TargetProvenance receiver) =>
        IsOrdinary(path, receiver, RuntimeHelpers.TryEnsureSufficientExecutionStack);

    internal static bool IsOrdinary(string path, TargetProvenance receiver, Func<bool> hasSufficientStack)
    {
        if (receiver.Kind == TargetProvenanceKind.Unproven)
        {
            return false;
        }

        // An empty path addresses the receiver itself and has no tree.
        return (path.Length == 0 ? receiver : CultureNeutral.Run(() => Trace(path, receiver, hasSufficientStack))).Kind == TargetProvenanceKind.Ordinary;
    }

    /// <summary>Returns the provenance of what <paramref name="expression"/> selects from <paramref name="receiver"/>.</summary>
    public static TargetProvenance Trace(Expression expression, TargetProvenance receiver) =>
        KnownKinds.Contains(expression.GetType()) ? expression.AcceptVisitor(Instance, receiver) : default;

    public TargetProvenance VisitScope(ScopeExpression expression, TargetProvenance context) => expression.ScopeName is "this" or "that" ? context : default;

    public TargetProvenance VisitPropertyAccess(PropertyAccessExpression expression, TargetProvenance context) =>
        (expression.Focus is { } focus ? Trace(focus, context) : context).Step(expression.PropertyName);

    public TargetProvenance VisitChild(ChildExpression expression, TargetProvenance context) =>
        expression.Focus is { } focus ? Trace(focus, context).Step(expression.ChildName) : default;

    // These select among the occurrences of their focus; any other call may return something else entirely.
    public TargetProvenance VisitFunctionCall(FunctionCallExpression expression, TargetProvenance context) =>
        expression is { FunctionName: "where" or "ofType" or "as", Focus: { } focus, Arguments.Count: 1 } ? Trace(focus, context) : default;

    public TargetProvenance VisitIndexer(IndexerExpression expression, TargetProvenance context) => Trace(expression.Collection, context);

    public TargetProvenance VisitParenthesized(ParenthesizedExpression expression, TargetProvenance context) => Trace(expression.InnerExpression, context);

    // A variable's value comes from an evaluation context, not from the receiver.
    public TargetProvenance VisitVariable(VariableRefExpression expression, TargetProvenance context) => default;

    // Computed values, literals and type names address no position.
    public TargetProvenance VisitBinary(BinaryExpression expression, TargetProvenance context) => default;

    public TargetProvenance VisitUnary(UnaryExpression expression, TargetProvenance context) => default;

    public TargetProvenance VisitConstant(ConstantExpression expression, TargetProvenance context) => default;

    public TargetProvenance VisitIdentifier(IdentifierExpression expression, TargetProvenance context) => default;

    public TargetProvenance VisitQuantity(QuantityExpression expression, TargetProvenance context) => default;

    public TargetProvenance VisitEmpty(EmptyExpression expression, TargetProvenance context) => default;

    public TargetProvenance VisitInstanceSelector(InstanceSelectorExpression expression, TargetProvenance context) => default;

    private static TargetProvenance Trace(string path, TargetProvenance receiver, Func<bool> hasSufficientStack) =>
        IsBounded(path) && hasSufficientStack() && PublishedFhirPathParser.TryParseExpression(path) is { } expression
            ? Trace(expression, receiver)
            : default;

    // Counts the published tokens only, before the recursive parser runs; a text they refuse is not parsed either.
    private static bool IsBounded(string path)
    {
        if (path.Length > MaxLength)
        {
            return false;
        }

        var tokens = PublishedFhirPathParser.SignificantTokenizer()(path);
        if (!tokens.HasValue)
        {
            return false;
        }

        var (count, open) = (0, 0);
        foreach (var token in tokens.Value)
        {
            open += token.Kind switch
            {
                FhirPathTokenKind.LeftParen or FhirPathTokenKind.LeftBracket or FhirPathTokenKind.LeftBrace => 1,
                FhirPathTokenKind.RightParen or FhirPathTokenKind.RightBracket or FhirPathTokenKind.RightBrace => -1,
                _ => 0,
            };

            // The parser never reads past an unmatched closing bracket, so it must not buy later depth.
            if (++count > MaxTokens || open > MaxOpenBrackets || open < 0)
            {
                return false;
            }
        }

        return true;
    }
}
