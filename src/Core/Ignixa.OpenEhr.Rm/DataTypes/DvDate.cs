// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

public partial class DvDate
{
    /// <summary>Parses <see cref="Value"/> without modifying it; false when it is null or not a valid ISO 8601 date.</summary>
    public bool TryParseValue(out Iso8601Date value) => Iso8601Date.TryParse(Value, out value);

    /// <summary>Parses <see cref="Value"/> without modifying it.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Value"/> is null.</exception>
    /// <exception cref="FormatException"><see cref="Value"/> is not a valid ISO 8601 date.</exception>
    public Iso8601Date ParseValue() => Iso8601Date.Parse(Value ?? throw new InvalidOperationException("DV_DATE value is not set."));
}
