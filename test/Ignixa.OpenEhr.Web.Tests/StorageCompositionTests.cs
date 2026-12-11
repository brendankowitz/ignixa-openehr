// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Net;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

// No SQL Server is reachable from these tests: the SQL provider is composed against a server that does not exist, and
// nothing here issues a request that needs the database.
public sealed class StorageCompositionTests
{
    private const string Secret = "Zq7Secret";

    private const string WellFormedConnectionString =
        $"Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;User ID=openehr;Password={Secret};Encrypt=True;Connect Timeout=1";

    [Theory]
    [InlineData("SqlServer")]
    [InlineData("sqlserver")]
    public async Task GivenTheSqlServerProviderInAnyCase_WhenHostStarts_ThenEveryStoragePortIsOneSqlServerStoreAndAqlRunsOnSqlServer(string provider)
    {
        await using WebFactory factory = SqlServer().WithSetting("OpenEhr:Storage:Provider", provider);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        StoragePorts().Select(port => factory.Services.GetRequiredService(port))
            .ShouldAllBe(store => ReferenceEquals(store, factory.Services.GetRequiredService<IEhrStore>()));
        factory.Services.GetRequiredService<IEhrStore>().ShouldBeOfType<SqlServerOpenEhrStore>();
        factory.Services.GetRequiredService<IAqlExecutor>().ShouldBeOfType<SqlServerAqlExecutor>();
    }

    [Fact]
    public async Task GivenTheSqlServerProvider_WhenHostStarts_ThenNoInMemoryWarningIsLoggedAndTheConnectionStringNeverIs()
    {
        await using WebFactory factory = SqlServer();
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains("not durable", StringComparison.Ordinal));
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains(Secret, StringComparison.OrdinalIgnoreCase));
    }

    // The SQL Server settings are present but ignored when the provider is InMemory, even when they would be invalid.
    [Fact]
    public async Task GivenTheInMemoryProviderWithSqlServerSettings_WhenHostStarts_ThenEveryStoragePortIsOneInMemoryStoreAndTheSettingsAreIgnored()
    {
        await using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Storage:Provider", "InMemory")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", $"Bogus={Secret}")
            .WithSetting("OpenEhr:Storage:SqlServer:Unknown", "1");
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        StoragePorts().Select(port => factory.Services.GetRequiredService(port))
            .ShouldAllBe(store => ReferenceEquals(store, factory.Services.GetRequiredService<IEhrStore>()));
        factory.Services.GetRequiredService<IEhrStore>().ShouldBeOfType<InMemoryOpenEhrStore>();
        factory.Services.GetRequiredService<IAqlExecutor>().ShouldBeOfType<InMemoryAqlExecutor>();
        factory.Logs.Entries.ShouldContain(entry => entry.Level == LogLevel.Warning && entry.Message.Contains("not durable", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("In Memory")]
    [InlineData("Sql Server")]
    [InlineData("1")]
    [InlineData(Secret)]
    public void GivenAStorageProviderThatIsNeitherInMemoryNorSqlServer_WhenHostStarts_ThenFailsNamingTheSettingButNotTheValue(string provider)
    {
        using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Storage:Provider", provider);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Storage:Provider must be 'InMemory' or 'SqlServer'.");
        failure.ShouldNotContain(Secret);
    }

    [Fact]
    public void GivenAProviderWithChildKeys_WhenHostStarts_ThenFailsNamingTheSetting()
    {
        using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Storage:Provider", "InMemory")
            .WithSetting("OpenEhr:Storage:Provider:x", Secret);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OpenEhr:Storage:Provider must be 'InMemory' or 'SqlServer'.");
        failure.ShouldNotContain(Secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void GivenTheSqlServerProviderWithoutAConnectionString_WhenHostStarts_ThenFailsNamingTheSetting(string? connectionString)
    {
        using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Storage:Provider", "SqlServer");
        if (connectionString is not null)
        {
            factory.WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", connectionString);
        }

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Storage:SqlServer:ConnectionString is required when OpenEhr:Storage:Provider is SqlServer.");
    }

    // SqlClient's own parse errors quote the string: a keyword ("Keyword not supported: 'bogus'.") or a value ("The input
    // string 'Zq7Secret' was not in a correct format."). None of it may reach the failure or the logs.
    [Theory]
    [InlineData($"Bogus=1;Password={Secret}")]
    [InlineData($"{Secret}")]
    [InlineData($"Server=a;Password=p;Connect Timeout={Secret}")]
    [InlineData($"Server=a;Password={Secret};Connect Timeout=99999999999")]
    [InlineData($"Server=a;Password={Secret};Encrypt=maybe")]
    [InlineData($"Server=a;Password={Secret};Min Pool Size=10;Max Pool Size=1")]
    public void GivenAMalformedConnectionString_WhenHostStarts_ThenFailsWithAFixedMessageThatEchoesNoPartOfIt(string connectionString)
    {
        using WebFactory factory = new WebFactory()
            .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
            .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", connectionString);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Storage:SqlServer:ConnectionString is not a well-formed SQL Server connection string.");
        failure.ShouldNotContain(Secret, Case.Insensitive);
        failure.ShouldNotContain("bogus", Case.Insensitive);
        failure.ShouldNotContain("maybe", Case.Insensitive);
        failure.ShouldNotContain("Pool Size", Case.Insensitive);
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains(Secret, StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("OpenEhr:Storage:Providr", "OpenEhr:Storage:Providr is not a setting of OpenEhr:Storage.")]
    [InlineData("OpenEhr:Storage:SqlServer:ConectionString", "OpenEhr:Storage:SqlServer:ConectionString is not a setting of OpenEhr:Storage:SqlServer.")]
    [InlineData("OpenEhr:Storage:SqlServer:ConnectionString:x", "OpenEhr:Storage:SqlServer:ConnectionString must be a connection string.")]
    [InlineData("OpenEhr:Storage:SqlServer", "OpenEhr:Storage:SqlServer must be a section of settings.")]
    public void GivenTheSqlServerProviderWithAMisplacedSetting_WhenHostStarts_ThenFailsNamingTheKeyButNotTheValue(string key, string expected)
    {
        using WebFactory factory = SqlServer().WithSetting(key, Secret);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(Secret);
    }

    private static WebFactory SqlServer() => new WebFactory()
        .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
        .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", WellFormedConnectionString);

    // Every storage port of the Domain, so a port added there without being registered for a provider fails here.
    private static Type[] StoragePorts()
    {
        Type[] ports = typeof(IEhrStore).Assembly.GetExportedTypes()
            .Where(type => type.IsInterface && type.Namespace == typeof(IEhrStore).Namespace && type != typeof(IAqlExecutor))
            .ToArray();
        ports.ShouldContain(typeof(IOpenEhrUnitOfWork));

        return ports;
    }
}
