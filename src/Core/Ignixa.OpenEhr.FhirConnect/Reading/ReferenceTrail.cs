// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

namespace Ignixa.OpenEhr.FhirConnect.Reading;

/// <summary>
/// The resources a traversal is currently inside, outermost first: the start resource, the resources that own each
/// followed reference, and every reference target followed to reach the current frame. It is immutable, so each frame
/// passes its own trail down and a sibling branch never sees another branch's hops. A reference back to a resource on
/// the trail is a cycle. Only followed references are hops: entering the resource that owns a reference (a Bundle-root
/// read reaching an entry, a contained resource) is not.
/// </summary>
internal sealed class ReferenceTrail
{
    private readonly SourceResource? _resource;
    private readonly ReferenceTrail? _outer;

    private ReferenceTrail(SourceResource? resource, ReferenceTrail? outer, int hops) => (_resource, _outer, Hops) = (resource, outer, hops);

    /// <summary>Gets the trail of a traversal that has not entered any resource yet.</summary>
    public static ReferenceTrail Empty { get; } = new(null, null, -1);

    /// <summary>Gets the number of references followed: 0 for the start resource alone, -1 for the empty trail.</summary>
    public int Hops { get; }

    /// <summary>Returns the trail entered into <paramref name="resource"/>: a start resource, or the target of one more hop.</summary>
    public ReferenceTrail Enter(SourceResource resource) => new(resource, this, Hops + 1);

    /// <summary>
    /// Returns this trail when <paramref name="resource"/> is already its innermost resource; otherwise the trail inside
    /// <paramref name="resource"/> as well, without a hop (it owns what the traversal reads next), or the start resource of
    /// an empty trail.
    /// </summary>
    public ReferenceTrail Including(SourceResource resource) =>
        ReferenceEquals(_resource, resource) ? this : ReferenceEquals(this, Empty) ? Enter(resource) : new(resource, this, Hops);

    /// <summary>Returns whether the traversal is already inside <paramref name="resource"/>.</summary>
    public bool Contains(SourceResource resource)
    {
        for (var trail = this; trail is not null; trail = trail._outer)
        {
            if (ReferenceEquals(trail._resource, resource))
            {
                return true;
            }
        }

        return false;
    }
}
