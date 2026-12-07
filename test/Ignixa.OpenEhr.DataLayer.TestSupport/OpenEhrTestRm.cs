// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Globalization;
using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.DataLayer.TestSupport;

/// <summary>Builders for the RM objects the storage tests commit: EHR_STATUS, COMPOSITION, audits and version uids.</summary>
public static class OpenEhrTestRm
{
    /// <summary>The creating system id used by the builders.</summary>
    public const string SystemId = "test-system";

    /// <summary>A fixed base time; version times in tests are offsets from it.</summary>
    public static readonly DateTimeOffset BaseTime = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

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

    /// <summary>Creates an EHR_STATUS whose subject has an external reference when <paramref name="subject"/> is given.</summary>
    public static EhrStatus EhrStatus(SubjectKey? subject = null, bool isModifiable = true, string name = "EHR Status") =>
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
                        Type = "PERSON",
                        Id = new GenericId { Value = subject.Id, Scheme = "test" },
                    },
            },
            IsQueryable = true,
            IsModifiable = isModifiable,
        };

    /// <summary>Creates a minimal COMPOSITION with the given name.</summary>
    public static Composition Composition(string name = "Test composition") =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = "openEHR-EHR-COMPOSITION.test.v1",
            Language = CodePhrase("ISO_639-1", "en"),
            Territory = CodePhrase("ISO_3166-1", "NZ"),
            Category = OpenEhrCoded("433", "event"),
            Composer = new PartyIdentified { Name = "Test composer" },
            Content = [],
        };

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
