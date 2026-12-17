// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Aql.Visitors;
using static Ignixa.OpenEhr.Aql.Ast.AqlFeature;

namespace Ignixa.OpenEhr.Aql.Tests;

/// <summary>
/// The feature scan assigns a capability only to a construct it knows. The public constructors reject an undefined
/// enum value or a node the scan does not expect, so these cases build the corrupt state by reflection to prove the
/// scan fails rather than reporting a real feature for an input it cannot classify.
/// </summary>
public class FeatureScannerDefaultTests
{
    private static readonly AqlPosition At = new AqlPosition(1, 1);

    private static readonly Dictionary<AqlFunction, AqlFeature> FunctionFeatures = new Dictionary<AqlFunction, AqlFeature>
    {
        [AqlFunction.Length] = StringFunction,
        [AqlFunction.Contains] = StringFunction,
        [AqlFunction.Position] = StringFunction,
        [AqlFunction.Substring] = StringFunction,
        [AqlFunction.Concat] = StringFunction,
        [AqlFunction.ConcatWs] = StringFunction,
        [AqlFunction.Abs] = NumericFunction,
        [AqlFunction.Mod] = NumericFunction,
        [AqlFunction.Ceil] = NumericFunction,
        [AqlFunction.Floor] = NumericFunction,
        [AqlFunction.Round] = NumericFunction,
        [AqlFunction.CurrentDate] = TemporalFunction,
        [AqlFunction.CurrentTime] = TemporalFunction,
        [AqlFunction.CurrentDateTime] = TemporalFunction,
        [AqlFunction.Now] = TemporalFunction,
        [AqlFunction.CurrentTimezone] = TemporalFunction,
        [AqlFunction.Terminology] = TerminologyFunction,
    };

    public static TheoryData<AqlFunction> Functions => new TheoryData<AqlFunction>(Enum.GetValues<AqlFunction>());

    [Fact]
    public void GivenFunctionTable_WhenCompared_ThenItNamesEveryFunction()
    {
        FunctionFeatures.Keys.OrderBy(f => f).ShouldBe(Enum.GetValues<AqlFunction>());
    }

    [Theory]
    [MemberData(nameof(Functions))]
    public void GivenFunctionCall_WhenFeaturesRead_ThenItsCategoryIsReportedWithTheColumn(AqlFunction function)
    {
        AqlQuery query = Query(Select(Call(function)));

        query.Features.OrderBy(f => f).ShouldBe(new[] { FunctionColumn, FunctionFeatures[function] }.OrderBy(f => f));
    }

    [Fact]
    public void GivenUndefinedFunction_WhenFeaturesRead_ThenScanFailsInsteadOfReportingTemporalFunction()
    {
        AqlQuery query = Query(Select(Call((AqlFunction)999)));

        Should.Throw<ArgumentOutOfRangeException>(() => query.Features);
    }

    [Theory]
    [InlineData(AqlAggregateFunction.Min, Min)]
    [InlineData(AqlAggregateFunction.Max, Max)]
    [InlineData(AqlAggregateFunction.Sum, Sum)]
    [InlineData(AqlAggregateFunction.Avg, Avg)]
    public void GivenAggregate_WhenFeaturesRead_ThenItsOwnFeatureIsReported(AqlAggregateFunction function, AqlFeature expected)
    {
        AqlQuery query = Query(Select(new AqlAggregate(function, PathC(), false, At)));

        query.Features.OrderBy(f => f).ShouldBe(new[] { expected }.OrderBy(f => f));
    }

    [Fact]
    public void GivenAggregateFunctionTable_WhenCompared_ThenItNamesEveryAggregate()
    {
        AqlAggregateFunction[] covered = [AqlAggregateFunction.Count, AqlAggregateFunction.Min, AqlAggregateFunction.Max, AqlAggregateFunction.Sum, AqlAggregateFunction.Avg];

        Enum.GetValues<AqlAggregateFunction>().OrderBy(f => f).ShouldBe(covered.OrderBy(f => f));
    }

    [Theory]
    [InlineData(false, false, CountPath)]
    [InlineData(false, true, CountDistinct)]
    public void GivenCountWithPath_WhenFeaturesRead_ThenDistinctnessSelectsTheFeature(bool star, bool distinct, AqlFeature expected)
    {
        AqlQuery query = Query(Select(new AqlAggregate(AqlAggregateFunction.Count, star ? null : PathC(), distinct, At)));

        query.Features.OrderBy(f => f).ShouldBe(new[] { expected }.OrderBy(f => f));
    }

    [Fact]
    public void GivenCountStar_WhenFeaturesRead_ThenCountStarIsReported()
    {
        AqlQuery query = Query(Select(new AqlAggregate(AqlAggregateFunction.Count, null, false, At)));

        query.Features.ShouldBe([CountStar]);
    }

