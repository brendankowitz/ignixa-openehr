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
/// limits while consuming events, before anything unbounded is materialized. Per node it stores only
/// O(1) state (paths are shared parent chains; pointer text is rendered only for a failure). One
/// instance reads one file.
/// </summary>
internal sealed class YamlTreeBuilder(string file, FhirConnectLoadOptions options)
{
    private static readonly HashSet<string> CoreTags = new(StringComparer.Ordinal) { "str", "int", "float", "bool", "null", "map", "seq" };

    private readonly Stack<YamlContainerFrame> _frames = new();
    private JsonNode? _root;
    private PositionNode? _rootPosition;
    private int _documents;
    private int _nodes;

    public YamlReadResult Build(string content)
    {
        var scanner = new Scanner(new StringReader(content));
        var parser = new Parser(scanner);
        while (true)
        {
            bool advanced;
            try
            {
                advanced = parser.MoveNext();
            }
            catch (YamlException ex)
            {
                return YamlReadResult.Failed(Fail(FhirConnectIssueCodes.YamlSyntax, $"YAML syntax error: {ex.Message}", ex.Start, NextPath()));
            }
            catch (ArgumentException ex)
            {
                // YamlDotNet's scanner passes some malformed escapes (for example \UFFFFFFFF) to char.ConvertFromUtf32,
                // which throws ArgumentOutOfRangeException instead of a YamlException. Only event advancement is
                // guarded, so this is the scanner rejecting the file's text; it is reported where the scanner stopped.
                return YamlReadResult.Failed(Fail(
                    FhirConnectIssueCodes.YamlSyntax,
                    $"YAML syntax error: invalid character or escape sequence ({MessageText.Excerpt(ex.Message)})",
                    scanner.CurrentPosition,
                    NextPath()));
            }

            if (!advanced)
            {
                break;
            }

            if (Accept(parser.Current!) is { } failure)
            {
                return YamlReadResult.Failed(failure);
            }
        }

        return _root is null || _rootPosition is null
            ? YamlReadResult.Failed(Fail(FhirConnectIssueCodes.YamlUnsupported, "the file has no YAML content", Mark.Empty, PointerPath.Root))
            : YamlReadResult.Success(new YamlDocument(_root, new SourcePositions(_rootPosition)));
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
                return Fail(FhirConnectIssueCodes.YamlUnsupported, "a file must contain exactly one YAML document", start.Start, PointerPath.Root);
            case AnchorAlias alias:
                return Fail(FhirConnectIssueCodes.YamlUnsupported, "YAML aliases are not supported", alias.Start, NextPath());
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
        if (!node.Anchor.IsEmpty)
        {
            return Fail(FhirConnectIssueCodes.YamlUnsupported, "YAML anchors are not supported", node.Start, NextPath());
        }

        if (++_nodes > options.MaxNodes)
        {
            return Fail(FhirConnectIssueCodes.YamlLimit, $"the file has more than {options.MaxNodes} YAML nodes", node.Start, NextPath());
        }

        _frames.TryPeek(out var frame);
        if (frame is { AwaitingKey: true })
        {
            return AcceptKey(frame, node);
        }

        var position = new NodePosition(frame?.PendingKey?.Position, ToPosition(node.Start));
        return node switch
        {
            Scalar scalar => AcceptScalar(frame, scalar, position),
            MappingStart mapping => OpenContainer(frame, mapping, "map", position),
            SequenceStart sequence => OpenContainer(frame, sequence, "seq", position),
            _ => null,
        };
    }

    private FhirConnectIssue? AcceptKey(YamlContainerFrame frame, NodeEvent node)
    {
        if (node is not Scalar scalar)
        {
            return Fail(FhirConnectIssueCodes.YamlUnsupported, "mapping keys must be strings, not mappings or sequences", node.Start, frame.Path);
        }

        if (TryConvert(scalar, frame.Path, out var key) is { } failure)
        {
            return failure;
        }

        if (key is not JsonValue value || value.GetValueKind() != JsonValueKind.String)
        {
            return Fail(FhirConnectIssueCodes.YamlUnsupported, "mapping keys must be strings", scalar.Start, frame.Path);
        }

        var name = value.GetValue<string>();
        return frame.TryBeginEntry(name, ToPosition(scalar.Start))
            ? null
            : Fail(FhirConnectIssueCodes.YamlUnsupported, $"duplicate key '{MessageText.Excerpt(name)}'", scalar.Start, frame.Path.Property(name));
    }

