// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.DataLayer.SqlServer;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Reads <see cref="SqlServerAqlOptions"/> from <c>OpenEhr:Storage:SqlServer:Aql</c>, setting by setting, for
/// <see cref="OpenEhrStorageOptionsSetup"/>. A setting that is absent keeps the default; every bad value, unknown key and
/// setting of the wrong shape adds a failure that names the key, never the value.
/// </summary>
/// <remarks>
/// The options' init-only setters own the rules (positive, finite, below a maximum). Each value is checked by setting it
/// alone on a fresh instance, so its failure names its key; the options are then built from checked values only.
/// </remarks>
internal sealed class SqlServerAqlOptionsReader(IConfigurationSection section, List<string> failures)
{
    private const string PositiveInteger = "a positive integer";

    // Time spans in the one shape the README documents, [d.]hh:mm:ss[.fffffff], invariant culture. TimeSpan.TryParse
    // would also read a bare number as days ("30") and hh:mm ("0:30") as hours and minutes.
    private static readonly string[] DurationFormats = [@"hh\:mm\:ss", @"hh\:mm\:ss\.FFFFFFF", @"d\.hh\:mm\:ss", @"d\.hh\:mm\:ss\.FFFFFFF"];

    private readonly HashSet<string> _settings = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads the options, adding a failure for each setting that cannot be used.</summary>
    public SqlServerAqlOptions Read()
    {
        var defaults = new SqlServerAqlOptions();

        // An empty value is no setting (WebApplicationFactory passes every parent section of its settings with one).
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{section.Path} must be a section of settings.");
            return defaults;
        }

        SqlServerAqlOptions options = new()
        {
            MaxConcurrentQueries = Integer(
                nameof(SqlServerAqlOptions.MaxConcurrentQueries), defaults.MaxConcurrentQueries, PositiveInteger, value => new() { MaxConcurrentQueries = value }),
            MaxConcurrentQueriesPerTenant = Integer(
                nameof(SqlServerAqlOptions.MaxConcurrentQueriesPerTenant), defaults.MaxConcurrentQueriesPerTenant, PositiveInteger, value => new() { MaxConcurrentQueriesPerTenant = value }),
            AdmissionWaitTimeout = Duration(
                nameof(SqlServerAqlOptions.AdmissionWaitTimeout), defaults.AdmissionWaitTimeout, "a positive time span (for example 00:00:00.250)", value => new() { AdmissionWaitTimeout = value }),
            MaxContainmentNodes = Integer(
                nameof(SqlServerAqlOptions.MaxContainmentNodes), defaults.MaxContainmentNodes, PositiveInteger, value => new() { MaxContainmentNodes = value }),
            MaxJoinUnits = Integer(
                nameof(SqlServerAqlOptions.MaxJoinUnits), defaults.MaxJoinUnits, PositiveInteger, value => new() { MaxJoinUnits = value }),
            MaxProjectedPaths = Integer(
                nameof(SqlServerAqlOptions.MaxProjectedPaths), defaults.MaxProjectedPaths, PositiveInteger, value => new() { MaxProjectedPaths = value }),
            MaxPredicateTerms = Integer(
                nameof(SqlServerAqlOptions.MaxPredicateTerms), defaults.MaxPredicateTerms, PositiveInteger, value => new() { MaxPredicateTerms = value }),
            MaxRows = Integer(
                nameof(SqlServerAqlOptions.MaxRows), defaults.MaxRows, $"a positive integer below {int.MaxValue}", value => new() { MaxRows = value }),
            MaxResultBytes = Integer(
                nameof(SqlServerAqlOptions.MaxResultBytes), defaults.MaxResultBytes, PositiveInteger, value => new() { MaxResultBytes = value }),
            CommandTimeout = Duration(
                nameof(SqlServerAqlOptions.CommandTimeout), defaults.CommandTimeout, $"a positive time span of at most {int.MaxValue} seconds (for example 00:00:30)", value => new() { CommandTimeout = value }),
        };

        foreach (IConfigurationSection setting in section.GetChildren().Where(setting => !_settings.Contains(setting.Key)))
        {
            failures.Add($"{setting.Path} is not a setting of {section.Path}.");
        }

        return options;
    }

    private int Integer(string name, int defaultValue, string requirement, Func<int, SqlServerAqlOptions> check) =>
        Setting(
            name,
            defaultValue,
            requirement,
            TryParseInteger,
            check);

    private TimeSpan Duration(string name, TimeSpan defaultValue, string requirement, Func<TimeSpan, SqlServerAqlOptions> check) =>
        Setting(
            name,
            defaultValue,
            requirement,
            (string text, out TimeSpan value) => TimeSpan.TryParseExact(text, DurationFormats, CultureInfo.InvariantCulture, out value),
            check);

    private T Setting<T>(string name, T defaultValue, string requirement, TryParse<T> parse, Func<T, SqlServerAqlOptions> check)
    {
        _settings.Add(name);
        IConfigurationSection setting = section.GetSection(name);
        if (!setting.Exists())
        {
            return defaultValue;
        }

        if (setting.ScalarValue() is { } text && parse(text, out T value) && Accepts(check, value))
        {
            return value;
        }

        failures.Add($"{section.Path}:{name} must be {requirement}.");
        return defaultValue;
    }

    // The setter's own message quotes the value; the caller's failure names the key instead.
    private static bool Accepts<T>(Func<T, SqlServerAqlOptions> check, T value)
    {
        try
        {
            _ = check(value);
            return true;
        }
        catch (ArgumentOutOfRangeException)
        {
            return false;
        }
    }

    private static bool TryParseInteger(string text, out int value)
    {
        ReadOnlySpan<char> digits = text is ['+' or '-', ..] ? text.AsSpan(1) : text.AsSpan();
        if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9'))
        {
            value = default;
            return false;
        }

        return int.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
    }

    private delegate bool TryParse<T>(string text, out T value);
}
