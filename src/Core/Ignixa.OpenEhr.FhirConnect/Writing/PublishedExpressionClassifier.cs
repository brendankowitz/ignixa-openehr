// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Expressions;
using Ignixa.FhirPath.Visitors;

namespace Ignixa.OpenEhr.FhirConnect.Writing;

/// <summary>Classifies one published syntax-tree node by visitor dispatch; it holds no state and does not descend.</summary>
internal sealed class PublishedExpressionClassifier : IFhirPathExpressionVisitor<object?, PublishedExpressionKind>
{
    public static readonly PublishedExpressionClassifier Instance = new();

    private PublishedExpressionClassifier()
    {
    }

    public static PublishedExpressionKind Classify(Expression expression) => expression.AcceptVisitor(Instance, null);

    public PublishedExpressionKind VisitScope(ScopeExpression expression, object? context) => PublishedExpressionKind.Scope;

    public PublishedExpressionKind VisitBinary(BinaryExpression expression, object? context) => PublishedExpressionKind.Binary;

    public PublishedExpressionKind VisitUnary(UnaryExpression expression, object? context) => PublishedExpressionKind.Unary;

    public PublishedExpressionKind VisitFunctionCall(FunctionCallExpression expression, object? context) => PublishedExpressionKind.FunctionCall;

    public PublishedExpressionKind VisitChild(ChildExpression expression, object? context) => PublishedExpressionKind.Child;

    public PublishedExpressionKind VisitConstant(ConstantExpression expression, object? context) => PublishedExpressionKind.Constant;

    public PublishedExpressionKind VisitIdentifier(IdentifierExpression expression, object? context) => PublishedExpressionKind.Identifier;

    public PublishedExpressionKind VisitVariable(VariableRefExpression expression, object? context) => PublishedExpressionKind.Variable;

    public PublishedExpressionKind VisitIndexer(IndexerExpression expression, object? context) => PublishedExpressionKind.Indexer;

    public PublishedExpressionKind VisitParenthesized(ParenthesizedExpression expression, object? context) => PublishedExpressionKind.Parenthesized;

    public PublishedExpressionKind VisitQuantity(QuantityExpression expression, object? context) => PublishedExpressionKind.Quantity;

    public PublishedExpressionKind VisitEmpty(EmptyExpression expression, object? context) => PublishedExpressionKind.Empty;

    public PublishedExpressionKind VisitPropertyAccess(PropertyAccessExpression expression, object? context) => PublishedExpressionKind.PropertyAccess;

        public PublishedExpressionKind VisitInstanceSelector(InstanceSelectorExpression expression, object? context) => PublishedExpressionKind.InstanceSelector;
}
