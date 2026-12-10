// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;

namespace Ignixa.OpenEhr.Web.Tests;

/// <summary>The real Web entry point with configuration overrides and a log recorder.</summary>
internal sealed class WebFactory : WebApplicationFactory<Program>
{
    private readonly Dictionary<string, string?> _settings = [];

    public RecordingLoggerProvider Logs { get; } = new();

    public WebFactory WithSetting(string key, string? value)
    {
        _settings[key] = value;

        return this;
    }

    /// <summary>Starts the host and returns the flattened messages of the exception that stopped it.</summary>
    public string StartupFailure()
    {
        Exception exception = Should.Throw<Exception>(() => CreateClient().Dispose());

        return string.Join(Environment.NewLine, Flatten(exception).Select(e => $"{e.GetType().Name}: {e.Message}"));
    }

    public static IEnumerable<Exception> Flatten(Exception exception)
    {
        Queue<Exception> pending = new([exception]);
        while (pending.TryDequeue(out Exception? current))
        {
            yield return current;
            if (current is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions)
                {
                    pending.Enqueue(inner);
                }
            }
            else if (current.InnerException is not null)
            {
                pending.Enqueue(current.InnerException);
            }
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        foreach ((string key, string? value) in _settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(logging => logging.AddProvider(Logs));
    }
}
