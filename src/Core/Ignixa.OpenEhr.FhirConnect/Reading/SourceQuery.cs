// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;
using System.Runtime.CompilerServices;
using Ignixa.FhirPath.Expressions;
using Ignixa.OpenEhr.FhirConnect.Writing;
using IgnixaFhirPathParser = Ignixa.FhirPath.Parser.FhirPathParser;

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// A mapping's FHIRPath read, compiled once into the bounded source dialect:
/// <list type="bullet">
/// <item>navigation by element name, and a leading <c>$resource</c> or <c>$fhirRoot</c> (bound as actual focuses);</item>
/// <item>the schema casts <c>ofType</c>, <c>as</c> and <c>is</c>, whose type is normalized to its R4 name, so openFHIR's HAPI
/// class names (<c>as(DateTimeType)</c>, <c>as(DateTime)</c>, <c>ofType(FHIR.Quantity)</c>) select R4 types;</item>
/// <item><c>first()</c>, <c>exists()</c> and <c>empty()</c>;</item>
/// <item><c>where</c> whose criterion is navigation from <c>$this</c>, literals, casts, <c>=</c>, <c>!=</c>, <c>and</c> and <c>or</c>;</item>
/// <item><c>resolve()</c> on the path itself (not in a criterion), which the source resolves locally (see <see cref="FhirSource.Resolve"/>).</item>
/// </list>
/// Everything else (indexers, other functions, operators, environment variables, recursion such as <c>descendants()</c>)
/// is refused: the expression never runs. Supplied values are never part of an expression.
/// </summary>
internal sealed class SourceQuery
{
    private const string ResourceVariable = "fcResource";
    private const string FhirRootVariable = "fcFhirRoot";
    private const string ParseRefusal = "does not parse as FHIRPath";

    private SourceQuery(string text, IReadOnlyList<Expression?> segments, int nodeCount) => (Text, Segments, NodeCount) = (text, segments, nodeCount);

    /// <summary>Gets the expression as the mapping wrote it.</summary>
    public string Text { get; }

    /// <summary>Gets the bound on nodes visited when schema-checking an absent input.</summary>
    internal int NodeCount { get; }

    /// <summary>
    /// Gets the expression split at each <c>resolve()</c>: each segment runs on the targets the previous one's results
    /// resolve to. A null segment selects its input itself (the expression ends with, or starts at, <c>resolve()</c>).
    /// </summary>
    internal IReadOnlyList<Expression?> Segments { get; }

    /// <summary>The names <see cref="Segments"/> bind the FHIR Connect variables under.</summary>
    internal static (string Resource, string FhirRoot) VariableNames => (ResourceVariable, FhirRootVariable);

    /// <summary>Compiles <paramref name="text"/>, or returns a fixed reason (never quoting the expression) why it is outside the dialect.</summary>
    public static bool TryCompile(string text, [NotNullWhen(true)] out SourceQuery? query, [NotNullWhen(false)] out string? problem) =>
        TryCompile(text, RuntimeHelpers.TryEnsureSufficientExecutionStack, out query, out problem);

    internal static bool TryCompile(
        string text, Func<bool> hasSufficientStack, [NotNullWhen(true)] out SourceQuery? query, [NotNullWhen(false)] out string? problem)
    {
        query = null;
        problem = text.Length > SourceLimits.MaxExpressionLength
            ? $"is longer than {SourceLimits.MaxExpressionLength} characters, or has more structure than {SourceLimits.MaxExpressionNodes} steps can need"
            : Precheck(text);
        if (problem is not null)
        {
            return false;
        }

        if (!TryBindVariable(text, out var body, out problem))
        {
            return false;
        }

        // The parser reads decimal literals with the current culture (see CultureNeutral).
        if (CultureNeutral.Run(() => hasSufficientStack()
            && new IgnixaFhirPathParser(preserveTrivia: false).TryParse(body, out var tree, out _) ? tree : null) is not { } parsed)
        {
            problem = ParseRefusal;
            return false;
        }

        var lowering = new Lowering(body.StartsWith('%', StringComparison.Ordinal));
        if (lowering.Lower(parsed, inWhere: false) is not { } lowered)
        {
            problem = lowering.Problem!;
            return false;
        }

        var segments = Split(lowered);
        if (segments.Skip(1).Any(AggregatesAfterResolve))
        {
            // Each segment after a resolve() runs on one resolved resource at a time, so first(), exists(), empty() and
            // is() would answer per resource, not for the resolved collection. Refused until that is supported.
            problem = "applies first(), exists(), empty() or is() to the result of resolve(), which is not supported";
            return false;
        }

        query = new SourceQuery(text, segments, lowering.NodeCount);
        return true;
    }

