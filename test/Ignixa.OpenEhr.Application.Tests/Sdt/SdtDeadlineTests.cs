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
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Application.Versioning;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// M1-23 §3-4: the operator's elapsed-time limit (<c>OpenEhr:Application:Sdt:MaxElapsedTime</c>) and the host's clock reach
/// every simplified-format operation, and the request's token reaches the generation and the read of each request. Expiry
/// is the existing typed <c>work-limit</c> refusal with the existing mapping of each request, and only ever before a write
/// commits; cancellation propagates as <see cref="OperationCanceledException"/>. The clock is a test double: once it races,
/// every read of it is a full limit later than the one before, so whatever operation runs then expires at its next poll.
/// </summary>
public sealed class SdtDeadlineTests
{
    private const string NotExpressible = "The template cannot be expressed as a web template.";
    private const string NotConstructible = "The template's example cannot be constructed.";
    private const string TemplateUnavailable = "The composition's template is not available to represent it in the requested format.";
    private const string Creation = "249";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);

    private readonly RacingClock _clock = new();
    private readonly FormattedCompositionFixture _fixture;

    public SdtDeadlineTests() => _fixture = new FormattedCompositionFixture(_clock, Limit);

    private ApplicationHarness App => _fixture.App;

    public static TheoryData<TimeSpan> NotPositiveAndFinite() => [TimeSpan.Zero, TimeSpan.FromTicks(-1), Timeout.InfiniteTimeSpan, TimeSpan.MaxValue];

    public static TheoryData<string> Writes() => ["create", "update", "contribution"];

    [Fact]
    public void GivenNoSetting_WhenTheSettingsAreTaken_ThenTheLimitIsThirtySeconds() =>
        new SdtSettings(new SdtOptions()).MaxElapsedTime.ShouldBe(TimeSpan.FromSeconds(30));

    [Fact]
    public void GivenASetting_WhenTheSettingsAreTaken_ThenItIsSnapshotted()
    {
        var options = new SdtOptions { MaxElapsedTime = TimeSpan.FromSeconds(5) };

        var settings = new SdtSettings(options);
        options.MaxElapsedTime = TimeSpan.FromSeconds(9);

        settings.MaxElapsedTime.ShouldBe(TimeSpan.FromSeconds(5));
    }

    [Theory]
    [MemberData(nameof(NotPositiveAndFinite))]
    public void GivenALimitThatIsNotPositiveAndFinite_WhenTheSettingsAreTaken_ThenStartupFailsNamingTheOptionAndNotItsValue(TimeSpan value)
    {
        var error = Should.Throw<InvalidOperationException>(() => new SdtSettings(new SdtOptions { MaxElapsedTime = value }));

        error.Message.ShouldBe("The Sdt options are invalid:" + Environment.NewLine
            + "MaxElapsedTime: the elapsed-time limit is not greater than zero and less than TimeSpan.MaxValue.");
    }

    [Fact]
    public void GivenTheOperatorsLimit_WhenOptionsAreCreated_ThenTheyCarryItAndTheHostsClockAndAGenerationAlsoTheRequestsToken()
    {
        using var source = new CancellationTokenSource();

        SdtFormatOptions codec = _fixture.SdtOptions.Create(App.Time.GetUtcNow());
        WebTemplateOptions generation = _fixture.SdtOptions.CreateWebTemplate(source.Token);

        (codec.MaxElapsedTime, codec.WorkClock, codec.CancellationToken).ShouldBe((Limit, (TimeProvider)_clock, CancellationToken.None));
        (generation.MaxElapsedTime, generation.WorkClock, generation.CancellationToken).ShouldBe((Limit, (TimeProvider)_clock, source.Token));
    }

    [Fact]
    public async Task GivenTheLimitPassed_WhenTheWebTemplateIsRequested_ThenItIsTheExistingUnprocessableWithItsFixedText()
    {
        await _fixture.ProvisionAsync(OptXml);
        _clock.Racing = true;

        OpenEhrResult<WebTemplateDocument> result = await WebTemplateHandler().HandleAsync(new GetWebTemplateQuery(Tenant, SdtTemplateId), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotExpressible]);
    }

    [Fact]
    public async Task GivenTheRequestCanceledAtTheGenerationsFirstPoll_WhenTheWebTemplateIsRequested_ThenItsCancellationPropagatesAtOnce()
    {
        await _fixture.ProvisionAsync(OptXml);
        using var source = new CancellationTokenSource();
        int start = _clock.Reads;
        _clock.OnRead = read =>
        {
            if (read == start + 2)
            {
                source.Cancel();
            }
        };

        var canceled = await Should.ThrowAsync<OperationCanceledException>(
            () => WebTemplateHandler().HandleAsync(new GetWebTemplateQuery(Tenant, SdtTemplateId), source.Token));

        canceled.CancellationToken.ShouldBe(source.Token);
        _clock.Reads.ShouldBe(start + 2);
    }

    [Fact]
    public async Task GivenTheLimitPassed_WhenTheExampleIsRequested_ThenItIsTheExistingInvalidWithItsFixedText()
    {
        await _fixture.ProvisionAsync(OptXml);
        _clock.Racing = true;

        OpenEhrResult<TemplateExampleDocument> result = await ExampleHandler().HandleAsync(
            new GetTemplateExampleQuery(Tenant, SdtTemplateId, null, null, new CompositionOutput.CanonicalJson()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotConstructible]);
    }

    [Fact]
    public async Task GivenTheLimitPassed_WhenAStoredCompositionIsReadAsFlat_ThenItIsTheExistingNotAcceptableWithItsFixedText()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        _clock.Racing = true;

        OpenEhrResult<SdtCompositionView> result = await new GetSdtCompositionHandler(
            App.GetComposition, App.Templates, new FlatFormat(), new StructuredFormat(), _fixture.SdtOptions, App.Time).HandleAsync(
            new GetSdtCompositionQuery(Tenant, ehr.EhrId, created.Uid.ObjectIdPart, null, new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe(TemplateUnavailable);
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task GivenTheLimitPassed_WhenAWriteDecodes_ThenItIsTheExistingUnprocessableWithItsFixedTextAndNothingIsCommitted(string write)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView existing = await CreateAsync(ehr);
        int commits = App.UnitOfWork.Commits.Count;
        _clock.Racing = true;

        OpenEhrProblem problem = await WriteAsync(write, ehr, existing, CancellationToken.None) ?? throw new ShouldAssertException("Committed.");

        // A contribution labels each version's errors with its index, as for every other refusal of a version.
        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([(write == "contribution" ? "versions[0]: " : string.Empty) + NotExpressible]);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task GivenTheLimitPassingOnceTheStoreHasCommitted_WhenAWriteIsAnswered_ThenItIsTheCommittedWriteNeverARefusal(string write)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView existing = await CreateAsync(ehr);
        int commits = App.UnitOfWork.Commits.Count;
        App.UnitOfWork.AfterNextCommit(_ =>
        {
            _clock.Racing = true;
            return Task.CompletedTask;
        });

        OpenEhrProblem? problem = await WriteAsync(write, ehr, existing, CancellationToken.None, CompositionOutputFor(write));

        problem.ShouldBeNull();
        App.UnitOfWork.Commits.Count.ShouldBe(commits + 1);
        _clock.Racing.ShouldBeTrue();
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task GivenTheLimitPassingAsTheBodyIsRead_WhenAWriteDecodes_ThenItIsTheExistingLimitRefusalAndNothingIsCommitted(string write)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView existing = await CreateAsync(ehr);
        int commits = App.UnitOfWork.Commits.Count;
        var flat = new RecordingFlat { BeforeRead = () => _clock.Racing = true };

        OpenEhrProblem problem = await WriteAsync(write, ehr, existing, CancellationToken.None, flat: flat) ?? throw new ShouldAssertException("Committed.");

        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(
            [(write == "contribution" ? "versions[0]: " : string.Empty) + "The body exceeds a limit of the simplified format. (work-limit)"]);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task GivenTheLimitPassingAsTheCommittedCopyIsRendered_WhenAWriteAnswersInFlat_ThenItIsTheExistingNotAcceptableAndNothingIsCommitted(string write)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView existing = await CreateAsync(ehr);
        int commits = App.UnitOfWork.Commits.Count;
        var flat = new RecordingFlat { BeforeWrite = () => _clock.Racing = true };

        OpenEhrProblem problem = await WriteAsync(write, ehr, existing, CancellationToken.None, new CompositionOutput.Flat(), flat)
            ?? throw new ShouldAssertException("Committed.");

        problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe("The composition cannot be represented in the requested format; nothing was committed.");
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Theory]
    [InlineData(SdtShape.Flat)]
    [InlineData(SdtShape.Structured)]
    public async Task GivenDecodeSpendsThreeOfFiveSeconds_WhenResponseEncodingSpendsTheRemainingTwo_ThenTheStoreIsNotSubmitted(SdtShape shape)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;
        var flat = new RecordingFlat
        {
            BeforeRead = () => _clock.AdvanceOnNextPoll(TimeSpan.FromSeconds(3)),
            BeforeWrite = () => _clock.AdvanceOnNextPoll(TimeSpan.FromSeconds(2)),
        };
        var structured = new RecordingStructured(() => _clock.AdvanceOnNextPoll(TimeSpan.FromSeconds(2)));
        var handler = new CreateFormattedCompositionHandler(
            App.Store, App.Store, App.UnitOfWork, App.SystemIds, App.Options, App.Time,
            App.Templates, App.CodeMemberships, flat, structured, _fixture.SdtOptions);
        CompositionOutput output = shape == SdtShape.Flat ? new CompositionOutput.Flat() : new CompositionOutput.Structured();

        OpenEhrResult<FormattedCompositionView> result = await handler.HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields()), AuditInput.Empty, output),
            CancellationToken.None);

        (shape == SdtShape.Flat ? flat.Writes : structured.Writes).ShouldHaveSingleItem().MaxElapsedTime.ShouldBe(TimeSpan.FromSeconds(2));
        result.Problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe(
            "The composition cannot be represented in the requested format; nothing was committed.");
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenThreeVersionsEachTakingTwoSeconds_WhenCommittedWithFiveSeconds_ThenTheThirdIsRefusedAndNothingIsStored()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;
        var uid = Guid.NewGuid();
        var flat = new RecordingFlat
        {
            BeforeRead = () => _clock.AdvanceOnNextPoll(TimeSpan.FromSeconds(2)),
        };
        var command = new CommitSdtContributionCommand(
            Tenant, ehr.EhrId, SdtTemplateId, SdtShape.Flat,
            [
                new SdtContributionVersion(FlatBody(FlatFields("One")), null, ApplicationHarness.ChangeType(Creation)),
                new SdtContributionVersion(FlatBody(FlatFields("Two")), null, ApplicationHarness.ChangeType(Creation)),
                new SdtContributionVersion(FlatBody(FlatFields("Three")), null, ApplicationHarness.ChangeType(Creation)),
            ],
            AuditInput.Empty) with { ContributionUid = uid };

        OpenEhrResult<SdtContributionView> result = await ContributionHandler(flat).HandleAsync(command, CancellationToken.None);

        result.IsSuccess.ShouldBeFalse("the three decodes share one five-second allowance");
        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(
            ["versions[2]: The body exceeds a limit of the simplified format. (work-limit)"]);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await App.Store.ExistsAsync(Tenant, uid, CancellationToken.None)).ShouldBeFalse();
    }

    [Fact]
    public async Task GivenTheLimitPassingAsAStoredCompositionIsRendered_WhenItIsReadAsFlat_ThenItIsTheExistingNotAcceptable()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        var flat = new RecordingFlat { BeforeWrite = () => _clock.Racing = true };

        OpenEhrResult<SdtCompositionView> result = await new GetSdtCompositionHandler(
            App.GetComposition, App.Templates, flat, new StructuredFormat(), _fixture.SdtOptions, App.Time).HandleAsync(
            new GetSdtCompositionQuery(Tenant, ehr.EhrId, created.Uid.ObjectIdPart, null, new CompositionOutput.Flat()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe("The composition cannot be represented in the requested format.");
    }

    [Fact]
    public async Task GivenTheLimitPassingOnceTheWebTemplateIsGenerated_WhenTheExampleIsRequested_ThenItIsTheExistingInvalidNamingTheWorkLimit()
    {
        await _fixture.ProvisionAsync(OptXml);
        int start = _clock.Reads;
        (await WebTemplateHandler().HandleAsync(new GetWebTemplateQuery(Tenant, SdtTemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        int generation = _clock.Reads - start;
        start = _clock.Reads;
        // The example coordinator reads the attempt's start and remaining time before entering web-template generation.
        _clock.OnRead = read => _clock.Racing |= read > start + 2 + generation;

        OpenEhrResult<TemplateExampleDocument> result = await ExampleHandler().HandleAsync(
            new GetTemplateExampleQuery(Tenant, SdtTemplateId, null, null, new CompositionOutput.CanonicalJson()), CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe(
            ["The template's example cannot be constructed: the example exceeds a limit of the server. (work-limit)"]);
    }

    [Fact]
    public async Task GivenGenerationAndEncodingEachTakeThreeSeconds_WhenAFlatExampleHasFiveSeconds_ThenEncodingIsRefused()
    {
        await _fixture.ProvisionAsync(ExampleOpt.Template(SdtTemplateId));
        // After the coordinator's two reads and the generator's start, advance at the generator's first poll.
        _clock.AdvanceAfterReads(4, TimeSpan.FromSeconds(3));
        var flat = new RecordingFlat { BeforeWrite = () => _clock.AdvanceOnNextPoll(TimeSpan.FromSeconds(3)) };

        OpenEhrResult<TemplateExampleDocument> result = await ExampleHandler(flat).HandleAsync(
            new GetTemplateExampleQuery(Tenant, SdtTemplateId, null, null, new CompositionOutput.Flat()), CancellationToken.None);

        result.IsSuccess.ShouldBeFalse("generation and encoding share one five-second allowance");
        result.Problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe(
            "The example cannot be represented in the requested format.");
        flat.Writes.ShouldHaveSingleItem().MaxElapsedTime.ShouldBe(TimeSpan.FromSeconds(2));
    }

    [Theory]
    [MemberData(nameof(Writes))]
    public async Task GivenARequestToken_WhenAWriteReadsItsBody_ThenTheReadIsGivenItWithTheOperatorsLimitAndTheHostsClock(string write)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView existing = await CreateAsync(ehr);
        using var source = new CancellationTokenSource();
        var flat = new RecordingFlat();

        (await WriteAsync(write, ehr, existing, source.Token, flat: flat)).ShouldBeNull();

        SdtFormatOptions read = flat.Reads.ShouldHaveSingleItem();
        (read.CancellationToken, read.MaxElapsedTime, read.WorkClock).ShouldBe((source.Token, Limit, (TimeProvider)_clock));
    }

    [Fact]
    public async Task GivenTheRequestCanceledAsAStoredCompositionIsRendered_WhenItIsReadAsFlat_ThenTheCodecObservesTheRequestsTokenAtItsCharge()
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView created = await CreateAsync(ehr);
        using var source = new CancellationTokenSource();
        var flat = new RecordingFlat { BeforeWrite = source.Cancel };

        var canceled = await Should.ThrowAsync<OperationCanceledException>(() => new GetSdtCompositionHandler(
            App.GetComposition, App.Templates, flat, new StructuredFormat(), _fixture.SdtOptions, App.Time).HandleAsync(
            new GetSdtCompositionQuery(Tenant, ehr.EhrId, created.Uid.ObjectIdPart, null, new CompositionOutput.Flat()), source.Token));

        canceled.CancellationToken.ShouldBe(source.Token);
        flat.WriteCanceled.ShouldNotBeNull().CancellationToken.ShouldBe(source.Token);
        flat.Writes.ShouldHaveSingleItem().CancellationToken.ShouldBe(source.Token);
    }

    [Theory]
    [InlineData("create")]
    [InlineData("update")]
    public async Task GivenTheRequestCanceledAsTheCommittedCopyIsRendered_WhenAWriteAnswersInFlat_ThenTheCodecObservesTheRequestsTokenAndNothingIsCommitted(string write)
    {
        EhrView ehr = await _fixture.ProvisionAsync(OptXml);
        VersionView existing = await CreateAsync(ehr);
        int commits = App.UnitOfWork.Commits.Count;
        using var source = new CancellationTokenSource();
        var flat = new RecordingFlat { BeforeWrite = source.Cancel };

        var canceled = await Should.ThrowAsync<OperationCanceledException>(
            () => WriteAsync(write, ehr, existing, source.Token, new CompositionOutput.Flat(), flat));

        canceled.CancellationToken.ShouldBe(source.Token);
        flat.WriteCanceled.ShouldNotBeNull().CancellationToken.ShouldBe(source.Token);
        flat.Writes.ShouldHaveSingleItem().CancellationToken.ShouldBe(source.Token);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public void GivenOnlyTheSettings_WhenTheFactoryIsConstructedWithItsEarlierConstructor_ThenItMeasuresOnTheSystemClock()
    {
        var factory = new SdtFormatOptionsFactory(new SdtSettings(new SdtOptions { MaxElapsedTime = Limit }));

        SdtFormatOptions codec = factory.Create(App.Time.GetUtcNow());

        (codec.MaxElapsedTime, codec.WorkClock).ShouldBe((Limit, TimeProvider.System));
        factory.CreateWebTemplate(CancellationToken.None).WorkClock.ShouldBe(TimeProvider.System);
    }

    private static CompositionOutput CompositionOutputFor(string write) => write == "contribution" ? new CompositionOutput.None() : new CompositionOutput.Flat();

    private async Task<VersionView> CreateAsync(EhrView ehr) =>
        (await _fixture.CreateHandler().HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields()), AuditInput.Empty, new CompositionOutput.None()),
            CancellationToken.None)).Value.Version;

    /// <summary>Runs <paramref name="write"/> of a FLAT body; null when it committed, else its problem.</summary>
    private async Task<OpenEhrProblem?> WriteAsync(
        string write, EhrView ehr, VersionView existing, CancellationToken cancellationToken, CompositionOutput? output = null, IFlatFormat? flat = null)
    {
        output ??= new CompositionOutput.None();
        switch (write)
        {
            case "create":
                OpenEhrResult<FormattedCompositionView> created = await _fixture.CreateHandler(flat: flat).HandleAsync(
                    new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields("Created")), AuditInput.Empty, output), cancellationToken);
                return created.IsSuccess ? null : created.Problem;
            case "update":
                OpenEhrResult<FormattedCompositionView> updated = await _fixture.UpdateHandler(flat: flat).HandleAsync(
                    new UpdateFormattedCompositionCommand(
                        Tenant, ehr.EhrId, Guid.Parse(existing.Uid.ObjectIdPart), existing.Uid, FlatBody(FlatFields("Updated")), AuditInput.Empty, output),
                    cancellationToken);
                return updated.IsSuccess ? null : updated.Problem;
            default:
                OpenEhrResult<SdtContributionView> committed = await ContributionHandler(flat).HandleAsync(
                    new CommitSdtContributionCommand(
                        Tenant, ehr.EhrId, SdtTemplateId, SdtShape.Flat, [new SdtContributionVersion(FlatBody(FlatFields("Contributed")), null, ApplicationHarness.ChangeType(Creation))], AuditInput.Empty),
                    cancellationToken);
                return committed.IsSuccess ? null : committed.Problem;
        }
    }

    private GetWebTemplateHandler WebTemplateHandler() => new(App.Templates, _fixture.SdtOptions);

    private GetTemplateExampleHandler ExampleHandler(IFlatFormat? flat = null) =>
        new(App.Templates, App.CodeMemberships, App.Options, App.SystemIds, App.Time, flat ?? new FlatFormat(), new StructuredFormat(), _fixture.SdtOptions);

    private CommitSdtContributionHandler ContributionHandler(IFlatFormat? flat) =>
        new(
            App.Store,
            App.Store,
            App.Store,
            App.UnitOfWork,
            App.SystemIds,
            App.Options,
            App.Time,
            App.Templates,
            App.CodeMemberships,
            flat ?? new FlatFormat(),
            new StructuredFormat(),
            _fixture.SdtOptions);

    /// <summary>A work clock that stands still until it races; then each read is a full limit later than the one before.</summary>
    private sealed class RacingClock : TimeProvider
    {
        private long _now;
        private int _advanceAt;
        private TimeSpan _advanceBy;

        public bool Racing { get; set; }

        public int Reads { get; private set; }

        public System.Action<int>? OnRead { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        // The codec reads its start first, then polls. Move the clock at that poll, not at the start.
        public void AdvanceOnNextPoll(TimeSpan elapsed) => AdvanceAfterReads(2, elapsed);

        public void AdvanceAfterReads(int reads, TimeSpan elapsed) => (_advanceAt, _advanceBy) = (Reads + reads, elapsed);

        public override long GetTimestamp()
        {
            Reads++;
            OnRead?.Invoke(Reads);
            if (Racing)
            {
                _now += Limit.Ticks;
            }

            if (Reads == _advanceAt)
            {
                _now += _advanceBy.Ticks;
            }

            return _now;
        }
    }

    /// <summary>The FLAT format, recording the options of every read and running a hook before each read and write.</summary>
    private sealed class RecordingFlat : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public List<SdtFormatOptions> Reads { get; } = [];

        public List<SdtFormatOptions> Writes { get; } = [];

        /// <summary>Gets the cancellation the inner codec raised from within its write, if any.</summary>
        public OperationCanceledException? WriteCanceled { get; private set; }

        public System.Action? BeforeRead { get; init; }

        public System.Action? BeforeWrite { get; init; }

        public SdtReadResult Read(System.Text.Json.JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Reads.Add(options!);
            BeforeRead?.Invoke();
            return _inner.Read(input, webTemplate, options);
        }

        public System.Text.Json.JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Writes.Add(options!);
            BeforeWrite?.Invoke();
            try
            {
                return _inner.Write(composition, webTemplate, options);
            }
            catch (OperationCanceledException canceled)
            {
                WriteCanceled = canceled;
                throw;
            }
        }
    }

    private sealed class RecordingStructured(System.Action beforeWrite) : IStructuredFormat
    {
        private readonly StructuredFormat _inner = new();

        public List<SdtFormatOptions> Writes { get; } = [];

        public SdtReadResult Read(System.Text.Json.JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Read(input, webTemplate, options);

        public System.Text.Json.JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Writes.Add(options!);
            beforeWrite();
            return _inner.Write(composition, webTemplate, options);
        }
    }
}
