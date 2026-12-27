// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Application.Templates;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Purge;
using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// The FHIR integration over one <see cref="InMemoryOpenEhrStore"/> and a bootstrap folder in a fresh temporary
/// directory, deleted on <see cref="Dispose"/>. <see cref="Tenant"/> is configured; <see cref="Unconfigured"/> is not.
/// <see cref="CopyBloodPressure"/> lays out the vendored blood pressure OPT and ported mappings as a tenant's
/// bootstrap folder. <see cref="Upload"/> opts in to <see cref="TemplateReuploadPolicy.ReplaceUnreferenced"/>, so tests
/// can show which templates the bootstrap protects from replacement.
/// </summary>
public sealed class FhirIntegrationHarness : IDisposable
{
    public const string SourceBaseUrl = "https://fhir.example.org/r4";
    public const string BloodPressureTemplateId = "Blood Pressure";
    public const string BloodPressureOptFile = "Blood Pressure.opt";

    /// <summary>
    /// The coded R4 blood pressure Observation of the FHIR Connect engine's round-trip tests: panel 85354-9, systolic
    /// 125 and diastolic 85 mm[Hg], with a time and a Patient subject.
    /// </summary>
    public const string BloodPressureObservation = """
        {"resourceType":"Observation","id":"bp","meta":{"versionId":"2"},"status":"final",
         "code":{"coding":[{"system":"http://loinc.org","code":"85354-9","display":"Blood pressure panel with all children optional"}],"text":"Blood pressure"},
         "subject":{"reference":"Patient/p1"},
         "effectiveDateTime":"2024-05-01T09:30:00+02:00",
         "component":[
          {"code":{"coding":[{"system":"http://loinc.org","code":"8480-6"}]},"valueQuantity":{"value":125,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}},
          {"code":{"coding":[{"system":"http://loinc.org","code":"8462-4"}]},"valueQuantity":{"value":85,"unit":"mmHg","system":"http://unitsofmeasure.org","code":"mm[Hg]"}}]}
        """;

    public static readonly TenantId Tenant = new(3);
    public static readonly TenantId Unconfigured = new(5);

    private static readonly string FixtureFolder = Path.Combine(AppContext.BaseDirectory, "fhirconnect", "blood_pressure");

    private readonly string? _link;

