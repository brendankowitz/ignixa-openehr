// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Domain;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.DataLayer.SqlServer.Tests;

/// <summary>Minimal RM objects, and their canonical JSON, for rows seeded directly into the storage tables.</summary>
internal static class StoreTestRm
{
    public const string SystemId = "sql.test.system";

    public static ObjectVersionId VersionUid(Guid objectUid, int trunk) =>
        ObjectVersionId.Create(objectUid.ToString("D"), SystemId, trunk);

    public static AuditDetails Audit(string committerName) =>
        new()
        {
            SystemId = SystemId,
            TimeCommitted = new DvDateTime { Value = "2026-01-01T00:00:00.000+00:00" },
            ChangeType = new DvCodedText
            {
                Value = OpenEhrTerms.CreationRubric,
                DefiningCode = CodePhrase(OpenEhrTerms.TerminologyId, OpenEhrTerms.Creation),
            },
            Committer = new PartyIdentified { Name = committerName },
        };

    public static Composition Composition(string name) =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = "openEHR-EHR-COMPOSITION.test.v1",
            Language = CodePhrase("ISO_639-1", "en"),
            Territory = CodePhrase("ISO_3166-1", "NZ"),
            Category = new DvCodedText { Value = "event", DefiningCode = CodePhrase(OpenEhrTerms.TerminologyId, "433") },
            Composer = new PartyIdentified { Name = "Test composer" },
            Content = [],
        };

    public static EhrStatus EhrStatus(string name) =>
        new()
        {
            Name = new DvText { Value = name },
            ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
            Subject = new PartySelf(),
            IsQueryable = true,
            IsModifiable = true,
        };

    public static string Json(object value) => OpenEhrJson.Serialize(value);

    private static CodePhrase CodePhrase(string terminology, string code) =>
        new()
        {
            TerminologyId = new TerminologyId { Value = terminology },
            CodeString = code,
        };
}
