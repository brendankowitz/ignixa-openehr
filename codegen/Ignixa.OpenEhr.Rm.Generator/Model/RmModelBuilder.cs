// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using Ignixa.OpenEhr.Rm.Generator.Bmm;

namespace Ignixa.OpenEhr.Rm.Generator.Model;

/// <summary>
/// Builds the <see cref="RmModel"/> from a merged BMM schema.
/// </summary>
/// <remarks>
/// <para>
/// <b>Scope.</b> Every class of the root schema outside <c>org.openehr.rm.demographic</c>, plus every
/// class of an included schema reachable from those through ancestors, property types, generic
/// arguments and constraints, and function signatures, plus the included-schema descendants of each
/// reachable class (a property typed <c>OBJECT_ID</c> can hold any of them).
/// </para>
/// <para>
/// <b>Ancestors and bare generic names.</b> BMM names generic classes bare when they are used as
/// ancestors (<c>POINT_EVENT</c> inherits <c>EVENT</c>, <c>VERSIONED_COMPOSITION</c> inherits
/// <c>VERSIONED_OBJECT</c>) and sometimes as property types (<c>REFERENCE_RANGE&lt;T&gt;.range:
/// DV_INTERVAL</c>). Each target parameter is passed through when the enclosing class has a
/// same-named parameter whose constraint conforms to the target's, otherwise closed by default (its
/// constraint, or <c>Any</c>): <c>DV_ORDERED.normal_range: DV_INTERVAL</c> becomes
/// <c>DV_INTERVAL&lt;DV_ORDERED&gt;</c>. The versioned specializations are the exception: their
/// bindings, stated only in BMM documentation, come from <see cref="AncestorBindings"/>
/// (<c>VERSIONED_COMPOSITION</c> inherits <c>VERSIONED_OBJECT&lt;COMPOSITION&gt;</c>). Of several RM ancestors, the CLR base is the one with the most
/// attributes (ties: BMM order); the other ancestors' attributes are declared on the class itself.
/// Primitive ancestors contribute their own properties only (not their ancestors'), with formal
/// parameters matched by name, so <c>Interval&lt;T&gt;</c> gives <c>DV_INTERVAL</c> its bounds.
/// </para>
/// <para>
/// <b>Redefinitions.</b> A redefinition in a descendant keeps the CLR property of the first
/// declaration and only updates the RM type, mandatory flag and cardinality the registry reports.
/// </para>
/// </remarks>
internal sealed class RmModelBuilder
{
    private const string DemographicPackage = "org.openehr.rm.demographic";
    private const int MaxClosures = 10_000;

    /// <summary>Types versioned in an openEHR EHR, registered as arguments of every unconstrained parameter.</summary>
    private static readonly string[] VersionableContentTypes = ["COMPOSITION", "EHR_ACCESS", "EHR_STATUS", "FOLDER"];

    private readonly BmmSchema _schema;
    private readonly SortedSet<string> _scope;
    private readonly Dictionary<string, IReadOnlyList<RmGenericParameter>> _parameters = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RmClass> _classes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _building = new(StringComparer.Ordinal);
    private readonly List<RmRedefinition> _redefinitions = [];

    private RmModelBuilder(BmmSchema schema)
    {
        _schema = schema;
        _scope = ComputeScope(schema);
        ValidateAncestorBindings();
    }

