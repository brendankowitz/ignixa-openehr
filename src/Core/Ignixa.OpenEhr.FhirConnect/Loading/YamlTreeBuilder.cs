// -------------------------------------------------------------------------------------------------
// Copyright (c) Ignixa Contributors. All rights reserved.
// Licensed under the MIT License. See LICENSE in the repo root for license information.
// -------------------------------------------------------------------------------------------------

using System.Text.Json;
using System.Text.Json.Nodes;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Ignixa.OpenEhr.FhirConnect.Loading;

/// <summary>
/// Builds a JSON tree from YamlDotNet parser events. It never uses the YamlDotNet deserializer or
/// representation model, so no type is instantiated from the YAML, and it enforces the depth and node
/// limits while consuming events, before anything unbounded is materialized. One instance reads one file.
/// </summary>
internal sealed class YamlTreeBuilder(string file, FhirConnectLoadOptions options)
{
    private static readonly HashSet<string> CoreTags = new(StringComparer.Ordinal) { "str", "int", "float", "bool", "null", "map", "seq" };

    private readonly Stack<YamlContainerFrame> _frames = new();
    private readonly Dictionary<string, NodePosition> _positions = new(StringComparer.Ordinal);
    private JsonNode? _root;
    private int _documents;
    private int _nodes;

    public YamlReadResult Build(string content)
    {
        var parser = new Parser(new StringReader(content));
        try
        {
            while (parser.MoveNext())
            {
                if (Accept(parser.Current!) is { } failure)
                {
                    return YamlReadResult.Failed(failure);
                }
            }
        }
        catch (YamlException ex)
        {
            return YamlReadResult.Failed(Fail(FhirConnectIssueCodes.YamlSyntax, $"YAML syntax error: {ex.Message}", ex.Start, NextPointer()));
        }

        return _root is null
            ? YamlReadResult.Failed(Fail(FhirConnectIssueCodes.YamlUnsupported, "the file has no YAML content", Mark.Empty, string.Empty))
            : YamlReadResult.Success(new YamlDocument(_root, new SourcePositions(_positions)));
    }

    private static string? CoreTagName(TagName tag)
    {
        if (tag.IsEmpty || !tag.Value.StartsWith(YamlCoreSchema.TagPrefix, StringComparison.Ordinal))
        {
            return null;
        }

        var name = tag.Value[YamlCoreSchema.TagPrefix.Length..];
        return CoreTags.Contains(name) ? name : null;
    }

    private static TextPosition ToPosition(Mark mark) => new((int)mark.Line, (int)mark.Column);

    private FhirConnectIssue? Accept(ParsingEvent parsingEvent)
    {
        switch (parsingEvent)
        {
            case DocumentStart start when ++_documents > 1:
                return Fail(FhirConnectIssueCodes.YamlUnsupported, "a file must contain exactly one YAML document", start.Start, string.Empty);
            case AnchorAlias alias:
                return Fail(FhirConnectIssueCodes.YamlUnsupported, "YAML aliases are not supported", alias.Start, NextPointer());
            case NodeEvent node:
                return AcceptNode(node);
            case MappingEnd or SequenceEnd:
                _frames.Pop();
                return null;
            default:
                return null;
        }
    }

    private FhirConnectIssue? AcceptNode(NodeEvent node)
    {
        var pointer = NextPointer();
        if (!node.Anchor.IsEmpty)
        {
            return Fail(FhirConnectIssueCodes.YamlUnsupported, "YAML anchors are not supported", node.Start, pointer);
        }

        if (++_nodes > options.MaxNodes)
        {
            return Fail(FhirConnectIssueCodes.YamlLimit, $"the file has more than {options.MaxNodes} YAML nodes", node.Start, pointer);
        }

        _frames.TryPeek(out var frame);
        if (frame is { AwaitingKey: true })
        {
            return AcceptKey(frame, node);
        }

        var position = new NodePosition(frame?.PendingKey?.Position, ToPosition(node.Start));
        return node switch
        {
            Scalar scalar => AcceptScalar(frame, scalar, pointer, position),
            MappingStart mapping => OpenContainer(frame, mapping, "map", pointer, position),
            SequenceStart sequence => OpenContainer(frame, sequence, "seq", pointer, position),
            _ => null,
        };
    }

