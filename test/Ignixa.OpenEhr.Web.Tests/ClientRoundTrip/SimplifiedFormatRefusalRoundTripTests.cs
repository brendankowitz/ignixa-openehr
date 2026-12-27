// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using System.Text.Json;
using Autofac;
using Ignixa.OpenEhr.Client;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;
using static Ignixa.OpenEhr.Web.Tests.ClientRoundTrip.SimplifiedFields;

namespace Ignixa.OpenEhr.Web.Tests.ClientRoundTrip;

/// <summary>
/// Simplified-format writes the real host refuses, as the client surfaces them: a composition the template refuses (422), the
/// same composition in a contribution (400, nothing of the contribution committed), and a write whose representation cannot be
/// produced (406, nothing committed). The C# snippet of the "Outcomes" part of the client docs' "Simplified formats" section is
/// a verbatim excerpt of these tests.
/// </summary>
public sealed class SimplifiedFormatRefusalRoundTripTests
{
    private const string TemplateId = ClientFixtures.EvaluationTemplateId;

    [Fact]
    public async Task GivenAFlatCompositionWithoutARequiredField_WhenCreated_Then422WhoseErrorEndsWithTheFormatsCode()
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        const string templateId = TemplateId;
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(templateId, OpenEhrSimplifiedFormat.Flat)).Value;
        OpenEhrSimplifiedComposition withoutComposer = WithoutFlatField(example, "composer");

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.CreateSimplifiedCompositionAsync(ehrId, templateId, withoutComposer));
        OpenEhrErrorDetail reason = refused.Errors.Single();   // "A field the template requires is missing. (missing-required)", Code "422"

        refused.StatusCode.ShouldBe(HttpStatusCode.UnprocessableEntity);
        refused.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        refused.ServerMessage.ShouldBe("The request content is not acceptable openEHR content.");
        refused.Code.ShouldBe(422);
        reason.Message.ShouldBe("A field the template requires is missing. (missing-required)");
        reason.Message.ShouldEndWith("(missing-required)");
        reason.Code.ShouldBe("422");
        refused.Message.ShouldNotContain("missing");
        refused.Message.ShouldNotContain("acceptable");
    }

    [Fact]
    public async Task GivenASimplifiedContributionWithAnUnprocessableVersion_WhenCommitted_Then400NamingTheVersionAndNothingIsCommitted()
    {
        await using WebFactory factory = ClientHosts.SimplifiedFormats();
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(TemplateId, OpenEhrSimplifiedFormat.Flat)).Value;
        string existing = (await client.CreateSimplifiedCompositionAsync(ehrId, TemplateId, example)).ETag!;
        var contribution = new OpenEhrNewSimplifiedContribution(
            OpenEhrSimplifiedFormat.Flat,
            [
                new OpenEhrSimplifiedVersion(WithComposerName(example, "Dr. Revised"), Code("complete", "532"), Audit("modification", "251"))
                {
                    PrecedingVersionUid = existing,
                },
                new OpenEhrSimplifiedVersion(WithoutFlatField(example, "composer"), Code("complete", "532"), Audit("creation", "249")),
            ],
            Audit("creation", "249"));

        OpenEhrApiException refused = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.CreateSimplifiedContributionAsync(ehrId, TemplateId, contribution, OpenEhrReturn.Representation));
        OpenEhrResponse<OpenEhrSimplifiedComposition?> unchanged = await client.GetSimplifiedCompositionAsync(
            ehrId, ClientFixtures.ObjectIdOf(existing), OpenEhrSimplifiedFormat.Flat);

        refused.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        refused.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
        refused.ServerMessage.ShouldBe("The request content is not acceptable openEHR content.");
        refused.Code.ShouldBe(400);
        OpenEhrErrorDetail reason = refused.Errors.ShouldHaveSingleItem();
        reason.Message.ShouldBe("versions[1]: A field the template requires is missing. (missing-required)");
        reason.Message.ShouldEndWith("(missing-required)");
        reason.Code.ShouldBe("400");
        unchanged.ETag.ShouldBe(existing);
        ComposerName(unchanged.Value.ShouldNotBeNull()).ShouldBe("Example composer");
    }

    // The server renders a FLAT or STRUCTURED answer before it commits, so one it cannot render is a 406 with nothing stored. A
    // real composition that decodes but cannot be rendered is not reachable with the shipped limits (a key or value the render
    // would refuse is refused by the decoder first, as 422), so the codec here lets the SDT deadline expire as rendering starts,
    // the server's own path for a render that does not finish (Api.Tests' SdtLimitEndpointsTests does the same).
    [Fact]
    public async Task GivenARepresentationTheServerCannotRender_WhenCreatedOrUpdatedWithReturnRepresentation_Then406AndNothingIsCommitted()
    {
        var clock = new DeadlineClock();
        var codec = new FlatProbe();
        await using WebFactory factory = ClientHosts.SimplifiedFormats().WithContainer(builder =>
        {
            builder.RegisterInstance(clock).As<TimeProvider>();
            builder.RegisterInstance(codec).As<IFlatFormat>();
        });
        using HttpClient http = factory.CreateClient();
        OpenEhrClient client = ClientHosts.Client(http, factory);
        const string templateId = TemplateId;
        await client.UploadTemplateAsync(ClientFixtures.EvaluationTemplate);
        string ehrId = (await client.CreateEhrAsync()).ETag!;
        OpenEhrSimplifiedComposition example = (await client.GetTemplateExampleAsync(templateId, OpenEhrSimplifiedFormat.Flat)).Value;
        string existing = (await client.CreateSimplifiedCompositionAsync(ehrId, templateId, example)).ETag!;
        var proposed = new List<string?>();
        codec.BeforeWrite = composition =>
        {
            proposed.Add(composition.Uid?.Value);
            clock.Expiring = true;
        };

        OpenEhrApiException created = await Should.ThrowAsync<OpenEhrApiException>(
            () => client.CreateSimplifiedCompositionAsync(ehrId, templateId, example, returnPreference: OpenEhrReturn.Representation));
        clock.Expiring = false;
        OpenEhrApiException updated = await Should.ThrowAsync<OpenEhrApiException>(() => client.UpdateSimplifiedCompositionAsync(
            ehrId, ClientFixtures.ObjectIdOf(existing), existing, templateId, example, returnPreference: OpenEhrReturn.Representation));
        clock.Expiring = false;
        codec.BeforeWrite = null;
        OpenEhrApiException neverStored = await Should.ThrowAsync<OpenEhrApiException>(() => client.GetCompositionAsync(ehrId, proposed[0]!));
        OpenEhrResponse<OpenEhrSimplifiedComposition?> latest = await client.GetSimplifiedCompositionAsync(
            ehrId, ClientFixtures.ObjectIdOf(existing), OpenEhrSimplifiedFormat.Flat);

        foreach (OpenEhrApiException refused in new[] { created, updated })
        {
            refused.StatusCode.ShouldBe(HttpStatusCode.NotAcceptable);
            refused.Reason.ShouldBe(OpenEhrFailureReason.Rejected);
            refused.ServerMessage.ShouldBe("The requested media type is not supported.");
            refused.Code.ShouldBe(406);
            refused.Errors.ShouldBeEmpty();
        }

        proposed.Count.ShouldBe(2);
        proposed[0].ShouldNotBeNullOrEmpty();
        proposed[1].ShouldBe(existing[..^1] + "2");
        neverStored.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        latest.ETag.ShouldBe(existing);
    }

    private static OpenEhrUpdateAudit Audit(string changeType, string code) => new(Code(changeType, code), new PartySelf());

    private static DvCodedText Code(string value, string code) => new()
    {
        Value = value,
        DefiningCode = new CodePhrase { TerminologyId = new TerminologyId { Value = "openehr" }, CodeString = code },
    };

    // The SDT deadline is measured with GetTimestamp: while Expiring, every reading is a minute later than the one before.
    private sealed class DeadlineClock : TimeProvider
    {
        private long _timestamp;

        public bool Expiring { get; set; }

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Expiring
            ? Interlocked.Add(ref _timestamp, TimeSpan.TicksPerMinute)
            : Interlocked.Read(ref _timestamp);
    }

    // The shipped FLAT codec, with a hook that runs when the server starts rendering a composition.
    private sealed class FlatProbe : IFlatFormat
    {
        private readonly FlatFormat _inner = new();

        public Action<Rm.Composition>? BeforeWrite { get; set; }

        public SdtReadResult Read(JsonElement input, WebTemplate webTemplate, SdtFormatOptions? options = null) =>
            _inner.Read(input, webTemplate, options);

        public JsonElement Write(Rm.Composition composition, WebTemplate webTemplate, SdtFormatOptions? options = null)
        {
            BeforeWrite?.Invoke(composition);
            return _inner.Write(composition, webTemplate, options);
        }
    }
}
