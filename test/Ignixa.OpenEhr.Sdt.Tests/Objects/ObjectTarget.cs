// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.Sdt.Tests.Objects;

/// <summary>
/// Where an object codec reads in the minimal action template: the key prefix of its fields, the owner reached from the
/// composition through registered attributes, and the attribute (a node's own occurrence when <see cref="IsNode"/>).
/// </summary>
/// <param name="Prefix">The FLAT key of the object, which field keys extend: <c>minimal_action.en.v1/composer</c>.</param>
/// <param name="OwnerPath">The attributes from the composition to the owner (each first occurrence).</param>
/// <param name="Attribute">The registered attribute of the owner that holds the object.</param>
/// <param name="Index">The list position, for a list attribute.</param>
/// <param name="OwnerType">The owner's RM type, whose attribute types the slot.</param>
/// <param name="LogicalType">The logical type of the slot.</param>
/// <param name="IsNode">True when the object is a web template node's occurrence rather than fields of the owner's attribute.</param>
internal sealed record ObjectTarget(string Prefix, string[] OwnerPath, string Attribute, int? Index, string OwnerType, string LogicalType, bool IsNode)
{
    public const string Root = "minimal_action.en.v1";

    public static ObjectTarget Composer { get; } = new(Root + "/composer", [], "composer", null, "COMPOSITION", "PARTY_PROXY", true);

    public static ObjectTarget Subject { get; } = new(Root + "/minimal:0/subject", ["content"], "subject", null, "ACTION", "PARTY_PROXY", true);

    public static ObjectTarget Facility { get; } = new(Root + "/context/_health_care_facility", ["context"], "health_care_facility", null, "EVENT_CONTEXT", "PARTY_IDENTIFIED", false);

    public static ObjectTarget Provider { get; } = new(Root + "/minimal:0/_provider", ["content"], "provider", null, "ACTION", "PARTY_PROXY", false);

    public static ObjectTarget Participation { get; } = new(Root + "/context/_participation:0", ["context"], "participations", 0, "EVENT_CONTEXT", "PARTICIPATION", false);

    public static ObjectTarget Link { get; } = new(Root + "/_link:0", [], "links", 0, "COMPOSITION", "LINK", false);

    public static ObjectTarget Uid { get; } = new(Root + "/minimal:0/_uid", ["content"], "uid", null, "ACTION", "UID_BASED_ID", false);

    public static ObjectTarget WorkflowId { get; } = new(Root + "/minimal:0/_work_flow_id", ["content"], "workflow_id", null, "ACTION", "OBJECT_REF", false);

    public static ObjectTarget FeederAudit { get; } = new(Root + "/minimal:0/_feeder_audit", ["content"], "feeder_audit", null, "ACTION", "FEEDER_AUDIT", false);

    public static ObjectTarget InstructionDetails { get; } = new(Root + "/minimal:0/_instruction_details", ["content"], "instruction_details", null, "ACTION", "INSTRUCTION_DETAILS", false);

    /// <summary>Gets the diagnostic path the harness gives the object.</summary>
    public string Path =>
        "/" + string.Join('/', [.. OwnerPath.Select(attribute => attribute == "content" ? "content[0]" : attribute), Attribute + (Index is { } index ? $"[{index}]" : string.Empty)]);
}
