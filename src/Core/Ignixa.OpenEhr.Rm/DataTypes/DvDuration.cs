// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Rm;

public partial class DvDuration
{
    /// <summary>Parses <see cref="Value"/> without modifying it; false when it is null or not a valid ISO 8601 duration.</summary>
    public bool TryParseValue(out Iso8601Duration value) => Iso8601Duration.TryParse(Value, out value);

    /// <summary>Parses <see cref="Value"/> without modifying it.</summary>
    /// <exception cref="InvalidOperationException"><see cref="Value"/> is null.</exception>
    /// <exception cref="FormatException"><see cref="Value"/> is not a valid ISO 8601 duration.</exception>
    public Iso8601Duration ParseValue() => Iso8601Duration.Parse(Value ?? throw new InvalidOperationException("DV_DURATION value is not set."));
}
