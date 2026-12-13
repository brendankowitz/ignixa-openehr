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
