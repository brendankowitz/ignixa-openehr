// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Contributions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Compositions;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Application.Tests.Compositions.FormattedCompositionFixture;

namespace Ignixa.OpenEhr.Application.Tests.Sdt;

/// <summary>
/// M1-F96: a simplified-format attempt and an example request share one elapsed-time window, and each stage is given only
/// what is left. When the window has run out exactly as a stage would start, that stage is not entered: the answer is
/// the request's existing limit problem, never the exception a limit of zero would raise when the stage's options are
/// built. When part of it is left, a stage that spends more than that part expires, even though the full limit would
/// have let it finish. The work clock is scripted by the number of times it is read, so nothing depends on host speed.
/// </summary>
public sealed class SdtExpiredWindowTests
{
    private const string NotExpressible = "The template cannot be expressed as a web template.";
    private const string BodyWorkLimit = "The body exceeds a limit of the simplified format. (work-limit)";
    private const string NotConstructible = "The template's example cannot be constructed.";
    private const string ExampleWorkLimit = "The template's example cannot be constructed: the example exceeds a limit of the server. (work-limit)";
    private const string Creation = "249";

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan Part = TimeSpan.FromSeconds(3);

    private readonly ScriptedClock _clock = new();
    private readonly FormattedCompositionFixture _fixture;

    public SdtExpiredWindowTests() => _fixture = new FormattedCompositionFixture(_clock, Limit);

    private ApplicationHarness App => _fixture.App;

