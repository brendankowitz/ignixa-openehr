// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Templates.Tests;

/// <summary>One input of the parser baseline, parsed through the public API unless it sets a diagnostic budget.</summary>
/// <param name="Name">The '/'-separated case name; its first segment is the category, and it names the baseline file.</param>
/// <param name="Open">Opens the document.</param>
/// <param name="MaxCharactersInDocument">The document character limit passed to the parser.</param>
/// <param name="DiagnosticLimit">A diagnostic budget other than the default, through the internal overload, or <see langword="null"/>.</param>
internal sealed record ParserBaselineCase(
    string Name,
    Func<Stream> Open,
    long MaxCharactersInDocument = OperationalTemplateParser.DefaultMaxCharactersInDocument,
    int? DiagnosticLimit = null)
{
    public OperationalTemplate Parse()
    {
        using var stream = Open();
        if (DiagnosticLimit is { } limit)
        {
            return OperationalTemplateParser.Parse(stream, MaxCharactersInDocument, new DiagnosticBudget(limit));
        }

        return MaxCharactersInDocument == OperationalTemplateParser.DefaultMaxCharactersInDocument
            ? OperationalTemplateParser.Parse(stream)
            : OperationalTemplateParser.Parse(stream, MaxCharactersInDocument);
    }
}
