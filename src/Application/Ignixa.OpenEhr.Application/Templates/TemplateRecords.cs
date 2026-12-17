// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Domain.Templates;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Application.Templates;

/// <summary>The record upload and replacement store for a checked template.</summary>
internal static class TemplateRecords
{
    /// <summary>
    /// Builds the record of <paramref name="template"/>, parsed from <paramref name="optXml"/>, created now: a whole
    /// millisecond, as commit times are, since stores keep millisecond precision and the returned view must equal a read.
    /// </summary>
    public static TemplateRecord New(OperationalTemplate template, string optXml, TimeProvider timeProvider)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        return new TemplateRecord(
            template.TemplateId,
            optXml,
            template.Concept,
            template.Definition.ArchetypeId,
            now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMillisecond)));
    }
}