    /// <summary>
    /// Generic-ancestor bindings the BMM leaves implicit: these classes name their generic ancestor
    /// bare, and the binding is stated only in their documentation in the vendored RM 1.1.0 BMM
    /// (<c>VERSIONED_COMPOSITION</c>: "defined by inheriting <c>VERSIONED_OBJECT&lt;COMPOSITION&gt;</c>";
    /// <c>VERSIONED_EHR_STATUS</c>: "Version container for EHR_STATUS instance";
    /// <c>X_VERSIONED_COMPOSITION</c>: "Form of <c>X_VERSIONED_OBJECT</c> for <c>COMPOSITION</c>"; and so on).
    /// <c>VERSIONED_PARTY</c> is demographic and <c>X_VERSIONED_PARTY</c> would bind demographic
    /// <c>PARTY</c>, which is not generated, so <c>X_VERSIONED_PARTY</c> keeps the default closure.
    /// </summary>
    private static readonly Dictionary<string, (string Ancestor, string Argument)> AncestorBindings = new(StringComparer.Ordinal)
    {
        ["VERSIONED_COMPOSITION"] = ("VERSIONED_OBJECT", "COMPOSITION"),
        ["VERSIONED_EHR_ACCESS"] = ("VERSIONED_OBJECT", "EHR_ACCESS"),
        ["VERSIONED_EHR_STATUS"] = ("VERSIONED_OBJECT", "EHR_STATUS"),
        ["VERSIONED_FOLDER"] = ("VERSIONED_OBJECT", "FOLDER"),
        ["X_VERSIONED_COMPOSITION"] = ("X_VERSIONED_OBJECT", "COMPOSITION"),
        ["X_VERSIONED_EHR_ACCESS"] = ("X_VERSIONED_OBJECT", "EHR_ACCESS"),
        ["X_VERSIONED_EHR_STATUS"] = ("X_VERSIONED_OBJECT", "EHR_STATUS"),
        ["X_VERSIONED_FOLDER"] = ("X_VERSIONED_OBJECT", "FOLDER"),
    };

    public static RmModel Build(BmmSchema schema)
    {
        var builder = new RmModelBuilder(schema);
        foreach (var name in builder._scope)
        {
            builder.GetClass(name);
        }

        var model = new RmModel(
            schema,
            new SortedDictionary<string, RmClass>(builder._classes, StringComparer.Ordinal),
            [],
            [.. builder._redefinitions.OrderBy(r => r.ClassName, StringComparer.Ordinal).ThenBy(r => r.AttributeName, StringComparer.Ordinal)]);
        return model with { Closures = ComputeClosures(model) };
    }

    private static SortedSet<string> ComputeScope(BmmSchema schema)
    {
        var rootClasses = schema.Classes.Values.Where(c => c.SchemaId == schema.RootSchemaId && !c.IsPrimitive).ToList();
        var unpackaged = rootClasses.FirstOrDefault(c => c.Package is null);
        if (unpackaged is not null)
        {
            throw new InvalidDataException($"Class {unpackaged.Name} of schema {schema.RootSchemaId} is in no package.");
        }

        var scope = new SortedSet<string>(
            rootClasses.Where(c => !c.Package!.StartsWith(DemographicPackage, StringComparison.Ordinal)).Select(c => c.Name),
            StringComparer.Ordinal);
        var pending = new Queue<string>(scope);
        while (pending.TryDequeue(out var name))
        {
            var bmmClass = schema[name];
            foreach (var reference in StructuralReferences(bmmClass))
            {
                Include(name, reference, structural: true);
            }

            foreach (var reference in bmmClass.FunctionTypeNames)
            {
                Include(name, reference, structural: false);
            }

            var includedDescendants = schema.Classes.Values
                .Where(c => c.SchemaId != schema.RootSchemaId && !c.IsPrimitive && c.Ancestors.Contains(name));
            foreach (var descendant in includedDescendants)
            {
                Include(name, descendant.Name, structural: true);
            }
        }

        return scope;

        void Include(string from, string name, bool structural)
        {
            if (!schema.Classes.TryGetValue(name, out var target) || target.IsPrimitive || scope.Contains(name))
            {
                return;
            }

            if (target.SchemaId == schema.RootSchemaId)
            {
                // Only demographic classes of the root schema are out of scope. A function may mention
                // one; an ancestor or property type may not, or the generated code would not compile.
                if (structural)
                {
                    throw new InvalidDataException($"{from} references demographic class {name}, which is not generated.");
                }

                return;
            }

            scope.Add(name);
            pending.Enqueue(name);
        }
    }

    private static IEnumerable<string> StructuralReferences(BmmClass bmmClass) =>
        bmmClass.Ancestors
            .Concat(bmmClass.GenericParameters.Select(p => p.ConformsTo).OfType<string>())
            .Concat(bmmClass.Properties.SelectMany(p => TypeNames(p.Type)));

    private static IEnumerable<string> TypeNames(BmmType type) => type switch
    {
        BmmNamedType named => named.Arguments.SelectMany(TypeNames).Prepend(named.Name),
        BmmContainerType container => (container.Key is null ? [] : TypeNames(container.Key)).Concat(TypeNames(container.Element)),
        _ => throw new ArgumentOutOfRangeException(nameof(type)),
    };

