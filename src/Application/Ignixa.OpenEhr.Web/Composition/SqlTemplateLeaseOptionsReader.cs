// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.DataLayer.SqlServer;

namespace Ignixa.OpenEhr.Web.Composition;

internal sealed class SqlTemplateLeaseOptionsReader(IConfigurationSection section, List<string> failures)
{
    private static readonly SqlTemplateLeaseOptions Defaults = new();
    private static readonly string[] Settings =
    [
        nameof(SqlTemplateLeaseOptions.LifetimeSeconds),
        nameof(SqlTemplateLeaseOptions.RenewalIntervalSeconds),
        nameof(SqlTemplateLeaseOptions.SafetyMarginSeconds),
    ];

    internal SqlTemplateLeaseOptions Read()
    {
        if (section.Value is { Length: > 0 } || section.GetChildren().Any(setting => !Settings.Contains(setting.Key, StringComparer.OrdinalIgnoreCase)))
        {
            failures.Add($"{section.Path} must be a section with only the documented SQL lease settings.");
        }

        int lifetime = Seconds(nameof(SqlTemplateLeaseOptions.LifetimeSeconds), Defaults.LifetimeSeconds, 4);
        int renewal = Seconds(nameof(SqlTemplateLeaseOptions.RenewalIntervalSeconds), Defaults.RenewalIntervalSeconds, 1);
        int margin = Seconds(nameof(SqlTemplateLeaseOptions.SafetyMarginSeconds), Defaults.SafetyMarginSeconds, 1);
        if (renewal * 3 >= lifetime)
        {
            failures.Add($"{section.Path}:RenewalIntervalSeconds must be less than one third of LifetimeSeconds.");
            return Defaults;
        }

        if (margin < renewal || margin + (2 * renewal) >= lifetime)
        {
            failures.Add($"{section.Path}:SafetyMarginSeconds must allow at least two renewal intervals before the cutoff and must be at least one renewal interval.");
            return Defaults;
        }

        return new SqlTemplateLeaseOptions(lifetime, renewal, margin);
    }

    private int Seconds(string name, int fallback, int minimum)
    {
        IConfigurationSection setting = section.GetSection(name);
        if (!setting.Exists())
        {
            return fallback;
        }

        if (int.TryParse(setting.ScalarValue(), NumberStyles.None, CultureInfo.InvariantCulture, out int value)
            && value >= minimum && value <= 300)
        {
            return value;
        }

        failures.Add(string.Create(CultureInfo.InvariantCulture, $"{setting.Path} must be an integer from {minimum} to 300 seconds."));
        return fallback;
    }
}
