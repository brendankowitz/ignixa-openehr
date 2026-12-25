// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using System.Runtime.CompilerServices;
using Microsoft.Data.SqlClient;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>
/// Pins the retry that guards the benchmark's read-only last-plan evidence query. The SQL errors are simulated: a real
/// 952 (database in transition) cannot be produced on demand, and CI's occurrence is not proven to be reproducible.
/// </summary>
public sealed class AqlBenchmarkPlanRetryTests
{
    [Fact]
    public async Task GivenOneDatabaseInTransitionError_WhenReading_ThenRetriesOnceAndReturnsTheValue()
    {
        int calls = 0;

        (string value, int retries) = await AqlBenchmarkPlan.RetryDatabaseTransitionAsync(
            () => ++calls == 1 ? throw SqlError(952) : Task.FromResult("plan"), TimeSpan.Zero);

        value.ShouldBe("plan");
        retries.ShouldBe(1);
        calls.ShouldBe(2);
    }

    [Fact]
    public async Task GivenNoError_WhenReading_ThenReadsOnceWithoutRetry()
    {
        int calls = 0;

        (string value, int retries) = await AqlBenchmarkPlan.RetryDatabaseTransitionAsync(
            () => { calls++; return Task.FromResult("plan"); }, TimeSpan.Zero);

        (value, retries, calls).ShouldBe(("plan", 0, 1));
    }

    [Fact]
    public async Task GivenPersistentDatabaseInTransitionError_WhenReading_ThenStopsAtTheBoundAndSurfacesTheError()
    {
        int calls = 0;

        SqlException error = await Should.ThrowAsync<SqlException>(() => AqlBenchmarkPlan.RetryDatabaseTransitionAsync<string>(
            () => { calls++; throw SqlError(952); }, TimeSpan.Zero));

        error.Number.ShouldBe(952);
        calls.ShouldBe(5);
        AqlBenchmarkPlan.MaxLastPlanAttempts.ShouldBe(5);
    }

    [Theory]
    [InlineData(1205)]
    [InlineData(4060)]
    [InlineData(-2)]
    [InlineData(951)]
    [InlineData(953)]
    public async Task GivenAnyOtherSqlError_WhenReading_ThenItIsNotRetried(int number)
    {
        int calls = 0;

        SqlException error = await Should.ThrowAsync<SqlException>(() => AqlBenchmarkPlan.RetryDatabaseTransitionAsync<string>(
            () => { calls++; throw SqlError(number); }, TimeSpan.Zero));

        error.Number.ShouldBe(number);
        calls.ShouldBe(1);
    }

    [Fact]
    public async Task GivenANonSqlError_WhenReading_ThenItIsNotRetried()
    {
        int calls = 0;

        await Should.ThrowAsync<InvalidOperationException>(() => AqlBenchmarkPlan.RetryDatabaseTransitionAsync<string>(
            () => { calls++; throw new InvalidOperationException("The plan is wrong."); }, TimeSpan.Zero));

        calls.ShouldBe(1);
    }

    [Fact]
    public async Task GivenAnotherErrorAfterATransition_WhenReading_ThenTheOtherErrorSurfaces()
    {
        int calls = 0;

        SqlException error = await Should.ThrowAsync<SqlException>(() => AqlBenchmarkPlan.RetryDatabaseTransitionAsync<string>(
            () => { calls++; throw SqlError(calls == 1 ? 952 : 1205); }, TimeSpan.Zero));

        error.Number.ShouldBe(1205);
        calls.ShouldBe(2);
    }

    /// <summary>SqlException has no public constructor, so build one with the given first error number by reflection.</summary>
    private static SqlException SqlError(int number)
    {
        const BindingFlags Any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
        ConstructorInfo errorConstructor = typeof(SqlError).GetConstructors(Any)
            .Where(c => c.GetParameters().Length >= 8 && c.GetParameters()[0].ParameterType == typeof(int))
            .OrderBy(c => c.GetParameters().Length).First();
        object?[] arguments = [.. errorConstructor.GetParameters().Select(p => p.ParameterType == typeof(int) ? 0 : p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null)];
        arguments[0] = number;
        arguments[2] = (byte)16;
        arguments[3] = "server";
        arguments[4] = "Simulated SQL error " + number;
        arguments[5] = string.Empty;
        object sqlError = errorConstructor.Invoke(arguments);

        var errors = (SqlErrorCollection)RuntimeHelpers.GetUninitializedObject(typeof(SqlErrorCollection));
        typeof(SqlErrorCollection).GetField("_errors", Any)!.SetValue(errors, new List<object>());
        typeof(SqlErrorCollection).GetMethod("Add", Any)!.Invoke(errors, [sqlError]);

        var exception = (SqlException)RuntimeHelpers.GetUninitializedObject(typeof(SqlException));
        typeof(SqlException).GetField("_errors", Any)!.SetValue(exception, errors);
        return exception;
    }
}
