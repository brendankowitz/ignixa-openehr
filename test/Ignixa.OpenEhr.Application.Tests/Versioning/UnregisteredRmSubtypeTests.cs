// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.Versioning;

/// <summary>
/// An in-process caller can pass a CLR subclass of an RM type that the registry does not know, as content or as an
/// audit's committer or description. In an audit it is invalid input (400); as content it is unprocessable (422). It is
/// reported by field alone (never by value), and nothing reaches the unit of work; an unknown type nested deeper is
/// reported at its path, since it has no canonical JSON form.
/// </summary>
public sealed class UnregisteredRmSubtypeTests
{
    private const string Marker = "Zq7Secret";
    private static readonly TenantId Tenant = ApplicationHarness.TenantA;
    private readonly ApplicationHarness _app = new();

    [Fact]
    public async Task GivenDescriptionOfAnUnregisteredDvTextSubtype_WhenCreatingAComposition_ThenInvalidByFieldAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(
            ehr.EhrId, OpenEhrTestRm.Composition(), new AuditInput(Description: new UnregisteredText { Value = Marker }));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldBe("description: the value is not of a registered RM type.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCommitterOfAnUnregisteredPartyProxySubtype_WhenCreatingAComposition_ThenInvalidByFieldAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(
            ehr.EhrId, OpenEhrTestRm.Composition(), new AuditInput(Committer: new UnregisteredParty()));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldHaveSingleItem()
            .ShouldBe("committer: the value is not of a registered RM type.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenUnregisteredSubtypesInBothAudits_WhenCommittingAContribution_ThenEachIsReportedAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [
                    new ContributionVersionInput(
                        OpenEhrTestRm.Composition(),
                        null,
                        ApplicationHarness.ChangeType("249") with { Description = new UnregisteredText { Value = Marker } }),
                ],
                new AuditInput(Committer: new UnregisteredParty())),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
        [
            "audit: committer: the value is not of a registered RM type.",
            "versions[0]: description: the value is not of a registered RM type.",
        ]);
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionOfAnUnregisteredSubtype_WhenCreatingIt_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, CompositionOfAnUnregisteredSubtype(), AuditInput.Empty);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe("/: the content is not of a registered RM type.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionOfAnUnregisteredSubtype_WhenCommittingItInAContribution_ThenUnprocessableAndNothingIsCommitted()
    {
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;

        OpenEhrResult<ContributionView> result = await _app.CommitContribution.HandleAsync(
            new CommitContributionCommand(
                Tenant,
                ehr.EhrId,
                [new ContributionVersionInput(CompositionOfAnUnregisteredSubtype(), null, ApplicationHarness.ChangeType("249"))],
                AuditInput.Empty),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe("versions[0]: /: the content is not of a registered RM type.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenEhrStatusOfAnUnregisteredSubtype_WhenCreatingAnEhrWithIt_ThenUnprocessableAndNothingIsCommitted()
    {
        int commits = _app.UnitOfWork.Commits.Count;
        var status = new UnregisteredEhrStatus
        {
            Name = new DvText { Value = Marker },
            ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
            Subject = new PartySelf(),
            IsQueryable = true,
            IsModifiable = true,
        };

        OpenEhrResult<EhrView> result = await _app.CreateEhr.HandleAsync(
            new CreateEhrCommand(Tenant, status, AuditInput.Empty), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe("/: the content is not of a registered RM type.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenCompositionWithAnUnregisteredSubtypeNestedInIt_WhenCreatingIt_ThenUnprocessableAtItsPathAndNothingIsCommitted()
    {
        // The serializer reports an object of an unregistered type at its path, so a nested one needs no check of its own.
        EhrView ehr = await _app.CreateEhrAsync(Tenant);
        int commits = _app.UnitOfWork.Commits.Count;
        Composition composition = OpenEhrTestRm.Composition();
        composition.Name = new UnregisteredText { Value = Marker };

        OpenEhrResult<VersionView> result = await CreateCompositionAsync(ehr.EhrId, composition, AuditInput.Empty);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem()
            .ShouldBe("/name: the content cannot be represented in canonical JSON.");
        _app.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    private static UnregisteredComposition CompositionOfAnUnregisteredSubtype()
    {
        Composition template = OpenEhrTestRm.Composition(Marker);
        return new UnregisteredComposition
        {
            Name = template.Name,
            ArchetypeNodeId = template.ArchetypeNodeId,
            Language = template.Language,
            Territory = template.Territory,
            Category = template.Category,
            Composer = template.Composer,
            Content = template.Content,
        };
    }

    private Task<OpenEhrResult<VersionView>> CreateCompositionAsync(Guid ehrId, Composition composition, AuditInput audit) =>
        _app.CreateComposition.HandleAsync(new CreateCompositionCommand(Tenant, ehrId, composition, audit), CancellationToken.None);

    private sealed class UnregisteredText : DvText;

    private sealed class UnregisteredParty : PartyProxy;

    private sealed class UnregisteredComposition : Composition;

    private sealed class UnregisteredEhrStatus : EhrStatus;
}
