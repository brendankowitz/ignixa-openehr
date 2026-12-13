// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Aql.Ast;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Aql;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

public sealed class SqlServerAqlExecutorAdmissionTests
{
    private static readonly TimeSpan TestTimeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenOccupiedExecutor_WhenAdmissionWaitEnds_ThenResolverIsNotCalled(bool cancelWait)
    {
        var enteredResolver = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var releaseResolver = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var resolverFailure = new InvalidOperationException("Stop before opening a SQL connection.");
        int resolverCalls = 0;
        var executor = new SqlServerAqlExecutor(
            _ =>
            {
                if (Interlocked.Increment(ref resolverCalls) == 1)
                {
                    enteredResolver.SetResult();
                    releaseResolver.Task.WaitAsync(TestTimeout).GetAwaiter().GetResult();
                }

                throw resolverFailure;
            },
            new SqlServerAqlOptions
            {
                MaxConcurrentQueries = 1,
                MaxConcurrentQueriesPerTenant = 1,
                AdmissionWaitTimeout = cancelWait ? TimeSpan.FromMinutes(1) : TimeSpan.FromMilliseconds(30),
            });
        var tenant = new TenantId(1);
        AqlQuery query = AqlTestData.Parse("SELECT c/name/value FROM COMPOSITION c");
        var parameters = new Dictionary<string, object?>();
        using var cancellation = new CancellationTokenSource();

        Task<AqlExecutionResult> holder = Task.Run(() =>
            executor.ExecuteAsync(tenant, query, parameters, null, null, CancellationToken.None));
        try
        {
            await enteredResolver.Task.WaitAsync(TestTimeout);

            Task<AqlExecutionResult> waiting = executor.ExecuteAsync(tenant, query, parameters, null, null, cancellation.Token);
            if (cancelWait)
            {
                await cancellation.CancelAsync();
                var exception = await Should.ThrowAsync<OperationCanceledException>(() => waiting.WaitAsync(TestTimeout));
                exception.CancellationToken.ShouldBe(cancellation.Token);
            }
            else
            {
                AqlExecutionResult result = await waiting.WaitAsync(TestTimeout);
                result.ShouldBeOfType<AqlExecutionResult.Busy>();
            }

            Volatile.Read(ref resolverCalls).ShouldBe(1);
        }
        finally
        {
            releaseResolver.TrySetResult();
            var failure = await Should.ThrowAsync<InvalidOperationException>(() => holder.WaitAsync(TestTimeout));
            failure.ShouldBeSameAs(resolverFailure);
        }

        // The resolver failure must return the lease so the next call can reach the resolver.
        var nextFailure = await Should.ThrowAsync<InvalidOperationException>(() =>
            executor.ExecuteAsync(tenant, query, parameters, null, null, CancellationToken.None).WaitAsync(TestTimeout));
        nextFailure.ShouldBeSameAs(resolverFailure);
        Volatile.Read(ref resolverCalls).ShouldBe(2);
    }
}
