// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// CONTRIBUTION request bodies (ITS-REST 1.1.0 <c>NewContribution</c>: <c>uid</c>, <c>versions</c> of UPDATE_VERSION and an
/// UPDATE_AUDIT <c>audit</c>). Every call builds new nodes, so the parts can be combined freely.
/// </summary>
internal static class Contributions
{
    public const string Committer = "Dr. Contributor";

    public static string Body(JsonObject[] versions, JsonObject? audit = null, string? uid = null) =>
        BodyNode(versions, audit, uid).ToJsonString();

    public static JsonObject BodyNode(JsonObject[] versions, JsonObject? audit = null, string? uid = null)
    {
        JsonObject body = [];
        if (uid is not null)
        {
            body["uid"] = new JsonObject { ["_type"] = "HIER_OBJECT_ID", ["value"] = uid };
        }

        body["versions"] = new JsonArray([.. versions]);
        body["audit"] = audit ?? Audit();

        return body;
    }

    /// <summary>A version creating <paramref name="data"/> (change type 249).</summary>
    public static JsonObject Create(string data, JsonObject? commitAudit = null) =>
        Version(data, precedingVersionUid: null, commitAudit ?? Audit("249"));

    /// <summary>A version updating the object of <paramref name="precedingVersionUid"/> (change type 251).</summary>
    public static JsonObject Update(string data, string precedingVersionUid, JsonObject? commitAudit = null) =>
        Version(data, precedingVersionUid, commitAudit ?? Audit("251"));

    /// <summary>A version deleting the composition of <paramref name="precedingVersionUid"/> (change type 523), with no data.</summary>
    public static JsonObject Delete(string precedingVersionUid, JsonObject? commitAudit = null) =>
        Version(data: null, precedingVersionUid, commitAudit ?? Audit("523"), lifecycleState: ("523", "deleted"));

    public static JsonObject Version(string? data, string? precedingVersionUid, JsonObject commitAudit, (string Code, string Rubric)? lifecycleState = null)
    {
        (string code, string rubric) = lifecycleState ?? ("532", "complete");
        JsonObject version = [];
        if (precedingVersionUid is not null)
        {
            version["preceding_version_uid"] = new JsonObject { ["_type"] = "OBJECT_VERSION_ID", ["value"] = precedingVersionUid };
        }

        version["lifecycle_state"] = Coded(code, rubric);
        if (data is not null)
        {
            version["data"] = JsonNode.Parse(data);
        }

        version["commit_audit"] = commitAudit;

        return version;
    }

    /// <summary>An UPDATE_AUDIT with a PARTY_IDENTIFIED committer.</summary>
    public static JsonObject Audit(string changeType = "249", string committer = Committer, string? description = null, string? systemId = null)
    {
        JsonObject audit = new() { ["_type"] = "UPDATE_AUDIT" };
        if (systemId is not null)
        {
            audit["system_id"] = systemId;
        }

        audit["change_type"] = Coded(changeType, "change");
        if (description is not null)
        {
            audit["description"] = new JsonObject { ["_type"] = "DV_TEXT", ["value"] = description };
        }

        audit["committer"] = new JsonObject { ["_type"] = "PARTY_IDENTIFIED", ["name"] = committer };

        return audit;
    }

    /// <summary>A DV_CODED_TEXT in the openEHR terminology.</summary>
    public static JsonObject Coded(string code, string rubric) => new()
    {
        ["_type"] = "DV_CODED_TEXT",
        ["value"] = rubric,
        ["defining_code"] = new JsonObject
        {
            ["_type"] = "CODE_PHRASE",
            ["terminology_id"] = new JsonObject { ["_type"] = "TERMINOLOGY_ID", ["value"] = "openehr" },
            ["code_string"] = code,
        },
    };

    /// <summary>The text of the vendored CNF <c>contributions/valid/minimal/{name}.contribution.json</c>, as copied to the test output.</summary>
    public static string Cnf(string name) =>
        Encoding.UTF8.GetString(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "cnf", "contributions", name + ".contribution.json")));
}
