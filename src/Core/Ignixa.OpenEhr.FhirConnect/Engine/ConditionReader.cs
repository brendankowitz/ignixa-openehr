// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Paths;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.FhirConnect.Engine;

/// <summary>
/// Reads the attributes of one condition below its targetRoot occurrences. A targetAttribute naming an RM attribute
/// the nodes do not have is reported and sets <see cref="Unresolved"/>, so the condition cannot hold through it.
/// </summary>
internal sealed class ConditionReader(OpenEhrSelector selector, OccurrenceBindings bindings, IReadOnlyList<ArchetypePath?> attributes, Action<string> reportUnresolved)
{
    public bool Unresolved { get; private set; }

    public IReadOnlyList<AttributeRead> Read(RmSelection root) =>
        [.. attributes.Select(attribute => new AttributeRead(Select(root, attribute), LinksCountAsPresent(root, attribute)))];

    private IReadOnlyList<RmSelection> Select(RmSelection root, ArchetypePath? attribute)
    {
        var values = selector.Select(root, attribute, bindings, out var unresolved);
        if (unresolved is not null)
        {
            Unresolved = true;
            reportUnresolved(unresolved);
        }

        return values;
    }

    /// <summary>
    /// openFHIR compatibility (core OpenEhrConditionEvaluator.java:218-240 with OpenFhirStringUtils.java:49 and 315 at
    /// 554a83b5): openFHIR evaluates <c>links</c> against the FLAT key of an ELEMENT whose value is written with pipe
    /// attributes (<c>|id</c>, <c>|code</c>, <c>|magnitude</c>, <c>|numerator</c>, <c>|ordinal</c>: IdentifierParser.java:34,
    /// QuantityParser.java:63-65 and 108-112, FhirValueReaders.java:34). Its group key keeps the pipe suffix, the attribute
    /// key <c>group/links</c> is cut at the pipe, and the cut key is the element's own, so such an element's
    /// <c>links</c> always count as present. The KDS analyte specimen mapping (<c>identifierInReference</c> under links
    /// <c>not empty</c>) relies on it: it is why the goldens hold a contained Specimen with only an identifier although the
    /// compositions have no links. Other attributes, and <c>links</c> of other nodes, are read from the RM.
    /// </summary>
    private static bool LinksCountAsPresent(RmSelection root, ArchetypePath? attribute) =>
        attribute is { Text: "links" }
        && root.Node is Element { Value: DvIdentifier or DvCodedText or DvQuantity or DvProportion or DvOrdinal };
}
