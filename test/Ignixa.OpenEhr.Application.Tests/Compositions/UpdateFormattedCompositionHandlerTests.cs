// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>
/// <see cref="UpdateFormattedCompositionCommand"/>: a FLAT or STRUCTURED body commits the next version of a composition,
/// with the outcomes of the canonical update, and the requested representation of the committed version.
/// </summary>
public sealed class UpdateFormattedCompositionHandlerTests
{
    private readonly FormattedCompositionFixture _fixture = new();

    public static TheoryData<CompositionOutput, string> Outputs() => new()
    {
        { new CompositionOutput.CanonicalJson(), "application/json" },
        { new CompositionOutput.CanonicalXml(OpenEhrXmlNamespace.V2), "application/xml" },
        { new CompositionOutput.Flat(), "application/openehr.wt.flat+json" },
        { new CompositionOutput.Structured(), "application/openehr.wt.structured+json" },
    };

    [Theory]
    [MemberData(nameof(Outputs))]
    public async Task GivenAFlatBody_WhenUpdated_ThenTheNextVersionIsCommittedAndRenderedInTheRequestedFormat(CompositionOutput output, string mediaType)
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();

        FormattedCompositionView view = (await UpdateAsync(ehr, first, FlatBody(FlatFields("Second")), output)).Value;

