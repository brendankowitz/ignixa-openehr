// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Serialization;

namespace Ignixa.OpenEhr.Application.Versioning;

/// <summary>
/// Deep copies of request content. The server fills in parts of what it commits (the version uid, a default subject),
/// and it must do so on its own copy: the caller's object is never changed, whether the commit succeeds or not, and one
/// object passed for two versions becomes two independent ones.
/// </summary>
internal static class ContentSnapshot
{
    /// <summary>Copies <paramref name="content"/> through its canonical JSON form.</summary>
    /// <exception cref="OpenEhrJsonException">The content has no canonical JSON form (it could not be stored either).</exception>
    public static T Of<T>(T content)
        where T : Locatable
    {
        ArgumentNullException.ThrowIfNull(content);
        return OpenEhrJson.Deserialize<T>(OpenEhrJson.Serialize(content));
    }
}
