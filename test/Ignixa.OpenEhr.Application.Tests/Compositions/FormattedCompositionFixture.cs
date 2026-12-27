// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text;
using System.Text.Json;
using Ignixa.OpenEhr.Application.Compositions;
using Ignixa.OpenEhr.Application.Ehrs;
using Ignixa.OpenEhr.Application.Sdt;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.Application.Tests.Templates;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Sdt;

namespace Ignixa.OpenEhr.Application.Tests.Compositions;

/// <summary>
/// The formatted composition handlers over an <see cref="ApplicationHarness"/>, with a template whose web template reads
/// and writes the test bodies here, and operator terminology rows for the composition category and setting, so a body
/// that leaves them out is completed from the template and the context defaults.
/// </summary>
public sealed class FormattedCompositionFixture
{
    public const string SdtTemplateId = "ignixa_sdt.en.v1";

    /// <summary>The start time every full test body states.</summary>
    public const string StartTime = "2026-01-01T00:00:00Z";

    public static readonly TenantId Tenant = ApplicationHarness.TenantA;

    /// <summary>The test template, constraining the composition category to event (433).</summary>
    public static readonly string OptXml = OptText.TestTemplate(SdtTemplateId, string.Empty);

    public FormattedCompositionFixture()
        : this(TimeProvider.System)
    {
    }

    /// <summary>A fixture whose Sdt options measure their elapsed-time limit, <paramref name="maxElapsedTime"/> when given, on <paramref name="workClock"/>.</summary>
    public FormattedCompositionFixture(TimeProvider workClock, TimeSpan? maxElapsedTime = null)
    {
        SdtOptions options = new();
        if (maxElapsedTime is { } max)
        {
            options.MaxElapsedTime = max;
        }

        foreach ((string group, string code, string display) in (ReadOnlySpan<(string, string, string)>)
            [("composition category", "433", "event"), ("composition category", "431", "persistent"), ("setting", "238", "other care")])
        {
            options.TerminologyRows.Add(new SdtTerminologyRowOptions { Group = group, Language = "en", Code = code, Display = display });
        }

        SdtOptions = new SdtFormatOptionsFactory(new SdtSettings(options), workClock);
    }

    public ApplicationHarness App { get; } = new();

    public SdtFormatOptionsFactory SdtOptions { get; }

    /// <summary>The fields of a full FLAT body of the test template, by key; a test changes them before building the body.</summary>
    public static Dictionary<string, string> FlatFields(string name = "Test composition") => new(StringComparer.Ordinal)
    {
        [$"{SdtTemplateId}/_name"] = name,
        [$"{SdtTemplateId}/category|code"] = "433",
        [$"{SdtTemplateId}/category|value"] = "event",
        [$"{SdtTemplateId}/category|terminology"] = "openehr",
        [$"{SdtTemplateId}/language|code"] = "en",
        [$"{SdtTemplateId}/language|terminology"] = "ISO_639-1",
        [$"{SdtTemplateId}/territory|code"] = "NZ",
        [$"{SdtTemplateId}/territory|terminology"] = "ISO_3166-1",
        [$"{SdtTemplateId}/composer|name"] = "Test composer",
        [$"{SdtTemplateId}/context/start_time"] = StartTime,
        [$"{SdtTemplateId}/context/setting|code"] = "238",
        [$"{SdtTemplateId}/context/setting|value"] = "other care",
        [$"{SdtTemplateId}/context/setting|terminology"] = "openehr",
    };

    /// <summary>
    /// The fields of a FLAT body that states only the name and the context short forms: the category comes from the
    /// template (its only permitted code), and the context start time and setting from the context defaults.
    /// </summary>
    public static Dictionary<string, string> MinimalFlatFields(string name = "Test composition") => new(StringComparer.Ordinal)
    {
        [$"{SdtTemplateId}/_name"] = name,
        ["ctx/language"] = "en",
        ["ctx/territory"] = "NZ",
        ["ctx/composer_name"] = "Test composer",
    };

    public static SdtBody FlatBody(Dictionary<string, string> fields, string templateId = SdtTemplateId) =>
        new(templateId, SdtShape.Flat, JsonSerializer.SerializeToUtf8Bytes(fields));

    public static SdtBody RawFlatBody(string json, string templateId = SdtTemplateId) =>
        new(templateId, SdtShape.Flat, Encoding.UTF8.GetBytes(json));

    /// <summary>An audit whose resolution copies a committer and a description of <paramref name="length"/> characters through canonical JSON.</summary>
    public static AuditInput CostlyAudit(int length) =>
        new(new PartyIdentified { Name = "Committer" }, new DvText { Value = new string('d', length) });

    /// <summary>
    /// The answer of <paramref name="handle"/> and the bytes it allocates on this thread before it returns: up to its first
    /// await, so all of a refusal answered before the first await.
    /// </summary>
    public static async Task<(OpenEhrResult<T> Result, long Allocated)> AllocatedAsync<T>(Func<Task<OpenEhrResult<T>>> handle)
        where T : notnull
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        Task<OpenEhrResult<T>> handled = handle();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        handled.IsCompleted.ShouldBeTrue();
        return (await handled, allocated);
    }

    public static SdtBody StructuredBody(string name = "Test composition") =>
        new(SdtTemplateId, SdtShape.Structured, Encoding.UTF8.GetBytes(
            "{\"" + SdtTemplateId + "\":{\"_name\":[" + JsonSerializer.Serialize(name) + "],"
            + "\"category\":[{\"|code\":\"433\",\"|value\":\"event\",\"|terminology\":\"openehr\"}],"
            + "\"language\":[{\"|code\":\"en\",\"|terminology\":\"ISO_639-1\"}],"
            + "\"territory\":[{\"|code\":\"NZ\",\"|terminology\":\"ISO_3166-1\"}],"
            + "\"composer\":[{\"|name\":\"Test composer\"}],"
            + "\"context\":[{\"start_time\":[\"" + StartTime + "\"],\"setting\":[{\"|code\":\"238\",\"|value\":\"other care\",\"|terminology\":\"openehr\"}]}]}}"));

    public async Task<EhrView> ProvisionAsync(string optXml)
    {
        (await App.UploadTemplate.HandleAsync(new UploadTemplateCommand(Tenant, optXml), CancellationToken.None)).IsSuccess.ShouldBeTrue();
        return await App.CreateEhrAsync(Tenant);
    }

    public CreateFormattedCompositionHandler CreateHandler(
        IOpenEhrUnitOfWork? unitOfWork = null, IFlatFormat? flat = null, TimeProvider? time = null, TemplateCatalog? templates = null) =>
        new(
            App.Store,
            App.Store,
            unitOfWork ?? App.UnitOfWork,
            App.SystemIds,
            App.Options,
            time ?? App.Time,
            templates ?? App.Templates,
            App.CodeMemberships,
            flat ?? new FlatFormat(),
            new StructuredFormat(),
            SdtOptions);

    public UpdateFormattedCompositionHandler UpdateHandler(IOpenEhrUnitOfWork? unitOfWork = null, IFlatFormat? flat = null) =>
        new(
            App.Store,
            App.Store,
            unitOfWork ?? App.UnitOfWork,
            App.SystemIds,
            App.Options,
            App.Time,
            App.Templates,
            App.CodeMemberships,
            flat ?? new FlatFormat(),
            new StructuredFormat(),
            SdtOptions);
}
