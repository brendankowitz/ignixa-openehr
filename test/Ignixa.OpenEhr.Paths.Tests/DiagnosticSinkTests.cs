// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using System.Reflection.Emit;
using Ignixa.OpenEhr.Rm;
using Ignixa.OpenEhr.Templates;

namespace Ignixa.OpenEhr.Paths.Tests;

public class DiagnosticSinkTests
{
    private static readonly Dictionary<short, OpCode> Instructions = typeof(OpCodes).GetFields()
        .Select(field => (OpCode)field.GetValue(null)!).ToDictionary(op => op.Value);

    [Fact]
    public void GivenOwnedAssemblies_WhenEmittingIssues_ThenOnlyBudgetedFactoriesConstructThem()
    {
        var sinks = new Dictionary<Type, Type>
        {
            [typeof(BuildIssue)] = typeof(BuildDiagnostics),
            [typeof(ArchetypePathIssue)] = typeof(ArchetypePathParser),
            [typeof(TemplateValidationIssue)] = typeof(TemplateValidator),
            [typeof(OperationalTemplateIssue)] = typeof(ParserDiagnostics),
            [typeof(OperationalTemplateParseException)] = typeof(ParserDiagnostics),
        };
        const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
            | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var assembly in new[] { typeof(BuildIssue).Assembly, typeof(TemplateValidator).Assembly })
        {
            foreach (var type in assembly.GetTypes())
            {
                foreach (var method in type.GetMethods(members).Cast<MethodBase>().Concat(type.GetConstructors(members)))
                {
                    foreach (var target in Calls(method))
                    {
                        if (target is ConstructorInfo && sinks.TryGetValue(target.DeclaringType!, out var factory))
                        {
                            // Exclude the public records' compiler-generated clone/copy machinery.
                            (type == target.DeclaringType || type == factory || type.DeclaringType == factory)
                                .ShouldBeTrue($"{type.Name}.{method.Name} constructs {target.DeclaringType!.Name}");
                        }

                        (target.DeclaringType == typeof(RmValidator) && target.Name == nameof(RmValidator.CheckMandatory))
                            .ShouldBeFalse($"{type.Name}.{method.Name} collects RM diagnostics before the build allowance");
                    }
                }
            }
        }
    }

    // Inspect compiled calls, so target-typed new and aliases can't silently evade a source-text grep.
    private static IEnumerable<MethodBase> Calls(MethodBase method)
    {
        var il = method.GetMethodBody()?.GetILAsByteArray() ?? [];
        for (int i = 0; i < il.Length;)
        {
            int first = il[i++];
            var op = Instructions[(short)(first == 0xfe ? 0xfe00 | il[i++] : first)];
            if (op == OpCodes.Newobj || op == OpCodes.Call)
            {
                yield return method.Module.ResolveMethod(BitConverter.ToInt32(il, i), method.DeclaringType!.GetGenericArguments(),
                    method.IsGenericMethod ? method.GetGenericArguments() : null)!;
            }

            i += op.OperandType switch
            {
                OperandType.InlineNone => 0,
                OperandType.ShortInlineBrTarget or OperandType.ShortInlineI or OperandType.ShortInlineVar => 1,
                OperandType.InlineVar => 2,
                OperandType.InlineI8 or OperandType.InlineR => 8,
                OperandType.InlineSwitch => 4 + 4 * BitConverter.ToInt32(il, i),
                _ => 4,
            };
        }
    }
}
