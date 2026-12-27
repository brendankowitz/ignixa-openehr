// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Compositions;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Ingestion;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// Why the simplified-format writes need no storage guard of their own: they state the revisions they decoded with only to
/// a unit of work that enforces them, and a template store that can replace or delete templates (one implementing
/// <see cref="ITemplateLifecycle"/>) is never asked to while the unit of work does not enforce them. So mutable template
/// storage without that enforcement cannot arise: under such a unit of work every template is add-only, and a write
/// without stated revisions cannot meet a template changed after its decode.
/// </summary>
public sealed class SdtTemplateStorageCapabilityTests
{
    private const string NotSupported = "This server's storage cannot replace or delete templates.";
    private const string Creation = "249";

    private static readonly string Revised = OptXml + "\n<!-- revised -->";

    private readonly FormattedCompositionFixture _fixture = new();

    private ApplicationHarness App => _fixture.App;

    [Fact]
    public async Task GivenALifecycleTemplateStoreAndAUnitOfWorkThatDoesNotEnforceRevisions_WhenTheTemplateIsChangedAndSdtWritesAreCommitted_ThenEveryChangeIsRefusedAndTheWritesCommitAgainstTheUnchangedTemplate()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        App.Store.ShouldBeAssignableTo<ITemplateLifecycle>();
        var plain = new PlainUnitOfWork(App.UnitOfWork);

        (await new ReplaceTemplateHandler(App.Store, plain, App.Time, App.Templates, App.Options)
                .HandleAsync(new ReplaceTemplateCommand(Tenant, SdtTemplateId, Revised), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));
        (await new DeleteTemplateHandler(App.Store, plain, App.Templates)
                .HandleAsync(new DeleteTemplateCommand(Tenant, SdtTemplateId), CancellationToken.None))
            .Problem.ShouldBe(new OpenEhrProblem.NotSupported(NotSupported));
        (await new UploadTemplateHandler(App.Store, plain, App.Time, App.Templates, App.Options, App.UploadOptions)
                .HandleAsync(new UploadTemplateCommand(Tenant, Revised), CancellationToken.None))
            .Problem.ShouldBeOfType<OpenEhrProblem.AlreadyExists>();

        (await _fixture.CreateHandler(plain).HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields("One")), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).IsSuccess.ShouldBeTrue();
        (await ContributionHandler(plain).HandleAsync(
            new CommitSdtContributionCommand(
                Tenant,
                ehr.EhrId,
                SdtTemplateId,
                SdtShape.Flat,
                [new SdtContributionVersion(FlatBody(FlatFields("Two")), null, ApplicationHarness.ChangeType(Creation))],
                AuditInput.Empty),
            CancellationToken.None)).IsSuccess.ShouldBeTrue();

        plain.Commits.Count.ShouldBe(2);
        plain.Commits.ShouldAllBe(commit => commit.ExpectedTemplates == null);
        (await App.Templates.GetWithRevisionAsync(Tenant, SdtTemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of(OptXml));
    }

    private CommitSdtContributionHandler ContributionHandler(IOpenEhrUnitOfWork unitOfWork) =>
        new(
            App.Store,
            App.Store,
            App.Store,
            unitOfWork,
            App.SystemIds,
            App.Options,
            App.Time,
            App.Templates,
            App.CodeMemberships,
            new FlatFormat(),
            new StructuredFormat(),
            _fixture.SdtOptions);

    // A unit of work that declares no capability, as storage without template revision enforcement offers it.
    private sealed class PlainUnitOfWork(IOpenEhrUnitOfWork inner) : IOpenEhrUnitOfWork
    {
        private readonly List<ContributionWrite> _commits = [];

        public IReadOnlyList<ContributionWrite> Commits => _commits;

        public Task<CommitResult> CommitAsync(
            TenantId tenantId, ContributionWrite contribution, IngestionWrite? ingestion, CancellationToken cancellationToken)
        {
            _commits.Add(contribution);
            return inner.CommitAsync(tenantId, contribution, ingestion, cancellationToken);
        }
    }
}