    private static IReadOnlyList<RmClosure> ComputeClosures(RmModel model)
    {
        var closures = new SortedDictionary<string, RmClosure>(StringComparer.Ordinal);
        var pending = new Queue<RmClosure>();

        foreach (var rmClass in model.Classes.Values)
        {
            var argumentSets = rmClass.GenericParameters.Select(p => SeedArguments(model, p)).ToList();
            foreach (var arguments in CartesianProduct(argumentSets))
            {
                Add(rmClass, arguments);
            }
        }

        while (pending.TryDequeue(out var closure))
        {
            var map = closure.ArgumentMap;
            foreach (var ancestor in closure.Class.Ancestors)
            {
                Visit(BmmTypes.Substitute(ancestor, map));
            }

            foreach (var attribute in closure.Class.Attributes)
            {
                Visit(BmmTypes.Substitute(attribute.RmType, map));
                Visit(BmmTypes.Substitute(attribute.ClrType, map));
            }

            // A slot typed G<A> can hold any concrete descendant D<A>, so register those too
            // (VERSION<X_CONTRIBUTION> brings ORIGINAL_VERSION<X_CONTRIBUTION> and IMPORTED_VERSION<X_CONTRIBUTION>).
            foreach (var descendant in model.Classes.Values.Where(c => c.IsGeneric))
            {
                foreach (var ancestor in descendant.Ancestors.Where(a => a.Name == closure.Class.Name))
                {
                    if (TryBindDescendant(model, descendant, ancestor, closure.Arguments) is { } arguments)
                    {
                        Add(descendant, arguments);
                    }
                }
            }
        }

        return [.. closures.Values];

        void Add(RmClass rmClass, IReadOnlyList<BmmType> arguments)
        {
            var closure = new RmClosure(rmClass, arguments);
            if (!closures.TryAdd(closure.RmName, closure))
            {
                return;
            }

            if (closures.Count > MaxClosures)
            {
                throw new InvalidOperationException($"More than {MaxClosures} generic closures; the BMM generic usage does not converge (last: {closure.RmName}).");
            }

            pending.Enqueue(closure);
        }

        void Visit(BmmType type)
        {
            switch (type)
            {
                case BmmNamedType named:
                    foreach (var argument in named.Arguments)
                    {
                        Visit(argument);
                    }

                    if (named.Arguments.Count > 0 && model.Classes.TryGetValue(named.Name, out var rmClass))
                    {
                        Add(rmClass, named.Arguments);
                    }

                    break;
                case BmmContainerType container:
                    if (container.Key is not null)
                    {
                        Visit(container.Key);
                    }

                    Visit(container.Element);
                    break;
            }
        }
    }

    /// <summary>
    /// The arguments that make generic <paramref name="descendant"/> a subtype of the closure
    /// <c>G&lt;<paramref name="closureArguments"/>&gt;</c>, given its ancestor reference
    /// <paramref name="ancestor"/> to G: each descendant parameter takes the closure argument at the
    /// position where the reference passes it through. Null when a parameter is not passed through,
    /// a fixed reference argument differs from the closure's, or an argument breaks a constraint.
    /// </summary>
    private static List<BmmType>? TryBindDescendant(
        RmModel model,
        RmClass descendant,
        BmmNamedType ancestor,
        IReadOnlyList<BmmType> closureArguments)
    {
        var bound = new Dictionary<string, BmmType>(StringComparer.Ordinal);
        for (var i = 0; i < ancestor.Arguments.Count; i++)
        {
            if (ancestor.Arguments[i] is BmmNamedType { Arguments.Count: 0 } passed && descendant.GenericParameters.Any(p => p.Name == passed.Name))
            {
                bound[passed.Name] = closureArguments[i];
            }
            else if (BmmTypes.RmName(ancestor.Arguments[i]) != BmmTypes.RmName(closureArguments[i]))
            {
                return null;
            }
        }

        var arguments = new List<BmmType>();
        foreach (var parameter in descendant.GenericParameters)
        {
            if (!bound.TryGetValue(parameter.Name, out var argument) || !Satisfies(model, argument, parameter.Constraint))
            {
                return null;
            }

            arguments.Add(argument);
        }

        return arguments;
    }

    private static bool Satisfies(RmModel model, BmmType argument, string? constraint) =>
        constraint is null
        || (argument is BmmNamedType named
            && model.Classes.ContainsKey(named.Name)
            && (named.Name == constraint || model.AncestorClassNames(named.Name).Contains(constraint)));