    // A create's attempt reads its start (1), then the time left as it enters generation (2); the generator reads its own
    // start (3) and polls at its first charge (4).
    [Fact]
    public async Task GivenTheWindowSpentAsAWriteEntersGeneration_WhenItDecodes_ThenGenerationIsNotEnteredAndTheAnswerIsNotExpressible()
    {
        EhrView ehr = await ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;
        _clock.AdvanceAtRead(2, Limit);

        OpenEhrProblem problem = await CreateAsync(ehr, new CompositionOutput.None());

        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotExpressible]);
        _clock.Reads.ShouldBe(2);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    [Fact]
    public async Task GivenPartOfTheWindowLeftAsAWriteEntersGeneration_WhenGenerationSpendsMore_ThenGenerationExpires()
    {
        EhrView ehr = await ProvisionAsync(OptXml);
        _clock.AdvanceAtRead(2, Part);
        _clock.AdvanceAtRead(4, Part);

        OpenEhrProblem problem = await CreateAsync(ehr, new CompositionOutput.None());

        // With the full limit, generation would finish and the decode after it would be refused instead.
        problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe([NotExpressible]);
    }

    [Fact]
    public async Task GivenTheWindowSpentByTheFirstDecode_WhenAContributionDecodesTheSecond_ThenItIsNotEnteredAndTheAnswerIsItsLabelledLimit()
    {
        EhrView ehr = await ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;
        var uid = Guid.NewGuid();
        var flat = new HookedFlat { AfterRead = () => _clock.Advance(Limit) };
        var command = new CommitSdtContributionCommand(
            Tenant, ehr.EhrId, SdtTemplateId, SdtShape.Flat,
            [
                new SdtContributionVersion(FlatBody(FlatFields("One")), null, ApplicationHarness.ChangeType(Creation)),
                new SdtContributionVersion(FlatBody(FlatFields("Two")), null, ApplicationHarness.ChangeType(Creation)),
            ],
            AuditInput.Empty) with { ContributionUid = uid };

        OpenEhrResult<SdtContributionView> result = await ContributionHandler(flat).HandleAsync(command, CancellationToken.None);

        result.Problem.ShouldBeOfType<OpenEhrProblem.Unprocessable>().Errors.ShouldBe(["versions[1]: " + BodyWorkLimit]);
        flat.Reads.ShouldBe(1);
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
        (await App.Store.ExistsAsync(Tenant, uid, CancellationToken.None)).ShouldBeFalse();
    }

    [Theory]
    [InlineData(SdtShape.Flat)]
    [InlineData(SdtShape.Structured)]
    public async Task GivenTheWindowSpentByTheDecode_WhenAWriteAnswersInASimplifiedFormat_ThenTheRenderIsNotEnteredAndNothingIsCommitted(SdtShape shape)
    {
        EhrView ehr = await ProvisionAsync(OptXml);
        int commits = App.UnitOfWork.Commits.Count;
        var flat = new HookedFlat { AfterRead = () => _clock.Advance(Limit) };
        var structured = new HookedStructured();
        CompositionOutput output = shape == SdtShape.Flat ? new CompositionOutput.Flat() : new CompositionOutput.Structured();

        OpenEhrProblem problem = await CreateAsync(ehr, output, flat, structured);

        problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe(
            "The composition cannot be represented in the requested format; nothing was committed.");
        (flat.Writes, structured.Writes).ShouldBe((0, 0));
        App.UnitOfWork.Commits.Count.ShouldBe(commits);
    }

    // An example request reads its start (1), then the time left as it enters web template generation (2); the generator
    // reads its own start (3) and polls at its first charge (4).
    [Fact]
    public async Task GivenTheWindowSpentAsAnExampleEntersWebTemplateGeneration_WhenRequested_ThenGenerationIsNotEnteredAndTheExampleIsNotConstructible()
    {
        await ProvisionAsync(ExampleOpt.Template(SdtTemplateId));
        _clock.AdvanceAtRead(2, Limit);

        OpenEhrResult<TemplateExampleDocument> result = await ExampleAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotConstructible]);
        _clock.Reads.ShouldBe(2);
    }

    [Fact]
    public async Task GivenPartOfTheWindowLeftAsAnExampleEntersWebTemplateGeneration_WhenGenerationSpendsMore_ThenGenerationExpires()
    {
        await ProvisionAsync(ExampleOpt.Template(SdtTemplateId));
        _clock.AdvanceAtRead(2, Part);
        _clock.AdvanceAtRead(4, Part);

        OpenEhrResult<TemplateExampleDocument> result = await ExampleAsync(new CompositionOutput.CanonicalJson());

        // With the full limit, web template generation would finish and the example generation after it would be refused.
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([NotConstructible]);
    }

    // After web template generation's own reads, the request reads the time left as it enters example generation, then
    // the example generator reads its start and polls at its first charge.
    [Fact]
    public async Task GivenTheWindowSpentAsTheExampleIsGenerated_WhenRequested_ThenExampleGenerationIsNotEnteredAndTheAnswerIsTheWorkLimit()
    {
        await ProvisionAsync(ExampleOpt.Template(SdtTemplateId));
        int entered = 2 + await WebTemplateGenerationReadsAsync() + 1;
        _clock.AdvanceAtRead(entered, Limit);

        OpenEhrResult<TemplateExampleDocument> result = await ExampleAsync(new CompositionOutput.CanonicalJson());

        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([ExampleWorkLimit]);
        _clock.Reads.ShouldBe(entered);
    }

    [Fact]
    public async Task GivenPartOfTheWindowLeftAsTheExampleIsGenerated_WhenExampleGenerationSpendsMore_ThenItExpires()
    {
        await ProvisionAsync(ExampleOpt.Template(SdtTemplateId));
        int entered = 2 + await WebTemplateGenerationReadsAsync() + 1;
        _clock.AdvanceAtRead(entered, Part);
        _clock.AdvanceAtRead(entered + 2, Part);

        OpenEhrResult<TemplateExampleDocument> result = await ExampleAsync(new CompositionOutput.CanonicalJson());

        // With the full limit, the example would be generated and answered: canonical JSON has no render stage to refuse it.
        result.Problem.ShouldBeOfType<OpenEhrProblem.Invalid>().Errors.ShouldBe([ExampleWorkLimit]);
    }

    [Fact]
    public async Task GivenTheWindowSpentAsTheExampleIsRendered_WhenRequestedAsFlat_ThenTheRenderIsNotEnteredAndTheAnswerIsNotAcceptable()
    {
        await ProvisionAsync(ExampleOpt.Template(SdtTemplateId));

        // A canonical JSON example reads the clock in every stage but the render; the FLAT render reads it once more first.
        (await ExampleAsync(new CompositionOutput.CanonicalJson())).IsSuccess.ShouldBeTrue();
        int beforeRender = _clock.Reads;
        _clock.Restart();
        _clock.AdvanceAtRead(beforeRender + 1, Limit);
        var flat = new HookedFlat();

        OpenEhrResult<TemplateExampleDocument> result = await ExampleAsync(new CompositionOutput.Flat(), flat);

        result.Problem.ShouldBeOfType<OpenEhrProblem.NotAcceptable>().Message.ShouldBe("The example cannot be represented in the requested format.");
        flat.Writes.ShouldBe(0);
        _clock.Reads.ShouldBe(beforeRender + 1);
    }

    // Reads of the clock count from the request under test.
    private async Task<EhrView> ProvisionAsync(string optXml)
    {
        EhrView ehr = await _fixture.ProvisionAsync(optXml);
        _clock.Restart();
        return ehr;
    }

    private async Task<OpenEhrProblem> CreateAsync(
        EhrView ehr, CompositionOutput output, IFlatFormat? flat = null, IStructuredFormat? structured = null)
    {
        var handler = new CreateFormattedCompositionHandler(
            App.Store, App.Store, App.UnitOfWork, App.SystemIds, App.Options, App.Time,
            App.Templates, App.CodeMemberships, flat ?? new FlatFormat(), structured ?? new StructuredFormat(), _fixture.SdtOptions);
        OpenEhrResult<FormattedCompositionView> result = await handler.HandleAsync(
            new CreateFormattedCompositionCommand(Tenant, ehr.EhrId, FlatBody(FlatFields()), AuditInput.Empty, output), CancellationToken.None);
        result.IsSuccess.ShouldBeFalse("the write was committed");
        return result.Problem;
    }

    private Task<OpenEhrResult<TemplateExampleDocument>> ExampleAsync(CompositionOutput output, IFlatFormat? flat = null) =>
        new GetTemplateExampleHandler(
            App.Templates, App.CodeMemberships, App.Options, App.SystemIds, App.Time, flat ?? new FlatFormat(), new StructuredFormat(), _fixture.SdtOptions)
            .HandleAsync(new GetTemplateExampleQuery(Tenant, SdtTemplateId, null, null, output), CancellationToken.None);

    // The clock reads of one generation of the provisioned template's web template, which the example generates the same way.
    private async Task<int> WebTemplateGenerationReadsAsync()
    {
        (await new GetWebTemplateHandler(App.Templates, _fixture.SdtOptions)
            .HandleAsync(new GetWebTemplateQuery(Tenant, SdtTemplateId), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        int reads = _clock.Reads;
        _clock.Restart();
        return reads;
    }

    private CommitSdtContributionHandler ContributionHandler(IFlatFormat flat) =>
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
            flat,
            new StructuredFormat(),
            _fixture.SdtOptions);

    /// <summary>A work clock that stands still, except where the test moves it: now, or as a given read is answered.</summary>
    private sealed class ScriptedClock : TimeProvider
    {
        private readonly Dictionary<int, TimeSpan> _advances = [];
        private long _now;

        public int Reads { get; private set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public void Advance(TimeSpan elapsed) => _now += elapsed.Ticks;

        /// <summary>Moves the clock by <paramref name="elapsed"/> as it answers its <paramref name="read"/>th read (counted from 1).</summary>
        public void AdvanceAtRead(int read, TimeSpan elapsed) => _advances[read] = elapsed;

        /// <summary>Counts reads from zero again and drops the script; the time already passed stays.</summary>
        public void Restart()
        {
            Reads = 0;
            _advances.Clear();
        }

        public override long GetTimestamp()
        {
            Reads++;
            if (_advances.TryGetValue(Reads, out TimeSpan elapsed))
            {
                _now += elapsed.Ticks;
            }

            return _now;
        }
    }

    private sealed class HookedFlat : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public int Reads { get; private set; }

        public int Writes { get; private set; }

        public System.Action? AfterRead { get; init; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Reads++;
            SdtReadResult read = _inner.Read(input, webTemplate, options);
            AfterRead?.Invoke();
            return read;
        }

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Writes++;
            return _inner.Write(composition, webTemplate, options);
        }
    }

    private sealed class HookedStructured : IStructuredFormat
    {
        private readonly StructuredFormat _inner = new();

        public int Writes { get; private set; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Read(input, webTemplate, options);

        public JsonElement Write(Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            Writes++;
            return _inner.Write(composition, webTemplate, options);
        }
    }
}
