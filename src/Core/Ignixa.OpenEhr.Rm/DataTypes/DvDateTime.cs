// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

public partial class DvDateTime
{
    /// <summary>Parses <see cref="Value"/> without modifying it; false when it is null or not a valid ISO 8601 date-time.</summary>
    public bool TryParseValue(out Iso8601DateTime value) => Iso8601DateTime.TryParse(Value, out value);

    /// <summary>Parses <see cref="Value"/> without modifying it.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Value"/> is null.</exception>
    /// <exception cref="FormatException"><see cref="Value"/> is not a valid ISO 8601 date-time.</exception>
    public Iso8601DateTime ParseValue() => Iso8601DateTime.Parse(Value ?? throw new InvalidOperationException("DV_DATE_TIME value is not set."));
}