    private FhirConnectIssue? AcceptKey(YamlContainerFrame frame, NodeEvent node)
    {
        if (node is not Scalar scalar)
        {
            return Fail(FhirConnectIssueCodes.YamlUnsupported, "mapping keys must be strings, not mappings or sequences", node.Start, frame.Pointer);
        }

        if (TryConvert(scalar, frame.Pointer, out var key) is { } failure)
        {
            return failure;
        }

        if (key is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
        {
            return Fail(FhirConnectIssueCodes.YamlUnsupported, "mapping keys must be strings", scalar.Start, frame.Pointer);
        }

        var name = value.GetValue<string>();
        return frame.TryBeginEntry(name, ToPosition(scalar.Start))
            ? null
            : Fail(FhirConnectIssueCodes.YamlUnsupported, $"duplicate key '{MessageText.Excerpt(name)}'", scalar.Start, JsonPointerText.Append(frame.Pointer, name));
    }

    private FhirConnectIssue? AcceptScalar(YamlContainerFrame? frame, Scalar scalar, string pointer, NodePosition position)
    {
        if (TryConvert(scalar, pointer, out var value) is { } failure)
        {
            return failure;
        }

        Attach(frame, value, pointer, position);
        return null;
    }

    private FhirConnectIssue? OpenContainer(YamlContainerFrame? frame, NodeEvent node, string coreTag, string pointer, NodePosition position)
    {
        if (CheckContainerTag(node, coreTag, pointer) is { } failure)
        {
            return failure;
        }

        if (_frames.Count + 1 > options.MaxDepth)
        {
            return Fail(FhirConnectIssueCodes.YamlLimit, $"the file nests YAML deeper than {options.MaxDepth} levels", node.Start, pointer);
        }

        YamlContainerFrame opened;
        if (coreTag == "map")
        {
            var obj = new JsonObject();
            Attach(frame, obj, pointer, position);
            opened = YamlContainerFrame.ForMapping(obj, pointer);
        }
        else
        {
            var array = new JsonArray();
            Attach(frame, array, pointer, position);
            opened = YamlContainerFrame.ForSequence(array, pointer);
        }

        _frames.Push(opened);
        return null;
    }

    private FhirConnectIssue? CheckContainerTag(NodeEvent node, string coreTag, string pointer)
    {
        if (node.Tag.IsEmpty)
        {
            return null;
        }

        var name = CoreTagName(node.Tag);
        if (name is null)
        {
            return UnsupportedTag(node, pointer);
        }

        return name == coreTag
            ? null
            : Fail(FhirConnectIssueCodes.InvalidValue, $"the !!{name} tag does not match a {(coreTag == "map" ? "mapping" : "sequence")}", node.Start, pointer);
    }

    /// <summary>Types a scalar: quoted and block scalars are strings, plain ones follow the YAML 1.2 core schema, tagged ones their core tag.</summary>
    private FhirConnectIssue? TryConvert(Scalar scalar, string pointer, out JsonNode? value)
    {
        value = null;
        bool resolved;
        string? error;
        if (scalar.Tag.IsEmpty)
        {
            if (scalar.Style != ScalarStyle.Plain)
            {
                value = JsonValue.Create(scalar.Value);
                return null;
            }

            resolved = YamlCoreSchema.TryResolvePlain(scalar.Value, out value, out error);
        }
        else
        {
            var name = CoreTagName(scalar.Tag);
            if (name is null)
            {
                return UnsupportedTag(scalar, pointer);
            }

            resolved = YamlCoreSchema.TryResolveTagged(name, scalar.Value, out value, out error);
        }

        return resolved ? null : Fail(FhirConnectIssueCodes.InvalidValue, $"invalid scalar: {error}", scalar.Start, pointer);
    }

    private FhirConnectIssue UnsupportedTag(NodeEvent node, string pointer) =>
        Fail(
            FhirConnectIssueCodes.YamlUnsupported,
            $"YAML tag '{MessageText.Excerpt(node.Tag.Value)}' is not supported; only the core tags !!str, !!int, !!float, !!bool, !!null, !!map and !!seq are",
            node.Start,
            pointer);

    private void Attach(YamlContainerFrame? frame, JsonNode? value, string pointer, NodePosition position)
    {
        if (frame is null)
        {
            _root = value;
        }
        else
        {
            frame.Add(value);
        }

        _positions[pointer] = position;
    }

    private string NextPointer()
    {
        if (!_frames.TryPeek(out var frame))
        {
            return string.Empty;
        }

        return frame.AwaitingKey ? frame.Pointer : frame.NextValuePointer;
    }

    private FhirConnectIssue Fail(string code, string message, Mark mark, string pointer)
    {
        var position = mark.Line > 0 ? ToPosition(mark) : TextPosition.Start;
        return new FhirConnectIssue(FhirConnectIssueSeverity.Fatal, code, message, file, position.Line, position.Column, pointer);
    }
}