    /// <summary>
    /// The registered arguments for one parameter before fix-point expansion: the constraint and all
    /// its in-scope descendants (each closed by default when generic), or, when unconstrained,
    /// <c>Any</c> plus the versionable content types.
    /// </summary>
    private static List<BmmType> SeedArguments(RmModel model, RmGenericParameter parameter)
    {
        if (parameter.Constraint is not { } constraint)
        {
            var missing = VersionableContentTypes.FirstOrDefault(t => !model.Classes.ContainsKey(t));
            return missing is null
                ? [BmmNamedType.Simple(BmmTypes.Any), .. VersionableContentTypes.Select(BmmNamedType.Simple)]
                : throw new InvalidDataException($"Versionable content type {missing} is not generated.");
        }

        return
        [
            model.DefaultClosure(constraint),
            .. model.Classes.Keys
                .Where(name => name != constraint && model.AncestorClassNames(name).Contains(constraint))
                .Select(model.DefaultClosure),
        ];
    }

    private static IEnumerable<IReadOnlyList<BmmType>> CartesianProduct(List<List<BmmType>> sets) =>
        sets.Aggregate(
            (IEnumerable<IReadOnlyList<BmmType>>)[[]],
            (prefixes, set) => prefixes.SelectMany(prefix => set.Select(item => (IReadOnlyList<BmmType>)[.. prefix, item])));

    private IReadOnlyList<RmGenericParameter> GetParameters(string className)
    {
        if (_parameters.TryGetValue(className, out var cached))
        {
            return cached;
        }

        var bmmClass = _schema[className];
        var parameters = bmmClass.GenericParameters
            .Select(p => new RmGenericParameter(p.Name, p.ConformsTo ?? InheritedConstraint(bmmClass, p.Name)))
            .ToList();
        var outOfScope = parameters.FirstOrDefault(p => p.Constraint is not null && !_scope.Contains(p.Constraint));
        if (outOfScope is not null)
        {
            throw new InvalidDataException($"Generic parameter {className}.{outOfScope.Name} conforms to {outOfScope.Constraint}, which is not generated.");
        }

        _parameters[className] = parameters;
        return parameters;
    }

    private string? InheritedConstraint(BmmClass bmmClass, string parameterName) =>
        bmmClass.Ancestors
            .Where(_scope.Contains)
            .Select(a => GetParameters(a).FirstOrDefault(p => p.Name == parameterName))
            .FirstOrDefault(p => p is not null)
            ?.Constraint;

    private BmmNamedType DefaultClosure(string className) =>
        new(className, [.. GetParameters(className).Select(DefaultArgument)]);

    private BmmType DefaultArgument(RmGenericParameter parameter) =>
        parameter.Constraint is { } constraint ? DefaultClosure(constraint) : BmmNamedType.Simple(BmmTypes.Any);

    private RmClass GetClass(string name)
    {
        if (_classes.TryGetValue(name, out var cached))
        {
            return cached;
        }

        if (!_building.Add(name))
        {
            throw new InvalidDataException($"BMM inheritance cycle through {name}.");
        }

        var rmClass = CreateClass(name);
        _building.Remove(name);
        _classes[name] = rmClass;
        return rmClass;
    }

