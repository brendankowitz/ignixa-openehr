// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Globalization;
using Ignixa.OpenEhr.DataLayer.TestSupport;

namespace Ignixa.OpenEhr.Application.Tests.Templates;

/// <summary>Edits of OPT XML text, for templates a test crafts from a known-good one.</summary>
public static class OptText
{
    /// <summary>An <c>occurrences</c> or <c>existence</c> interval body of <c>lower..upper</c>.</summary>
    public static string Interval(int lower, int upper) =>
        $"<lower_included>true</lower_included><upper_included>true</upper_included><lower_unbounded>false</lower_unbounded>"
        + $"<upper_unbounded>false</upper_unbounded><lower>{lower}</lower><upper>{upper}</upper>";

    /// <summary>
    /// The test template every <see cref="OpenEhrTestRm.Composition"/> conforms to, renamed to <paramref name="templateId"/>
    /// and with <paramref name="definitionContent"/> added to its definition, after the root node id.
    /// </summary>
    public static string TestTemplate(string templateId, string definitionContent)
    {
        string xml = ReplaceFirst(OpenEhrTestRm.TemplateOptXml(), $"<value>{OpenEhrTestRm.TemplateId}</value>", $"<value>{templateId}</value>");
        return ReplaceFirst(xml, "<node_id>at0000</node_id>", "<node_id>at0000</node_id>" + definitionContent);
    }

    /// <summary>
    /// The test template every <see cref="OpenEhrTestRm.Composition"/> conforms to, renamed to <paramref name="templateId"/>
    /// and with <paramref name="count"/> constraints outside any attribute added to its definition, one per line
    /// (<see cref="WarningChild"/> 1 to <paramref name="count"/>): the parser warns about each, so every COMPOSITION of
    /// the template gets <paramref name="count"/> findings.
    /// </summary>
    public static string TemplateWithWarnings(string templateId, int count) =>
        TestTemplate(templateId, string.Concat(Enumerable.Range(1, count).Select(number => $"\n<{WarningChild(number)}</children>")));

    /// <summary>The text, from its tag name to its last child, of the <paramref name="number"/>th constraint of <see cref="TemplateWithWarnings"/>.</summary>
    public static string WarningChild(int number) => string.Create(
        CultureInfo.InvariantCulture,
        $"children xsi:type=\"C_COMPLEX_OBJECT\"><rm_type_name>DV_TEXT</rm_type_name><occurrences>{Interval(1, 1)}</occurrences><node_id>at{number:D4}</node_id>");

    /// <summary>
    /// The 1-based line and position of the first occurrence of <paramref name="text"/> in <paramref name="xml"/>, as the
    /// XML reader counts them (a line feed ends a line).
    /// </summary>
    public static (int Line, int Position) PositionOf(string xml, string text)
    {
        int at = xml.IndexOf(text, StringComparison.Ordinal);
        at.ShouldBeGreaterThanOrEqualTo(0);
        int lineStart = at == 0 ? 0 : xml.LastIndexOf('\n', at - 1, StringComparison.Ordinal) + 1;
        return (xml.AsSpan(0, at).Count('\n') + 1, at - lineStart + 1);
    }

    /// <summary>Replaces the first occurrence of <paramref name="original"/>, which must occur.</summary>
    public static string ReplaceFirst(string text, string original, string replacement)
    {
        int at = text.IndexOf(original, StringComparison.Ordinal);
        at.ShouldBeGreaterThanOrEqualTo(0);
        return string.Concat(text.AsSpan(0, at), replacement, text.AsSpan(at + original.Length));
    }
}
