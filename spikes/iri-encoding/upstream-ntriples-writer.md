<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# N-Triples, N-Quads, Turtle and TriG writers change IRIs that hold percent-encoded UTF-8

**Version:** dotNetRdf.Core 3.5.2, the latest release on NuGet on 2026-12-06, on .NET 10.0.15. The same code is on the default branch at commit `2dba3ad` (2026-11-15), as read in a local clone.

A draft for the dotNetRDF issue tracker, not filed.

## Summary

The N-Triples writer, in both `NTriplesSyntax.Rdf11` and the default `Original` syntax, writes an IRI whose text holds a percent-encoded UTF-8 sequence with that sequence decoded. `<http://example.org/caf%C3%A9>` is written as `<http://example.org/café>` (or `<http://example.org/café>` in the `Original` syntax). Under RDF 1.1 these are two different IRIs, so the output states a different graph from the input. The N-Quads writer, `CompressingTurtleWriter` and `TriGWriter` do the same.

## Reproduction

A console project with only `dotNetRdf.Core` 3.5.2:

```csharp
using VDS.RDF;
using VDS.RDF.Parsing;
using VDS.RDF.Writing;

string[] subjects =
[
    "http://example.org/caf%C3%A9",
    "http://example.org/a?q=caf%C3%A9",
    "http://example.org/a#caf%C3%A9",
    "http://example.org/%E2%82%AC",
    "http://example.org/a%2Fb",
    "http://example.org/a%20b",
];
var input = string.Concat(subjects.Select(s => $"<{s}> <http://example.org/p> \"x\" .\n"));
var g = new Graph();
new NTriplesParser(NTriplesSyntax.Rdf11).Load(g, new StringReader(input));
var store = new TripleStore();
store.Add(g);

Console.WriteLine("ntriples-rdf11:\n" + Write(w => new NTriplesWriter(NTriplesSyntax.Rdf11).Save(g, w)));
Console.WriteLine("ntriples-default:\n" + Write(w => new NTriplesWriter().Save(g, w)));
Console.WriteLine("nquads-rdf11:\n" + Write(w => new NQuadsWriter(NQuadsSyntax.Rdf11).Save(store, w)));
Console.WriteLine("turtle:\n" + Write(w => new CompressingTurtleWriter(TurtleSyntax.W3C).Save(g, w)));
Console.WriteLine("trig:\n" + Write(w => new TriGWriter().Save(store, w)));

static string Write(Action<TextWriter> save)
{
    var w = new System.IO.StringWriter();
    save(w);
    return w.ToString();
}
```

Input:

```
<http://example.org/caf%C3%A9> <http://example.org/p> "x" .
<http://example.org/a?q=caf%C3%A9> <http://example.org/p> "x" .
<http://example.org/a#caf%C3%A9> <http://example.org/p> "x" .
<http://example.org/%E2%82%AC> <http://example.org/p> "x" .
<http://example.org/a%2Fb> <http://example.org/p> "x" .
<http://example.org/a%20b> <http://example.org/p> "x" .
```

Output, as printed:

```
ntriples-rdf11:
<http://example.org/café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a?q=café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a#café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/€> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a%2Fb> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a%20b> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .

ntriples-default:
<http://example.org/café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a?q=café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a#café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/€> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a%2Fb> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a%20b> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .

nquads-rdf11:
<http://example.org/café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a?q=café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a#café> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/€> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a%2Fb> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
<http://example.org/a%20b> <http://example.org/p> "x"^^<http://www.w3.org/2001/XMLSchema#string> .
```

The Turtle and TriG output writes the same six IRIs as the N-Quads output.

Read by two other RDF libraries, rdflib 7.6.0 and Oxigraph (pyoxigraph 0.5.13), each of the five outputs gives the subjects `http://example.org/café`, `http://example.org/a?q=café`, `http://example.org/a#café` and `http://example.org/€`, four IRIs that are not in the input. `%2F`, `%20` and the ASCII IRIs come through unchanged. dotNetRDF itself reads the output back as the input's IRIs, since it treats the two spellings as one URI, so a round trip inside dotNetRDF does not show the change.

## Expected

Each IRI written as it was read, `<http://example.org/caf%C3%A9>` and so on, which rdflib and Oxigraph then read as the input's IRIs.

The specifications:

- RDF 1.1 Concepts and Abstract Syntax, section 3.2: "Two IRIs are equal if and only if they are equivalent under Simple String Comparison according to section 5.1 of [RFC3987]. Further normalization MUST NOT be performed when comparing IRIs for equality."
- RDF 1.1 N-Triples, section 2.2: "IRIs may be written only as absolute IRIs. IRIs are enclosed in '<' and '>' and may contain numeric escape sequences."
- RDF 1.1 N-Triples, section 8.1: "The characters between "<" and ">" are taken, with escape sequences unescaped, to form the unicode string of the IRI."

By section 8.1 a reader takes `café` between the brackets as the IRI `http://example.org/café`, and by section 3.2 that IRI is not equal to `http://example.org/caf%C3%A9`. The writer therefore has to write the IRI's characters as they are.

## Where

At the tag `v3.5.2`, under `Libraries/dotNetRdf.Core/Writing/Formatting/`:

- `NTriplesFormatter.cs`, `FormatUri(Uri u)` from line 271. Line 283 takes `u.ToString()`, which unescapes percent-encoded UTF-8 sequences and unreserved ASCII. Lines 284 to 291 adjust a trailing `/` and `/#` against `u.OriginalString`. Line 293 passes the result to `Rfc3987Formatter.EscapeUriString` (`Rfc3987Formatter.cs`, line 75), which escapes characters `ToString()` decoded that may not appear in an IRI, such as `"` and `<`, but does not restore the percent-encoding of characters that may.
- `BaseFormatter.cs`, `FormatUri(Uri u)` at line 145, `return FormatUri(u.ToString());`, which the Turtle and TriG formatters reach.
- The N-Quads writer formats through `new NTriplesFormatter(Syntax)` (`Writing/Contexts/NTriplesWriterContext.cs`, line 59).

## Suggested fix

Format from `u.OriginalString` in `NTriplesFormatter.FormatUri(Uri)` and `BaseFormatter.FormatUri(Uri)`, for an absolute URI, and drop the trailing-slash and `/#` adjustments, which exist to undo what `ToString()` changes. Escaping the result for the output syntax stays as it is. Where a node's `Uri` was made with an `OriginalString` that differs from the IRI the node stands for, that is a separate question for the parsers and the URI factory.

## A related note

The RDF 1.1 N-Triples, N-Quads and Turtle writers write a simple literal as `"x"^^<http://www.w3.org/2001/XMLSchema#string>`. That is legal, since RDF 1.1 treats a simple literal as an `xsd:string` literal, but it is longer than needed, and the TriG writer omits it. `NTriples11Formatter` (in `NTriplesFormatter.cs`) already omits the datatype for `xsd:string`, and the writers above do not use it. Using it, or the same rule, in the RDF 1.1 writers would make their output match the usual form.
