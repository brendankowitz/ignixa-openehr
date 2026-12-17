// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using Ignixa.OpenEhr.Aql.Ast;

namespace Ignixa.OpenEhr.Aql.Parsing;

/// <summary>
/// Checks a syntactically valid query: FROM variables are unique (case-insensitive), explicit SELECT aliases are
/// unique (case-sensitive), every identified path uses a
/// FROM variable, and EHR appears only as the FROM root. Collects every issue rather than stopping at the first.
/// Recursion follows the AST, whose depth the parser bounds.
/// </summary>
internal sealed class AqlSemantics
{
    private readonly HashSet<string> _variables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    private readonly ImmutableArray<AqlIssue>.Builder _issues = ImmutableArray.CreateBuilder<AqlIssue>();

    private AqlSemantics()
    {
    }

    public static ImmutableArray<AqlIssue> Check(AqlQuery query)
    {
        AqlSemantics semantics = new AqlSemantics();
        semantics.Define(query.From, isRoot: true);
        HashSet<string> aliases = new HashSet<string>(StringComparer.Ordinal);
        foreach (AqlColumn column in query.Select.Columns)
        {
            semantics.Use(column.Expression switch
            {
                AqlAggregate aggregate => aggregate.Argument,
                IAqlColumnExpression expression => expression as AqlOperand,
            });
            if (column.Alias is not null && !aliases.Add(column.Alias))
            {
                semantics._issues.Add(new AqlIssue(AqlIssueKind.Semantic, $"Alias '{column.Alias}' is defined more than once in SELECT.", column.AliasPosition));
            }
        }

        if (query.Where is not null)
        {
            semantics.Use(query.Where);
        }

        foreach (AqlOrderBy item in query.OrderBy)
        {
            semantics.Use(item.Path);
        }

        return semantics._issues.ToImmutable();
    }

    private void Define(AqlContainment containment, bool isRoot)
    {
        if (containment is not AqlClassExpression type)
        {
            ImmutableArray<AqlContainment> operands = containment is AqlContainmentAnd and
                ? and.Operands
                : ((AqlContainmentOr)containment).Operands;
            foreach (AqlContainment operand in operands)
            {
                Define(operand, isRoot: false);
            }

            return;
        }

        if (!isRoot && type.RmType == "EHR")
        {
            _issues.Add(new AqlIssue(AqlIssueKind.Unsupported, "EHR is supported only as the FROM root.", type.Position, "EHR below FROM root"));
        }

        if (type.Variable is not null && !_variables.Add(type.Variable))
        {
            _issues.Add(new AqlIssue(AqlIssueKind.Semantic, $"Variable '{type.Variable}' is defined more than once.", type.Position));
        }

        if (type.Contains is not null)
        {
            Define(type.Contains, isRoot: false);
        }
    }

    private void Use(AqlCondition condition)
    {
        switch (condition)
        {
            case AqlAnd and:
                foreach (AqlCondition operand in and.Operands)
                {
                    Use(operand);
                }

                break;
            case AqlOr or:
                foreach (AqlCondition operand in or.Operands)
                {
                    Use(operand);
                }

                break;
            case AqlNot not:
                Use(not.Operand);
                break;
            case AqlExists exists:
                Use(exists.Path);
                break;
            case AqlComparison comparison:
                Use(comparison.Left);
                Use(comparison.Right as AqlIdentifiedPath);
                break;
            case AqlFunctionComparison comparison:
                Use(comparison.Left);
                Use(comparison.Right);
                break;
            case AqlLike like:
                Use(like.Left);
                break;
            case AqlMatches matches:
                Use(matches.Left);
                break;
            case AqlMatchesUri matches:
                Use(matches.Left);
                break;
            case AqlMatchesTerminology matches:
                Use(matches.Left);
                foreach (AqlOperand value in matches.Values)
                {
                    Use(value);
                }

                break;
        }
    }

    /// <summary>Checks a path operand, or every path among a function call's arguments in source order.</summary>
    private void Use(AqlOperand? operand)
    {
        switch (operand)
        {
            case AqlIdentifiedPath path:
                Use(path);
                break;
            case AqlFunctionCall call:
                foreach (AqlOperand argument in call.Arguments)
                {
                    Use(argument);
                }

                break;
        }
    }

    private void Use(AqlIdentifiedPath? path)
    {
        if (path is not null && !_variables.Contains(path.Variable))
        {
            _issues.Add(new AqlIssue(AqlIssueKind.Semantic, $"Variable '{path.Variable}' is not defined in FROM.", path.Position));
        }
    }
}
