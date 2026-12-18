// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>
/// Builders for the RM objects the storage tests commit: EHR_STATUS, COMPOSITION, FOLDER, audits and version uids. Every
/// <see cref="Composition"/> conforms to the operational template <see cref="TemplateOptXml"/> (<see cref="TemplateId"/>).
/// </summary>
public static class OpenEhrTestRm
{
    /// <summary>The creating system id used by the builders.</summary>
    public const string SystemId = "test-system";

    /// <summary>The template id of <see cref="TemplateOptXml"/>, which every built COMPOSITION names.</summary>
    public const string TemplateId = "ignixa_test.en.v1";

    /// <summary>The archetype of every built COMPOSITION, the root of <see cref="TemplateOptXml"/>.</summary>
    public const string CompositionArchetypeId = "openEHR-EHR-COMPOSITION.test.v1";

    /// <summary>The archetype node id of every built FOLDER.</summary>
    public const string FolderArchetypeId = "openEHR-EHR-FOLDER.generic.v1";

    /// <summary>The <c>GENERIC_ID</c> scheme of the subject external reference id <see cref="EhrStatus"/> builds by default.</summary>
    public const string SubjectScheme = "test";

    /// <summary>The party type (<c>external_ref.type</c>) of the subject <see cref="EhrStatus"/> builds by default.</summary>
    public const string SubjectPartyType = "PERSON";

    /// <summary>A fixed base time; version times in tests are offsets from it.</summary>
    public static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Returns the whole link of the subject <see cref="EhrStatus"/> builds for <paramref name="subject"/> by default.</summary>
    public static SubjectLinkIdentity LinkOf(SubjectKey subject) => new(subject, SubjectScheme, SubjectPartyType);

    /// <summary>Returns <see cref="BaseTime"/> plus <paramref name="minutes"/>.</summary>
    public static DateTimeOffset At(int minutes) => BaseTime.AddMinutes(minutes);

    /// <summary>Creates <c>objectUid::systemId::trunk</c>.</summary>
    public static ObjectVersionId VersionId(Guid objectUid, int trunk, string systemId = SystemId) =>
        ObjectVersionId.Create(objectUid.ToString("D"), systemId, trunk);

    /// <summary>Creates a commit audit with the given change type.</summary>
    public static AuditDetails Audit(
        DateTimeOffset time,
        string changeTypeCode = OpenEhrTerms.Creation,
        string changeTypeRubric = OpenEhrTerms.CreationRubric,
        string committerName = "Test committer") =>
        new()
        {
            SystemId = SystemId,
            TimeCommitted = new DvDateTime
            {
                Value = time.ToString("yyyy-MM-dd'T'HH:mm:ss.fffzzz", CultureInfo.InvariantCulture),
            },
            ChangeType = OpenEhrCoded(changeTypeCode, changeTypeRubric),
            Committer = new PartyIdentified { Name = committerName },
        };

    /// <summary>
    /// Creates an EHR_STATUS whose subject has an external reference when <paramref name="subject"/> is given, of type
    /// <paramref name="partyType"/> and identified by a <c>GENERIC_ID</c> in the <paramref name="scheme"/> scheme.
    /// </summary>
    public static EhrStatus EhrStatus(
        SubjectKey? subject = null,
        bool isModifiable = true,
        string name = "EHR Status",
        string scheme = SubjectScheme,
        string partyType = SubjectPartyType) =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
            Subject = new PartySelf
            {
                ExternalRef = subject is null
                    ? null
                    : new PartyRef
                    {
                        Namespace = subject.Namespace,
                        Type = partyType,
                        Id = new GenericId { Value = subject.Id, Scheme = scheme },
                    },
            },
            IsQueryable = true,
            IsModifiable = isModifiable,
        };

    /// <summary>
    /// Creates a minimal COMPOSITION with the given name. It conforms to <see cref="TemplateOptXml"/>: its archetype
    /// details name <see cref="CompositionArchetypeId"/> and <paramref name="templateId"/> (by default
    /// <see cref="TemplateId"/>, the id of <see cref="TemplateOptXml"/>), and its category is event (433).
    /// </summary>
    public static Composition Composition(string name = "Test composition", string templateId = TemplateId) =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = CompositionArchetypeId,
            ArchetypeDetails = new Archetyped
            {
                ArchetypeId = new ArchetypeId { Value = CompositionArchetypeId },
                TemplateId = new TemplateId { Value = templateId },
                RmVersion = "1.1.0",
            },
            Language = CodePhrase("ISO_639-1", "en"),
            Territory = CodePhrase("ISO_3166-1", "NZ"),
            Category = OpenEhrCoded("433", "event"),
            Composer = new PartyIdentified { Name = "Test composer" },
            Content = [],
        };

    /// <summary>
    /// Creates a directory FOLDER named <paramref name="name"/> with one sub-folder (<c>episodes</c>) that holds one item, an
    /// OBJECT_REF to a composition, so a round trip covers nested folders and items.
    /// </summary>
    public static Folder Folder(string name = "root") =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = FolderArchetypeId,
            Folders =
            [
                new Folder
                {
                    Name = new DvText { Value = "episodes" },
                    ArchetypeNodeId = FolderArchetypeId,
                    Items =
                    [
                        new ObjectRef
                        {
                            Namespace = "local",
                            Type = "VERSIONED_COMPOSITION",
                            Id = new HierObjectId { Value = "8f1f6d3c-4a2b-4c5d-9e6f-708192a3b4c5" },
                        },
                    ],
                },
            ],
        };

    /// <summary>Returns the OPT 1.4 XML of the template every built COMPOSITION conforms to.</summary>
    public static string TemplateOptXml()
    {
        using Stream stream = typeof(OpenEhrTestRm).Assembly.GetManifestResourceStream("Ignixa.OpenEhr.DataLayer.TestSupport.ignixa_test.opt")
            ?? throw new InvalidOperationException("The embedded test template is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private static DvCodedText OpenEhrCoded(string code, string rubric) =>
        new()
        {
            Value = rubric,
            DefiningCode = CodePhrase(OpenEhrTerms.TerminologyId, code),
        };

    private static CodePhrase CodePhrase(string terminology, string code) =>
        new()
        {
            TerminologyId = new TerminologyId { Value = terminology },
            CodeString = code,
        };
}
