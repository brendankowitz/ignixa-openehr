// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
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
        const BindingFlags members = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static
            | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        var reported = typeof(TemplateValidator).GetNestedType("ReportedFindings", BindingFlags.NonPublic)!;
        var warn = typeof(ParserDiagnostics).GetMethod(nameof(ParserDiagnostics.Warn), members)!;
        var sinks = new Dictionary<Type, MethodBase[]>
        {
            [typeof(BuildIssue)] = [typeof(BuildDiagnostics).GetMethod(nameof(BuildDiagnostics.Add), members)!],
            [typeof(ArchetypePathIssue)] = [typeof(ArchetypePathParser).GetMethod("Issue", members)!,
                typeof(ArchetypePathGrammar).GetMethod("Issue", members)!],
            [typeof(TemplateValidationIssue)] = [reported.GetMethod("Result", members)!],
            [typeof(OperationalTemplateIssue)] = [warn],
            [typeof(OperationalTemplateParseException)] = [warn, typeof(ParserDiagnostics).GetMethod(nameof(ParserDiagnostics.Error),
                [typeof(DiagnosticBudget), typeof(DiagnosticText), typeof(int), typeof(int), typeof(Exception)])!],
        };
        foreach (var assembly in new[] { typeof(BuildIssue).Assembly, typeof(TemplateValidator).Assembly })
        {
            foreach (var type in assembly.GetTypes())
            {
                foreach (var method in type.GetMethods(members).Cast<MethodBase>().Concat(type.GetConstructors(members)))
                {
                    foreach (var target in Calls(method))
                    {
                        if (target is ConstructorInfo ctor && sinks.TryGetValue(ctor.DeclaringType!, out var factories))
                        {
                            // Only the synthesized record clone may call its own copy constructor.
                            bool recordClone = type == ctor.DeclaringType && method.Name == "<Clone>$"
                                && method.IsDefined(typeof(CompilerGeneratedAttribute), inherit: false)
                                && ctor.GetParameters() is [{ ParameterType: var parameter }] && parameter == type;
                            (recordClone || factories.Contains(method)).ShouldBeTrue($"{type.Name}.{method.Name} constructs {ctor.DeclaringType!.Name}");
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
