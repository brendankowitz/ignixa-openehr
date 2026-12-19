// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using Ignixa.OpenEhr.Aql.Visitors;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// The Core default visitor walks an unsupported node and returns a default result, which in SQL lowering would drop
/// part of a query. The SQL visitor base must therefore override every node visit and refuse it explicitly.
/// </summary>
public sealed class AqlSqlCompilerVisitorGuardTests
{
    [Fact]
    public void GivenTheCoreDefaultVisitor_WhenInspectingTheSqlVisitorBase_ThenEveryPublicVirtualIsOverridden()
    {
        Type sqlVisitor = typeof(AqlSqlCompiler).GetNestedType("SqlVisitor`2", BindingFlags.NonPublic)!
            .MakeGenericType(typeof(int), typeof(string));
        Type coreVisitor = sqlVisitor.BaseType!;
        coreVisitor.GetGenericTypeDefinition().ShouldBe(typeof(DefaultAqlExpressionVisitor<,>));

        MethodInfo[] inherited = [.. coreVisitor
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.IsVirtual && !method.IsFinal)];
        string[] overridden = [.. sqlVisitor
            .GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Where(method => method.GetBaseDefinition().DeclaringType == coreVisitor)
            .Select(Signature)];

        inherited.ShouldNotBeEmpty();
        inherited.Select(Signature).Except(overridden).ShouldBeEmpty();
    }

    private static string Signature(MethodInfo method) =>
        $"{method.Name}({string.Join(", ", method.GetParameters().Select(p => p.ParameterType.Name))})";
}
