// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.FhirPath.Expressions;
using Ignixa.FhirPath.Visitors;

namespace Ignixa.OpenEhr.FhirConnect.Tests.Writing;

/// <summary>A node kind the published parser does not produce, which dispatches as an ordinary-looking element.</summary>
internal sealed class UnknownExpression : Expression
{
    public override TOutput AcceptVisitor<TContext, TOutput>(IFhirPathExpressionVisitor<TContext, TOutput> visitor, TContext context) =>
        visitor.VisitPropertyAccess(new PropertyAccessExpression(null, "code"), context);
}