    /// <summary>
    /// Checks an expression that has no actual focus, using the declared types of the absent elements and the
    /// variables. A member without a verifiable declaration is reported, including navigation below an absent
    /// resource of unknown concrete type.
    /// </summary>
    public void CheckAbsent(string? resource, string? fhirRoot, IReadOnlyList<string>? focus, Action<Expression> unknown)
    {
        for (var i = 0; i < Segments.Count; i++)
        {
            Infer(Segments[i], resource, fhirRoot, i == 0 ? focus : null, unknown);
        }
    }

    internal static IReadOnlyList<string>? Infer(Expression? expression, string? resource, string? fhirRoot, IReadOnlyList<string>? input, Action<Expression> unknown) =>
        new SchemaWalk(resource, fhirRoot, unknown).Walk(expression, input);

    // Whether a step of the segment's own path (not a where criterion) is a function over the whole focus collection.
    private static bool AggregatesAfterResolve(Expression? segment)
    {
        for (var step = segment; step is not null; step = Focus(step))
        {
            if (step is FunctionCallExpression { FunctionName: "first" or "exists" or "empty" or "is" } and not ChildExpression)
            {
                return true;
            }
        }

        return false;
    }

    // Splits the path (the chain of foci, bottom first) at each resolve(). The step after a resolve() starts from the
    // resolved target, its implicit focus ($that).
    private static List<Expression?> Split(Expression expression)
    {
        switch (expression)
        {
            case FunctionCallExpression { FunctionName: "resolve", Focus: { } resolved } when expression is not ChildExpression:
                var before = Split(resolved);
                before.Add(null);
                return before;
            case ChildExpression or FunctionCallExpression { Focus: not null } and not BinaryExpression and not IndexerExpression and not UnaryExpression:
            case PropertyAccessExpression { Focus: not null }:
                var segments = Split(Focus(expression)!);
                var focus = segments[^1] ?? new ScopeExpression("that", expression.Location);
                segments[^1] = Rebuild(expression, focus);
                return segments;
            default:
                return [expression];
        }
    }

    private static Expression? Focus(Expression expression) => expression switch
    {
        FunctionCallExpression call => call.Focus,
        PropertyAccessExpression property => property.Focus,
        _ => null,
    };

    private static Expression Rebuild(Expression expression, Expression focus) => expression switch
    {
        _ when ReferenceEquals(Focus(expression), focus) => expression,
        ChildExpression child => new ChildExpression(focus, child.ChildName, child.Location),
        PropertyAccessExpression property => new PropertyAccessExpression(focus, property.PropertyName, property.Location),
        FunctionCallExpression call => new FunctionCallExpression(focus, call.FunctionName, call.Arguments, call.Location),
        _ => expression,
    };

    // Scans the text as the parser tokenizes it, before parsing (the parser recurses on nesting and on chained
    // operators). Only single-quoted strings with \ escapes are text; a comment, a delimited identifier (`…`) or a double
    // quote would make the scan and the parser disagree about what is text, so each is refused. Square and curly brackets
    // are outside the dialect. Parentheses have a separate nesting cap from the punctuation and AST budgets.
    private static string? Precheck(string text)
    {
        int depth = 0, punctuation = 0;
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var character = text[i];
            if (quoted)
            {
                i += character == '\\' ? 1 : 0;
                quoted = character != '\'';
                continue;
            }

            if (character == '/' && i + 1 < text.Length && text[i + 1] is '/' or '*')
            {
                return "has a comment, which the read dialect does not allow";
            }

            if (character is '`' or '"')
            {
                return "has a delimited identifier or a double quote, which the read dialect does not allow";
            }

            if (character is '[' or ']')
            {
                return "uses an indexer or an operator outside the supported where criteria";
            }

            if (character is '{' or '}')
            {
                return "uses a brace, which the read dialect does not allow";
            }

            quoted = character == '\'';
            if (character == '(' && ++depth > SourceLimits.MaxExpressionNesting)
            {
                return $"has more than {SourceLimits.MaxExpressionNesting} levels of parenthesis nesting";
            }

            if (character == ')' && --depth < 0)
            {
                return ParseRefusal;
            }

            punctuation += char.IsAsciiLetterOrDigit(character) || char.IsWhiteSpace(character) || character == '_' ? 0 : 1;
            if (punctuation > 4 * SourceLimits.MaxExpressionNodes)
            {
                return $"is longer than {SourceLimits.MaxExpressionLength} characters, or has more structure than {SourceLimits.MaxExpressionNodes} steps can need";
            }
        }

