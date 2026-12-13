// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>Restores the attribution that was current before <see cref="IssueSink.Attribute"/>.</summary>
internal readonly struct AttributionScope(IssueSink sink, (string MappingName, string? OpenEhrPath)? previous) : IDisposable
{
    public void Dispose() => sink.Restore(previous);
}
