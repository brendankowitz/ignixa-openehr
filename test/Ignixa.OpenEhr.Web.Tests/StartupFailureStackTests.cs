// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Runtime.CompilerServices;
using Autofac;
using Ignixa.OpenEhr.Application.FhirIntegration;
using Ignixa.OpenEhr.Web.Composition;
using Medino;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>
/// A lifecycle service that fails startup hands the host an exception of fixed text, which the host logs ("Hosting failed
/// to start") with its stack. The symbols are embedded, so a stack frame of this repository's code would name its source
/// file, the build path and the line; no entry of any category, at Trace, may carry one.
/// </summary>
public sealed class StartupFailureStackTests : IDisposable
{
    private const string SchemaDeploymentFailed =
        "InvalidOperationException: OpenEhr:Storage:SqlServer:ApplySchemaOnStartup is true and applying the SQL Server schema failed; the host will not start.";

    private const string Marker = "Zq7";

    private const string BootstrapFailed = "InvalidOperationException: FHIR Connect bootstrap of tenant 3 failed; the host will not start.";

    private readonly BootstrapFolder _folder = new();

    public static TheoryData<string, string> Failures => new()
    {
        { "schema deployment throws", SchemaDeploymentFailed },
        { "schema deployment's failure log throws", SchemaDeploymentFailed },
        { "bootstrap throws", BootstrapFailed },
        { "bootstrap answers a problem", $"{BootstrapFailed} The FHIR integration bootstrap path does not exist." },
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void GivenAStartupServiceThatFails_WhenHostStarts_ThenStartupFailsWithTheFixedTextAndNoLogEntryNamesASourceFile(
        string scenario, string expected)
    {
        using WebFactory factory = Failing(scenario);

        string failure = factory.StartupFailure();

        failure.ShouldBe(expected);
        string hostFailure = factory.Logs.Entries
            .Where(entry => entry.Category == "Microsoft.Extensions.Hosting.Internal.Host" && entry.Exception is not null)
            .ShouldHaveSingleItem().Exception!;
        hostFailure.ShouldContain(expected[(expected.IndexOf(": ", StringComparison.Ordinal) + 2)..]);
        string[] texts = [.. factory.Logs.Entries.SelectMany(entry => entry.Texts), .. factory.Logs.Scopes];
        foreach (string marker in (string[])[Marker, ".cs:line", "SqlServerSchemaDeploymentService.cs", "FhirConnectBootstrapService.cs", "Program.cs", RepositoryRoot()])
        {
            texts.Where(text => text.Contains(marker, StringComparison.OrdinalIgnoreCase)).ShouldBeEmpty(marker);
        }
    }

    public void Dispose() => _folder.Dispose();

    // The repository's root as this file's build path names it: the prefix of every source path a frame could carry.
    private static string RepositoryRoot([CallerFilePath] string thisFile = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(thisFile)!, "..", ".."));

    private static WebFactory Tracing(WebFactory factory) => factory
        .WithSetting("Logging:LogLevel:Default", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.AspNetCore", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.Extensions.Hosting", "Trace")
        .WithSetting("Logging:LogLevel:Microsoft.Hosting.Lifetime", "Trace");

    private WebFactory Failing(string scenario)
    {
        switch (scenario)
        {
            case "schema deployment throws":
                return FailingSchemaDeployment();
            case "schema deployment's failure log throws":
                // A failure of the deployment's own error handling is a fault of the start itself, not a deployment
                // failure it describes; it fails startup with the same fixed text and its message reaches no log.
                return FailingSchemaDeployment().WithServices(services => services.AddSingleton<ILoggerProvider>(new ErrorThrowingLoggerProvider(
                    "Ignixa.OpenEhr.Web.Composition.SqlServerSchemaDeploymentService")));
            case "bootstrap throws":
                IMediator mediator = Substitute.For<IMediator>();
                mediator.SendAsync(Arg.Any<BootstrapFhirConnectCommand>(), Arg.Any<CancellationToken>())
                    .ThrowsAsync(new InvalidOperationException($"The bootstrap failed ({Marker})."));
                return _folder.Configure(Tracing(new WebFactory()), withBootstrapPath: false, 3)
                    .WithContainer(builder => builder.RegisterInstance(mediator).As<IMediator>());
            default:
                return _folder.Configure(Tracing(new WebFactory()), withBootstrapPath: false, 3)
                    .WithSetting("OpenEhr:FhirIntegration:BootstrapPath", Path.Combine(_folder.Root, "missing"));
        }
    }

    private static WebFactory FailingSchemaDeployment() => Tracing(new WebFactory())
        .WithSetting("OpenEhr:Storage:Provider", "SqlServer")
        .WithSetting("OpenEhr:Storage:SqlServer:ConnectionString", "Server=tcp:ignixa-openehr-test.invalid,1433;Database=openehr;Integrated Security=true;Encrypt=True;Connect Timeout=1")
        .WithSetting("OpenEhr:Storage:SqlServer:ApplySchemaOnStartup", "true")
        .WithContainer(builder => builder.RegisterInstance<SchemaDeployment>(
            (_, _) => throw new InvalidOperationException($"The deployment failed ({Marker}).")));

    // Throws, with the marker in its message, when an Error is logged in the given category.
    private sealed class ErrorThrowingLoggerProvider(string category) : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new Logger(categoryName == category);

        public void Dispose()
        {
        }

        private sealed class Logger(bool throws) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => throws && logLevel == LogLevel.Error;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                if (IsEnabled(logLevel))
                {
                    throw new InvalidOperationException($"The log sink failed ({Marker}).");
                }
            }
        }
    }
}
