// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Paths;

internal sealed record ConstructionRequest(int Order, OccurrenceHandle Handle, ArchetypePath? RelativePath, object? Value, string? Hint)
{
    public string Path => RelativePath is null ? Handle.Path.Text : CompositionBuilder.Join(Handle.Path.Text, RelativePath.Text);
}