    private FhirConnectIssue? AcceptScalar(YamlContainerFrame? frame, Scalar scalar, NodePosition position)
    {
        if (TryConvert(scalar, NextPath(), out var value) is { } failure)
        {
            return failure;
        }

        Attach(frame, value, new PositionNode(position));
        return null;
    }

    private FhirConnectIssue? OpenContainer(YamlContainerFrame? frame, NodeEvent node, string coreTag, NodePosition position)
    {
        var path = NextPath();
        if (CheckContainerTag(node, coreTag, path) is { } failure)
        {
            return failure;
        }

        if (_frames.Count + 1 > options.MaxDepth)
        {
            return Fail(FhirConnectIssueCodes.YamlLimit, $"the file nests YAML deeper than {options.MaxDepth} levels", node.Start, path);
        }

        var positions = new PositionNode(position);
        YamlContainerFrame opened;
        if (coreTag == "map")
        {
            var obj = new JsonObject();
            Attach(frame, obj, positions);
            opened = YamlContainerFrame.ForMapping(obj, path, positions);
        }
        else
        {
            var array = new JsonArray();
            Attach(frame, array, positions);
            opened = YamlContainerFrame.ForSequence(array, path, positions);
        }

        _frames.Push(opened);
        return null;
    }

    private FhirConnectIssue? CheckContainerTag(NodeEvent node, string coreTag, PointerPath path)
    {
        if (node.Tag.IsEmpty)
        {
            return null;
        }

        var name = CoreTagName(node.Tag);
        if (name is null)
        {
            return UnsupportedTag(node, path);
        }

        return name == coreTag
            ? null
            : Fail(FhirConnectIssueCodes.InvalidValue, $"the !!{name} tag does not match a {(coreTag == "map" ? "mapping" : "sequence")}", node.Start, path);
    }

    /// <summary>Types a scalar: quoted and block scalars are strings, plain ones follow the YAML 1.2 core schema, tagged ones their core tag.</summary>
    private FhirConnectIssue? TryConvert(Scalar scalar, PointerPath path, out JsonNode? value)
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
                return UnsupportedTag(scalar, path);
            }

            resolved = YamlCoreSchema.TryResolveTagged(name, scalar.Value, out value, out error);
        }

        return resolved ? null : Fail(FhirConnectIssueCodes.InvalidValue, $"invalid scalar: {error}", scalar.Start, path);
    }

    private FhirConnectIssue UnsupportedTag(NodeEvent node, PointerPath path) =>
        Fail(
            FhirConnectIssueCodes.YamlUnsupported,
            $"YAML tag '{MessageText.Excerpt(node.Tag.Value)}' is not supported; only the core tags !!str, !!int, !!float, !!bool, !!null, !!map and !!seq are",
            node.Start,
            path);

    private void Attach(YamlContainerFrame? frame, JsonNode? value, PositionNode position)
    {
        if (frame is null)
        {
            _root = value;
            _rootPosition = position;
        }
        else
        {
            frame.Add(value, position);
        }
    }

    /// <summary>The path of the node that comes next: the containing mapping while a key is read.</summary>
    private PointerPath NextPath()
    {
        if (!_frames.TryPeek(out var frame))
        {
            return PointerPath.Root;
        }

        return frame.AwaitingKey ? frame.Path : frame.NextValuePath;
    }

    private FhirConnectIssue Fail(string code, string message, Mark mark, PointerPath path)
    {
        var position = mark.Line > 0 ? ToPosition(mark) : TextPosition.Start;
        return new FhirConnectIssue(FhirConnectIssueSeverity.Fatal, code, message, file, position.Line, position.Column, path.ToString());
    }
}
