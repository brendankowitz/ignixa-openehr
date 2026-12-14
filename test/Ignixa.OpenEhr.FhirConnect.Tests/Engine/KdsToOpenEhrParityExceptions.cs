// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Tests.Engine;

/// <summary>
/// A difference from a KDS toOpenEHR golden that the parity test tolerates, pinned to its patient, its exact JSON Pointer,
/// its family and both values. There are no wildcards: one entry tolerates one difference.
/// </summary>
/// <param name="Patient">The MII example patient number (the fixture file name carries it).</param>
/// <param name="Pointer">The JSON Pointer of the difference, in the canonical RM JSON of the composition.</param>
/// <param name="Family">The named, parent-approved family (<c>N1</c> to <c>N4</c>) of DECISIONS p11 D5.</param>
/// <param name="Expected">The golden's value as compact JSON.</param>
/// <param name="Actual">The output's value as compact JSON; null when it is missing.</param>
/// <param name="Reason">Why it is tolerated, citing the decision.</param>
internal sealed record KdsToOpenEhrParityException(int Patient, string Pointer, string Family, string Expected, string? Actual, string Reason)
{
    public bool Matches(int patient, JsonDifference difference) =>
        Patient == patient && difference.Pointer == Pointer && difference.Expected == Expected && difference.Actual == Actual;
}

/// <summary>
/// DECISIONS p11 D5: the only differences the ten MII toOpenEHR pairs may show against their openFHIR goldens, one list per
/// patient and family. A family lists the nodes it affects; each node's pointer is the node plus the family's fixed member
/// suffix, so every entry is still an exact pointer and matches only itself. An unlisted difference and a listed one that no
/// longer occurs both fail <see cref="KdsToOpenEhrParityTests"/>. Measured in 11.11A (kds-diff-report.md): 221 in all.
/// </summary>
internal static class KdsToOpenEhrParityExceptions
{
    public const string N1 = "N1";
    public const string N2 = "N2";
    public const string N3 = "N3";
    public const string N4 = "N4";

    /// <summary>The families D5 approved, and nothing else.</summary>
    public static readonly IReadOnlyList<string> Families = [N1, N2, N3, N4];

    private const string Composition = "";
    private const string OtherContextIdentity = "/context/other_context/items/2";
    private const string Observation = "/content/0";
    private const string Tree = "/content/0/data/events/0/data/items/";

    private const string RmVersion = "/archetype_details/rm_version";
    private const string SnomedTerminology = "/value/defining_code/terminology_id/value";
    private const string Issuer = "/value/issuer";

