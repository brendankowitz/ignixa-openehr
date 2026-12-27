// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using Autofac;
using Ignixa.OpenEhr.DataLayer.InMemory;
using Ignixa.OpenEhr.DataLayer.SqlServer;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Domain.Storage;
using Ignixa.OpenEhr.Web.Composition;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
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

        // One executor for the host: its admission limits are per instance, so an instance per request scope would
        // multiply them. Two request scopes get the same instance.
        using IServiceScope firstRequest = factory.Services.CreateScope();
        using IServiceScope secondRequest = factory.Services.CreateScope();
        firstRequest.ServiceProvider.GetRequiredService<IAqlExecutor>()
            .ShouldBeSameAs(secondRequest.ServiceProvider.GetRequiredService<IAqlExecutor>());
    }

    // The application finds both capabilities by type on the ports it injects, not in the container.
    [Fact]
    public async Task GivenTheSqlServerProvider_WhenHostStarts_ThenItsPortsServeDirectoriesAndPhysicalDeletion()
    {
        await using WebFactory factory = SqlServer();

        factory.Services.GetRequiredService<IVersionedObjectStore>().ShouldBeAssignableTo<IFolderStore>();
        IOpenEhrUnitOfWork unitOfWork = factory.Services.GetRequiredService<IOpenEhrUnitOfWork>();
        unitOfWork.ShouldBeAssignableTo<IFolderStore>();
        unitOfWork.ShouldBeAssignableTo<IPhysicalDelete>().ShouldBeSameAs(factory.Services.GetRequiredService<IIngestionStore>());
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
    [InlineData($"Server=a;Password={Secret};Context Connection=true")]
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

    // The setup binds setting by setting and rejects unknown keys, so a limit added to SqlServerAqlOptions without a
    // setting there could not be configured at all. Every public settable (init) property is configured with a value other
    // than its default and must reach the settings instance the AQL executor is built from.
    [Fact]
    public async Task GivenEveryPublicSettableAqlOption_WhenConfigured_ThenTheSetupBindsEachOne()
    {
        var defaults = new SqlServerAqlOptions();
        await using WebFactory factory = SqlServer();
        List<(PropertyInfo Property, object Expected)> checks = [];
        foreach (PropertyInfo property in typeof(SqlServerAqlOptions).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(property => property.SetMethod?.IsPublic == true))
        {
            object? value = property.GetValue(defaults) switch
            {
                int number => number + 1,
                TimeSpan duration => duration + TimeSpan.FromSeconds(1),
                _ => null,
            };
            if (value is null)
            {
                Assert.Fail($"{property.Name} ({property.PropertyType}) has no guard value: bind it in SqlServerAqlOptionsReader and add its type here.");
            }
            else
            {
                factory.WithSetting($"OpenEhr:Storage:SqlServer:Aql:{property.Name}", Convert.ToString(value, CultureInfo.InvariantCulture));
                checks.Add((property, value));
            }
        }

        using HttpClient client = factory.CreateClient();
        SqlServerAqlOptions bound = factory.Services.GetRequiredService<OpenEhrSqlServerStorageOptions>().Aql;

        checks.Select(check => check.Property.Name).ShouldBe(
        [
            nameof(SqlServerAqlOptions.MaxConcurrentQueries),
            nameof(SqlServerAqlOptions.MaxConcurrentQueriesPerTenant),
            nameof(SqlServerAqlOptions.AdmissionWaitTimeout),
            nameof(SqlServerAqlOptions.MaxContainmentNodes),
            nameof(SqlServerAqlOptions.MaxJoinUnits),
            nameof(SqlServerAqlOptions.MaxProjectedPaths),
            nameof(SqlServerAqlOptions.MaxPredicateTerms),
            nameof(SqlServerAqlOptions.MaxRows),
            nameof(SqlServerAqlOptions.MaxResultBytes),
            nameof(SqlServerAqlOptions.CommandTimeout),
        ], ignoreOrder: true);
        foreach ((PropertyInfo property, object expected) in checks)
        {
            property.GetValue(bound).ShouldBe(expected, property.Name);
        }
    }

    [Fact]
    public async Task GivenAqlLimitsAtTheEndsOfTheirRanges_WhenHostStarts_ThenTheyAreBound()
    {
        await using WebFactory factory = SqlServer()
            .WithSetting("OpenEhr:Storage:SqlServer:Aql:MaxRows", "2147483646")
            .WithSetting("OpenEhr:Storage:SqlServer:Aql:MaxResultBytes", "1")
            .WithSetting("OpenEhr:Storage:SqlServer:Aql:AdmissionWaitTimeout", "00:00:00.001")
            .WithSetting("OpenEhr:Storage:SqlServer:Aql:CommandTimeout", "24855.03:14:07");
        using HttpClient client = factory.CreateClient();

        SqlServerAqlOptions bound = factory.Services.GetRequiredService<OpenEhrSqlServerStorageOptions>().Aql;

        bound.MaxRows.ShouldBe(int.MaxValue - 1);
        bound.MaxResultBytes.ShouldBe(1);
        bound.AdmissionWaitTimeout.ShouldBe(TimeSpan.FromMilliseconds(1));
        bound.CommandTimeout.ShouldBe(TimeSpan.FromSeconds(int.MaxValue));
    }

    // TimeSpan.Parse would read a bare number ("30", "250") as days and "0:30" as minutes; the time spans are
    // [d.]hh:mm:ss[.fffffff] only.
    [Theory]
    [InlineData("MaxConcurrentQueries", "0", "OpenEhr:Storage:SqlServer:Aql:MaxConcurrentQueries must be a positive integer.")]
    [InlineData("MaxConcurrentQueriesPerTenant", "-1", "OpenEhr:Storage:SqlServer:Aql:MaxConcurrentQueriesPerTenant must be a positive integer.")]
    [InlineData("MaxContainmentNodes", Secret, "OpenEhr:Storage:SqlServer:Aql:MaxContainmentNodes must be a positive integer.")]
    [InlineData("MaxJoinUnits", "0", "OpenEhr:Storage:SqlServer:Aql:MaxJoinUnits must be a positive integer.")]
    [InlineData("MaxProjectedPaths", "99999999999", "OpenEhr:Storage:SqlServer:Aql:MaxProjectedPaths must be a positive integer.")]
    [InlineData("MaxPredicateTerms", "0", "OpenEhr:Storage:SqlServer:Aql:MaxPredicateTerms must be a positive integer.")]
    [InlineData("MaxRows", "10\0", "OpenEhr:Storage:SqlServer:Aql:MaxRows must be a positive integer below 2147483647.")]
    [InlineData("MaxRows", "2147483647", "OpenEhr:Storage:SqlServer:Aql:MaxRows must be a positive integer below 2147483647.")]
    [InlineData("MaxRows:x", "5", "OpenEhr:Storage:SqlServer:Aql:MaxRows must be a positive integer below 2147483647.")]
    [InlineData("MaxResultBytes", "0", "OpenEhr:Storage:SqlServer:Aql:MaxResultBytes must be a positive integer.")]
    [InlineData("AdmissionWaitTimeout", "00:00:00", "OpenEhr:Storage:SqlServer:Aql:AdmissionWaitTimeout must be a positive time span (for example 00:00:00.250).")]
    [InlineData("AdmissionWaitTimeout", "-00:00:01", "OpenEhr:Storage:SqlServer:Aql:AdmissionWaitTimeout must be a positive time span (for example 00:00:00.250).")]
    [InlineData("AdmissionWaitTimeout", "250", "OpenEhr:Storage:SqlServer:Aql:AdmissionWaitTimeout must be a positive time span (for example 00:00:00.250).")]
    [InlineData("AdmissionWaitTimeout", "00:00:01.", "OpenEhr:Storage:SqlServer:Aql:AdmissionWaitTimeout must be a positive time span (for example 00:00:00.250).")]
    [InlineData("CommandTimeout", "1.00:00:30.", "OpenEhr:Storage:SqlServer:Aql:CommandTimeout must be a positive time span of at most 2147483647 seconds (for example 00:00:30).")]
    [InlineData("CommandTimeout", "30", "OpenEhr:Storage:SqlServer:Aql:CommandTimeout must be a positive time span of at most 2147483647 seconds (for example 00:00:30).")]
    [InlineData("CommandTimeout", "0:30", "OpenEhr:Storage:SqlServer:Aql:CommandTimeout must be a positive time span of at most 2147483647 seconds (for example 00:00:30).")]
    [InlineData("CommandTimeout", Secret, "OpenEhr:Storage:SqlServer:Aql:CommandTimeout must be a positive time span of at most 2147483647 seconds (for example 00:00:30).")]
    [InlineData("CommandTimeout", "24855.03:14:08", "OpenEhr:Storage:SqlServer:Aql:CommandTimeout must be a positive time span of at most 2147483647 seconds (for example 00:00:30).")]
    [InlineData("MaxRow", "5", "OpenEhr:Storage:SqlServer:Aql:MaxRow is not a setting of OpenEhr:Storage:SqlServer:Aql.")]
    public void GivenAnInvalidAqlSetting_WhenHostStarts_ThenFailsNamingTheKeyButNotTheValue(string setting, string value, string expected)
    {
        using WebFactory factory = SqlServer().WithSetting($"OpenEhr:Storage:SqlServer:Aql:{setting}", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain(expected);
        failure.ShouldNotContain(Secret);
    }

    [Theory]
    [InlineData("SqlServer")]
    [InlineData(Secret)]
    public void GivenAValueOnTheStorageSection_WhenHostStarts_ThenFailsNamingTheSection(string value)
    {
        using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Storage", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Storage must be a section of settings.");
        failure.ShouldNotContain(Secret);
    }

    [Fact]
    public void GivenAValueOnTheAqlSection_WhenHostStarts_ThenFailsNamingTheSection()
    {
        using WebFactory factory = SqlServer().WithSetting("OpenEhr:Storage:SqlServer:Aql", Secret);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OpenEhr:Storage:SqlServer:Aql must be a section of settings.");
        failure.ShouldNotContain(Secret);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("false")]
    [InlineData("False")]
    [InlineData("FALSE")]
    public async Task GivenTheSqlServerProviderWithoutApplySchemaOnStartup_WhenHostStarts_ThenTheSchemaIsNotDeployed(string? apply)
    {
        await using WebFactory factory = SqlServer();
        if (apply is not null)
        {
            factory.WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", apply);
        }

        ConcurrentQueue<(string ConnectionString, bool HostedServiceStarted)> deployments = RecordDeployments(factory);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        deployments.ShouldBeEmpty();
    }

    // The web server is a hosted service registered through ConfigureServices, as the probe is; the deployment must run
    // before any hosted service has started, so before the server accepts a request.
    [Theory]
    [InlineData("true")]
    [InlineData("True")]
    [InlineData("TRUE")]
    public async Task GivenApplySchemaOnStartup_WhenHostStarts_ThenTheSchemaIsDeployedOnceToTheConfiguredDatabaseBeforeAnyHostedServiceStarts(string apply)
    {
        await using WebFactory factory = SqlServer().WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", apply);
        ConcurrentQueue<(string ConnectionString, bool HostedServiceStarted)> deployments = RecordDeployments(factory);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        deployments.ShouldHaveSingleItem().ShouldBe((WellFormedConnectionString, false));
        factory.Logs.Entries.ShouldNotContain(entry => entry.Message.Contains(Secret, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task GivenTheInMemoryProviderWithApplySchemaOnStartup_WhenHostStarts_ThenTheSchemaIsNotDeployed()
    {
        await using WebFactory factory = new WebFactory().WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        ConcurrentQueue<(string ConnectionString, bool HostedServiceStarted)> deployments = RecordDeployments(factory);
        using HttpClient client = factory.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/health/live");

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        deployments.ShouldBeEmpty();
    }

    // SqlClient's messages can name the server, the database or the user. Neither they nor the connection string may
    // reach any log entry (the host's own "Hosting failed to start" one included) or the startup failure; the log names
    // the exception type and, for a SqlException, its error numbers.
    [Theory]
    [InlineData(false, "System.InvalidOperationException", "none")]
    [InlineData(true, "Microsoft.Data.SqlClient.SqlException", "53, 4060")]
    public void GivenApplySchemaOnStartupAndTheDeploymentFails_WhenHostStarts_ThenStartupFailsAndNothingLoggedNamesTheServerOrTheConnectionString(
        bool sqlException, string exceptionType, string errorNumbers)
    {
        const string SecretServer = SqlFailures.Server;
        const string ProviderMessage = $"A connection was not made to server '{SecretServer}' (User ID=openehr;Password={Secret}).";
        using WebFactory factory = SqlServer().WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        _ = RecordDeployments(factory, () => throw (sqlException ? (Exception)SqlFailures.Create(ProviderMessage, 53, 4060) : new InvalidOperationException(ProviderMessage)));

        string failure = factory.StartupFailure();

        string logged = string.Join(Environment.NewLine, factory.Logs.Entries.Select(entry => $"{entry.Message} {entry.Exception}"));
        logged.ShouldNotContain(SecretServer, Case.Insensitive);
        logged.ShouldNotContain(Secret, Case.Insensitive);
        logged.ShouldNotContain("Password", Case.Insensitive);
        factory.Logs.Entries.ShouldContain(entry =>
            entry.Level == LogLevel.Error
            && entry.Exception == null
            && entry.Message == $"OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true and applying the SQL Server schema failed with {exceptionType} (SQL Server error numbers: {errorNumbers}); the host will not start.");
        failure.ShouldBe(
            "InvalidOperationException: OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true and applying the SQL Server schema failed; the host will not start.");
    }

    // The deployment awaits the host's start token, which stopping the host while it starts cancels. That is not a
    // deployment failure: the host is handed a fresh cancellation of the start token (StartupFailure), not the fixed
    // failure, and the deployment logs no failure (its event 3).
    [Fact]
    public async Task GivenApplySchemaOnStartup_WhenTheHostIsStoppedWhileDeploying_ThenTheCancellationSurfacesAndNoFailureIsLogged()
    {
        await using WebFactory factory = SqlServer().WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true");
        TaskCompletionSource<IHostApplicationLifetime> deploying = new(TaskCreationOptions.RunContinuationsAsynchronously);
        factory.WithContainer(container => container.Register<SchemaDeployment>(context =>
        {
            IHostApplicationLifetime lifetime = context.Resolve<IHostApplicationLifetime>();
            return async (_, cancellationToken) =>
            {
                deploying.SetResult(lifetime);
                await Task.Delay(TimeSpan.FromSeconds(30), cancellationToken);
            };
        }));
        Task starting = Task.Run(() => factory.CreateClient().Dispose());

        (await factory.WaitForStartupServiceAsync(deploying.Task, starting, CancellationToken.None)).StopApplication();

        Exception exception = await Should.ThrowAsync<Exception>(starting);
        exception.ShouldBeAssignableTo<OperationCanceledException>();
        factory.Logs.Entries.ShouldNotContain(entry =>
            entry.Category == "Ignixa.OpenEhr.Web.Composition.SqlServerSchemaDeploymentService"
            && entry.Level == LogLevel.Error
            && entry.EventId.Id == 3);
    }

    [Theory]
    [InlineData("maybe")]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData(Secret)]
    [InlineData(" true")]
    [InlineData("true ")]
    [InlineData("true\0")]
    [InlineData("false\0")]
    [InlineData("\tfalse")]
    public void GivenAnApplySchemaOnStartupThatIsNotABoolean_WhenHostStarts_ThenFailsNamingTheKeyButNotTheValue(string value)
    {
        using WebFactory factory = SqlServer().WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", value);

        string failure = factory.StartupFailure();

        failure.ShouldContain("OptionsValidationException");
        failure.ShouldContain("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup must be true or false.");
        failure.ShouldNotContain(Secret);
    }

    // Replaces the schema deployment with one that records each call (its connection string and whether a hosted service
    // registered as the web server is, through ConfigureServices, had been started) and then runs the given behaviour.
    private static ConcurrentQueue<(string ConnectionString, bool HostedServiceStarted)> RecordDeployments(WebFactory factory, Action? behaviour = null)
    {
        ConcurrentQueue<(string ConnectionString, bool HostedServiceStarted)> deployments = new();
        StartProbe probe = new();
        factory.WithServices(services => services.AddSingleton<IHostedService>(probe));
        factory.WithContainer(container => container.RegisterInstance<SchemaDeployment>((connectionString, _) =>
        {
            deployments.Enqueue((connectionString, probe.Started));
            behaviour?.Invoke();
            return Task.CompletedTask;
        }));

        return deployments;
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

    // A hosted service that records whether the host has started it.
    private sealed class StartProbe : IHostedService
    {
        private volatile bool _started;

        public bool Started => _started;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            _started = true;
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
