// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths;

internal sealed record ConstructionRequest(int Order, OccurrenceHandle Handle, ArchetypePath? RelativePath, object? Value, string? Hint)
{
    public DiagnosticPath Path => Location(Handle.Path, RelativePath);

    internal static DiagnosticPath Location(ArchetypePath binding, ArchetypePath? relative = null)
    {
        DiagnosticPath? prefix = binding.IsAbsolute ? DiagnosticPath.Root : null;
        if (relative?.IsAbsolute != true)
        {
            foreach (var segment in binding.Segments)
            {
                prefix = Append(prefix, binding, segment);
            }
        }

        if (relative is not null)
        {
            if (relative.IsAbsolute)
            {
                prefix = DiagnosticPath.Root;
            }

            foreach (var segment in relative.Segments)
            {
                prefix = Append(prefix, relative, segment);
            }
        }

        return prefix!;
    }

    internal static DiagnosticPath Append(DiagnosticPath? prefix, ArchetypePath source, ArchetypePathSegment segment)
    {
        var name = (segment.Attribute ?? "..").AsMemory();
        var path = prefix is null ? DiagnosticPath.Field(name) : prefix.Child(name);
        int offset = segment.Span.Start + name.Length;
        foreach (var predicate in segment.Predicates)
        {
            path = path.Suffix(source.Text.AsMemory(offset, predicate.Span.Start - offset));
            var token = source.Text.AsMemory(predicate.Span.Start, predicate.Span.Length);
            if (predicate is NameValuePredicate)
            {
                // Preserve the spelling, quotes and escapes from the request. The quoted value,
                // not its name/value='...' syntax, is the field to excerpt.
                int start = token.Span.IndexOfAny('\'', '"') + 1;
                path = path.Suffix(token[..start]).Suffix(token[start..^1]).Suffix(token[^1..]);
            }
            else
            {
                path = path.Suffix(token);
            }
            offset = predicate.Span.End;
        }

        return offset == segment.Span.End ? path : path.Suffix(source.Text.AsMemory(offset, segment.Span.End - offset));
    }
}