        view.Version.Uid.TrunkVersion.ShouldBe(2);
        view.Version.Uid.ObjectIdPart.ShouldBe(first.Uid.ObjectIdPart);
        view.Version.PrecedingVersionUid.ShouldNotBeNull().Value.ShouldBe(first.Uid.Value);
        Composition stored = await ReadStoredAsync(ehr, view.Version);
        stored.Name.ShouldNotBeNull().Value.ShouldBe("Second");
        stored.Uid.ShouldNotBeNull().Value.ShouldBe(view.Version.Uid.Value);
        view.Document.ShouldNotBeNull().MediaType.ShouldBe(mediaType);
        view.Document.Content.Span.IndexOf(System.Text.Encoding.UTF8.GetBytes(view.Version.Uid.Value!)).ShouldBeGreaterThanOrEqualTo(0);
    }

    [Fact]
    public async Task GivenAStructuredBody_WhenUpdatedWithStructuredOutput_ThenTheDocumentCarriesTheNewVersionUid()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();

        FormattedCompositionView view = (await UpdateAsync(ehr, first, StructuredBody("Structured second"), new CompositionOutput.Structured())).Value;

        using JsonDocument structured = JsonDocument.Parse(view.Document.ShouldNotBeNull().Content);
        JsonElement root = structured.RootElement.GetProperty(SdtTemplateId);
        root.GetProperty("_uid")[0].GetString().ShouldBe(view.Version.Uid.Value);
        root.GetProperty("_name")[0].GetString().ShouldBe("Structured second");
    }

    [Fact]
    public async Task GivenAStalePrecedingVersion_WhenUpdated_ThenVersionConflictWithTheLatestAndNothingIsCommitted()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();
        FormattedCompositionView second = (await UpdateAsync(ehr, first, FlatBody(FlatFields("Second")), new CompositionOutput.None())).Value;

        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(ehr, first, FlatBody(FlatFields("Third")), new CompositionOutput.Flat());

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(second.Version.Uid.Value);
    }

    [Fact]
    public async Task GivenAStalePrecedingVersionAndAWriterThatRefuses_WhenUpdated_ThenVersionConflictWithTheLatestRatherThanNotAcceptable()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();
        FormattedCompositionView second = (await UpdateAsync(ehr, first, FlatBody(FlatFields("Second")), new CompositionOutput.None())).Value;
        var refusing = new RefusingWriteFlatFormat();
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        OpenEhrResult<FormattedCompositionView> result = await _fixture.UpdateHandler(flat: refusing).HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, FlatBody(FlatFields("Third")), AuditInput.Empty, new CompositionOutput.Flat()),
            CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.VersionConflict>().LatestVersionUid.Value.ShouldBe(second.Version.Uid.Value);
        refusing.Writes.ShouldBe(0);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenABodyWhoseUidNamesAnotherObject_WhenUpdated_ThenInvalid()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();
        Dictionary<string, string> fields = FlatFields("Second");
        fields[$"{SdtTemplateId}/_uid"] = $"{Guid.NewGuid():D}::{ApplicationHarness.SystemIdA}::1";

        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(ehr, first, FlatBody(fields), new CompositionOutput.None());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(["COMPOSITION.uid does not name the versioned object being updated."]);
    }

    [Fact]
    public async Task GivenABodyOverTheByteLimitAndACostlyAudit_WhenUpdated_ThenMalformedBodyWithoutResolvingTheAudit()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();
        var oversized = new SdtBody(SdtTemplateId, SdtShape.Flat, new byte[ParsedSdtBody.MaxBytes + 1]);
        UpdateFormattedCompositionHandler handler = _fixture.UpdateHandler();
        var plain = new UpdateFormattedCompositionCommand(
            Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, oversized, AuditInput.Empty, new CompositionOutput.None());
        UpdateFormattedCompositionCommand costly = plain with { Audit = CostlyAudit(1024 * 1024) };
        _ = await handler.HandleAsync(plain, CancellationToken.None);

        (_, long plainBytes) = await AllocatedAsync(() => handler.HandleAsync(plain, CancellationToken.None));
        (OpenEhrResult<FormattedCompositionView> result, long costlyBytes) = await AllocatedAsync(() => handler.HandleAsync(costly, CancellationToken.None));

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([SdtRefusals.MalformedBody]);
        (costlyBytes - plainBytes).ShouldBeLessThan(64 * 1024);
    }

    [Fact]
    public async Task GivenAnOverlongTemplateId_WhenUpdated_ThenInvalidBeforeTheBodyIsParsedOrAnyTemplateIsRead()
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();
        int commits = _fixture.App.UnitOfWork.Commits.Count;

        // Not JSON, so parsing the body first would be refused as malformed instead.
        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(
            ehr, first, RawFlatBody("not json", new string('t', 100_000)), new CompositionOutput.None());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([TemplateIdBound.TooLong]);
        _fixture.App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData(16, true)]
    [InlineData(15, false)]
    public async Task GivenATemplateIdAtAndOneByteOverTheLimit_WhenUpdated_ThenOnlyTheOneOverIsRefused(int limit, bool accepted)
    {
        (EhrView ehr, VersionView first) = await CreateFirstAsync();
        SdtTemplateId.Length.ShouldBe(16);
        _fixture.App.Options.TemplateIdMaxUtf8Bytes = limit;

        OpenEhrResult<FormattedCompositionView> result = await UpdateAsync(ehr, first, FlatBody(FlatFields("Second")), new CompositionOutput.None());

        if (accepted)
        {
            result.IsSuccess.ShouldBeTrue();
        }
        else
        {
            result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([TemplateIdBound.TooLong]);
        }
    }

    private async Task<(EhrView Ehr, VersionView First)> CreateFirstAsync()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        FormattedCompositionView created = (await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields()), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value;
        return (ehr, created.Version);
    }

    private Task<OpenEhrResult<FormattedCompositionView>> UpdateAsync(EhrView ehr, VersionView preceding, SdtBody body, CompositionOutput output) =>
        _fixture.UpdateHandler().HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(preceding.Uid.ObjectIdPart), preceding.Uid, body, AuditInput.Empty, output),
            CancellationToken.None);

    private async Task<Composition> ReadStoredAsync(EhrView ehr, VersionView version)
    {
        VersionRecord stored = (await _fixture.App.Store.GetVersionAsync(Tenant, ehr.EhrId, version.Uid, CancellationToken.None)).ShouldNotBeNull();
        return stored.Data.ShouldBeOfType<Composition>();
    }
}
