// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client.Tests.TestSupport;

/// <summary>
/// Identifiers, RM objects and the canonical JSON each one must produce. The JSON literals are written by
/// hand from the openEHR canonical JSON rules (<c>_type</c> first, then attributes in BMM order, absent
/// attributes omitted), not captured from the serializer, so a serializer or client regression shows up.
/// </summary>
internal static class Fixtures
{
    public const string BaseUri = "https://ehr.example.org/openehr/v1/";

    public const string EhrId = "7d44b88c-4199-4bad-97dc-d78268e01398";

    public const string VersionedObjectUid = "8849182c-82ad-4088-a07f-48ead4180515";

    public const string CompositionVersionUid = "8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::1";

    public const string CompositionVersionUidEscaped = "8849182c-82ad-4088-a07f-48ead4180515%3A%3AopenEHRSys.example.com%3A%3A1";

    public const string NextCompositionVersionUid = "8849182c-82ad-4088-a07f-48ead4180515::openEHRSys.example.com::2";

    public const string EhrStatusVersionUid = "6cb19121-4307-4648-9da0-d62e4d51f19b::openEHRSys.example.com::1";

    public const string EhrStatusVersionUidEscaped = "6cb19121-4307-4648-9da0-d62e4d51f19b%3A%3AopenEHRSys.example.com%3A%3A1";

    public const string EhrStatusJson =
        """{"_type":"EHR_STATUS","name":{"_type":"DV_TEXT","value":"EHR Status"},"archetype_node_id":"openEHR-EHR-EHR_STATUS.generic.v1","subject":{"_type":"PARTY_SELF"},"is_queryable":true,"is_modifiable":true}""";

    public const string CompositionJson =
        """{"_type":"COMPOSITION","name":{"_type":"DV_TEXT","value":"Vitals"},"archetype_node_id":"openEHR-EHR-COMPOSITION.encounter.v1","language":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_639-1"},"code_string":"en"},"territory":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"ISO_3166-1"},"code_string":"GB"},"category":{"_type":"DV_CODED_TEXT","value":"event","defining_code":{"_type":"CODE_PHRASE","terminology_id":{"_type":"TERMINOLOGY_ID","value":"openehr"},"code_string":"433"}},"composer":{"_type":"PARTY_SELF"}}""";

    public const string EhrJson =
        """{"_type":"EHR","system_id":{"_type":"HIER_OBJECT_ID","value":"openEHRSys.example.com"},"ehr_id":{"_type":"HIER_OBJECT_ID","value":"7d44b88c-4199-4bad-97dc-d78268e01398"},"time_created":{"_type":"DV_DATE_TIME","value":"2024-01-15T10:30:00Z"}}""";

    public static EhrStatus EhrStatus() => new()
    {
        Name = new DvText { Value = "EHR Status" },
        ArchetypeNodeId = "openEHR-EHR-EHR_STATUS.generic.v1",
        Subject = new PartySelf(),
        IsQueryable = true,
        IsModifiable = true,
    };

    public static Composition Composition() => new()
    {
        Name = new DvText { Value = "Vitals" },
        ArchetypeNodeId = "openEHR-EHR-COMPOSITION.encounter.v1",
        Language = Code("ISO_639-1", "en"),
        Territory = Code("ISO_3166-1", "GB"),
        Category = new DvCodedText { Value = "event", DefiningCode = Code("openehr", "433") },
        Composer = new PartySelf(),
    };

    public static CodePhrase Code(string terminology, string code) => new()
    {
        TerminologyId = new TerminologyId { Value = terminology },
        CodeString = code,
    };
}
