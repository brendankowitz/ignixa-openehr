// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Ignixa.OpenEhr.Aql.Ast;
using static Ignixa.OpenEhr.DataLayer.SqlServer.Tests.AqlTestData;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Every comparison operator has its own SQL symbol, and a value that is no operator is refused rather than lowered
/// as another one. The AST constructors reject an undefined operator, so the fabricated value reaches the symbol
/// switch only through reflection; nothing here connects to a database.
/// </summary>
public sealed class AqlSqlCompilerOperatorTests
{
    private const string FromC = " FROM COMPOSITION c";

    [Theory]
    [InlineData(AqlComparisonOperator.Equal, "=")]
    [InlineData(AqlComparisonOperator.NotEqual, "<>")]
    [InlineData(AqlComparisonOperator.GreaterThan, ">")]
    [InlineData(AqlComparisonOperator.GreaterThanOrEqual, ">=")]
    [InlineData(AqlComparisonOperator.LessThan, "<")]
    [InlineData(AqlComparisonOperator.LessThanOrEqual, "<=")]
    public void GivenAKnownOperator_WhenLookingUpItsSymbol_ThenItIsTheSqlSymbol(AqlComparisonOperator op, string symbol)
    {
        Symbol(op).ShouldBe(symbol);
    }

    [Theory]
    [InlineData("SELECT c/name/value" + FromC + " WHERE c/name/value <= 'a'")]
    [InlineData("SELECT c/name/value" + FromC + " WHERE LENGTH(c/name/value) <= 3")]
    public void GivenALessThanOrEqualComparison_WhenCompiling_ThenItLowersToTheSqlSymbol(string statement)
    {
        CompiledAqlQuery compiled = AqlSqlCompiler.Compile(Parse(statement), new Dictionary<string, object?>(), tenantId: 1, skip: 0, take: 100);

        compiled.Sql.ShouldContain(" <= ");
    }

    [Theory]
    [InlineData(99)]
    [InlineData(-1)]
    public void GivenAValueThatIsNoComparisonOperator_WhenLookingUpItsSymbol_ThenItIsRefusedWithAFixedMessage(int value)
    {
        AqlNotSupportedException error = Should.Throw<AqlNotSupportedException>(() => Symbol((AqlComparisonOperator)value));

        error.Message.ShouldBe("The comparison operator is not supported.");
        error.Feature.ShouldBeNull();
    }

    private static string Symbol(AqlComparisonOperator op)
    {
        MethodInfo symbol = typeof(AqlSqlCompiler).GetMethod("Symbol", BindingFlags.NonPublic | BindingFlags.Static)!;
        try
        {
            return (string)symbol.Invoke(null, [op])!;
        }
        catch (TargetInvocationException error) when (error.InnerException is not null)
        {
            // Surface the compiler's own exception rather than the reflection wrapper.
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error.InnerException).Throw();
            throw;
        }
    }
}
