// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>The generated RM: in-scope classes, registered closures and the redefinitions seen.</summary>
internal sealed record RmModel(
    BmmSchema Schema,
    IReadOnlyDictionary<string, RmClass> Classes,
    IReadOnlyList<RmClosure> Closures,
    IReadOnlyList<RmRedefinition> Redefinitions)
{
    /// <summary>
    /// The closure a bare generic name stands for: each parameter closed over its constraint (itself
    /// closed by default when generic), or <c>Any</c> when unconstrained.
    /// </summary>
    public BmmNamedType DefaultClosure(string className)
    {
        var rmClass = Classes[className];
        return new BmmNamedType(className, [.. rmClass.GenericParameters.Select(DefaultArgument)]);
    }

    public BmmType DefaultArgument(RmGenericParameter parameter) =>
        parameter.Constraint is { } constraint ? DefaultClosure(constraint) : BmmNamedType.Simple(BmmTypes.Any);

    /// <summary>All RM/BASE ancestors of a closure, transitive, nearest first, with generic arguments substituted.</summary>
    public IReadOnlyList<string> AncestorNames(RmClosure closure)
    {
        var names = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<BmmNamedType>(closure.Class.Ancestors.Select(a => BmmTypes.Substitute(a, closure.ArgumentMap)));
        while (pending.TryDequeue(out var ancestor))
        {
            if (!seen.Add(BmmTypes.RmName(ancestor)))
            {
                continue;
            }

            names.Add(BmmTypes.RmName(ancestor));
            var ancestorClass = Classes[ancestor.Name];
            var map = ancestorClass.ArgumentMap(ancestor.Arguments);
            foreach (var next in ancestorClass.Ancestors)
            {
                pending.Enqueue(BmmTypes.Substitute(next, map));
            }
        }

        return names;
    }

    /// <summary>Names of every transitive RM/BASE ancestor of a class, ignoring generic arguments.</summary>
    public ISet<string> AncestorClassNames(string className)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>(Classes[className].Ancestors.Select(a => a.Name));
        while (pending.TryDequeue(out var name))
        {
            if (names.Add(name))
            {
                foreach (var next in Classes[name].Ancestors)
                {
                    pending.Enqueue(next.Name);
                }
            }
        }

        return names;
    }
}
