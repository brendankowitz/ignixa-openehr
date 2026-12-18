// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Api.Tests.Endpoints;

/// <summary>
/// CONTRIBUTION request bodies (ITS-REST 1.1.0 <c>NewContribution</c>: <c>uid</c>, <c>versions</c> of UPDATE_VERSION and an
/// UPDATE_AUDIT <c>audit</c>). Every call builds new nodes, so the parts can be combined freely.
/// </summary>
internal static class Contributions
{
    public const string Committer = "Dr. Contributor";

    private static readonly XNamespace Xsi = "http://www.w3.org/2001/XMLSchema-instance";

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

    /// <summary>
    /// The canonical XML form of the NewContribution <paramref name="json"/>: a <c>contribution</c> root in the namespace of
    /// <paramref name="ns"/>, one element per member (a <c>versions</c> element per version), <c>_type</c> as <c>xsi:type</c>,
    /// <c>system_id</c> as text and every RM value as <see cref="OpenEhrXml"/> writes it, renamed to its member.
    /// </summary>
    public static string Xml(string json, OpenEhrXmlNamespace ns = OpenEhrXmlNamespace.V2) => XmlRoot(json, ns).ToString(SaveOptions.DisableFormatting);

    /// <inheritdoc cref="Xml(string, OpenEhrXmlNamespace)"/>
    public static XElement XmlRoot(string json, OpenEhrXmlNamespace ns = OpenEhrXmlNamespace.V2)
    {
        XNamespace rm = ns == OpenEhrXmlNamespace.V1 ? OpenEhrXml.V1NamespaceUri : OpenEhrXml.V2NamespaceUri;
        XElement root = XmlEnvelope(rm, "contribution", JsonNode.Parse(json)!.AsObject(), ns);
        root.Add(new XAttribute(XNamespace.Xmlns + "xsi", Xsi.NamespaceName));

        return root;
    }

    private static XElement XmlEnvelope(XNamespace rm, string name, JsonObject node, OpenEhrXmlNamespace ns)
    {
        XElement element = new(rm + name);
        foreach ((string key, JsonNode? value) in node)
        {
            switch (key)
            {
                case "_type":
                    element.Add(new XAttribute(Xsi + "type", value!.GetValue<string>()));
                    break;
                case "versions":
                    element.Add(value!.AsArray().Select(version => XmlEnvelope(rm, key, version!.AsObject(), ns)));
                    break;
                case "audit" or "commit_audit":
                    element.Add(XmlEnvelope(rm, key, value!.AsObject(), ns));
                    break;
                case "system_id":
                    element.Add(new XElement(rm + key, value!.GetValue<string>()));
                    break;
                default:
                    XElement written = XDocument.Parse(OpenEhrXml.Serialize(OpenEhrJson.Deserialize(value!.ToJsonString(), StaticType(name, key)), ns)).Root!;
                    written.Name = rm + key;
                    element.Add(written);
                    break;
            }
        }

        return element;
    }

    private static string StaticType(string envelope, string member) => member switch
    {
        "uid" => envelope == "contribution" ? "HIER_OBJECT_ID" : "OBJECT_VERSION_ID",
        "contribution" => "OBJECT_REF",
        "preceding_version_uid" => "OBJECT_VERSION_ID",
        "lifecycle_state" or "change_type" => "DV_CODED_TEXT",
        "data" => "LOCATABLE",
        "time_committed" => "DV_DATE_TIME",
        "description" => "DV_TEXT",
        "committer" => "PARTY_PROXY",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, null),
    };
}