    private RmClass CreateClass(string name)
    {
        var bmmClass = _schema[name];
        if (bmmClass.Enumeration is not null && (bmmClass.Properties.Count > 0 || bmmClass.GenericParameters.Count > 0))
        {
            throw new InvalidDataException($"Enumeration {name} declares properties or generic parameters; only plain item lists are supported.");
        }

        var clrName = RmNaming.ClassName(name);
        var parameters = GetParameters(name);
        var parameterNames = parameters.Select(p => p.Name).ToHashSet(StringComparer.Ordinal);
        var ancestors = new List<BmmNamedType>();
        var attributes = new List<RmAttribute>();
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var ancestorName in bmmClass.Ancestors)
        {
            if (_scope.Contains(ancestorName))
            {
                var ancestor = GetClass(ancestorName);
                var reference = new BmmNamedType(
                    ancestorName,
                    AncestorBindings.TryGetValue(name, out var binding) && binding.Ancestor == ancestorName
                        ? [BmmNamedType.Simple(binding.Argument)]
                        : BareArguments(ancestorName, parameters));
                ancestors.Add(reference);
                var map = ancestor.ArgumentMap(reference.Arguments);
                foreach (var attribute in ancestor.Attributes)
                {
                    AddInherited(attribute.Substitute(map));
                }

                continue;
            }

            var primitive = _schema[ancestorName];
            if (!primitive.IsPrimitive)
            {
                throw new InvalidDataException($"{name} inherits {ancestorName}, which is neither generated nor a primitive type.");
            }

            if (primitive.Properties.Count > 0 && primitive.GenericParameters.Any(p => !parameterNames.Contains(p.Name)))
            {
                throw new InvalidDataException($"{name} inherits primitive {ancestorName} but has no generic parameter matching its parameters by name.");
            }

            foreach (var property in primitive.Properties)
            {
                var type = Normalize(property.Type, parameters, $"{name} (from {ancestorName}).{property.Name}");
                AddInherited(NewAttribute(property, type, clrName, name));
            }
        }

        foreach (var property in bmmClass.Properties)
        {
            var type = Normalize(property.Type, parameters, $"{name}.{property.Name}");
            if (positions.TryGetValue(property.Name, out var index))
            {
                var previous = attributes[index];
                _redefinitions.Add(new RmRedefinition(name, property.Name, previous.RmType, type, previous.IsMandatory, property.IsMandatory));
                attributes[index] = previous with
                {
                    RmType = type,
                    IsMandatory = property.IsMandatory,
                    Cardinality = property.Cardinality ?? previous.Cardinality,
                };
            }
            else
            {
                positions[property.Name] = attributes.Count;
                attributes.Add(NewAttribute(property, type, clrName, name));
            }
        }

        // An enumeration (a C# enum) can never be a CLR base: DV_PROPORTION keeps PROPORTION_KIND as an RM ancestor by name only.
        // MaxBy keeps the first of equal keys, so ties go to BMM declaration order.
        var baseCandidates = ancestors.Where(a => !_classes[a.Name].IsEnumeration).ToList();
        var clrBase = baseCandidates.Count == 0 ? null : baseCandidates.MaxBy(a => _classes[a.Name].Attributes.Count);
        var declared = AssignClrDeclarations(name, clrName, clrBase, attributes);
        return new RmClass(bmmClass, clrName, parameters, ancestors, clrBase, declared);