    public static readonly IReadOnlyList<KdsToOpenEhrParityException> Approved =
    [
        .. N1For(1, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5"), T("6"), T("7")),
        .. N2For(1, T("1/items/0"), T("1/items/3"), T("1/items/4"), T("2/items/3"), T("3/items/3"), T("4/items/3"), T("5/items/3"), T("6/items/3")),
        .. N3For(1, T("1/items/1"), T("2/items/6"), T("3/items/6"), T("4/items/6"), T("5/items/6"), T("6/items/6")),
        .. N4For(1, T("1/items/6")),

        .. N1For(2, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(2, T("1/items/0"), T("1/items/2"), T("2/items/3"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(2, T("1/items/1"), T("2/items/6"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(2, T("1/items/4")),

        .. N1For(3, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(3, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(3, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(3, T("1/items/4"), T("2/items/4")),

        .. N1For(4, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(4, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(4, T("1/items/1"), T("2/items/1")),
        .. N3LowerCaseFor(4, T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(4, T("1/items/4"), T("2/items/4")),

        .. N1For(5, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(5, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/3"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(5, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(5, T("1/items/4"), T("2/items/5")),

        .. N1For(6, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(6, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(6, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(6, T("1/items/4"), T("2/items/4")),

        .. N1For(7, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(7, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(7, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(7, T("1/items/4"), T("2/items/4")),

        .. N1For(8, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(8, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(8, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(8, T("1/items/4"), T("2/items/4")),

        .. N1For(9, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(9, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(9, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(9, T("1/items/4"), T("2/items/4")),

        .. N1For(10, Composition, OtherContextIdentity, Observation, T("1"), T("2"), T("3"), T("4"), T("5")),
        .. N2For(10, T("1/items/0"), T("1/items/2"), T("2/items/0"), T("2/items/2"), T("3/items/3"), T("4/items/3"), T("5/items/3")),
        .. N3For(10, T("1/items/1"), T("2/items/1"), T("3/items/6"), T("4/items/6"), T("5/items/6")),
        .. N4For(10, T("1/items/4"), T("2/items/4")),
    ];

    /// <summary>A node under the observation's event data tree.</summary>
    private static string T(string relative) => Tree + relative;

    /// <summary>N1 (normalization): the Paths builder stamps RM release 1.1.0 where the 1.0.4 goldens carry 1.0.4.</summary>
    private static IEnumerable<KdsToOpenEhrParityException> N1For(int patient, params string[] nodes) => Entries(patient, N1, nodes, RmVersion, "\"1.0.4\"", "\"1.1.0\"",
        "D5 N1: the Paths builder stamps the RM release it implements (1.1.0); the golden was produced by an RM 1.0.4 stack");

    /// <summary>N2 (F134): the source's SNOMED edition-URI Coding.version is dropped by the default conversion options.</summary>
    private static IEnumerable<KdsToOpenEhrParityException> N2For(int patient, params string[] nodes) => Entries(patient, N2, nodes, SnomedTerminology, "\"http://snomed.info/sct (20230731)\"", "\"http://snomed.info/sct\"",
        "D5 N2 (F134): the source Coding.version is an edition URI; C-DT with default options drops it and reports Lossy");

    /// <summary>N3 (F112): the projection drops a DV_IDENTIFIER issuer that the OPT does not declare.</summary>
    private static IEnumerable<KdsToOpenEhrParityException> N3For(int patient, params string[] nodes) => Entries(patient, N3, nodes, Issuer, "\"https://www.charite.de/fhir/sid/Bioproben\"", null,
        "D5 N3 (F112): the OPT's DV_IDENTIFIER declares no attributes, so the value projection drops issuer and reports Lossy");

    /// <summary>N3 as <see cref="N3For"/>, for the three analyte specimen ids of patient 4, whose golden spells the issuer in lower case (the engine's output is absent either way).</summary>
    private static IEnumerable<KdsToOpenEhrParityException> N3LowerCaseFor(int patient, params string[] nodes) => Entries(patient, N3, nodes, Issuer, "\"https://www.charite.de/fhir/sid/bioproben\"", null,
        "D5 N3 (F112): the OPT's DV_IDENTIFIER declares no attributes, so the value projection drops issuer and reports Lossy; this golden spells it in lower case");

    /// <summary>N4 (F135): one of two same-id ELEMENT alternatives that differ only in value type cannot be addressed.</summary>
    private static IEnumerable<KdsToOpenEhrParityException> N4For(int patient, params string[] nodes) => Entries(patient, N4, nodes, string.Empty,
        "{\"_type\":\"ELEMENT\",\"name\":{\"_type\":\"DV_TEXT\",\"value\":\"Adequacy for testing\"},\"archetype_node_id\":\"at0041\",\"value\":{\"_type\":\"DV_CODED_TEXT\",\"value\":\"Satisfactory \",\"defining_code\":{\"_type\":\"CODE_PHRASE\",\"terminology_id\":{\"_type\":\"TERMINOLOGY_ID\",\"value\":\"local\"},\"code_string\":\"at0062\"}}}",
        null, "D5 N4 (F135): the OPT has two ELEMENT alternatives with node id at0041 that differ only in value type; the engine reports it Unmapped and writes neither");

    private static IEnumerable<KdsToOpenEhrParityException> Entries(int patient, string family, string[] nodes, string suffix, string expected, string? actual, string reason) =>
        nodes.Select(node => new KdsToOpenEhrParityException(patient, node + suffix, family, expected, actual, reason));
}
