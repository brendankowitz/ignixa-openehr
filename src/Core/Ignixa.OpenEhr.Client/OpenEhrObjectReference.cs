// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using System.Text.Json;

namespace Ignixa.OpenEhr.Client;

/// <summary>An <c>OBJECT_REF</c> as the REST API returns one: what it names, and how its identifier is typed.</summary>
public sealed class OpenEhrObjectReference
{
    private OpenEhrObjectReference(JsonElement obj)
    {
        JsonElement id = RestJson.Object(RestJson.Property(obj, "id"), "an object reference id");
        Id = RestJson.RequiredString(id, "value");
        IdType = RestJson.RequiredString(id, "_type");
        Type = RestJson.RequiredString(obj, "type");
        Namespace = RestJson.RequiredString(obj, "namespace");
    }

    /// <summary>The identifier's value, for example a versioned object uid or an <c>OBJECT_VERSION_ID</c>.</summary>
    public string Id { get; }

    /// <summary>The RM type of <see cref="Id"/>: <c>HIER_OBJECT_ID</c> or <c>OBJECT_VERSION_ID</c>.</summary>
    public string IdType { get; }

    /// <summary>The RM type of the referenced object, for example <c>COMPOSITION</c>, <c>EHR_STATUS</c> or <c>EHR</c>.</summary>
    public string Type { get; }

    /// <summary>The namespace, <c>local</c> for objects of the same server.</summary>
    public string Namespace { get; }

    internal static OpenEhrObjectReference Parse(JsonElement obj, string name)
        => new(RestJson.Object(RestJson.Property(obj, name), "an object reference"));
}