        void AddInherited(RmAttribute attribute)
        {
            if (positions.TryAdd(attribute.Name, attributes.Count))
            {
                attributes.Add(attribute);
            }
        }
    }

    /// <summary>
    /// Attributes the CLR base already has keep the base's CLR property; every other attribute is
    /// declared on this class with the type of its first BMM declaration.
    /// </summary>
    private List<RmAttribute> AssignClrDeclarations(string name, string clrName, BmmNamedType? clrBase, List<RmAttribute> attributes)
    {
        var inherited = new Dictionary<string, RmAttribute>(StringComparer.Ordinal);
        if (clrBase is not null)
        {
            var baseClass = _classes[clrBase.Name];
            var map = baseClass.ArgumentMap(clrBase.Arguments);
            foreach (var attribute in baseClass.Attributes)
            {
                inherited[attribute.Name] = attribute.Substitute(map);
            }
        }

        var result = attributes
            .Select(a => inherited.TryGetValue(a.Name, out var fromBase)
                ? a with
                {
                    ClrName = fromBase.ClrName,
                    ClrType = fromBase.ClrType,
                    DeclaredMandatory = fromBase.DeclaredMandatory,
                    DeclaringClass = fromBase.DeclaringClass,
                }
                : a with { ClrName = RmNaming.PropertyName(a.Name, clrName), DeclaredMandatory = a.IsMandatory, DeclaringClass = name })
            .ToList();

        var duplicate = result.GroupBy(a => a.ClrName, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        return duplicate is null
            ? result
            : throw new InvalidDataException($"{name} has several attributes named {duplicate.Key} in C#: {string.Join(", ", duplicate.Select(a => a.Name))}.");
    }

    private static RmAttribute NewAttribute(BmmProperty property, BmmType type, string clrName, string declaringClass) =>
        new(
            property.Name,
            RmNaming.PropertyName(property.Name, clrName),
            type,
            property.IsMandatory,
            property.Cardinality,
            type,
            property.IsMandatory,
            declaringClass);

    /// <summary>
    /// Fails the run when an <see cref="AncestorBindings"/> entry no longer matches the BMM: every
    /// class must be generated, the ancestor must be a direct BMM ancestor with one generic
    /// parameter, and the argument must satisfy that parameter's constraint.
    /// </summary>
    private void ValidateAncestorBindings()
    {
        foreach (var (className, (ancestor, argument)) in AncestorBindings)
        {
            var notGenerated = new[] { className, ancestor, argument }.FirstOrDefault(n => !_scope.Contains(n));
            if (notGenerated is not null)
            {
                throw new InvalidDataException($"Ancestor binding {className} -> {ancestor}<{argument}> names {notGenerated}, which is not a generated class.");
            }

            if (!_schema[className].Ancestors.Contains(ancestor))
            {
                throw new InvalidDataException($"Ancestor binding {className} -> {ancestor}<{argument}>: {ancestor} is not a BMM ancestor of {className}.");
            }

            var parameters = GetParameters(ancestor);
            if (parameters.Count != 1 || !ConstraintConforms(argument, parameters[0].Constraint))
            {
                throw new InvalidDataException($"Ancestor binding {className} -> {ancestor}<{argument}> does not fit the generic parameters of {ancestor}.");
            }
        }
    }

    /// <summary>
    /// Arguments for a bare use of generic class <paramref name="target"/> inside a class with
    /// <paramref name="enclosing"/> parameters, as an ancestor or a property type. Each target
    /// parameter is passed through when the enclosing class has a same-named parameter whose
    /// constraint conforms to the target parameter's (<c>REFERENCE_RANGE&lt;T&gt;.range: DV_INTERVAL</c>
    /// becomes <c>DV_INTERVAL&lt;T&gt;</c>); otherwise it is closed by default.
    /// </summary>
    private List<BmmType> BareArguments(string target, IReadOnlyList<RmGenericParameter> enclosing) =>
        [
            .. GetParameters(target).Select(p =>
                enclosing.FirstOrDefault(e => e.Name == p.Name) is { } match && ConstraintConforms(match.Constraint, p.Constraint)
                    ? BmmNamedType.Simple(p.Name)
                    : DefaultArgument(p)),
        ];

    /// <summary>Whether a parameter constrained by <paramref name="constraint"/> (null: unconstrained) satisfies <paramref name="required"/>.</summary>
    private bool ConstraintConforms(string? constraint, string? required)
    {
        if (required is null)
        {
            return true;
        }

        if (constraint is null)
        {
            return false;
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<string>([constraint]);
        while (pending.TryDequeue(out var name))
        {
            if (name == required)
            {
                return true;
            }

            if (seen.Add(name))
            {
                foreach (var ancestor in _schema[name].Ancestors.Where(_scope.Contains))
                {
                    pending.Enqueue(ancestor);
                }
            }
        }

        return false;
    }

    private BmmType Normalize(BmmType type, IReadOnlyList<RmGenericParameter> enclosing, string location)
    {
        switch (type)
        {
            case BmmContainerType container:
                return container with
                {
                    Key = container.Key is null ? null : Normalize(container.Key, enclosing, location),
                    Element = Normalize(container.Element, enclosing, location),
                };
            case BmmNamedType { Arguments.Count: 0 } named when enclosing.Any(p => p.Name == named.Name):
                return named;
            case BmmNamedType named when _scope.Contains(named.Name):
                var parameters = GetParameters(named.Name);
                if (named.Arguments.Count == 0)
                {
                    return named with { Arguments = BareArguments(named.Name, enclosing) };
                }

                return named.Arguments.Count == parameters.Count
                    ? named with { Arguments = [.. named.Arguments.Select(a => Normalize(a, enclosing, location))] }
                    : throw new InvalidDataException($"{BmmTypes.RmName(named)} at {location} has {named.Arguments.Count} generic arguments; {named.Name} takes {parameters.Count}.");
            case BmmNamedType { Arguments.Count: 0 } named when _schema.Classes.TryGetValue(named.Name, out var primitive) && primitive.IsPrimitive:
                return named;
            default:
                throw new InvalidDataException(
                    $"Type {BmmTypes.RmName(type)} at {location} is not a generated class, a primitive type or a generic parameter of the declaring class.");
        }
    }
}