    /// <param name="withBootstrapPath">Whether the bootstrap path is configured.</param>
    /// <param name="language">The tenant's language.</param>
    /// <param name="carriedSecurityLabels">The tenant's carried security labels.</param>
    /// <param name="bootstrapPathIsLink">
    /// Whether the configured bootstrap path is a link to <see cref="Root"/> (a junction on Windows, which needs no
    /// privilege; a symbolic link elsewhere) rather than <see cref="Root"/> itself.
    /// </param>
    /// <param name="purgeKeys">
    /// The purge keys of the store's source-key digester, so its data can be physically deleted; null for a store without
    /// purge keys.
    /// </param>
    public FhirIntegrationHarness(
        bool withBootstrapPath = true,
        string language = "en",
        IReadOnlyList<string>? carriedSecurityLabels = null,
        bool bootstrapPathIsLink = false,
        IPurgeKeyProvider? purgeKeys = null)
    {
        Root = Path.Combine(Path.GetTempPath(), "ignixa-openehr-p22-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
        if (bootstrapPathIsLink)
        {
            _link = Root + "-link";
            CreateDirectoryLink(_link, Root);
        }

        var options = new FhirIntegrationOptions { BootstrapPath = withBootstrapPath ? _link ?? Root : null };
        var tenant = new FhirIntegrationTenantOptions
        {
            TenantId = Tenant.Value,
            SourceBaseUrl = SourceBaseUrl,
            ComposerName = "Integration composer",
            Language = language,
            Territory = "DE",
            Setting = "228",
        };
        foreach (string label in carriedSecurityLabels ?? [])
        {
            tenant.CarriedSecurityLabels.Add(label);
        }

        options.Tenants.Add(tenant);
        Settings = new FhirIntegrationSettings(options);
        Store = purgeKeys is null ? new InMemoryOpenEhrStore() : new InMemoryOpenEhrStore(new HmacSourceKeyDigester(purgeKeys), TimeProvider.System);
        Time = new ManualTimeProvider(new DateTimeOffset(2026, 12, 15, 4, 5, 6, 789, TimeSpan.Zero));
        var applicationOptions = new OpenEhrApplicationOptions();
        var uploadOptions = new TemplateUploadOptions { Reupload = TemplateReuploadPolicy.ReplaceUnreferenced };
        Upload = new UploadTemplateHandler(Store, Store, Time, new TemplateCatalog(Store, applicationOptions), applicationOptions, uploadOptions);
        Bootstrap = new BootstrapFhirConnectHandler(Settings, Store, Upload, Registry, applicationOptions, Time);
    }

    /// <summary>Gets the bootstrap path: a fresh temporary directory.</summary>
    public string Root { get; }

    public FhirIntegrationSettings Settings { get; }

    public InMemoryOpenEhrStore Store { get; }

    public ManualTimeProvider Time { get; }

    public UploadTemplateHandler Upload { get; }

    public FhirConnectEngineRegistry Registry { get; } = new();

    public BootstrapFhirConnectHandler Bootstrap { get; }

    /// <summary>Gets the transformer over <see cref="Registry"/>.</summary>
    public FhirConnectToOpenEhrTransformer Transformer => new(Registry);

    /// <summary>Gets the text of the vendored blood pressure OPT, as the bootstrap reads it.</summary>
    public static string BloodPressureOptText => File.ReadAllText(Path.Combine(FixtureFolder, "templates", BloodPressureOptFile));

    /// <summary>Gets the folder of <paramref name="tenantId"/> under the bootstrap path.</summary>
    public string TenantFolder(TenantId tenantId) => Path.Combine(Root, tenantId.Value.ToString(CultureInfo.InvariantCulture));

    /// <summary>Lays out the vendored blood pressure OPT and its ported mappings as the bootstrap folder of <paramref name="tenantId"/>.</summary>
    public void CopyBloodPressure(TenantId tenantId)
    {
        foreach (string folder in (string[])["templates", "mappings"])
        {
            string target = Path.Combine(TenantFolder(tenantId), folder);
            Directory.CreateDirectory(target);
            foreach (string file in Directory.EnumerateFiles(Path.Combine(FixtureFolder, folder)))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)));
            }
        }
    }

    /// <summary>
    /// <see cref="CopyBloodPressure"/> with mapping text an operator might consider private: the observation model's
    /// <c>description</c> mapping is renamed to <paramref name="marker"/>, its <c>with.fhir</c> quotes
    /// <paramref name="marker"/> and its <c>with.openehr</c> names a node the template does not have; and the systolic
    /// <c>value</c> mapping, about which both directions report a lossy value, is renamed to <paramref name="marker"/>
    /// followed by <c>-value</c>.
    /// </summary>
    public async Task CopyBloodPressureWithPrivateMarkerAsync(TenantId tenantId, string marker)
    {
        CopyBloodPressure(tenantId);
        string model = Path.Combine(TenantFolder(tenantId), "mappings", "blood-pressure.model.yml");
        string text = await File.ReadAllTextAsync(model, CancellationToken.None);
        const string Systolic = "- name: \"value\"";
        int systolic = text.IndexOf(Systolic, StringComparison.Ordinal);
        text = string.Concat(text.AsSpan(0, systolic), $"- name: \"{marker}-value\"", text.AsSpan(systolic + Systolic.Length));
        await File.WriteAllTextAsync(
            model,
            text.Replace("- name: \"description\"", $"- name: \"{marker}\"", StringComparison.Ordinal)
                .Replace("fhir: \"$resource.code.text\"", $"fhir: \"$resource.code.where(text = '{marker}').text\"", StringComparison.Ordinal)
                .Replace("data[at0003]/items[at0033]", "data[at0003]/items[at9999]", StringComparison.Ordinal),
            CancellationToken.None);
    }

    /// <summary>Writes <paramref name="text"/> as UTF-8 to <paramref name="relativePath"/> under the folder of <paramref name="tenantId"/>.</summary>
    public void Write(TenantId tenantId, string relativePath, string text)
    {
        string path = Path.Combine(TenantFolder(tenantId), relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    public Task<OpenEhrResult<FhirConnectBootstrapView>> BootstrapAsync(TenantId tenantId) =>
        Bootstrap.HandleAsync(new BootstrapFhirConnectCommand(tenantId), CancellationToken.None);

    /// <summary>
    /// The caller metadata of the FHIR Connect engine tests (<c>PlanFixture.Context</c>) for <paramref name="templateId"/>:
    /// PARTY_SELF composer and subject, English, Germany, event, other care, UTF-8.
    /// </summary>
    public static ConstructionContext Context(string templateId) =>
        new(
            new PartySelf(),
            new PartySelf(),
            Code("ISO_639-1", "en"),
            Code("ISO_3166-1", "DE"),
            new DvCodedText { Value = "event", DefiningCode = Code("openehr", "433") },
            new DvDateTime { Value = "2024-01-02T03:04:05Z" },
            new DvCodedText { Value = "other care", DefiningCode = Code("openehr", "238") },
            templateId)
        {
            DefaultEncoding = Code("IANA_character-sets", "UTF-8"),
        };

    public static byte[] Utf8(string json) => Encoding.UTF8.GetBytes(json);

    /// <summary>
    /// <see cref="BloodPressureObservation"/> with the given root <c>id</c>, <c>meta.versionId</c> and subject reference
    /// (each left out when null), and the given <c>meta.security</c> codings (<c>system|code</c>).
    /// </summary>
    public static string BloodPressureObservationWith(
        string? id = "bp", string? versionId = "2", string? subjectReference = "Patient/p1", params string[] securityLabels)
    {
        JsonObject observation = JsonNode.Parse(BloodPressureObservation)!.AsObject();
        observation.Remove("id");
        observation.Remove("meta");
        observation.Remove("subject");
        var meta = new JsonObject();
        if (versionId is not null)
        {
            meta["versionId"] = versionId;
        }

        if (securityLabels.Length > 0)
        {
            meta["security"] = new JsonArray([.. securityLabels.Select(label =>
                (JsonNode)new JsonObject { ["system"] = label[..label.IndexOf('|', StringComparison.Ordinal)], ["code"] = label[(label.IndexOf('|', StringComparison.Ordinal) + 1)..] })]);
        }

        if (id is not null)
        {
            observation["id"] = id;
        }

        if (meta.Count > 0)
        {
            observation["meta"] = meta;
        }

        if (subjectReference is not null)
        {
            observation["subject"] = new JsonObject { ["reference"] = subjectReference };
        }

        return observation.ToJsonString();
    }

    public void Dispose()
    {
        if (_link is not null)
        {
            // Removes the link alone, never what it points to.
            if (OperatingSystem.IsWindows())
            {
                Directory.Delete(_link);
            }
            else
            {
                File.Delete(_link);
            }
        }

        Directory.Delete(Root, recursive: true);
    }

    /// <summary>Creates <paramref name="link"/> as a link to the folder <paramref name="target"/>: a junction on Windows, else a symbolic link.</summary>
    internal static void CreateDirectoryLink(string link, string target)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(link, target);
            return;
        }

        // A symbolic link needs a privilege (or developer mode) on Windows; a junction does not, and .NET has no API for one.
        var start = new ProcessStartInfo("cmd.exe") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true };
        foreach (string argument in (string[])["/c", "mklink", "/J", link, target])
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException("cmd.exe did not start.");
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        process.ExitCode.ShouldBe(0);
    }

    private static CodePhrase Code(string terminology, string code) =>
        new() { TerminologyId = new TerminologyId { Value = terminology }, CodeString = code };
}
