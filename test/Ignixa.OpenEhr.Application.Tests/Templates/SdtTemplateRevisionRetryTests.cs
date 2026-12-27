// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Compositions;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.DataLayer.TestSupport;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>
/// The template revision precondition on the simplified-format composition writes: every attempt decodes the body with
/// the template it pinned, so a template replaced or deleted between the decode and the check, or between the check and
/// the commit, never lets one revision validate a graph decoded with another. A retry decodes the original body again;
/// one that now decodes to another composition is refused rather than committed with a meaning the client did not send.
/// </summary>
public sealed class SdtTemplateRevisionRetryTests
{
    private const string TemplateChanged = "The composition's template changed while it was being committed; retry the request.";

    // The same template as other text: a new revision under which the test bodies decode to the same composition.
    private static readonly string Conforming = OptXml + "\n<!-- revised -->";

    // The template with the other composition category: a body that leaves the category to the template decodes to a
    // persistent composition (431) under it, where it decoded to an event (433) under the original.
    private static readonly string Persistent = OptText.ReplaceFirst(OptXml, "<code_list>433</code_list>", "<code_list>431</code_list>");

    private readonly FormattedCompositionFixture _fixture = new();

    private ApplicationHarness App => _fixture.App;

    [Fact]
    public async Task GivenATemplatePublishedBetweenTheDecodeAndTheCheck_WhenCreating_ThenTheCheckStatesTheDecodedRevisionAndTheRetryCommitsAgainstTheNewOne()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        var publishing = new AfterFirstReadFlatFormat(() => PublishReplacement(Conforming));

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(recorded, publishing).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        FormattedCompositionView view = result.Value;
        publishing.Reads.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        ShouldHaveRenderedWithEachAttemptsDecodingWebTemplate(publishing);
        recorded.Commits.Select(c => c.ExpectedTemplates.ShouldNotBeNull().ShouldHaveSingleItem())
            .ShouldBe([Expected(OptXml), Expected(Conforming)]);
        UidOf(view.Document.ShouldNotBeNull()).ShouldBe(view.Version.Uid.Value);
    }

    [Fact]
    public async Task GivenATemplateReplacedByConformingTextBetweenTheCheckAndTheCommit_WhenCreating_ThenTheBodyIsDecodedAgainAndCommittedAgainstTheNewRevision()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        var reading = new AfterFirstReadFlatFormat(() => { });

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(ReplacingOnce(recorded, Conforming), reading).HandleAsync(
            Command(ehr, FlatBody(MinimalFlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        FormattedCompositionView view = result.Value;
        reading.Reads.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        ShouldHaveRenderedWithEachAttemptsDecodingWebTemplate(reading);
        recorded.Commits.Select(c => c.ExpectedTemplates.ShouldNotBeNull().ShouldHaveSingleItem())
            .ShouldBe([Expected(OptXml), Expected(Conforming)]);
        UidOf(view.Document.ShouldNotBeNull()).ShouldBe(view.Version.Uid.Value);
        view.Warnings.ShouldBe([new SdtWarningCount("defaulted-time", 1)]);
        (await App.Templates.GetWithRevisionAsync(Tenant, SdtTemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of(Conforming));
    }

    [Fact]
    public async Task GivenATemplateReplacedByOneUnderWhichTheBodyMeansSomethingElse_WhenCreating_ThenAConflictAndNothingIsStored()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(ReplacingOnce(recorded, Persistent)).HandleAsync(
            Command(ehr, FlatBody(MinimalFlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SdtRefusals.ChangedMeaning));
        recorded.Commits.Count.ShouldBe(1);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenATemplateReplacedByOneTheBodyNoLongerFits_WhenCreating_ThenTheOrdinaryContentRefusalAndNothingIsStored()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);

        // The body states the event category, which the new revision does not permit.
        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(ReplacingOnce(recorded, Persistent)).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldHaveSingleItem();
        recorded.Commits.Count.ShouldBe(1);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenATemplateDeletedBetweenTheCheckAndTheCommit_WhenCreating_ThenTheRetryFindsItUnknownAndNothingIsStored()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
            (await App.Store.DeleteAsync(Tenant, SdtTemplateId, CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Deleted>()));

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(racing).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([SdtRefusals.UnknownTemplate]);
        recorded.Commits.Count.ShouldBe(1);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenATemplateReplacedBeforeEveryCommit_WhenCreating_ThenAfterOneRetryAConflictNothingIsStoredAndTheEntryIsEvicted()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        int revision = 0;
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, () => ReplaceInStoreAsync($"{OptXml}\n<!-- {++revision} -->"));

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(racing).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(TemplateChanged));
        recorded.Commits.Select(c => c.ExpectedTemplates.ShouldNotBeNull().ShouldHaveSingleItem())
            .ShouldBe([Expected(OptXml), Expected($"{OptXml}\n<!-- 1 -->")]);
        await ShouldHaveStoredNothingAsync(recorded);
        (await App.Templates.GetWithRevisionAsync(Tenant, SdtTemplateId, CancellationToken.None)).ShouldNotBeNull()
            .Revision.ShouldBe(TemplateRevision.Of($"{OptXml}\n<!-- 2 -->"));
    }

    [Fact]
    public async Task GivenATemplateReplacedByConformingTextBetweenTheCheckAndTheCommit_WhenUpdating_ThenTheRetryCommitsTheNextVersionAgainstTheNewRevision()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        // The template a stored composition uses cannot be replaced, so the update moves the composition to a second,
        // unreferenced template whose replacement is raced.
        const string Moved = "ignixa_sdt_moved.en.v1";
        string moved = OptText.TestTemplate(Moved, string.Empty);
        (await App.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, moved), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        VersionView first = (await _fixture.CreateHandler().HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None)).Value.Version;
        var recorded = new RecordingUnitOfWork(App.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
            (await App.Store.ReplaceAsync(Tenant, Record(Moved, moved + "\n<!-- revised -->"), CancellationToken.None))
                .ShouldBeOfType<TemplateChangeResult.Replaced>()));
        Dictionary<string, string> fields = FlatFields("Moved").ToDictionary(
            field => field.Key.Replace(SdtTemplateId, Moved, StringComparison.Ordinal), field => field.Value, StringComparer.Ordinal);

        OpenEhrResult<FormattedCompositionView> result = await _fixture.UpdateHandler(racing).HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), first.Uid, FlatBody(fields, Moved), AuditInput.Empty, new CompositionOutput.Flat()),
            CancellationToken.None);

        result.Value.Version.Uid.TrunkVersion.ShouldBe(2);
        recorded.Commits.Select(c => c.ExpectedTemplates.ShouldNotBeNull()[Moved])
            .ShouldBe([TemplateRevision.Of(moved), TemplateRevision.Of(moved + "\n<!-- revised -->")]);
    }

    [Fact]
    public async Task GivenARetryWhoseDecodeHasAnotherMeaningThatPlanningRefuses_WhenCreating_ThenAConflictRatherThanTheContentRefusal()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        var changing = new SecondReadWithoutLanguageFlatFormat();

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(ReplacingOnce(recorded, Conforming), changing).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None);

        result.Problem.ShouldBe(new OpenEhrProblem.AlreadyExists(SdtRefusals.ChangedMeaning));
        VersionPlan.NewComposition(changing.SecondRead.ShouldNotBeNull(), AuditInput.Empty).Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>();
        recorded.Commits.Count.ShouldBe(1);
        await ShouldHaveStoredNothingAsync(recorded);
    }

    [Fact]
    public async Task GivenARetryWhoseDecodeDiffersOnlyInTheRootUid_WhenCreating_ThenTheSameMeaningAndTheServerAssignsTheUid()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var recorded = new RecordingUnitOfWork(App.Store);
        var stamping = new FreshRootUidFlatFormat();

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(ReplacingOnce(recorded, Conforming), stamping).HandleAsync(
            Command(ehr, FlatBody(FlatFields()), new CompositionOutput.None()), CancellationToken.None);

        result.ToString().ShouldStartWith("Success(");
        stamping.Stamped.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        string stored = result.Value.Version.Data.ShouldBeOfType<Composition>().Uid.ShouldNotBeNull().Value.ShouldNotBeNull();
        stored.ShouldBe(result.Value.Version.Uid.Value);
        stamping.Stamped.ShouldNotContain(stored);
    }

    [Fact]
    public async Task GivenEveryPublicByteAccessorOfTheBodyWrittenOverBetweenAttempts_WhenCreating_ThenTheRetryDecodesTheBodyAsGiven()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        SdtBody body = FlatBody(FlatFields("Original"));
        var recorded = new RecordingUnitOfWork(App.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
        {
            await ReplaceInStoreAsync(Conforming);
            WriteOverPublicBytes(body, "Original", "Mutated!");
        }));

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(racing).HandleAsync(
            Command(ehr, body, new CompositionOutput.None()), CancellationToken.None);

        result.ToString().ShouldStartWith("Success(");
        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        result.Value.Version.Data.ShouldBeOfType<Composition>().Name.ShouldNotBeNull().Value.ShouldBe("Original");
    }

    [Fact]
    public async Task GivenTheCallerRewritingItsAuditWhileTheFirstAttemptIsAtTheStore_WhenCreating_ThenTheRetryCommitsTheOriginalAudit()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        var description = new DvText { Value = "Original" };
        var recorded = new RecordingUnitOfWork(App.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
        {
            await ReplaceInStoreAsync(Conforming);
            description.Value = "Rewritten";
        }));

        OpenEhrResult<FormattedCompositionView> result = await _fixture.CreateHandler(racing).HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields()), new AuditInput(Description: description), new CompositionOutput.None()),
            CancellationToken.None);

        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        (await App.Store.GetVersionAsync(Tenant, ehr.EhrId, result.Value.Version.Uid, CancellationToken.None)).ShouldNotBeNull()
            .CommitAudit.Description.ShouldNotBeNull().Value.ShouldBe("Original");
    }

    [Fact]
    public async Task GivenTheCallerRewritingItsPrecedingVersionAndAuditWhileTheFirstAttemptIsAtTheStore_WhenUpdating_ThenTheRetryCommitsTheOriginalDescriptors()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);

        // The template a stored composition uses cannot be replaced, so the update moves a composition of the canonical
        // test template to the unreferenced simplified-format template, whose replacement is raced.
        VersionView first = await App.CreateCompositionAsync(Tenant, ehr.EhrId);
        var preceding = new ObjectVersionId { Value = first.Uid.Value };
        var description = new DvText { Value = "Original" };
        var recorded = new RecordingUnitOfWork(App.Store);
        IOpenEhrUnitOfWork racing = new InterleavingUnitOfWork(recorded, Once(async () =>
        {
            await ReplaceInStoreAsync(Conforming);
            preceding.Value = $"{Guid.NewGuid():D}::{ApplicationHarness.SystemIdA}::1";
            description.Value = "Rewritten";
        }));

        OpenEhrResult<FormattedCompositionView> result = await _fixture.UpdateHandler(racing).HandleAsync(
            new UpdateFormattedCompositionCommand(
                Tenant, ehr.EhrId, Guid.Parse(first.Uid.ObjectIdPart), preceding, FlatBody(FlatFields("Moved")), new AuditInput(Description: description), new CompositionOutput.None()),
            CancellationToken.None);

        result.ToString().ShouldStartWith("Success(");
        recorded.Commits.Count.ShouldBe(TemplateCheckedCommit.MaxAttempts);
        result.Value.Version.Uid.Value.ShouldBe($"{first.Uid.ObjectIdPart}::{ApplicationHarness.SystemIdA}::2");
        (await App.Store.GetVersionAsync(Tenant, ehr.EhrId, result.Value.Version.Uid, CancellationToken.None)).ShouldNotBeNull()
            .CommitAudit.Description.ShouldNotBeNull().Value.ShouldBe("Original");
    }

    private static KeyValuePair<string, TemplateRevision> Expected(string optXml) => new(SdtTemplateId, TemplateRevision.Of(optXml));

    // Each attempt generates the web template of the revision it pinned and renders with that very instance: the writer
    // never gets the web template another attempt (another revision) decoded with.
    private static void ShouldHaveRenderedWithEachAttemptsDecodingWebTemplate(AfterFirstReadFlatFormat format)
    {
        format.ReadWith[1].ShouldNotBeSameAs(format.ReadWith[0]);
        format.WrittenWith.Count.ShouldBe(format.ReadWith.Count);
        for (int attempt = 0; attempt < format.ReadWith.Count; attempt++)
        {
            format.WrittenWith[attempt].ShouldBeSameAs(format.ReadWith[attempt]);
        }
    }

    // Writes over the bytes behind every public property and parameterless method of the body that yields a byte array or
    // memory, as a caller holding one could; at least one accessor must yield bytes, or the test proves nothing.
    private static void WriteOverPublicBytes(SdtBody body, string text, string replacement)
    {
        byte[] from = System.Text.Encoding.UTF8.GetBytes(text);
        byte[] to = System.Text.Encoding.UTF8.GetBytes(replacement);
        int written = 0;
        foreach (MemberInfo member in typeof(SdtBody).GetMembers(BindingFlags.Public | BindingFlags.Instance))
        {
            object? value = member switch
            {
                PropertyInfo property when property.GetIndexParameters().Length == 0 => property.GetValue(body),
                MethodInfo method when method.DeclaringType == typeof(SdtBody) && !method.IsSpecialName && method.GetParameters().Length == 0
                    => method.Invoke(body, null),
                _ => null,
            };
            ArraySegment<byte> bytes = value switch
            {
                byte[] array => array,
                ReadOnlyMemory<byte> memory when MemoryMarshal.TryGetArray(memory, out ArraySegment<byte> segment) => segment,
                Memory<byte> memory when MemoryMarshal.TryGetArray((ReadOnlyMemory<byte>)memory, out ArraySegment<byte> segment) => segment,
                _ => default,
            };
            if (bytes.Array is null)
            {
                continue;
            }

            int at = bytes.AsSpan().IndexOf(from);
            at.ShouldBeGreaterThanOrEqualTo(0);
            to.CopyTo(bytes.AsSpan(at));
            written++;
        }

        written.ShouldBeGreaterThan(0);
    }

    private static string? UidOf(CompositionDocument flat)
    {
        using JsonDocument document = JsonDocument.Parse(flat.Content);
        return document.RootElement.GetProperty($"{SdtTemplateId}/_uid").GetString();
    }

    private static CreateFormattedCompositionCommand Command(EhrView ehr, SdtBody body, CompositionOutput output) =>
        new(Tenant, ehr.EhrId, body, AuditInput.Empty, output);

    private static TemplateRecord Record(string templateId, string optXml) =>
        new(templateId, optXml, "Test", OpenEhrTestRm.CompositionArchetypeId, new DateTimeOffset(2026, 12, 7, 11, 0, 0, TimeSpan.Zero));

    private static Func<Task> Once(Func<Task> action)
    {
        bool done = false;
        return async () =>
        {
            if (!done)
            {
                done = true;
                await action();
            }
        };
    }

    // Replaces the stored text without the catalog knowing, as a replacement on another host would.
    private async Task ReplaceInStoreAsync(string optXml) =>
        (await App.Store.ReplaceAsync(Tenant, Record(SdtTemplateId, optXml), CancellationToken.None)).ShouldBeOfType<TemplateChangeResult.Replaced>();

    private InterleavingUnitOfWork ReplacingOnce(IOpenEhrUnitOfWork inner, string optXml) => new(inner, Once(() => ReplaceInStoreAsync(optXml)));

    // Replaces the stored text and publishes its parse in the catalog, as the replacement handler does, synchronously: the
    // in-memory store completes at once.
    private void PublishReplacement(string optXml)
    {
        TemplateCatalogChange change = App.Templates.BeginChange();
        App.Store.ReplaceAsync(Tenant, Record(SdtTemplateId, optXml), CancellationToken.None).GetAwaiter().GetResult()
            .ShouldBeOfType<TemplateChangeResult.Replaced>();
        App.Templates.Warm(Tenant, CatalogTemplate.Parse(optXml), change);
    }

    // Every contribution the handler submitted, and every versioned object it would have created, is absent.
    private async Task ShouldHaveStoredNothingAsync(RecordingUnitOfWork attempts)
    {
        attempts.Commits.ShouldNotBeEmpty();
        foreach (ContributionWrite attempted in attempts.Commits)
        {
            (await App.Store.ExistsAsync(Tenant, attempted.Uid, CancellationToken.None)).ShouldBeFalse();
            foreach (VersionWrite version in attempted.Versions)
            {
                (await App.Store.GetVersionedObjectAsync(Tenant, attempted.EhrId, version.VersionedObjectUid, CancellationToken.None)).ShouldBeNull();
            }
        }
    }

    /// <summary>
    /// Reads FLAT, but the second read's composition has no language: another composition, which the RM refuses, as a
    /// template under which a body decodes to an incomplete graph could give.
    /// </summary>
    private sealed class SecondReadWithoutLanguageFlatFormat : IFlatFormat
    {
        private readonly FlatFormat _inner = new();
        private int _reads;

        public Composition? SecondRead { get; private set; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            if (++_reads == 2)
            {
                SecondRead = read.Composition.ShouldNotBeNull();
                SecondRead.Language = null;
            }

            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }

    /// <summary>
    /// Reads FLAT, then stamps the composition with a root uid of its own, a new one every read, as a client that sends a
    /// uid with a create (which the server replaces) could.
    /// </summary>
    private sealed class FreshRootUidFlatFormat : IFlatFormat
    {
        private readonly FlatFormat _inner = new();
        private readonly List<string> _stamped = [];

        public IReadOnlyList<string> Stamped => _stamped;

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            string uid = Guid.NewGuid().ToString("D");
            _stamped.Add(uid);
            read.Composition.ShouldNotBeNull().Uid = new HierObjectId { Value = uid };
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Write(composition, webTemplate, options);
    }

    /// <summary>
    /// Reads FLAT, counting the reads and keeping the web template of every read and write, and runs an action once,
    /// right after the first read.
    /// </summary>
    private sealed class AfterFirstReadFlatFormat(System.Action afterFirstRead) : IFlatFormat
    {
        private readonly FlatFormat _inner = new();
        private readonly List<WebTemplate> _readWith = [];
        private readonly List<WebTemplate> _writtenWith = [];

        public int Reads => _readWith.Count;

        public IReadOnlyList<WebTemplate> ReadWith => _readWith;

        public IReadOnlyList<WebTemplate> WrittenWith => _writtenWith;

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            _readWith.Add(webTemplate);
            if (Reads == 1)
            {
                afterFirstRead();
            }

            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            _writtenWith.Add(webTemplate);
            return _inner.Write(composition, webTemplate, options);
        }
    }
}
