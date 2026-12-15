// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Application.FhirIntegration;

namespace Ignixa.OpenEhr.Application.Tests.FhirIntegration;

/// <summary>
/// Ruling 7: every malformed entry of <see cref="FhirIntegrationOptions"/> is reported, by tenant index, field and entry
/// index, and no message quotes the configured value (each malformed value carries <see cref="Marker"/>).
/// </summary>
public sealed class FhirIntegrationOptionsValidatorTests
{
    private const string Marker = "Zq7Secret";
    private const string ValidUrl = "https://fhir.example.org/r4";
    private const string Confidentiality = "http://terminology.hl7.org/CodeSystem/v3-Confidentiality";

    private const string BadUrl =
        "Tenants[0].SourceBaseUrl: the source base URL must be an absolute http or https URL in ASCII without user information, query, fragment, percent-encoding or surrounding white space.";

    private const string BadLabel =
        "Tenants[0].CarriedSecurityLabels[1]: a carried security label must be 'system|code': exactly one '|' between a system and a code that are neither empty, white space alone, nor padded with white space.";

    private const string BadRestBase =
        "Tenants[0].SourceBaseUrl: the source base URL must be a REST base an absolute FHIR reference can name: a host name without a final dot, or an IP literal, then path segments that are not empty and hold only letters, digits and -._~!$&'()*+,=:@.";

    private const string NotCanonical =
        "Tenants[0].SourceBaseUrl: the source base URL must be written in its canonical form: a lower-case scheme and host, no default or empty port, no dot segments, an IPv6 address in its shortest lower-case form, and no final slash.";

    public static TheoryData<string, string> MalformedTenants => new()
    {
        { "tenant-zero", "Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable." },
        { "tenant-negative", "Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable." },
        { "url-missing", "Tenants[0].SourceBaseUrl: the source base URL is not set." },
        { "url-relative", BadUrl },
        { "url-scheme", BadUrl },
        { "url-query", BadUrl },
        { "url-empty-query", BadUrl },
        { "url-fragment", BadUrl },
        { "url-user-info", BadUrl },
        { "url-padded", BadUrl },
        { "url-percent-encoded", BadUrl },
        { "url-non-ascii-host", BadUrl },
        { "url-non-ascii-path", BadUrl },
        { "url-escaped-by-uri", BadUrl },
        { "url-final-empty-segment", BadRestBase },
        { "url-inner-empty-segment", BadRestBase },
        { "url-leading-empty-segment", BadRestBase },
        { "url-semicolon", BadRestBase },
        { "url-rooted-host", BadRestBase },
        { "url-upper-scheme", NotCanonical },
        { "url-upper-host", NotCanonical },
        { "url-default-port", NotCanonical },
        { "url-empty-port", NotCanonical },
        { "url-dot-segment", NotCanonical },
        { "url-current-segment", NotCanonical },
        { "url-final-slash", NotCanonical },
        { "url-root-slash", NotCanonical },
        { "url-upper-host-default-port-final-slash", NotCanonical },
        { "url-ipv6-uncompressed", NotCanonical },
        { "url-ipv6-upper", NotCanonical },
        { "url-ipv6-prefix", NotCanonical },
        { "url-backslash", BadUrl },
        { "label-no-separator", BadLabel },
        { "label-two-separators", BadLabel },
        { "label-empty-system", BadLabel },
        { "label-empty-code", BadLabel },
        { "label-blank-code", BadLabel },
        { "label-padded-system", BadLabel },
        { "label-padded-code", BadLabel },
        { "label-null", BadLabel },
        { "label-duplicate", "Tenants[0].CarriedSecurityLabels[2]: the label is already listed at CarriedSecurityLabels[0]." },
        { "composer-blank", "Tenants[0].ComposerName: the composer name is blank." },
        { "composer-null", "Tenants[0].ComposerName: the composer name is blank." },
        { "language-upper", "Tenants[0].Language: the language must be an ISO 639-1 code, two lower-case ASCII letters." },
        { "language-long", "Tenants[0].Language: the language must be an ISO 639-1 code, two lower-case ASCII letters." },
        { "language-tag", "Tenants[0].Language: the language must be an ISO 639-1 code, two lower-case ASCII letters." },
        { "territory-lower", "Tenants[0].Territory: the territory must be an ISO 3166-1 alpha-2 code, two upper-case ASCII letters." },
        { "territory-numeric", "Tenants[0].Territory: the territory must be an ISO 3166-1 alpha-2 code, two upper-case ASCII letters." },
        { "setting-text", "Tenants[0].Setting: the setting must be a code of the openEHR terminology's setting group (225, or 227 to 238)." },
        { "setting-not-in-group", "Tenants[0].Setting: the setting must be a code of the openEHR terminology's setting group (225, or 227 to 238)." },
        { "setting-null", "Tenants[0].Setting: the setting must be a code of the openEHR terminology's setting group (225, or 227 to 238)." },
    };

