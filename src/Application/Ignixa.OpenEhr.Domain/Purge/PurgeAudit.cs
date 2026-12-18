// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Diagnostics.CodeAnalysis;

namespace Ignixa.OpenEhr.Domain.Purge;

/// <summary>
/// Who made a physical delete and why: the audit a tombstone keeps. The actor is the stable id of the authenticated
/// principal the Api supplies (never derived in the application, never anonymous).
/// </summary>
public sealed record PurgeAudit
{
    /// <summary>The most UTF-16 code units an actor id has.</summary>
    public const int MaxActorIdLength = 256;

    /// <summary>Initializes a new instance of the <see cref="PurgeAudit"/> class.</summary>
    /// <exception cref="ArgumentException"><paramref name="actorId"/> is not valid (<see cref="IsValidActorId"/>).</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason"/> is not a defined <see cref="PurgeReason"/>.</exception>
    public PurgeAudit(string actorId, PurgeReason reason)
    {
        if (!IsValidActorId(actorId))
        {
            throw new ArgumentException("The purge actor is not valid.", nameof(actorId));
        }

        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason), "The purge reason is not defined.");
        }

        ActorId = actorId;
        Reason = reason;
    }

    /// <summary>Gets the actor's stable id.</summary>
    public string ActorId { get; }

    /// <summary>Gets the reason code.</summary>
    public PurgeReason Reason { get; }

    /// <summary>
    /// Gets a value indicating whether <paramref name="actorId"/> may be a tombstone's actor: not blank, at most
    /// <see cref="MaxActorIdLength"/> UTF-16 code units, no control character and no unpaired surrogate, so every store can
    /// keep it as text exactly.
    /// </summary>
    public static bool IsValidActorId([NotNullWhen(true)] string? actorId)
    {
        if (string.IsNullOrWhiteSpace(actorId) || actorId.Length > MaxActorIdLength)
        {
            return false;
        }

        for (int i = 0; i < actorId.Length; i++)
        {
            char c = actorId[i];
            if (char.IsControl(c))
            {
                return false;
            }

            if (char.IsHighSurrogate(c) && i + 1 < actorId.Length && char.IsLowSurrogate(actorId[i + 1]))
            {
                i++;
            }
            else if (char.IsSurrogate(c))
            {
                return false;
            }
        }

        return true;
    }
}
