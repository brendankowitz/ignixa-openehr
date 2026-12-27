// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------
using Ignixa.OpenEhr.Rm;

namespace Ignixa.OpenEhr.Client;

/// <summary>
/// The codes a contribution version without data must carry: change type and lifecycle state both 523 (deleted) in the
/// <c>openehr</c> terminology, as the server requires of a delete. The RM objects stay the caller's and mutable, so a
/// version checks them when it is made and again when it is written.
/// </summary>
internal static class DeleteCodes
{
    private const string Deleted = "523";

    private const string OpenEhrTerminology = "openehr";

    /// <exception cref="ArgumentException">A code is not <c>openehr::523</c>; the parameter is the one it belongs to.</exception>
    public static void Require(DvCodedText lifecycleState, DvCodedText changeType, string lifecycleStateParam, string changeTypeParam)
    {
        if (!IsDeleted(changeType))
        {
            throw new ArgumentException("A delete's commit audit must have change type 523 (deleted) in the openehr terminology.", changeTypeParam);
        }

        if (!IsDeleted(lifecycleState))
        {
            throw new ArgumentException("A delete's lifecycle state must be 523 (deleted) in the openehr terminology.", lifecycleStateParam);
        }
    }

    private static bool IsDeleted(DvCodedText coded)
        => coded.DefiningCode is { CodeString: Deleted, TerminologyId.Value: OpenEhrTerminology };
}
