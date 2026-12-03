// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text;

namespace Ignixa.OpenEhr.Rm.Generator;

/// <summary>
/// Maps BMM names to CLR names: <c>UPPER_SNAKE</c> classes and <c>snake_case</c> properties become
/// PascalCase by capitalizing the first letter of each underscore-separated word and lower-casing
/// the rest (<c>ISO_OID</c> to <c>IsoOid</c>, <c>archetype_node_id</c> to <c>ArchetypeNodeId</c>).
/// </summary>
/// <remarks>
/// Collision rule: C# forbids a member named like its enclosing type (CS0542), so a property whose
/// PascalCase name equals the CLR name of the class that declares it gets the suffix <c>Value</c>
/// (<c>MESSAGE.message</c> would become <c>Message.MessageValue</c>). The rule depends only on the
/// two names, so it is deterministic. The vendored RM 1.1.0 / BASE 1.2.0 schemas have no such
/// collision today.
/// </remarks>
public static class RmNaming
{
    public const string CollisionSuffix = "Value";

    public static string ClassName(string rmClassName) => ToPascalCase(rmClassName);

    /// <summary>The C# enum member for a BMM enumeration item (<c>pk_integer_fraction</c> to <c>PkIntegerFraction</c>).</summary>
    public static string EnumMemberName(string rmItemName) => ToPascalCase(rmItemName);

    public static string PropertyName(string rmPropertyName, string declaringClrClassName)
    {
        var name = ToPascalCase(rmPropertyName);
        return string.Equals(name, declaringClrClassName, StringComparison.Ordinal) ? name + CollisionSuffix : name;
    }

    private static string ToPascalCase(string bmmName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bmmName);

        var builder = new StringBuilder(bmmName.Length);
        foreach (var word in bmmName.Split('_', StringSplitOptions.RemoveEmptyEntries))
        {
            builder.Append(char.ToUpperInvariant(word[0]));
            foreach (var c in word.AsSpan(1))
            {
                builder.Append(char.ToLowerInvariant(c));
            }
        }

        return builder.ToString();
    }
}