    [Fact]
    public void GivenDefaults_WhenValidated_ThenThereIsNoFailure()
    {
        FhirIntegrationOptionsValidator.Validate(new FhirIntegrationOptions()).ShouldBeEmpty();
    }

    [Fact]
    public void GivenAValidTenantWithDefaults_WhenValidated_ThenThereIsNoFailure()
    {
        FhirIntegrationOptionsValidator.Validate(Options(ValidTenant(1))).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("225")]
    [InlineData("227")]
    [InlineData("238")]
    public void GivenASettingOfTheOpenEhrSettingGroup_WhenValidated_ThenThereIsNoFailure(string setting)
    {
        FhirIntegrationTenantOptions tenant = ValidTenant(1);
        tenant.Setting = setting;

        FhirIntegrationOptionsValidator.Validate(Options(tenant)).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("https://fhir.example.org/r4")]
    [InlineData("https://fhir.example.org")]
    [InlineData("http://fhir.example.org:8080/R4")]
    [InlineData("https://fhir.example.org:80/r4")]
    [InlineData("http://127.0.0.1:5000/fhir")]
    [InlineData("http://[::1]/fhir")]
    [InlineData("http://[2001:db8::a:1]")]
    [InlineData("https://fhir_1.example.org/a-b_c.d~e!$&'()*+,=:@/r4")]
    public void GivenACanonicalSourceBaseUrlWhoseRestBaseAReferenceCanName_WhenValidated_ThenThereIsNoFailure(string url)
    {
        FhirIntegrationTenantOptions tenant = ValidTenant(1);
        tenant.SourceBaseUrl = url;

        FhirIntegrationOptionsValidator.Validate(Options(tenant)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(MalformedTenants))]
    public void GivenAMalformedTenantEntry_WhenValidated_ThenItIsReportedByIndexAndFieldWithoutItsValue(string malformation, string expected)
    {
        FhirIntegrationTenantOptions tenant = ValidTenant(1);
        Malform(tenant, malformation);

        IReadOnlyList<string> failures = FhirIntegrationOptionsValidator.Validate(Options(tenant));

        failures.ShouldBe([expected]);
        failures.ShouldAllBe(f => !f.Contains(Marker, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GivenABlankBootstrapPath_WhenValidated_ThenItIsReported()
    {
        var options = new FhirIntegrationOptions { BootstrapPath = "   " };

        FhirIntegrationOptionsValidator.Validate(options).ShouldBe(["BootstrapPath: the bootstrap path is blank; leave it unset for none."]);
    }

    [Fact]
    public void GivenTwoTenantEntriesForOneTenant_WhenValidated_ThenTheLaterIsReportedNamingTheEarlier()
    {
        FhirIntegrationOptions options = Options(ValidTenant(3), ValidTenant(4), ValidTenant(3));

        FhirIntegrationOptionsValidator.Validate(options)
            .ShouldBe(["Tenants[2].TenantId: the tenant is already configured by Tenants[0]."]);
    }

    [Fact]
    public void GivenANullTenantEntry_WhenValidated_ThenItIsReported()
    {
        FhirIntegrationOptions options = Options(ValidTenant(1));
        options.Tenants.Add(null!);

        FhirIntegrationOptionsValidator.Validate(options).ShouldBe(["Tenants[1]: the tenant entry is not set."]);
    }

    [Fact]
    public void GivenLabelsDifferingOnlyInCase_WhenValidated_ThenTheyAreNotDuplicates()
    {
        FhirIntegrationTenantOptions tenant = ValidTenant(1);
        AddAll(tenant.CarriedSecurityLabels, [$"{Confidentiality}|R", $"{Confidentiality}|r", $"{Confidentiality.ToUpperInvariant()}|R"]);

        FhirIntegrationOptionsValidator.Validate(Options(tenant)).ShouldBeEmpty();
    }

    [Fact]
    public void GivenSeveralMalformedEntries_WhenValidated_ThenEveryOneIsReportedInOrder()
    {
        var first = new FhirIntegrationTenantOptions
        {
            TenantId = 0,
            SourceBaseUrl = $"ftp://{Marker}.example/",
            Language = Marker,
            Territory = Marker,
            Setting = Marker,
            ComposerName = string.Empty,
        };
        AddAll(first.CarriedSecurityLabels, [Marker, $"{Confidentiality}|R", $"{Confidentiality}|R"]);
        FhirIntegrationTenantOptions second = ValidTenant(2);
        second.SourceBaseUrl = null;
        var options = new FhirIntegrationOptions { BootstrapPath = string.Empty };
        AddAll(options.Tenants, [first, second, ValidTenant(2)]);

        IReadOnlyList<string> failures = FhirIntegrationOptionsValidator.Validate(options);

        failures.ShouldBe(
        [
            "BootstrapPath: the bootstrap path is blank; leave it unset for none.",
            "Tenants[0].TenantId: tenant numbers are positive; tenant 0 is reserved and never addressable.",
            "Tenants[0].SourceBaseUrl: the source base URL must be an absolute http or https URL in ASCII without user information, query, fragment, percent-encoding or surrounding white space.",
            "Tenants[0].CarriedSecurityLabels[0]: a carried security label must be 'system|code': exactly one '|' between a system and a code that are neither empty, white space alone, nor padded with white space.",
            "Tenants[0].CarriedSecurityLabels[2]: the label is already listed at CarriedSecurityLabels[1].",
            "Tenants[0].ComposerName: the composer name is blank.",
            "Tenants[0].Language: the language must be an ISO 639-1 code, two lower-case ASCII letters.",
            "Tenants[0].Territory: the territory must be an ISO 3166-1 alpha-2 code, two upper-case ASCII letters.",
            "Tenants[0].Setting: the setting must be a code of the openEHR terminology's setting group (225, or 227 to 238).",
            "Tenants[1].SourceBaseUrl: the source base URL is not set.",
            "Tenants[2].TenantId: the tenant is already configured by Tenants[1].",
        ]);
        failures.ShouldAllBe(f => !f.Contains(Marker, StringComparison.OrdinalIgnoreCase));
    }

    private static FhirIntegrationTenantOptions ValidTenant(int tenantId) => new() { TenantId = tenantId, SourceBaseUrl = ValidUrl };

    private static FhirIntegrationOptions Options(params FhirIntegrationTenantOptions[] tenants)
    {
        var options = new FhirIntegrationOptions();
        AddAll(options.Tenants, tenants);
        return options;
    }

    // Each malformed value carries the marker where it can, so a message quoting it is caught.
    private static void Malform(FhirIntegrationTenantOptions tenant, string malformation)
    {
        switch (malformation)
        {
            case "tenant-zero": tenant.TenantId = 0; break;
            case "tenant-negative": tenant.TenantId = -7; break;
            case "url-missing": tenant.SourceBaseUrl = null; break;
            case "url-relative": tenant.SourceBaseUrl = $"/{Marker}/r4"; break;
            case "url-scheme": tenant.SourceBaseUrl = $"ftp://{Marker}.example/r4"; break;
            case "url-query": tenant.SourceBaseUrl = $"https://fhir.example/r4?{Marker}=1"; break;
            case "url-empty-query": tenant.SourceBaseUrl = $"https://{Marker}.example/r4?"; break;
            case "url-fragment": tenant.SourceBaseUrl = $"https://fhir.example/r4#{Marker}"; break;
            case "url-user-info": tenant.SourceBaseUrl = $"https://user:{Marker}@fhir.example/r4"; break;
            case "url-padded": tenant.SourceBaseUrl = $" https://{Marker}.example/r4"; break;
            case "url-percent-encoded": tenant.SourceBaseUrl = $"https://fhir.example/{Marker}%7Er4"; break;
            case "url-non-ascii-host": tenant.SourceBaseUrl = $"https://{Marker}.b\u00FCcher.example/r4"; break;
            case "url-non-ascii-path": tenant.SourceBaseUrl = $"https://fhir.example/{Marker}/\u00FC"; break;
            case "url-escaped-by-uri": tenant.SourceBaseUrl = $"https://fhir.example/{Marker}/r 4"; break;
            case "url-final-empty-segment": tenant.SourceBaseUrl = $"https://example.test/{Marker}//"; break;
            case "url-inner-empty-segment": tenant.SourceBaseUrl = $"https://example.test/{Marker}//r4"; break;
            case "url-leading-empty-segment": tenant.SourceBaseUrl = $"https://example.test//{Marker}"; break;
            case "url-semicolon": tenant.SourceBaseUrl = $"https://example.test/fhir;v={Marker}"; break;
            case "url-rooted-host": tenant.SourceBaseUrl = $"https://{Marker}.example./r4"; break;
            case "url-upper-scheme": tenant.SourceBaseUrl = $"HTTPS://fhir.example.org/{Marker}"; break;
            case "url-upper-host": tenant.SourceBaseUrl = $"https://FHIR.example.org/{Marker}"; break;
            case "url-default-port": tenant.SourceBaseUrl = $"https://fhir.example.org:443/{Marker}"; break;
            case "url-empty-port": tenant.SourceBaseUrl = $"https://fhir.example.org:/{Marker}"; break;
            case "url-dot-segment": tenant.SourceBaseUrl = $"https://fhir.example.org/a/../{Marker}"; break;
            case "url-current-segment": tenant.SourceBaseUrl = $"https://fhir.example.org/./{Marker}"; break;
            case "url-final-slash": tenant.SourceBaseUrl = $"https://fhir.example.org/{Marker}/"; break;
            case "url-root-slash": tenant.SourceBaseUrl = "https://fhir.example.org/"; break;
            case "url-upper-host-default-port-final-slash": tenant.SourceBaseUrl = $"https://FHIR.example.org:443/{Marker}/"; break;
            case "url-ipv6-uncompressed": tenant.SourceBaseUrl = $"http://[0:0:0:0:0:0:0:1]/{Marker}"; break;
            case "url-ipv6-upper": tenant.SourceBaseUrl = $"http://[::ABCD]/{Marker}"; break;
            case "url-ipv6-prefix": tenant.SourceBaseUrl = $"http://[::1/64]/{Marker}"; break;
            case "url-backslash": tenant.SourceBaseUrl = $"https://fhir.example.org\\{Marker}"; break;
            case "label-no-separator": AddLabel(tenant, Marker); break;
            case "label-two-separators": AddLabel(tenant, $"{Confidentiality}|R|{Marker}"); break;
            case "label-empty-system": AddLabel(tenant, $"|{Marker}"); break;
            case "label-empty-code": AddLabel(tenant, $"{Marker}|"); break;
            case "label-blank-code": AddLabel(tenant, $"{Marker}|  "); break;
            case "label-padded-system": AddLabel(tenant, $" {Marker}|R"); break;
            case "label-padded-code": AddLabel(tenant, $"{Marker}|R "); break;
            case "label-null": AddLabel(tenant, null!); break;
            case "label-duplicate":
                AddAll(tenant.CarriedSecurityLabels, [$"{Marker}|R", $"{Marker}|S", $"{Marker}|R"]);
                break;
            case "composer-blank": tenant.ComposerName = " \t"; break;
            case "composer-null": tenant.ComposerName = null; break;
            case "language-upper": tenant.Language = "EN"; break;
            case "language-long": tenant.Language = Marker; break;
            case "language-tag": tenant.Language = "en-US"; break;
            case "territory-lower": tenant.Territory = "us"; break;
            case "territory-numeric": tenant.Territory = "840"; break;
            case "setting-text": tenant.Setting = Marker; break;
            case "setting-not-in-group": tenant.Setting = "226"; break;
            case "setting-null": tenant.Setting = null; break;
            default: throw new ArgumentOutOfRangeException(nameof(malformation), malformation, "Unknown malformation.");
        }
    }

    // A valid label first, so the malformed one is entry 1 and the message must name that index.
    private static void AddLabel(FhirIntegrationTenantOptions tenant, string label) =>
        AddAll(tenant.CarriedSecurityLabels, [$"{Confidentiality}|R", label]);

    private static void AddAll<T>(ICollection<T> list, IEnumerable<T> items)
    {
        foreach (T item in items)
        {
            list.Add(item);
        }
    }
}
