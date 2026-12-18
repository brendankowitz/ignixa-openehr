// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using System.Net;
using System.Reflection;
using Ignixa.OpenEhr.Api.Configuration;
using Ignixa.OpenEhr.Application;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Tests;

public sealed class ServerCompositionTests
{
    [Fact]
    public async Task GivenDefaultConfiguration_WhenHostStarts_ThenTheApplicationAndTheInMemoryStoreAreComposed()
    {
        await using var factory = new WebFactory();
        using HttpClient client = factory.CreateClient();

        using IServiceScope scope = factory.Services.CreateScope();
        scope.ServiceProvider.GetRequiredService<ISystemIdProvider>().GetSystemId(new TenantId(1)).ShouldBe("ignixa-openehr");
        scope.ServiceProvider.GetRequiredService<Domain.Storage.ITemplateStore>().ShouldNotBeNull();
    }

    [Fact]
    public async Task GivenDefaultConfiguration_WhenHostStarts_ThenAWarningSaysTheInMemoryStoreIsNotDurable()
    {
        await using var factory = new WebFactory();
        using HttpClient client = factory.CreateClient();

        factory.Logs.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Warning && entry.Message.Contains("InMemory", StringComparison.Ordinal) && entry.Message.Contains("not durable", StringComparison.Ordinal));
    }

    // GET /ehr?subject_id= carries a patient identifier in its query string; the shipped logging configuration must not
    // write request URLs (ASP.NET Core's hosting diagnostics log each request's full URL at Information). In Development
    // the request is authenticated (LocalDemo), so it runs the whole pipeline down to the handler's 404.
    [Theory]
    [InlineData("Development", "LocalDemo", HttpStatusCode.NotFound)]
    [InlineData("Production", "JwtBearer", HttpStatusCode.Unauthorized)]
    public async Task GivenTheShippedLoggingConfiguration_WhenAnEhrIsFoundBySubject_ThenTheSubjectIdIsNotLogged(
        string environment, string authenticationMode, HttpStatusCode expected)
    {
        const string SubjectId = "Zq7Subject";
        await using WebFactory factory = new WebFactory()
            .WithSetting("environment", environment)
            .WithSetting("OpenEhr:Authentication:Mode", authenticationMode);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync($"/openehr/v1/ehr?subject_id={SubjectId}&subject_namespace=examples");

        response.StatusCode.ShouldBe(expected);
        factory.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().EnvironmentName.ShouldBe(environment);
        factory.Logs.Entries
            .Where(entry => entry.Message.Contains(SubjectId, StringComparison.Ordinal))
            .Select(entry => $"{entry.Category} ({entry.Level})")
            .ShouldBeEmpty();
    }

    [Theory]
    [InlineData("InMemory")]
    [InlineData("inmemory")]
    public async Task GivenTheInMemoryProviderInAnyCase_WhenHostStarts_ThenStarts(string provider)
    {
        await using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Storage:Provider", provider);

        using HttpClient client = factory.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.IsSuccessStatusCode.ShouldBeTrue();
    }

    [Fact]
    public async Task GivenApplicationSettings_WhenHostStarts_ThenTheContainerUsesTheBoundOptionsInstance()
    {
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Application:DefaultSystemId", "server.example")
            .WithSetting("OpenEhr:Application:TenantSystemIds:2", "tenant-two.example")
            .WithSetting("OpenEhr:Application:DefaultCommitterName", "Ignixa test")
            .WithSetting("OpenEhr:Application:TemplateValidationMaxTemplatesPerCommand", "3")
            .WithSetting("OpenEhr:Application:TemplateCatalogMaxEntries", "12");
        using HttpClient client = factory.CreateClient();

        OpenEhrApplicationOptions bound = factory.Services.GetRequiredService<IOptions<OpenEhrApplicationOptions>>().Value;
        OpenEhrApplicationOptions resolved = factory.Services.GetRequiredService<OpenEhrApplicationOptions>();
        ISystemIdProvider systemIds = factory.Services.GetRequiredService<ISystemIdProvider>();

        resolved.ShouldBeSameAs(bound);
        resolved.DefaultCommitterName.ShouldBe("Ignixa test");
        resolved.TemplateValidationMaxTemplatesPerCommand.ShouldBe(3);
        resolved.TemplateCatalogMaxEntries.ShouldBe(12);
        systemIds.GetSystemId(new TenantId(1)).ShouldBe("server.example");
        systemIds.GetSystemId(new TenantId(2)).ShouldBe("tenant-two.example");
    }

    [Theory]
    [InlineData("OpenEhr:Application:TemplateValidationMaxWorkUnitsPerComposition", "0", "OpenEhr:Application:TemplateValidationMaxWorkUnitsPerComposition must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateValidationMaxWorkUnitsPerCommand", "-5", "OpenEhr:Application:TemplateValidationMaxWorkUnitsPerCommand must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateValidationMaxFindingsPerCommand", "many", "OpenEhr:Application:TemplateValidationMaxFindingsPerCommand must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateValidationMaxFindingCharactersPerCommand", "99999999999", "OpenEhr:Application:TemplateValidationMaxFindingCharactersPerCommand must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateValidationMaxTemplatesPerCommand", "0", "OpenEhr:Application:TemplateValidationMaxTemplatesPerCommand must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateCatalogMaxEntries", "0", "OpenEhr:Application:TemplateCatalogMaxEntries must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateCatalogMaxEntries", "lots", "OpenEhr:Application:TemplateCatalogMaxEntries must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateCatalogMaxEntries", "64\0", "OpenEhr:Application:TemplateCatalogMaxEntries must be a positive integer.")]
    [InlineData("OpenEhr:Application:TemplateIdMaxUtf8Bytes", "0", "OpenEhr:Application:TemplateIdMaxUtf8Bytes must be a positive integer.")]
    [InlineData("OpenEhr:Application:DefaultSystemId", "not a system id", "DefaultSystemId: a system id must be a UID")]
    [InlineData("OpenEhr:Application:TenantSystemIds:1", "bad id", "TenantSystemIds[1]: a system id must be a UID")]
    [InlineData("OpenEhr:Application:TenantSystemIds:1\0", "tenant-one.example", "OpenEhr:Application:TenantSystemIds:1\0 is not a tenant number")]
    [InlineData("OpenEhr:Application:TenantSystemIds:0", "tenant-zero", "OpenEhr:Application:TenantSystemIds:0 is not a tenant number")]
    [InlineData("OpenEhr:Application:TenantSystemIds:x", "tenant-x", "OpenEhr:Application:TenantSystemIds:x is not a tenant number")]
    [InlineData("OpenEhr:Application:TenantSystemIds", "tenant-two.example", "OpenEhr:Application:TenantSystemIds must be a map of tenant numbers to system ids.")]
    [InlineData("OpenEhr:Application:DefaultCommitterName", " ", "OpenEhr:Application:DefaultCommitterName must not be blank.")]
    [InlineData("OpenEhr:Application:TemplateValidationMaxTemplatePerCommand", "4", "OpenEhr:Application:TemplateValidationMaxTemplatePerCommand is not a setting")]
    public void GivenAnInvalidApplicationSetting_WhenHostStarts_ThenFailsWithAnOptionsValidationFailureNamingIt(string key, string value, string expected)
    {
        using WebFactory factory = new WebFactory().WithSetting(key, value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
    }

    [Theory]
    [InlineData("OpenEhr:Application:DefaultSystemId")]
    [InlineData("OpenEhr:Application:TenantSystemIds")]
    public void GivenAnInvalidSystemId_WhenHostStarts_ThenTheFailureNeverEchoesTheValue(string key)
    {
        using WebFactory factory = new WebFactory().WithSetting(key, "secret value");

        factory.StartupFailure().ShouldNotContain("secret value");
    }

    [Theory]
    [InlineData("Zq7Secret")]
    [InlineData("1000")]
    public void GivenAValueOnTheApplicationSection_WhenHostStarts_ThenFailsNamingTheSection(string value)
    {
        using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Application", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Application must be a section of settings.");
        failure.ShouldNotContain("Zq7Secret");
    }

    // A configuration key can hold a value and child keys at once (an environment variable beside an appsettings section,
    // say). Neither half may be silently dropped: a map given a value, or a single value given children, fails startup.
    [Theory]
    [InlineData("TenantSystemIds", "Zq7Secret.example", "TenantSystemIds:2", "tenant-two.example", "OpenEhr:Application:TenantSystemIds must be a map of tenant numbers to system ids.")]
    [InlineData("TenantSystemIds:2", "tenant-two.example", "TenantSystemIds:2:x", "Zq7Secret", "OpenEhr:Application:TenantSystemIds:2 must be a system id.")]
    [InlineData("DefaultSystemId", "server.example", "DefaultSystemId:x", "Zq7Secret", "OpenEhr:Application:DefaultSystemId must be a system id.")]
    [InlineData("DefaultCommitterName", "Ignixa test", "DefaultCommitterName:x", "Zq7Secret", "OpenEhr:Application:DefaultCommitterName must be a name.")]
    [InlineData("TemplateCatalogMaxEntries", "12", "TemplateCatalogMaxEntries:x", "Zq7Secret", "OpenEhr:Application:TemplateCatalogMaxEntries must be a positive integer.")]
    public void GivenAValueAndChildKeysForOneSetting_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValues(
        string key, string value, string childKey, string childValue, string expected)
    {
        using WebFactory factory = new WebFactory()
            .WithSetting($"OpenEhr:Application:{key}", value)
            .WithSetting($"OpenEhr:Application:{childKey}", childValue);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain("Zq7Secret");
    }

    // The setup binds setting by setting and rejects unknown keys, so an option added to OpenEhrApplicationOptions without
    // a setting there could not be configured at all. Every public settable property, and every settable collection, is
    // configured here with a value other than its default and must reach the bound instance.
    [Fact]
    public async Task GivenEveryPublicSettableApplicationOption_WhenConfigured_ThenTheSetupBindsEachOne()
    {
        var defaults = new OpenEhrApplicationOptions();
        await using WebFactory factory = new();
        List<(PropertyInfo Property, Action<object?> Check)> checks = [];
        foreach (PropertyInfo property in typeof(OpenEhrApplicationOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            string key = $"OpenEhr:Application:{property.Name}";
            string text = $"{property.Name}.example";
            bool settable = property.SetMethod?.IsPublic == true;
            if (settable && property.PropertyType == typeof(int))
            {
                int value = (int)property.GetValue(defaults)! + 1;
                factory.WithSetting(key, value.ToString(CultureInfo.InvariantCulture));
                checks.Add((property, bound => bound.ShouldBe(value)));
            }
            else if (settable && property.PropertyType == typeof(string))
            {
                factory.WithSetting(key, text);
                checks.Add((property, bound => bound.ShouldBe(text)));
            }
            else if (!settable && property.PropertyType == typeof(IDictionary<int, string>))
            {
                factory.WithSetting($"{key}:7", text);
                checks.Add((property, bound => bound.ShouldBeAssignableTo<IDictionary<int, string>>().ShouldNotBeNull().ShouldContainKeyAndValue(7, text)));
            }
            else if (settable || IsCollection(property.PropertyType))
            {
                Assert.Fail($"{property.Name} ({property.PropertyType}) has no guard value: bind it in OpenEhrApplicationOptionsSetup and add its type here.");
            }
        }

        using HttpClient client = factory.CreateClient();
        OpenEhrApplicationOptions bound = factory.Services.GetRequiredService<IOptions<OpenEhrApplicationOptions>>().Value;

        checks.Select(check => check.Property.Name).ShouldBe(
        [
            nameof(OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerComposition),
            nameof(OpenEhrApplicationOptions.TemplateValidationMaxWorkUnitsPerCommand),
            nameof(OpenEhrApplicationOptions.TemplateValidationMaxFindingsPerCommand),
            nameof(OpenEhrApplicationOptions.TemplateValidationMaxFindingCharactersPerCommand),
            nameof(OpenEhrApplicationOptions.TemplateValidationMaxTemplatesPerCommand),
            nameof(OpenEhrApplicationOptions.TemplateCatalogMaxEntries),
            nameof(OpenEhrApplicationOptions.TemplateIdMaxUtf8Bytes),
            nameof(OpenEhrApplicationOptions.DefaultSystemId),
            nameof(OpenEhrApplicationOptions.TenantSystemIds),
            nameof(OpenEhrApplicationOptions.DefaultCommitterName),
        ], ignoreOrder: true);
        foreach ((PropertyInfo property, Action<object?> check) in checks)
        {
            check(property.GetValue(bound));
        }
    }

    // The canonical XML options are read setting by setting under OpenEhr:Api, so an option added to them without a
    // setting there could not be configured at all. Every public settable property is configured here with a value other
    // than its default and must reach the bound instance.
    [Fact]
    public async Task GivenEveryPublicSettableCanonicalXmlOption_WhenConfigured_ThenTheSetupBindsEachOne()
    {
        var defaults = new OpenEhrCanonicalXmlOptions();
        await using WebFactory factory = new();
        List<(PropertyInfo Property, Action<object?> Check)> checks = [];
        foreach (PropertyInfo property in typeof(OpenEhrCanonicalXmlOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            string key = $"OpenEhr:Api:{property.Name}";
            bool settable = property.SetMethod?.IsPublic == true;
            if (settable && property.PropertyType == typeof(OpenEhrXmlNamespace))
            {
                OpenEhrXmlNamespace value = Enum.GetValues<OpenEhrXmlNamespace>().First(candidate => !candidate.Equals(property.GetValue(defaults)));
                factory.WithSetting(key, value.ToString());
                checks.Add((property, bound => bound.ShouldBe(value)));
            }
            else if (settable || IsCollection(property.PropertyType))
            {
                Assert.Fail($"{property.Name} ({property.PropertyType}) has no guard value: bind it in OpenEhrCanonicalXmlOptionsSetup and add its type here.");
            }
        }

        using HttpClient client = factory.CreateClient();
        OpenEhrCanonicalXmlOptions bound = factory.Services.GetRequiredService<IOptions<OpenEhrCanonicalXmlOptions>>().Value;

        checks.Select(check => check.Property.Name).ShouldBe([nameof(OpenEhrCanonicalXmlOptions.CanonicalXmlNamespace)]);
        foreach ((PropertyInfo property, Action<object?> check) in checks)
        {
            check(property.GetValue(bound));
        }
    }

    [Fact]
    public void GivenACanonicalXmlNamespaceThatIsNotV1OrV2_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValue()
    {
        using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Api:CanonicalXmlNamespace", "Zq7Secret");

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Api:CanonicalXmlNamespace must be V1 or V2.");
        failure.ShouldNotContain("Zq7Secret");
    }
    // A system id is stamped into every version uid and audit the tenant writes, so it is bounded: 255 characters, more
    // than any DNS name (253) or practical OID. The failure names the key, never the value.
    [Theory]
    [InlineData("DefaultSystemId", "OpenEhr:Application:DefaultSystemId must be at most 255 characters.")]
    [InlineData("TenantSystemIds:2", "OpenEhr:Application:TenantSystemIds:2 must be at most 255 characters.")]
    public void GivenASystemIdLongerThan255Characters_WhenHostStarts_ThenFailsNamingTheKeyButNotTheValue(string key, string expected)
    {
        string systemId = Oid(256);
        using WebFactory factory = new WebFactory().WithSetting($"OpenEhr:Application:{key}", systemId);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(systemId);
    }

    [Fact]
    public async Task GivenSystemIdsOf255Characters_WhenHostStarts_ThenTheyAreUsed()
    {
        string defaultSystemId = Oid(255);
        string tenantSystemId = "2" + Oid(255)[1..];
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Application:DefaultSystemId", defaultSystemId)
            .WithSetting("OpenEhr:Application:TenantSystemIds:2", tenantSystemId);
        using HttpClient client = factory.CreateClient();

        ISystemIdProvider systemIds = factory.Services.GetRequiredService<ISystemIdProvider>();

        systemIds.GetSystemId(new TenantId(1)).ShouldBe(defaultSystemId);
        systemIds.GetSystemId(new TenantId(2)).ShouldBe(tenantSystemId);
    }

    // A well-formed ISO OID of exactly the given length (an odd length: "1" then ".1" pairs; an even one starts "11").
    private static string Oid(int length) =>
        (length % 2 == 0 ? "11" : "1") + string.Concat(Enumerable.Repeat(".1", (length - 1) / 2));

    private static bool IsCollection(Type type) =>
        type.GetInterfaces().Append(type).Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ICollection<>));
}
