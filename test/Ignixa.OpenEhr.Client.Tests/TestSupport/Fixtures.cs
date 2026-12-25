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

    /// <summary>
    /// <see cref="EhrStatus"/> as canonical XML in <paramref name="namespaceUri"/>, written by hand from the ITS-XML rules:
    /// <c>archetype_node_id</c> as an attribute, <c>subject</c> without <c>xsi:type</c> because PARTY_SELF is its declared type.
    /// </summary>
    public static string EhrStatusXml(string namespaceUri) =>
        $"""<?xml version="1.0" encoding="utf-8"?><ehr_status xmlns="{namespaceUri}" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="EHR_STATUS" archetype_node_id="openEHR-EHR-EHR_STATUS.generic.v1"><name><value>EHR Status</value></name><subject/><is_queryable>true</is_queryable><is_modifiable>true</is_modifiable></ehr_status>""";

    /// <summary>
    /// <see cref="Composition"/> as canonical XML in <paramref name="namespaceUri"/>, written by hand; <c>composer</c> carries
    /// <c>xsi:type</c> because its declared type, PARTY_PROXY, is abstract.
    /// </summary>
    public static string CompositionXml(string namespaceUri) =>
        $"""<?xml version="1.0" encoding="utf-8"?><composition xmlns="{namespaceUri}" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="COMPOSITION" archetype_node_id="openEHR-EHR-COMPOSITION.encounter.v1"><name><value>Vitals</value></name><language><terminology_id><value>ISO_639-1</value></terminology_id><code_string>en</code_string></language><territory><terminology_id><value>ISO_3166-1</value></terminology_id><code_string>GB</code_string></territory><category><value>event</value><defining_code><terminology_id><value>openehr</value></terminology_id><code_string>433</code_string></defining_code></category><composer xsi:type="PARTY_SELF"/></composition>""";

    /// <summary>
    /// <see cref="EhrJson"/> as canonical XML in <paramref name="namespaceUri"/>, written by hand; no child carries
    /// <c>xsi:type</c> because each value is of its declared type.
    /// </summary>
    public static string EhrXml(string namespaceUri) =>
        $"""<?xml version="1.0" encoding="utf-8"?><ehr xmlns="{namespaceUri}" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="EHR"><system_id><value>openEHRSys.example.com</value></system_id><ehr_id><value>7d44b88c-4199-4bad-97dc-d78268e01398</value></ehr_id><time_created><value>2024-01-15T10:30:00Z</value></time_created></ehr>""";

    public const string DirectoryVersionUid = "5a1ef2b4-0d5c-4b8e-9a54-3d6f0b7a9c21::openEHRSys.example.com::1";

    public const string DirectoryVersionUidEscaped = "5a1ef2b4-0d5c-4b8e-9a54-3d6f0b7a9c21%3A%3AopenEHRSys.example.com%3A%3A1";

    public const string NextDirectoryVersionUid = "5a1ef2b4-0d5c-4b8e-9a54-3d6f0b7a9c21::openEHRSys.example.com::2";

    public const string FolderJson =
        """{"_type":"FOLDER","name":{"_type":"DV_TEXT","value":"root"},"archetype_node_id":"at0000"}""";

    /// <summary><see cref="Folder"/> as canonical XML in <paramref name="namespaceUri"/>, written by hand from the ITS-XML rules.</summary>
    public static string FolderXml(string namespaceUri) =>
        $"""<?xml version="1.0" encoding="utf-8"?><folder xmlns="{namespaceUri}" xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xsi:type="FOLDER" archetype_node_id="at0000"><name><value>root</value></name></folder>""";

    public static Folder Folder() => new()
    {
        Name = new DvText { Value = "root" },
        ArchetypeNodeId = "at0000",
    };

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