    [Fact]
    public void GivenUndefinedAggregateFunction_WhenFeaturesRead_ThenScanFailsInsteadOfReportingAvg()
    {
        AqlAggregate aggregate = Uninitialized<AqlAggregate>();
        SetProperty(aggregate, nameof(AqlAggregate.Function), (AqlAggregateFunction)999);
        SetProperty(aggregate, nameof(AqlAggregate.Argument), PathC());
        AqlQuery query = Query(Select(aggregate));

        Should.Throw<ArgumentOutOfRangeException>(() => query.Features);
    }

    [Fact]
    public void GivenFeaturelessLeaves_WhenFeaturesRead_ThenTheyAreAcceptedWithoutAFeature()
    {
        AqlOperand[] leaves =
        [
            new AqlBooleanLiteral(true, At),
            new AqlIntegerLiteral(1, At),
            new AqlRealLiteral(1.5m, At),
            new AqlStringLiteral("x", At),
            new AqlParameter("p", At),
        ];
        AqlPredicate predicate = new AqlPredicate(
            null,
            null,
            [.. leaves.Select(leaf => new AqlPredicateComparison(Segments("a"), AqlComparisonOperator.Equal, leaf, At))],
            At);
        AqlQuery query = Query(Select(new AqlIdentifiedPath("c", predicate, null, At)));

        query.Features.ShouldBe([PathColumn]);
    }

    [Fact]
    public void GivenUnexpectedNodeKind_WhenFeaturesRead_ThenScanFailsInsteadOfIgnoringIt()
    {
        // Every AqlOperand subtype is known to the scan, so an AqlTop is smuggled in where an operand is expected.
        AqlOperand[] operands = Unsafe.As<AqlOperand[]>(new AqlNode[] { Uninitialized<AqlTop>() });
        AqlFunctionCall call = Call(AqlFunction.Abs);
        SetProperty(call, nameof(AqlFunctionCall.Arguments), ImmutableCollectionsMarshal.AsImmutableArray(operands));
        AqlQuery query = Query(Select(call));

        Should.Throw<InvalidOperationException>(() => query.Features);
    }

    [Fact]
    public void GivenContainmentNodeOutsideFrom_WhenFeaturesRead_ThenScanFailsInsteadOfIgnoringIt()
    {
        // Containment is FROM-only: reached from an operand position it would be classified out of context.
        AqlClassExpression stray = new AqlClassExpression("EHR", "x", null, null, null, At);
        AqlOperand[] operands = Unsafe.As<AqlOperand[]>(new AqlNode[] { stray });
        AqlFunctionCall call = Call(AqlFunction.Abs);
        SetProperty(call, nameof(AqlFunctionCall.Arguments), ImmutableCollectionsMarshal.AsImmutableArray(operands));
        AqlQuery query = Query(Select(call));

        Should.Throw<InvalidOperationException>(() => query.Features);
    }

    [Fact]
    public void GivenScanner_WhenVisitorMethodsResolved_ThenEveryOneIsImplementedByTheScannerItself()
    {
        // A method inherited from a default walk would let a future node type be scanned without being classified.
        // The scanner is internal and the test assembly has no access to it, so it is found by name.
        Type scanner = typeof(AqlQuery).Assembly.GetType("Ignixa.OpenEhr.Aql.Ast.AqlFeatureScanner", throwOnError: true)!;
        Type visitor = scanner.GetInterfaces().Single(type => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IAqlExpressionVisitor<,>));
        InterfaceMapping map = scanner.GetInterfaceMap(visitor);

        map.TargetMethods.ShouldNotBeEmpty();
        map.TargetMethods.ShouldAllBe(method => method.DeclaringType == scanner);
    }

    private static AqlQuery Query(AqlSelect select) =>
        new AqlQuery(select, new AqlClassExpression("COMPOSITION", "c", null, null, null, At), null, [], null, null, At);

    private static AqlSelect Select(IAqlColumnExpression expression) =>
        new AqlSelect(false, [new AqlColumn(expression, null, At)], At);

    private static AqlIdentifiedPath PathC() => new AqlIdentifiedPath("c", null, Segments("a"), At);

    private static AqlPath Segments(string name) => new AqlPath([new AqlPathSegment(name, null, At)], At);

    private static AqlFunctionCall Call(AqlFunction function)
    {
        AqlFunctionCall call = Uninitialized<AqlFunctionCall>();
        SetProperty(call, nameof(AqlFunctionCall.Function), function);
        SetProperty(call, nameof(AqlFunctionCall.Arguments), ImmutableArray<AqlOperand>.Empty);
        return call;
    }

    private static T Uninitialized<T>() => (T)RuntimeHelpers.GetUninitializedObject(typeof(T));

    private static void SetProperty<T>(object target, string name, T value)
    {
        FieldInfo field = target.GetType().GetField($"<{name}>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic).ShouldNotBeNull();
        field.SetValue(target, value);
    }
}
