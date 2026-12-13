// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Logging;

/// <summary>
/// The host's <see cref="ILoggerFactory"/>: a <see cref="LoggerFactory"/> it owns, built from the same services the
/// default registration uses, whose loggers for the categories <see cref="LogRedaction"/> names are wrapped in a
/// <see cref="RedactingLogger"/>. Redaction therefore happens before the level filters and before every provider
/// (console, OpenTelemetry, any added later), and configuration, which chooses levels and providers but not the factory,
/// cannot turn it off.
/// </summary>
internal sealed class RequestDataRedactingLoggerFactory : ILoggerFactory
{
    private readonly LoggerFactory _inner;

    public RequestDataRedactingLoggerFactory(
        IEnumerable<ILoggerProvider> providers,
        IOptionsMonitor<LoggerFilterOptions> filterOptions,
        IOptions<LoggerFactoryOptions>? options = null,
        IExternalScopeProvider? scopeProvider = null)
    {
        _inner = new LoggerFactory(providers, filterOptions, options, scopeProvider);
    }

    public ILogger CreateLogger(string categoryName)
    {
        ILogger logger = _inner.CreateLogger(categoryName);

        return LogRedaction.ForCategory(categoryName) is { } redaction ? new RedactingLogger(logger, redaction) : logger;
    }

    public void AddProvider(ILoggerProvider provider) => _inner.AddProvider(provider);

    public void Dispose() => _inner.Dispose();
}
