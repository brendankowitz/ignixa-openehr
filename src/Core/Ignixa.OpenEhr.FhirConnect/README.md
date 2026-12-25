# Ignixa.OpenEhr.FhirConnect

The write-side mapping target accepts a subset of FHIRPath: dotted element names, `ofType(T)` and `as(T)` with an optional `FHIR.` type prefix, and `where(a.b = literal)` with a single-quoted string or signed decimal. The Ignixa.FhirPath parser and an allowlisting visitor check that subset. They do not evaluate arbitrary FHIRPath against a target. The writer groups steps into chunks using the original mapping text rather than reprinting the AST.

## Exceptions to ADR 2613 Amendment 1 rule (e)

The write-side parser deliberately rejects a few spellings that the former parser accepted. These operator-authored mappings fail at load with fixed, positioned diagnostics rather than silently changing the write:

- Integer literals outside Int32, such as `2147483648` and `-2147483649`. The `Int32Minimum` exception is separate: the valid Int32 minimum (`-2147483648`, including leading-zero variants) is refused because Ignixa.FhirPath 0.6.108 parses the magnitude before applying unary minus.
- Decimal literals outside the published parser's supported range. Accepted numbers retain their original spelling, including leading zeroes, sign, and scale.
- Unquoted reserved words that the published parser does not interpret as element names, such as `and`, `div`, and `true`, or as cast-type names, such as `as`, `is`, `in`, and `contains`. General FHIRPath uses backticks for delimited identifiers; this writer subset does not support backticks, so use a supported mapping target spelling.
- Strings containing escaped UTF-16 surrogate pairs that the published parser cannot decode, or lone escaped surrogate code units, which are not Unicode scalar values. For a valid pair, use the actual Unicode character in the quoted literal instead.
- A `where()` left operand with more than 64 dotted names. The published parser processes that operand recursively, so the parser refuses the 65th name before making the call. The cap uses the writer's existing 64-step depth scale as a conservative bound; it is separate from the writer's remaining depth on an actual target. Ordinary flat navigation has no new parse-time depth limit.

See the FHIRPath N1 [formal grammar](https://hl7.org/fhirpath/N1/grammar.html) for keywords, delimited identifiers and string escape syntax, and the [Integer](https://hl7.org/fhirpath/N1/index.html#integer) and [Decimal](https://hl7.org/fhirpath/N1/index.html#decimal) literal definitions. Writer diagnostics do not include upstream parser text or echo the offending input.

`FhirTargetWriter.Resolve` returns `null` with an issue for an ordinary path refusal. A tokenizer or parser invariant violation instead propagates `UnreachableException` after rolling back the resolve. Its message may include a numeric position, but not the submitted path or the upstream diagnostic. Do not treat this exception as a recoverable mapping refusal.

A refused path may have been meant to write the resource's security label, so the refusal also withholds the owning resource (`resource-withheld`) unless the path provably addresses something else. The proof comes from the syntax tree that the Ignixa.FhirPath parser builds for the refused path, traced from the target the path starts at. Withholding never affects a path that the writer accepts.

- **Not withheld:** navigation to an element other than the resource's `meta`, including an unknown element name such as `code.unknown`, with indexers, parentheses, `where()`, `ofType()` or `as()` along the way.
- **Withheld:** a path at or below `meta`; the resource itself; an element that holds another resource, such as `contained`; any other function, operator, variable or literal; a root name that starts with a capital, because FHIRPath reads it as a type; a name written with a backslash escape, because the published parser does not decode it; and any path that the published parser refuses.
- **Bounds:** a refused path with more than 4096 characters, more than 512 tokens, or more than 8 brackets open at once, is withheld without being parsed, because the published parser is recursive.
