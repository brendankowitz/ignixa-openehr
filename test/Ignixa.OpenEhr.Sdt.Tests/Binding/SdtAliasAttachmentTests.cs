// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using Ignixa.OpenEhr.Sdt.Formats.Binding;
using static Ignixa.OpenEhr.Sdt.Tests.OptXml;

namespace Ignixa.OpenEhr.Sdt.Tests.Binding;

/// <summary>
/// An <c>_</c> spelling reaches the node the template generates for an RM attribute without spelling that node's id, so
/// the id may be longer than a key part could be (here a <c>LOCATABLE</c> the template places under
/// <c>context/participations</c>, named from a long term). Staging places each attached occurrence among its parent's
/// children by the node itself, never by hashing its id: the work of any number of attachments does not depend on the
/// id's width, and the short spelling is accepted.
/// </summary>
public class SdtAliasAttachmentTests
{
    private const int LongName = 4000;

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    public void GivenRepeatedAttachmentsThroughAShortAliasToANodeWithALongId_WhenStaged_ThenTheirWorkDoesNotDependOnTheIdsWidth(int attachments)
    {
        WebTemplate longNamed = Participations(new string('n', LongName));
        WebTemplate shortNamed = Participations("party");
        longNamed.Tree.SelfAndDescendants().Single(node => node.Route is [{ Attribute: "participations" }]).Id.Length.ShouldBe(LongName);

        long longWork = Work(longNamed, attachments);
        long shortWork = Work(shortNamed, attachments);

        longWork.ShouldBe(shortWork);
    }

    private static long Work(WebTemplate template, int attachments)
    {
        string fields = string.Join(", ", Enumerable.Range(0, attachments).Select(i => $"\"sdt_inline.v1/context/_participation:{i}/p\": \"a\""));
        using JsonDocument document = JsonDocument.Parse("{ " + fields + " }");

        SdtStagingResult result = SdtStaging.Flat(document.RootElement, template);

        result.IsSuccess.ShouldBeTrue(result.Issue?.ToString());
        return result.Ledger.Work;
    }

    // The context's participations hold a CLUSTER, a LOCATABLE, which the generator names from its term.
    private static WebTemplate Participations(string name) =>
        WebTemplateGenerator.Generate(OptFixtures.Parse(Template(
            Element("at0001"),
            Term("at0000", "Inline cluster") + Term("at0001", "Text"),
            compositionAttributes: Single("context", Complex("EVENT_CONTEXT", string.Empty, Multiple("participations", Complex("CLUSTER", "at0098", Multiple("items", Element("at0097")), upper: null)))))
            .Replace(
                """<term_definitions code="at0000"><items id="text">Inline</items></term_definitions>""",
                """<term_definitions code="at0000"><items id="text">Inline</items></term_definitions>""" + Term("at0098", name) + Term("at0097", "p"),
                StringComparison.Ordinal)));
}