        return quoted ? "has a string that is not closed" : depth != 0 ? ParseRefusal : null;
    }

    // FHIR Connect writes $resource and $fhirRoot, which FHIRPath has no syntax for; only a leading one is bound.
    private static bool TryBindVariable(string text, out string body, [NotNullWhen(false)] out string? problem)
    {
        body = text;
        problem = null;
        if (text.StartsWith('%', StringComparison.Ordinal))
        {
            problem = "uses a FHIRPath environment variable; only $resource and $fhirRoot are bound";
            return false;
        }

        if (!text.StartsWith('$', StringComparison.Ordinal))
        {
            return true;
        }

        var end = 1;
        while (end < text.Length && char.IsAsciiLetterOrDigit(text[end]))
        {
            end++;
        }

        var variable = text[1..end] switch
        {
            "resource" => ResourceVariable,
            "fhirRoot" => FhirRootVariable,
            _ => null,
        };
        if (variable is null)
        {
            problem = "starts with a variable other than $resource and $fhirRoot";
            return false;
        }

        body = "%" + variable + text[end..];
        return true;
    }

    // Infers the R4 definitions each step of a lowered read can select (a type name, or a backbone path such as
    // Observation.component). Null means there is no type information; an empty set means a preceding member
    // was already reported, so its suffix does not cause a cascade of issues.
    private sealed class SchemaWalk(string? resource, string? fhirRoot, Action<Expression> unknown)
    {
        public IReadOnlyList<string>? Walk(Expression? expression, IReadOnlyList<string>? input)
        {
            switch (expression)
            {
                case null:
                case ScopeExpression:
                    return input;
                case VariableRefExpression { Name: ResourceVariable }:
                    return One(resource);
                case VariableRefExpression { Name: FhirRootVariable }:
                    return One(fhirRoot);
                case ChildExpression child:
                    return Children(Walk(child.Focus, input), child.ChildName, () => unknown(child));
                case PropertyAccessExpression property:
                    return Children(Walk(property.Focus, input), property.PropertyName, () => unknown(property));
                case BinaryExpression binary:
                    Walk(binary.Left, input);
                    Walk(binary.Right, input);
                    return null;
                case ParenthesizedExpression parenthesized:
                    return Walk(parenthesized.InnerExpression, input);
                case FunctionCallExpression call:
                    var focus = Walk(call.Focus, input);
                    switch (call.FunctionName)
                    {
                        case "ofType" or "as" when call.Arguments is [IdentifierExpression { Name: var type }]:
                            // A cast to a resource base type does not establish a concrete type for its children.
                            return type is "Resource" or "DomainResource" ? focus : [type];
                        case "where" when call.Arguments.Count == 1:
                            Walk(call.Arguments[0], focus);
                            return focus;
                        case "first":
                            return focus;
                        default:
                            return null;
                    }

                default:
                    return null;
            }
        }

        private static IReadOnlyList<string>? One(string? definition) => definition is null ? null : [definition];
    }

    internal static IReadOnlyList<string> Children(IReadOnlyList<string>? definitions, string name, Action unknown)
    {
        if (definitions is null || definitions.Any(type => type is "Resource" or "DomainResource"))
        {
            unknown();
            return [];
        }

        HashSet<string> selected = new(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            selected.UnionWith(ChildTypes(definition, name));
        }

        if (definitions.Count != 0 && selected.Count == 0)
        {
            unknown();
        }

        return [.. selected];
    }

    internal static IReadOnlyList<string> ChildTypes(string definition, string name) =>
        R4Schema.Element(definition, name) is { } field ? [.. field.Types.Select(type => R4Schema.ChildDefinitionPath(definition, field, type))]
        : R4Schema.ElementForJsonKey(definition, name) is var (wire, type) ? [R4Schema.ChildDefinitionPath(definition, wire, type)] : [];

    // Checks the dialect and rebuilds the expression with normalized cast types. Expressions are immutable, so an
    // unchanged subtree is reused.
    private sealed class Lowering(bool boundVariable)
    {
        public int NodeCount { get; private set; }

        public string? Problem { get; private set; }

        public Expression? Lower(Expression? expression, bool inWhere)
        {
            if (expression is null)
            {
                return Fail("has an empty step");
            }

            if (++NodeCount > SourceLimits.MaxExpressionNodes)
            {
                return Fail($"has more than {SourceLimits.MaxExpressionNodes} steps");
            }

            switch (expression)
            {
                case ChildExpression child:
                    return LowerFocus(child.Focus, inWhere, focus => new ChildExpression(focus, child.ChildName, child.Location), child);
                case PropertyAccessExpression property:
                    return property.Focus is null ? expression
                        : LowerFocus(property.Focus, inWhere, focus => new PropertyAccessExpression(focus, property.PropertyName, property.Location), property);
                case ScopeExpression { ScopeName: "that" }:
                    return expression;
                case ScopeExpression { ScopeName: "this" } when inWhere:
                    return expression;
                case VariableRefExpression { Name: ResourceVariable or FhirRootVariable } when boundVariable && !inWhere:
                    // The parser only produces it from the leading variable bound above; nothing can follow into it.
                    return expression;
                case BinaryExpression binary when inWhere && binary.FunctionName is "binary.=" or "binary.!=" or "binary.and" or "binary.or":
                    return Lower(binary.Left, inWhere) is { } left && Lower(binary.Right, inWhere) is { } right
                        ? (ReferenceEquals(left, binary.Left) && ReferenceEquals(right, binary.Right) ? binary : new BinaryExpression(binary.Operator, left, right, binary.Location))
                        : null;
                case ConstantExpression { Value: string or bool or int or long or decimal } when inWhere:
                    return expression;
                case ParenthesizedExpression parenthesized when inWhere:
                    return Lower(parenthesized.InnerExpression, inWhere) is { } inner
                        ? (ReferenceEquals(inner, parenthesized.InnerExpression) ? parenthesized : new ParenthesizedExpression(inner, parenthesized.Location))
                        : null;
                case IndexerExpression or BinaryExpression or UnaryExpression:
                    return Fail("uses an indexer or an operator outside the supported where criteria");
                case FunctionCallExpression call:
                    return LowerCall(call, inWhere);
                default:
                    return Fail("uses a construct outside the supported FHIRPath read dialect");
            }
        }

        private Expression? LowerCall(FunctionCallExpression call, bool inWhere)
        {
            switch (call.FunctionName)
            {
                case "ofType" or "as" or "is" when call.Arguments.Count == 1:
                    if (CastType(call.Arguments[0]) is not { } type)
                    {
                        return Fail("casts to a name that is not an R4 type");
                    }

                    return LowerFocus(call.Focus, inWhere, focus => new FunctionCallExpression(focus, call.FunctionName, [new IdentifierExpression(type, call.Arguments[0].Location)], call.Location), null);
                case "where" when call.Arguments.Count == 1:
                    return Lower(call.Focus, inWhere) is { } whereFocus && Lower(call.Arguments[0], inWhere: true) is { } criterion
                        ? new FunctionCallExpression(whereFocus, call.FunctionName, [criterion], call.Location)
                        : null;
                case "first" or "exists" or "empty" when call.Arguments.Count == 0:
                    return LowerFocus(call.Focus, inWhere, focus => new FunctionCallExpression(focus, call.FunctionName, [], call.Location), call);
                case "resolve" when call.Arguments.Count == 0 && !inWhere:
                    return LowerFocus(call.Focus, inWhere, focus => new FunctionCallExpression(focus, call.FunctionName, [], call.Location), call);
                case "resolve":
                    return Fail("resolves a reference inside a where criterion");
                default:
                    return Fail("calls a function outside the supported FHIRPath read dialect");
            }
        }

        private Expression? LowerFocus(Expression? focus, bool inWhere, Func<Expression, Expression> rebuild, Expression? unchanged)
        {
            if (Lower(focus, inWhere) is not { } lowered)
            {
                return null;
            }

            return unchanged is not null && ReferenceEquals(lowered, focus) ? unchanged : rebuild(lowered);
        }

        private static string? CastType(Expression argument) => argument switch
        {
            IdentifierExpression identifier => R4Schema.CastTypeName(identifier.Name),
            PropertyAccessExpression { Focus: null } property => R4Schema.CastTypeName(property.PropertyName),
            _ => null,
        };

        private Expression? Fail(string problem)
        {
            Problem ??= problem;
            return null;
        }
    }
}
