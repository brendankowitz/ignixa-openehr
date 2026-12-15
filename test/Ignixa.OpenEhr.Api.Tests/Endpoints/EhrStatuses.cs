// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>EHR_STATUS request bodies.</summary>
internal static class EhrStatuses
{
    /// <summary>An EHR_STATUS whose subject is <paramref name="subjectId"/> in <paramref name="subjectNamespace"/>.</summary>
    public static string WithSubject(string subjectId, string subjectNamespace = "examples", bool isModifiable = true, string? uid = null) =>
        Status(
            $$$"""
            {"_type":"PARTY_SELF","external_ref":{"_type":"PARTY_REF","id":{"_type":"GENERIC_ID","value":"{{{subjectId}}}","scheme":"id_scheme"},"namespace":"{{{subjectNamespace}}}","type":"PERSON"}}
            """,
            isModifiable,
            uid);

    /// <summary>An EHR_STATUS with a PARTY_SELF subject and no external reference.</summary>
    public static string Anonymous(bool isModifiable = true, string? uid = null) =>
        Status("""{"_type":"PARTY_SELF"}""", isModifiable, uid);

    /// <summary>An EHR_STATUS without the mandatory subject.</summary>
    public static string WithoutSubject() =>
        """{"_type":"EHR_STATUS","archetype_node_id":"openEHR-EHR-EHR_STATUS.generic.v1","name":{"_type":"DV_TEXT","value":"EHR status"},"is_queryable":true,"is_modifiable":true}""";

    /// <summary>
    /// EHR_STATUS bodies that decode but break an RM rule (the CNF I_EHR_SERVICE create_ehr cases), each with the content
    /// errors the server reports for it, in order.
    /// </summary>
    public static TheoryData<string, string[]> BreakingAnRmRule => new()
    {
        {
            """{"_type":"EHR_STATUS","archetype_node_id":"openEHR-EHR-EHR_STATUS.generic.v1","subject":{"_type":"PARTY_SELF"},"is_queryable":true,"is_modifiable":true}""",
            ["/name: Mandatory attribute 'name' of EHR_STATUS is missing."]
        },
        {
            """{"_type":"EHR_STATUS","archetype_node_id":"","name":{"_type":"DV_TEXT","value":"EHR status"},"subject":{"_type":"PARTY_SELF"},"is_queryable":true,"is_modifiable":true}""",
            ["/archetype_node_id: Attribute 'archetype_node_id' of EHR_STATUS must not be empty or whitespace."]
        },
        {
            """{"_type":"EHR_STATUS","subject":{"_type":"PARTY_SELF"},"is_queryable":true,"is_modifiable":true}""",
            [
                "/name: Mandatory attribute 'name' of EHR_STATUS is missing.",
                "/archetype_node_id: Mandatory attribute 'archetype_node_id' of EHR_STATUS is missing.",
            ]
        },
        {
            Status("""{"_type":"PARTY_SELF","external_ref":{"_type":"PARTY_REF","namespace":"examples","type":"PERSON"}}""", isModifiable: true, uid: null),
            [
                "EHR_STATUS.subject.external_ref needs both a namespace and an id value.",
                "/subject/external_ref/id: Mandatory attribute 'id' of PARTY_REF is missing.",
            ]
        },
        {
            Status(
                """{"_type":"PARTY_SELF","external_ref":{"_type":"PARTY_REF","id":{"_type":"GENERIC_ID","value":"ins01","scheme":"id_scheme"},"type":"PERSON"}}""",
                isModifiable: true,
                uid: null),
            [
                "EHR_STATUS.subject.external_ref needs both a namespace and an id value.",
                "/subject/external_ref/namespace: Mandatory attribute 'namespace' of PARTY_REF is missing.",
            ]
        },
    };

    private static string Status(string subject, bool isModifiable, string? uid)
    {
        string uidProperty = uid is null ? string.Empty : $$$"""
            "uid":{"_type":"OBJECT_VERSION_ID","value":"{{{uid}}}"},
            """;
        string modifiable = isModifiable ? "true" : "false";

        return $$$"""
            {"_type":"EHR_STATUS",{{{uidProperty}}}"archetype_node_id":"openEHR-EHR-EHR_STATUS.generic.v1","name":{"_type":"DV_TEXT","value":"EHR status"},"subject":{{{subject}}},"is_queryable":true,"is_modifiable":{{{modifiable}}}
            """ + "}";
    }
}
