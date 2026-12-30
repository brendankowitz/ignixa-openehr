// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Serialization.Tests;

/// <summary>
/// The XML samples beside the vendored CNF templates (<c>vendor/openehr-cnf-templates</c>): COMPOSITION and ORIGINAL_VERSION
/// instances, read from the source directory. Every file is valid unless <see cref="Invalid"/> names it, so a file added to the
/// vendored set is tested as valid. A folder or file name with "valid" or "invalid" in it is upstream's and decides nothing here.
/// </summary>
internal static class CnfTemplateXmlFixtures
{
    private const string V2 = "http://schemas.openehr.org/v2";

    private static readonly string Root = Path.Combine(RepoPaths.Root, "vendor", "openehr-cnf-templates");

    /// <summary>The samples that break the schema, each with its defect and the result it is pinned to.</summary>
    public static readonly IReadOnlyList<InvalidXmlSample> Invalid =
    [
        FractionalCount("valid_templates/alternative_types/alternative_types.composition.extdatetimes.xml", "/composition", 134, 16),
        FractionalCount("valid_templates/alternative_types/alternative_types.composition.xml", "/composition", 134, 16),
        FractionalCount("valid_templates/alternative_types/alternative_types.version.xml", "/version/data", 161, 18),
        NoNamespace("valid_templates/minimal/minimal_observation.composition.participations.extdatetimes_FIXED_EXAMPLE.xml", 1),
        NoNamespace("valid_templates/minimal/test.xml", 2),
        MissingName("invalid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.invalid.xml"),
        MissingName("valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.invalid.xml"),
        MissingNarrative("invalid_templates/nested/nested.composition.extdatetimes.invalid.xml"),
        MissingNarrative("valid_templates/nested/nested.composition.extdatetimes.invalid.xml"),
        MissingIsmTransition("valid_templates/minimal/minimal_action_2.instance.composition.xml"),
        MissingIsmTransition("valid_templates/minimal/minimal_action_2.instance.version.xml"),
        MixedDateTimes(
            "valid_templates/minimal_entry_combination/obs_admin.composition.extdatetimes.xml",
            "2019-04-16T21:08:14,127+0000", "2019-04-16T21:08:14,129+0000", "2019-04-16T21:08:14,130+0000"),
        MixedDateTimes(
            "valid_templates/minimal_entry_combination/obs_eva.composition.extdatetimes.xml",
            "2019-04-16T21:08:52,970+0000", "2019-04-16T21:08:52,974+0000", "2019-04-16T21:08:52,975+0000"),
        MixedDateTimes(
            "valid_templates/minimal_entry_combination/obs_inst.composition.extdatetimes.xml",
            "2019-04-16T21:08:23,400+0000", "2019-04-16T21:08:23,403+0000", "2019-04-16T21:08:23,403+0000"),
        MixedDateTimes(
            "valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.v2.xml",
            "2019-04-16T21:08:11,380+0000", "2019-04-16T21:08:11,384+0000"),
        MixedDateTimes(
            "valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.v2_2.xml",
            "2019-04-16T21:08:11,380+0000", "2019-04-16T21:08:11,384+0000"),
        MixedDateTimes(
            "valid_templates/minimal_persistent/persistent_minimal.composition.extdatetime.xml",
            "2019-04-16T21:08:11,380+0000", "2019-04-16T21:08:11,384+0000"),
        MixedDateTimes(
            "valid_templates/minimal_persistent/persistent_minimal_all_entries.composition.extdatetimes.xml",
            "2019-04-16T21:08:56,406+0000", "2019-04-16T21:08:56,407+0000", "2019-04-16T21:08:56,477+0000"),
    ];

    /// <summary>Every sample <see cref="Invalid"/> does not name.</summary>
    public static TheoryData<string> Valid => [.. AllPaths().Except(Invalid.Select(sample => sample.Path))];

    public static TheoryData<string> Refused => [.. Invalid.Where(sample => sample.ReaderError is not null).Select(sample => sample.Path)];

    public static TheoryData<string> ReadButInvalid => [.. Invalid.Where(sample => sample.ReaderError is null).Select(sample => sample.Path)];

    public static IReadOnlyList<string> AllPaths() =>
        [.. Directory.EnumerateFiles(Root, "*.xml", SearchOption.AllDirectories)
            .Select(file => Path.GetRelativePath(Root, file).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

    public static byte[] ReadBytes(string path) => File.ReadAllBytes(Path.Combine(Root, path));

    public static InvalidXmlSample InvalidSample(string path) => Invalid.Single(sample => sample.Path == path);

    private static InvalidXmlSample FractionalCount(string path, string composition, int line, int position) => new(
        path,
        "A DV_COUNT magnitude is 456.789; DataTypes.xsd:86 declares it xs:long and RM 1.1.0 declares it Integer64.",
        $"The text is not an Integer64 (a 64-bit integer) at {composition}/content[0]/data/events[0]/data/items[0]/value/magnitude. Line {line}, position {position}.",
        []);

    private static InvalidXmlSample NoNamespace(string path, int line) => new(
        path,
        "The document has no namespace, so none of its elements is an openEHR element.",
        $"The root element is not in an openEHR namespace (http://schemas.openehr.org/v2 or http://schemas.openehr.org/v1) at /composition. Line {line}, position 2.",
        []);

    private static InvalidXmlSample MissingName(string path) => new(
        path,
        "The entry has no name (a comment in the file says it was removed); Common.xsd (LOCATABLE) requires it.",
        null,
        [$"The element 'content' in namespace '{V2}' has invalid child element 'archetype_details' in namespace '{V2}'. List of possible elements expected: 'name' in namespace '{V2}'."]);

    private static InvalidXmlSample MissingNarrative(string path) => new(
        path,
        "The INSTRUCTION has no narrative (a comment in the file says it was removed); the schema requires it.",
        null,
        [$"The element 'items' in namespace '{V2}' has invalid child element 'activities' in namespace '{V2}'. List of possible elements expected: 'provider, other_participations, workflow_id, protocol, guideline_id, narrative' in namespace '{V2}'."]);

    private static InvalidXmlSample MissingIsmTransition(string path) => new(
        path,
        "The ACTION has no ism_transition; the schema requires it.",
        null,
        [$"The element 'content' in namespace '{V2}' has incomplete content. List of possible elements expected: 'ism_transition' in namespace '{V2}'."]);

    private static InvalidXmlSample MixedDateTimes(string path, params string[] values) => new(
        path,
        "Date/times join an extended date and time to a basic offset (+0000); BaseTypes.xsd (Iso8601DateTime) allows one form or the other.",
        null,
        [.. values.Select(value => $"The '{V2}:value' element is invalid - The value '{value}' is invalid according to its datatype '{V2}:Iso8601DateTime' - The Pattern constraint failed.")]);
}
