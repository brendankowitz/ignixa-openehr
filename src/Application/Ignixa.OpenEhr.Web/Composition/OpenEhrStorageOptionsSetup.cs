// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.DataLayer.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Options;

namespace Ignixa.OpenEhr.Web.Composition;

/// <summary>
/// Binds <see cref="OpenEhrStorageOptions"/> from <c>OpenEhr:Storage</c>, setting by setting. <c>Provider</c> is
/// <c>InMemory</c> (the default) or <c>SqlServer</c>, compared case-insensitively. The <c>SqlServer</c> section is read
/// only for the SQL Server provider and is otherwise ignored, even when invalid. Every bad value, unknown key and setting
/// of the wrong shape is collected and thrown as one <see cref="OptionsValidationException"/> that names the keys, never
/// the values, so the host fails to start with a clear message.
/// </summary>
internal sealed class OpenEhrStorageOptionsSetup(IConfiguration configuration) : IConfigureOptions<OpenEhrStorageOptions>
{
    /// <summary>The <c>Provider</c> value that selects the in-memory store.</summary>
    public const string InMemoryProvider = "InMemory";

    /// <summary>The <c>Provider</c> value that selects the SQL Server store.</summary>
    public const string SqlServerProvider = "SqlServer";

    private const string ProviderKey = $"{OpenEhrStorageOptions.SectionName}:Provider";
    private const string SqlServerSectionName = $"{OpenEhrStorageOptions.SectionName}:{SqlServerProvider}";
    private const string ConnectionStringSetting = "ConnectionString";
    private const string ConnectionStringKey = $"{SqlServerSectionName}:{ConnectionStringSetting}";
    private const string ApplySchemaOnStartupSetting = "ApplySchemaOnStartup";
    private const string AqlSetting = "Aql";
    private const string LeaseSetting = "Lease";

    private static readonly string[] SqlServerSettings = [ConnectionStringSetting, ApplySchemaOnStartupSetting, AqlSetting, LeaseSetting];

    /// <inheritdoc />
    /// <exception cref="OptionsValidationException">A setting is not valid or not known.</exception>
    public void Configure(OpenEhrStorageOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        List<string> failures = [];
        IConfigurationSection section = configuration.GetSection(OpenEhrStorageOptions.SectionName);

        // An empty value is no setting (WebApplicationFactory passes every parent section of its settings with one); any
        // other value on the section, a provider set one level too high say, is refused rather than ignored.
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{OpenEhrStorageOptions.SectionName} must be a section of settings.");
        }

        RejectUnknownSettings(section, ["Provider", SqlServerProvider], failures);

        IConfigurationSection provider = section.GetSection("Provider");
        string? providerName = provider.Exists() ? provider.ScalarValue() : InMemoryProvider;
        if (string.Equals(providerName, SqlServerProvider, StringComparison.OrdinalIgnoreCase))
        {
            options.SqlServer = ReadSqlServer(section.GetSection(SqlServerProvider), failures);
        }
        else if (!string.Equals(providerName, InMemoryProvider, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{ProviderKey} must be '{InMemoryProvider}' or '{SqlServerProvider}'.");
        }

        if (failures.Count > 0)
        {
            throw new OptionsValidationException(Options.DefaultName, typeof(OpenEhrStorageOptions), failures);
        }
    }

    private static OpenEhrSqlServerStorageOptions? ReadSqlServer(IConfigurationSection section, List<string> failures)
    {
        // An empty value is no setting (WebApplicationFactory passes every parent section of its settings with one); any
        // other value on the section, a connection string set one level too high say, is refused rather than ignored.
        if (section.Value is { Length: > 0 })
        {
            failures.Add($"{SqlServerSectionName} must be a section of settings.");
            return null;
        }

        RejectUnknownSettings(section, SqlServerSettings, failures);
        string? connectionString = ReadConnectionString(section.GetSection(ConnectionStringSetting), failures);
        bool applySchemaOnStartup = ReadApplySchemaOnStartup(section.GetSection(ApplySchemaOnStartupSetting), failures);
        SqlServerAqlOptions aql = new SqlServerAqlOptionsReader(section.GetSection(AqlSetting), failures).Read();
        SqlTemplateLeaseOptions lease = new SqlTemplateLeaseOptionsReader(section.GetSection(LeaseSetting), failures).Read();

        return connectionString is null ? null : new OpenEhrSqlServerStorageOptions(connectionString, applySchemaOnStartup, aql, lease);
    }

    private static bool ReadApplySchemaOnStartup(IConfigurationSection setting, List<string> failures)
    {
        if (!setting.Exists())
        {
            return false;
        }

        // Exactly true or false in any case: bool.TryParse also accepts surrounding whitespace and trailing NULs.
        string? text = setting.ScalarValue();
        if (string.Equals(text, bool.TrueString, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (string.Equals(text, bool.FalseString, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        failures.Add($"{SqlServerSectionName}:{ApplySchemaOnStartupSetting} must be true or false.");
        return false;
    }

    private static string? ReadConnectionString(IConfigurationSection setting, List<string> failures)
    {
        if (setting.GetChildren().Any())
        {
            failures.Add($"{ConnectionStringKey} must be a connection string.");
            return null;
        }

        if (string.IsNullOrWhiteSpace(setting.Value))
        {
            failures.Add($"{ConnectionStringKey} is required when {ProviderKey} is {SqlServerProvider}.");
            return null;
        }

        if (!IsWellFormed(setting.Value, out int commandTimeout))
        {
            failures.Add($"{ConnectionStringKey} is not a well-formed SQL Server connection string.");
            return null;
        }

        // The authority derives a shorter bound from the validated lease intervals on its dedicated session.
        // Keep the original finite timeout for other SQL users.
        if (commandTimeout == 0)
        {
            failures.Add($"{ConnectionStringKey} must specify a positive Command Timeout for the SQL template authority lease.");
            return null;
        }

        return setting.Value;
    }

    // SqlClient's parse errors quote the string ("Keyword not supported: 'x'.", "The input string 'x' was not in a correct
    // format."), so they are replaced by the caller's fixed message and never surface. The builder parses keywords and
    // values; constructing a connection (which opens nothing) adds the checks across keywords, such as pool sizes. Every
    // exception means malformed, whatever its type: SqlClient also refuses some keywords with an InvalidOperationException
    // (Context Connection=true), and an exception that escaped here could carry the string to the logs.
    private static bool IsWellFormed(string connectionString, out int commandTimeout)
    {
        try
        {
            var builder = new SqlConnectionStringBuilder(connectionString);
            using var connection = new SqlConnection(connectionString);

            commandTimeout = builder.CommandTimeout;
            return true;
        }
        catch (Exception)
        {
            commandTimeout = default;
            return false;
        }
    }

    private static void RejectUnknownSettings(IConfigurationSection section, string[] known, List<string> failures)
    {
        foreach (IConfigurationSection setting in section.GetChildren())
        {
            if (!known.Contains(setting.Key, StringComparer.OrdinalIgnoreCase))
            {
                failures.Add($"{section.Path}:{setting.Key} is not a setting of {section.Path}.");
            }
        }
    }
}
