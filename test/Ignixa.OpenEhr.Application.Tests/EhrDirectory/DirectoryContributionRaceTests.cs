// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.EhrDirectory;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.EhrDirectory;

/// <summary>
/// A directory created by a contribution and one created by the directory request (or by another contribution) race for
/// the EHR's one directory link: the store sets it atomically with the FOLDER create, so exactly one wins and the other is
/// <see cref="OpenEhrProblem.AlreadyExists"/>, whichever route each came by. The two handlers run over the in-memory store
/// itself (thread-safe), started together by one barrier with a swept start offset, on a fresh EHR each race.
/// </summary>
public sealed class DirectoryContributionRaceTests
{
    // Each race test runs this many independent races (a fresh EHR each).
    private const int RaceIterations = 50;

    // The growth, in SpinWait iterations, of the start offset between the two sides of successive races (see RaceAsync).
    private const int RaceOffsetStep = 400;

    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private static readonly OpenEhrProblem DirectoryAlreadyExists = new OpenEhrProblem.AlreadyExists("The EHR already has a directory.");

    private readonly ApplicationHarness _app = new();
    private readonly CommitContributionHandler _contribution;
    private readonly CreateDirectoryHandler _create;

    public DirectoryContributionRaceTests()
    {
        var guardrails = new DirectoryGuardrailOptions();
        _contribution = new CommitContributionHandler(
            _app.Store, _app.Store, _app.Store, _app.Store, _app.SystemIds, _app.Options, _app.Time, _app.Templates, _app.CodeMemberships, guardrails);
        _create = new CreateDirectoryHandler(_app.Store, _app.Store, _app.Store, _app.SystemIds, _app.Options, _app.Time, guardrails);
    }

    [Fact]
    public async Task GivenAContributionFolderCreateAndADirectoryCreateStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheOtherAlreadyExists()
    {
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrView ehr = await _app.CreateEhrAsync(Tenant);

            (OpenEhrResult<ObjectVersionId> left, OpenEhrResult<ObjectVersionId> right) = await RaceAsync(
                iteration,
                () => CreateByContributionAsync(ehr.EhrId, "contribution"),
                () => CreateByRouteAsync(ehr.EhrId, "route"));

            await AssertOneWonAsync(ehr.EhrId, iteration, (left, "contribution"), (right, "route"));
        }
    }

    [Fact]
    public async Task GivenTwoContributionFolderCreatesStartedTogether_WhenBothComplete_ThenExactlyOneWinsAndTheOtherAlreadyExists()
    {
        for (int iteration = 0; iteration < RaceIterations; iteration++)
        {
            EhrView ehr = await _app.CreateEhrAsync(Tenant);

            (OpenEhrResult<ObjectVersionId> left, OpenEhrResult<ObjectVersionId> right) = await RaceAsync(
                iteration,
                () => CreateByContributionAsync(ehr.EhrId, "left"),
                () => CreateByContributionAsync(ehr.EhrId, "right"));

            await AssertOneWonAsync(ehr.EhrId, iteration, (left, "left"), (right, "right"));
        }
    }

    // Exactly one side created the directory: the other is AlreadyExists, and the link, the one version and its content
    // are the winner's.
    private async Task AssertOneWonAsync(
        Guid ehrId,
        int iteration,
        (OpenEhrResult<ObjectVersionId> Result, string Name) left,
        (OpenEhrResult<ObjectVersionId> Result, string Name) right)
    {
        string because = $"iteration {iteration}";
        (left.Result.IsSuccess ^ right.Result.IsSuccess).ShouldBeTrue(because);
        var (winner, loser) = left.Result.IsSuccess ? (left, right) : (right, left);
        loser.Result.Problem.ShouldBe(DirectoryAlreadyExists, because);
        var directoryUid = Guid.Parse(winner.Result.Value.ObjectIdPart);
        (await _app.Store.GetDirectoryUidAsync(Tenant, ehrId, CancellationToken.None)).ShouldBe(directoryUid, because);
        IReadOnlyList<VersionRecord> versions = await _app.Store.GetVersionsAsync(Tenant, ehrId, directoryUid, CancellationToken.None);
        versions.ShouldHaveSingleItem(because).Data.ShouldBeOfType<Folder>().Name!.Value.ShouldBe(winner.Name, because);
    }

    private async Task<OpenEhrResult<ObjectVersionId>> CreateByContributionAsync(Guid ehrId, string name)
    {
        OpenEhrResult<ContributionView> result = await _contribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehrId,
                [new ContributionVersionInput(OpenEhrTestRm.Folder(name), null, ApplicationHarness.ChangeType(OpenEhrTerms.Creation))],
                AuditInput.Empty),
            CancellationToken.None);
        return result.Map(contribution => contribution.Versions.ShouldHaveSingleItem().Uid);
    }

    private async Task<OpenEhrResult<ObjectVersionId>> CreateByRouteAsync(Guid ehrId, string name)
    {
        OpenEhrResult<VersionView> result = await _create.HandleAsync(
            new CreateDirectoryCommand(Tenant, ehrId, OpenEhrTestRm.Folder(name), AuditInput.Empty), CancellationToken.None);
        return result.Map(version => version.Uid);
    }

    // Starts the two operations on two thread-pool threads released together by one barrier (each blocks in
    // SignalAndWait until both have arrived), so neither is already done when the other begins. After the barrier one side
    // spins for an offset that grows with the iteration, the side alternating, so the races sweep the start of each
    // operation across the other's.
    private static async Task<(T Left, T Right)> RaceAsync<T>(int iteration, Func<Task<T>> left, Func<Task<T>> right)
    {
        int offset = (iteration / 2) * RaceOffsetStep;
        bool rightWaits = iteration % 2 == 0;
        using var barrier = new Barrier(participantCount: 2);
        Task<T> Gated(Func<Task<T>> operation, int spins)
        {
            // Bounded, so a handler that blocks one side forever fails the test instead of hanging it.
            barrier.SignalAndWait(TimeSpan.FromSeconds(10)).ShouldBeTrue("the other side of the race never started");
            Thread.SpinWait(spins);
            return operation();
        }

        Task<T> leftTask = Task.Run(() => Gated(left, rightWaits ? 0 : offset));
        Task<T> rightTask = Task.Run(() => Gated(right, rightWaits ? offset : 0));
        await Task.WhenAll(leftTask, rightTask);
        return (await leftTask, await rightTask);
    }
}
