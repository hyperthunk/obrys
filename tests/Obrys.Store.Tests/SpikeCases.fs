// SPDX-License-Identifier: MPL-2.0
/// The 262 cases of the extension function spike, translated mechanically from its Cases.cs with the ids unchanged. The expected values were written by hand from fn:encode-for-uri in the spike and are never produced by the code under test, except for a differential case, whose expectation is the engine's answer to its control query.
module Obrys.Store.Tests.SpikeCases

/// How a case's rows are compared with the expectation.
type CaseKind =
    /// SELECT rows, compared as a set.
    | Unordered
    /// SELECT rows, compared in order.
    | Ordered
    /// ASK, one row holding true or false.
    | Ask
    /// CONSTRUCT, triples compared as a set.
    | Construct
    /// A query whose expectation is the answer to the control query, which holds no call of the function.
    | Differential
    /// An update, compared on the triples of the dataset it leaves, less the seed's own predicates.
    | Update

type Case =
    { Id: string
      Position: string
      Kind: CaseKind
      Sparql: string
      /// Canonical rows or triples, as the test's formatter prints them.
      Expect: string list
      /// Sorts the pieces of a string joined with a pipe, for a GROUP_CONCAT whose order is not defined.
      SortPipes: bool
      Control: string option }

let private header = "PREFIX s: <urn:seed:> PREFIX xsd: <http://www.w3.org/2001/XMLSchema#> "

let all: Case list =
    [ { Id = "q01"
        Position = "SELECT projection (expr AS ?e)"
        Kind = Unordered
        Sparql = header + "SELECT ?x (ENCODE_FOR_URI(?x) AS ?e) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", x=\"a b/c:d\"" ]
        SortPipes = false
        Control = None }
      { Id = "q01b"
        Position = "SELECT projection, 3 rows (lang-tagged input)"
        Kind = Unordered
        Sparql = header + "SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q01c"
        Position = "SELECT * with BIND"
        Kind = Unordered
        Sparql = header + "SELECT * WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", x=\"a b/c:d\"" ]
        SortPipes = false
        Control = None }
      { Id = "q02"
        Position = "BIND top level"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q02b"
        Position = "BIND constant argument, empty group"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { BIND(ENCODE_FOR_URI(\"a b/c\") AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc\"" ]
        SortPipes = false
        Control = None }
      { Id = "q02c"
        Position = "BIND chain (result re-encoded)"
        Kind = Unordered
        Sparql = header + "SELECT ?e ?ee WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) . BIND(ENCODE_FOR_URI(?e) AS ?ee) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", ee=\"a%2520b%252Fc%253Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "q03"
        Position = "FILTER top level"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") }"
        Expect = [ "s=<urn:s1>" ]
        SortPipes = false
        Control = None }
      { Id = "q03b"
        Position = "FILTER over disjoint product (FilteredProduct)"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?t WHERE { ?s s:label ?x . ?t s:label ?y . FILTER(STRLEN(ENCODE_FOR_URI(?x)) = STRLEN(ENCODE_FOR_URI(?y))) }"
        Expect = [ "s=<urn:s1>, t=<urn:s1>"; "s=<urn:s1>, t=<urn:s3>"; "s=<urn:s3>, t=<urn:s1>"; "s=<urn:s3>, t=<urn:s3>"; "s=<urn:s2>, t=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q03c"
        Position = "FILTER before the patterns that bind its variable"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") ?s s:label ?x }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q03d"
        Position = "FILTER then BIND then FILTER on the BIND (IdentityFilter)"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) FILTER(?e = \"Los%20Angeles\") }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q04"
        Position = "FILTER inside OPTIONAL (inner vars)"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?l2 WHERE { ?s s:next ?n . OPTIONAL { ?n s:label ?l2 . FILTER(ENCODE_FOR_URI(?l2) = \"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\") } }"
        Expect = [ "l2=\"~b\u00E9b\u00E9?x=1&y=#z\", s=<urn:s1>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q05"
        Position = "BIND inside OPTIONAL"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { ?s s:next ?n . OPTIONAL { ?n s:label ?l2 . BIND(ENCODE_FOR_URI(?l2) AS ?e) } }"
        Expect = [ "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s1>"; "e=\"Los%20Angeles\", s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q06"
        Position = "OPTIONAL implicit left-join filter using an outer variable"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?k WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k . FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } }"
        Expect = [ "k=\"k1\", s=<urn:s1>"; "s=<urn:s2>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q07a"
        Position = "BIND inside UNION branches"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } UNION { <urn:s2> s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?e) } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\""; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = false
        Control = None }
      { Id = "q07b"
        Position = "FILTER inside UNION branches"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } UNION { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }"
        Expect = [ "s=<urn:s1>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q07c"
        Position = "UNION of three branches, FILTER in the third"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { { <urn:s1> s:kind ?k . BIND(<urn:s1> AS ?s) } UNION { <urn:s3> s:kind ?k . BIND(<urn:s3> AS ?s) } UNION { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\") } }"
        Expect = [ "s=<urn:s1>"; "s=<urn:s3>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q08a"
        Position = "BIND inside GRAPH ?g"
        Kind = Unordered
        Sparql = header + "SELECT ?g ?e WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", g=<urn:g1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", g=<urn:g1>"; "e=\"Los%20Angeles\", g=<urn:g2>" ]
        SortPipes = false
        Control = None }
      { Id = "q08b"
        Position = "FILTER inside GRAPH <iri>"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { GRAPH <urn:g1> { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } }"
        Expect = [ "s=<urn:s1>" ]
        SortPipes = false
        Control = None }
      { Id = "q08c"
        Position = "FROM NAMED + GRAPH + BIND"
        Kind = Unordered
        Sparql = header + "SELECT ?g ?e FROM NAMED <urn:g2> WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }"
        Expect = [ "e=\"Los%20Angeles\", g=<urn:g2>" ]
        SortPipes = false
        Control = None }
      { Id = "q08d"
        Position = "FROM <g2> default graph + FILTER"
        Kind = Unordered
        Sparql = header + "SELECT ?s FROM <urn:g2> WHERE { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q09a"
        Position = "FILTER inside MINUS"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x MINUS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } }"
        Expect = [ "s=<urn:s2>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q09b"
        Position = "BIND inside MINUS"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x MINUS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }"
        Expect = [ "s=<urn:s1>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q10a"
        Position = "BIND in nested group, FILTER outside it"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { { { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } FILTER(?e = \"Los%20Angeles\") } }"
        Expect = [ "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q10b"
        Position = "FILTER in nested group next to the patterns"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { { { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } } }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q10c"
        Position = "deep: GRAPH > OPTIONAL > FILTER NOT EXISTS > BIND (expected = control without ENCODE, engine ignores EXISTS in OPTIONAL)"
        Kind = Differential
        Sparql = header + "SELECT ?g ?s ?k WHERE { GRAPH ?g { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER NOT EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } } } }"
        Expect = [  ]
        SortPipes = false
        Control = Some (header + "SELECT ?g ?s ?k WHERE { GRAPH ?g { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER NOT EXISTS { ?s s:label ?y . BIND(STR(?y) AS ?z) FILTER(?z = \"Los Angeles\") } } } }") }
      { Id = "q11a"
        Position = "FILTER EXISTS, BIND+FILTER inside"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q11b"
        Position = "FILTER NOT EXISTS, FILTER inside"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x FILTER NOT EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }"
        Expect = [ "s=<urn:s1>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q11c"
        Position = "EXISTS inside BIND"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?b WHERE { ?s s:label ?x . BIND(EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } AS ?b) }"
        Expect = [ "b=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>, s=<urn:s1>"; "b=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>, s=<urn:s2>"; "b=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>, s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q11d"
        Position = "NOT EXISTS in projection"
        Kind = Unordered
        Sparql = header + "SELECT ?s (NOT EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } AS ?b) WHERE { ?s s:label ?x }"
        Expect = [ "b=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>, s=<urn:s1>"; "b=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>, s=<urn:s2>"; "b=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>, s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q11e"
        Position = "EXISTS nested in EXISTS"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:next ?n FILTER EXISTS { ?n s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }"
        Expect = [ "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q11f"
        Position = "EXISTS in HAVING"
        Kind = Unordered
        Sparql = header + "SELECT ?s (COUNT(?x) AS ?c) WHERE { ?s s:label ?x } GROUP BY ?s HAVING (EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") })"
        Expect = [ "c=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>, s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q11g"
        Position = "EXISTS in ORDER BY"
        Kind = Ordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") }) ?s"
        Expect = [ "s=<urn:s3>"; "s=<urn:s1>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q11h"
        Position = "EXISTS in OPTIONAL filter (expected = same query with STR(), engine returns k unbound for any EXISTS here)"
        Kind = Differential
        Sparql = header + "SELECT ?s ?k WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }"
        Expect = [  ]
        SortPipes = false
        Control = Some (header + "SELECT ?s ?k WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k FILTER EXISTS { ?s s:label ?y FILTER(STR(?y) = \"Los Angeles\") } } }") }
      { Id = "q11i"
        Position = "EXISTS in UNION branch"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { { ?s s:label ?x FILTER EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } } UNION { ?s s:next ?n FILTER NOT EXISTS { ?n s:next ?m . ?m s:label ?z FILTER(ENCODE_FOR_URI(?z) = \"Los%20Angeles\") } } }"
        Expect = [ "s=<urn:s1>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q11j"
        Position = "EXISTS containing a sub-query"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { SELECT ?s WHERE { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q11k"
        Position = "EXISTS inside GRAPH"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { GRAPH <urn:g1> { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"a%20b%2Fc%3Ad\") } } }"
        Expect = [ "s=<urn:s1>" ]
        SortPipes = false
        Control = None }
      { Id = "q11l"
        Position = "EXISTS pattern with its own UNION"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { { ?s s:kind ?k FILTER(ENCODE_FOR_URI(?k) = \"k3\") } UNION { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\") } } }"
        Expect = [ "s=<urn:s3>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q12a"
        Position = "sub-query projection"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { { SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x } } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q12b"
        Position = "BIND inside sub-query"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { { SELECT ?s ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q12c"
        Position = "FILTER inside sub-query"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { { SELECT ?s WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } } }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q12d"
        Position = "outer BIND over sub-query result"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { { SELECT ?s ?x WHERE { ?s s:label ?x } } BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q12e"
        Position = "sub-query GROUP_CONCAT"
        Kind = Unordered
        Sparql = header + "SELECT ?g WHERE { { SELECT (GROUP_CONCAT(ENCODE_FOR_URI(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x } } }"
        Expect = [ "g=\"Los%20Angeles|a%20b%2Fc%3Ad|~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = true
        Control = None }
      { Id = "q12f"
        Position = "sub-query ORDER BY + LIMIT"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { { SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x)) LIMIT 1 } }"
        Expect = [ "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q12g"
        Position = "sub-query GROUP BY expression"
        Kind = Unordered
        Sparql = header + "SELECT ?len ?n WHERE { { SELECT ?len (COUNT(*) AS ?n) WHERE { ?s s:label ?x } GROUP BY (STRLEN(ENCODE_FOR_URI(?x)) AS ?len) } }"
        Expect = [ "len=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>, n=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "len=\"34\"^^<http://www.w3.org/2001/XMLSchema#integer>, n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q12h"
        Position = "sub-query inside sub-query"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { { SELECT ?e WHERE { { SELECT (ENCODE_FOR_URI(?x) AS ?e) WHERE { <urn:s1> s:label ?x } } } } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "q12i"
        Position = "sub-query inside OPTIONAL"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { ?s s:kind ?k . OPTIONAL { { SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x } } } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q13a"
        Position = "GROUP BY (expr AS ?g)"
        Kind = Unordered
        Sparql = header + "SELECT ?g (COUNT(*) AS ?n) WHERE { ?s s:label ?x } GROUP BY (STRLEN(ENCODE_FOR_URI(?x)) AS ?g)"
        Expect = [ "g=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>, n=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "g=\"34\"^^<http://www.w3.org/2001/XMLSchema#integer>, n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q13b"
        Position = "GROUP BY expr, no alias"
        Kind = Unordered
        Sparql = header + "SELECT (COUNT(*) AS ?n) WHERE { ?s s:label ?x } GROUP BY STRLEN(ENCODE_FOR_URI(?x))"
        Expect = [ "n=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q13b2"
        Position = "GROUP BY expr is the function itself (alias)"
        Kind = Unordered
        Sparql = header + "SELECT ?g WHERE { ?s s:label ?x } GROUP BY (ENCODE_FOR_URI(?x) AS ?g)"
        Expect = [ "g=\"a%20b%2Fc%3Ad\""; "g=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "g=\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "q13c"
        Position = "HAVING with aggregate inside the function"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } GROUP BY ?s HAVING (ENCODE_FOR_URI(SAMPLE(?x)) = \"Los%20Angeles\")"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q13d"
        Position = "HAVING on a grouped variable"
        Kind = Unordered
        Sparql = header + "SELECT ?x WHERE { ?s s:label ?x } GROUP BY ?x HAVING (ENCODE_FOR_URI(?x) = \"Los%20Angeles\")"
        Expect = [ "x=\"Los Angeles\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "q13e"
        Position = "GROUP_CONCAT(ENCODE_FOR_URI(?x))"
        Kind = Unordered
        Sparql = header + "SELECT (GROUP_CONCAT(ENCODE_FOR_URI(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x }"
        Expect = [ "g=\"Los%20Angeles|a%20b%2Fc%3Ad|~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = true
        Control = None }
      { Id = "q13f"
        Position = "SAMPLE(ENCODE_FOR_URI(?x))"
        Kind = Unordered
        Sparql = header + "SELECT (SAMPLE(ENCODE_FOR_URI(?x)) AS ?g) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "g=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "q13g"
        Position = "MIN / MAX of ENCODE_FOR_URI"
        Kind = Unordered
        Sparql = header + "SELECT (MIN(ENCODE_FOR_URI(?x)) AS ?lo) (MAX(ENCODE_FOR_URI(?x)) AS ?hi) WHERE { { VALUES ?x { \"b c\" \"b d\" } } }"
        Expect = [ "hi=\"b%20d\", lo=\"b%20c\"" ]
        SortPipes = false
        Control = None }
      { Id = "q13h"
        Position = "SUM / COUNT DISTINCT over STRLEN(ENCODE_FOR_URI)"
        Kind = Unordered
        Sparql = header + "SELECT (SUM(STRLEN(ENCODE_FOR_URI(?x))) AS ?t) (COUNT(DISTINCT STRLEN(ENCODE_FOR_URI(?x))) AS ?d) WHERE { ?s s:label ?x }"
        Expect = [ "d=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>, t=\"60\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q13i"
        Position = "aggregate nested in a projection expression"
        Kind = Unordered
        Sparql = header + "SELECT (CONCAT(\"<\", SAMPLE(ENCODE_FOR_URI(?x)), \">\") AS ?c) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "c=\"<a%20b%2Fc%3Ad>\"" ]
        SortPipes = false
        Control = None }
      { Id = "q13j"
        Position = "COUNT(DISTINCT ENCODE_FOR_URI) with GROUP BY ?"
        Kind = Unordered
        Sparql = header + "SELECT ?s (COUNT(DISTINCT ENCODE_FOR_URI(?x)) AS ?n) WHERE { ?s s:label ?x } GROUP BY ?s"
        Expect = [ "n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>, s=<urn:s1>"; "n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>, s=<urn:s2>"; "n=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>, s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q13l"
        Position = "aggregate with ENCODE inside HAVING aggregate arg"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } GROUP BY ?s HAVING (MIN(ENCODE_FOR_URI(?x)) = \"Los%20Angeles\")"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q14a"
        Position = "ORDER BY DESC(ENCODE_FOR_URI(?x))"
        Kind = Ordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x))"
        Expect = [ "s=<urn:s2>"; "s=<urn:s1>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q14b"
        Position = "ORDER BY ENCODE_FOR_URI(?x)"
        Kind = Ordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } ORDER BY ENCODE_FOR_URI(?x)"
        Expect = [ "s=<urn:s3>"; "s=<urn:s1>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q14c"
        Position = "ORDER BY two keys, first is f(ENCODE_FOR_URI)"
        Kind = Ordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } ORDER BY STRLEN(ENCODE_FOR_URI(?x)) ?s"
        Expect = [ "s=<urn:s1>"; "s=<urn:s3>"; "s=<urn:s2>" ]
        SortPipes = false
        Control = None }
      { Id = "q14d"
        Position = "ORDER BY a BIND result + LIMIT"
        Kind = Ordered
        Sparql = header + "SELECT ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } ORDER BY ?e LIMIT 1"
        Expect = [ "e=\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "q14e"
        Position = "ORDER BY with ENCODE_FOR_URI(?x) not selected, DISTINCT"
        Kind = Ordered
        Sparql = header + "SELECT DISTINCT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x))"
        Expect = [ "s=<urn:s2>"; "s=<urn:s1>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q14f"
        Position = "ORDER BY after GROUP BY, on aggregate over function"
        Kind = Ordered
        Sparql = header + "SELECT ?s (MIN(ENCODE_FOR_URI(?x)) AS ?m) WHERE { ?s s:label ?x } GROUP BY ?s ORDER BY DESC(?m)"
        Expect = [ "m=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "m=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "m=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q15a"
        Position = "VALUES + BIND"
        Kind = Unordered
        Sparql = header + "SELECT ?x ?e WHERE { { VALUES ?x { \"a b/c:d\" \"q r\" } } BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", x=\"a b/c:d\""; "e=\"q%20r\", x=\"q r\"" ]
        SortPipes = false
        Control = None }
      { Id = "q15z"
        Position = "engine check, no ENCODE: BIND(STR(?x)) in the same group as VALUES"
        Kind = Unordered
        Sparql = header + "SELECT ?x ?e WHERE { VALUES ?x { \"a b\" } BIND(STR(?x) AS ?e) }"
        Expect = [ "e=\"a b\", x=\"a b\"" ]
        SortPipes = false
        Control = None }
      { Id = "q15b"
        Position = "VALUES + FILTER"
        Kind = Unordered
        Sparql = header + "SELECT ?x WHERE { VALUES ?x { \"a b/c:d\" \"q r\" } FILTER(ENCODE_FOR_URI(?x) = \"q%20r\") }"
        Expect = [ "x=\"q r\"" ]
        SortPipes = false
        Control = None }
      { Id = "q15c"
        Position = "VALUES joined with a pattern, BIND after"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { VALUES ?x { \"a b/c:d\" } ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>" ]
        SortPipes = false
        Control = None }
      { Id = "q15d"
        Position = "BIND then VALUES"
        Kind = Unordered
        Sparql = header + "SELECT ?e ?v WHERE { BIND(ENCODE_FOR_URI(\"a b\") AS ?e) VALUES ?v { 1 2 } }"
        Expect = [ "e=\"a%20b\", v=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "e=\"a%20b\", v=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q15e"
        Position = "trailing VALUES clause + projection expr"
        Kind = Unordered
        Sparql = header + "SELECT ?x (ENCODE_FOR_URI(?x) AS ?e) WHERE { } VALUES ?x { \"a b/c:d\" }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", x=\"a b/c:d\"" ]
        SortPipes = false
        Control = None }
      { Id = "q15f"
        Position = "multi-variable VALUES with UNDEF"
        Kind = Unordered
        Sparql = header + "SELECT ?x ?y ?e WHERE { { VALUES (?x ?y) { (\"p q\" 1) (UNDEF 2) } } BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"p%20q\", x=\"p q\", y=\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "y=\"2\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q17a"
        Position = "path + BIND"
        Kind = Unordered
        Sparql = header + "SELECT ?o ?e WHERE { <urn:s1> s:next+ ?o . ?o s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", o=<urn:s2>"; "e=\"Los%20Angeles\", o=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q17b"
        Position = "path + FILTER"
        Kind = Unordered
        Sparql = header + "SELECT ?o WHERE { <urn:s1> s:next* ?o . ?o s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }"
        Expect = [ "o=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q17c"
        Position = "alternative / inverse path + BIND"
        Kind = Unordered
        Sparql = header + "SELECT ?o ?e WHERE { <urn:s3> ^s:next|s:kind ?o . OPTIONAL { ?o s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }"
        Expect = [ "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", o=<urn:s2>"; "o=\"k3\"" ]
        SortPipes = false
        Control = None }
      { Id = "q17d"
        Position = "path only in OPTIONAL, FILTER in OPTIONAL"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?o WHERE { ?s s:kind ?k . OPTIONAL { ?s s:next+ ?o . ?o s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } }"
        Expect = [ "o=<urn:s3>, s=<urn:s1>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q18a"
        Position = "ASK + FILTER"
        Kind = Ask
        Sparql = header + "ASK { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }"
        Expect = [ "true" ]
        SortPipes = false
        Control = None }
      { Id = "q18b"
        Position = "ASK + FILTER (no match)"
        Kind = Ask
        Sparql = header + "ASK { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Nope\") }"
        Expect = [ "false" ]
        SortPipes = false
        Control = None }
      { Id = "q18c"
        Position = "ASK + BIND + FILTER"
        Kind = Ask
        Sparql = header + "ASK { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) FILTER(?e = \"a%20b%2Fc%3Ad\") }"
        Expect = [ "true" ]
        SortPipes = false
        Control = None }
      { Id = "q18d"
        Position = "ASK + EXISTS"
        Kind = Ask
        Sparql = header + "ASK { ?s s:label ?x FILTER EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }"
        Expect = [ "true" ]
        SortPipes = false
        Control = None }
      { Id = "q18e"
        Position = "ASK + UNION"
        Kind = Ask
        Sparql = header + "ASK { { ?s s:kind ?k FILTER(ENCODE_FOR_URI(?k) = \"zz\") } UNION { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } }"
        Expect = [ "true" ]
        SortPipes = false
        Control = None }
      { Id = "q18f"
        Position = "ASK + OPTIONAL with FILTER in it, LHS fails"
        Kind = Ask
        Sparql = header + "ASK { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"nothing\") OPTIONAL { ?s s:kind ?k FILTER(ENCODE_FOR_URI(?k) = \"k3\") } }"
        Expect = [ "false" ]
        SortPipes = false
        Control = None }
      { Id = "q18g"
        Position = "CONSTRUCT from BIND"
        Kind = Construct
        Sparql = header + "CONSTRUCT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "<urn:s1> <urn:out> \"a%20b%2Fc%3Ad\""; "<urn:s2> <urn:out> \"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "<urn:s3> <urn:out> \"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "q18h"
        Position = "CONSTRUCT from FILTER"
        Kind = Construct
        Sparql = header + "CONSTRUCT { ?s <urn:out> ?x } WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }"
        Expect = [ "<urn:s3> <urn:out> \"Los Angeles\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "q18i"
        Position = "CONSTRUCT with IRI minted from the function"
        Kind = Construct
        Sparql = header + "CONSTRUCT { ?s <urn:out> ?u } WHERE { ?s s:label ?x . BIND(IRI(CONCAT(\"urn:enc:\", ENCODE_FOR_URI(?x))) AS ?u) }"
        Expect = [ "<urn:s1> <urn:out> <urn:enc:a%20b%2Fc%3Ad>"; "<urn:s2> <urn:out> <urn:enc:~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z>"; "<urn:s3> <urn:out> <urn:enc:Los%20Angeles>" ]
        SortPipes = false
        Control = None }
      { Id = "q18j"
        Position = "CONSTRUCT WHERE-less template with ORDER BY LIMIT"
        Kind = Construct
        Sparql = header + "CONSTRUCT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } ORDER BY ?e LIMIT 1"
        Expect = [ "<urn:s3> <urn:out> \"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "q18k"
        Position = "DESCRIBE with FILTER"
        Kind = Differential
        Sparql = header + "DESCRIBE ?s WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }"
        Expect = [  ]
        SortPipes = false
        Control = Some (header + "DESCRIBE ?s WHERE { ?s s:label ?x FILTER(?x = \"Los Angeles\"@en) }") }
      { Id = "q18l"
        Position = "DESCRIBE with BIND"
        Kind = Differential
        Sparql = header + "DESCRIBE ?s WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) FILTER(?e = \"Los%20Angeles\") }"
        Expect = [  ]
        SortPipes = false
        Control = Some (header + "DESCRIBE ?s WHERE { ?s s:label ?x FILTER(?x = \"Los Angeles\"@en) }") }
      { Id = "q21a"
        Position = "LIMIT 1 over BIND (LazyBgp)"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } LIMIT 1"
        Expect = [ "e=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "q21b"
        Position = "LIMIT over FILTER (LazyBgp)"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x . FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } LIMIT 5"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "q21c"
        Position = "DISTINCT over derived value"
        Kind = Unordered
        Sparql = header + "SELECT DISTINCT ?l WHERE { ?s s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(?x)) AS ?l) }"
        Expect = [ "l=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "l=\"34\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q21d"
        Position = "REDUCED over derived value"
        Kind = Unordered
        Sparql = header + "SELECT REDUCED ?l WHERE { <urn:s1> s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(?x)) AS ?l) }"
        Expect = [ "l=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "q21e"
        Position = "LIMIT inside OPTIONAL's union"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } UNION { <urn:s2> s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?e) } } LIMIT 5"
        Expect = [ "e=\"a%20b%2Fc%3Ad\""; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = false
        Control = None }
      { Id = "q21f"
        Position = "OFFSET beyond the single row"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } OFFSET 1"
        Expect = [  ]
        SortPipes = false
        Control = None }
      { Id = "x01"
        Position = "xpath form: BIND"
        Kind = Unordered
        Sparql = header + "SELECT ?s ?e WHERE { ?s s:label ?x . BIND(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) AS ?e) }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\", s=<urn:s1>"; "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", s=<urn:s2>"; "e=\"Los%20Angeles\", s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "x02"
        Position = "xpath form: FILTER"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x . FILTER(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) = \"a%20b%2Fc%3Ad\") }"
        Expect = [ "s=<urn:s1>" ]
        SortPipes = false
        Control = None }
      { Id = "x03"
        Position = "xpath form: projection"
        Kind = Unordered
        Sparql = header + "SELECT ?x (<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) AS ?e) WHERE { <urn:s2> s:label ?x }"
        Expect = [ "e=\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\", x=\"~b\u00E9b\u00E9?x=1&y=#z\"" ]
        SortPipes = false
        Control = None }
      { Id = "x04"
        Position = "xpath form: inside EXISTS"
        Kind = Unordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }"
        Expect = [ "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "x05"
        Position = "xpath form: GROUP_CONCAT"
        Kind = Unordered
        Sparql = header + "SELECT (GROUP_CONCAT(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x }"
        Expect = [ "g=\"Los%20Angeles|a%20b%2Fc%3Ad|~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = true
        Control = None }
      { Id = "x06"
        Position = "xpath form: ORDER BY"
        Kind = Ordered
        Sparql = header + "SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x))"
        Expect = [ "s=<urn:s2>"; "s=<urn:s1>"; "s=<urn:s3>" ]
        SortPipes = false
        Control = None }
      { Id = "x07"
        Position = "xpath form: sub-query"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { { SELECT (<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) AS ?e) WHERE { <urn:s1> s:label ?x } } }"
        Expect = [ "e=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "x08"
        Position = "xpath form: errors (IRI, number, unbound)"
        Kind = Unordered
        Sparql = header + "SELECT ?v ?e WHERE { { VALUES ?v { <urn:i> 42 \"ok k\" } } BIND(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?v) AS ?e) }"
        Expect = [ "v=<urn:i>"; "v=\"42\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "e=\"ok%20k\", v=\"ok k\"" ]
        SortPipes = false
        Control = None }
      { Id = "x09"
        Position = "xpath form: HAVING / GROUP BY"
        Kind = Unordered
        Sparql = header + "SELECT ?g WHERE { ?s s:label ?x } GROUP BY (<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) AS ?g) HAVING (?g = \"Los%20Angeles\")"
        Expect = [ "g=\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "x10"
        Position = "xpath form inside sparql form inside xpath form"
        Kind = Unordered
        Sparql = header + "SELECT ?e WHERE { <urn:s1> s:label ?x . BIND(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(ENCODE_FOR_URI(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x))) AS ?e) }"
        Expect = [ "e=\"a%252520b%25252Fc%25253Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "k01"
        Position = "input kinds: plain/lang/xsd:string/IRI/number/bool/other datatype/UNDEF"
        Kind = Unordered
        Sparql = header + "SELECT ?v ?e WHERE { { VALUES ?v { \"plain x/y\" \"lang x/y\"@en \"typed x/y\"^^xsd:string <urn:iri/x> 42 true \"x\"^^<urn:dt> UNDEF } } BIND(ENCODE_FOR_URI(?v) AS ?e) }"
        Expect = [ "e=\"plain%20x%2Fy\", v=\"plain x/y\""; "e=\"lang%20x%2Fy\", v=\"lang x/y\"@en"; "e=\"typed%20x%2Fy\", v=\"typed x/y\""; "v=<urn:iri/x>"; "v=\"42\"^^<http://www.w3.org/2001/XMLSchema#integer>"; "v=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>"; "v=\"x\"^^<urn:dt>"; "{}" ]
        SortPipes = false
        Control = None }
      { Id = "k02"
        Position = "input kinds in FILTER (errors drop the row)"
        Kind = Unordered
        Sparql = header + "SELECT ?v WHERE { VALUES ?v { \"plain x/y\" \"lang x/y\"@en <urn:iri/x> 42 UNDEF } FILTER(ENCODE_FOR_URI(?v) = ENCODE_FOR_URI(?v)) }"
        Expect = [ "v=\"plain x/y\""; "v=\"lang x/y\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "k03"
        Position = "unbound variable, blank node argument"
        Kind = Unordered
        Sparql = header + "SELECT ?e ?f WHERE { BIND(ENCODE_FOR_URI(?nope) AS ?e) . BIND(BNODE() AS ?b) . BIND(ENCODE_FOR_URI(?b) AS ?f) }"
        Expect = [ "{}" ]
        SortPipes = false
        Control = None }
      { Id = "k04"
        Position = "characters: reserved, percent, CJK, astral, plus, unreserved, empty"
        Kind = Unordered
        Sparql = header + "SELECT ?v ?e WHERE { { VALUES ?v { \"!*'()\" \"%\" \"\u65E5\u672C\u8A9E\" \"\U0001F600\" \"a+b\" \"-_.~\" \"\" \"\u00E9\" \"\\n\" \";,/?:@&=+$#[]\" } } BIND(ENCODE_FOR_URI(?v) AS ?e) }"
        Expect = [ "e=\"%21%2A%27%28%29\", v=\"!*'()\""; "e=\"%25\", v=\"%\""; "e=\"%E6%97%A5%E6%9C%AC%E8%AA%9E\", v=\"\u65E5\u672C\u8A9E\""; "e=\"%F0%9F%98%80\", v=\"\U0001F600\""; "e=\"a%2Bb\", v=\"a+b\""; "e=\"-_.~\", v=\"-_.~\""; "e=\"\", v=\"\""; "e=\"%C3%A9\", v=\"\u00E9\""; "e=\"%0A\", v=\"\n\""; "e=\"%3B%2C%2F%3F%3A%40%26%3D%2B%24%23%5B%5D\", v=\";,/?:@&=+$#[]\"" ]
        SortPipes = false
        Control = None }
      { Id = "k05"
        Position = "result is a simple literal: LANG, DATATYPE, no language tag from a lang-tagged input"
        Kind = Unordered
        Sparql = header + "SELECT ?l ?d WHERE { BIND(ENCODE_FOR_URI(\"Los Angeles\"@en) AS ?e) . BIND(LANG(?e) AS ?l) . BIND(DATATYPE(?e) AS ?d) }"
        Expect = [ "d=<http://www.w3.org/2001/XMLSchema#string>, l=\"\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-if-bound"
        Position = "nested: if-bound (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(BOUND(?x), ENCODE_FOR_URI(?x), \"none\") AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-if-bound"
        Position = "nested: if-bound (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(BOUND(?x), ENCODE_FOR_URI(?x), \"none\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-if-true-branch"
        Position = "nested: if-true-branch (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(true, ENCODE_FOR_URI(?x), \"n\") AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-if-true-branch"
        Position = "nested: if-true-branch (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(true, ENCODE_FOR_URI(?x), \"n\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-if-false-branch"
        Position = "nested: if-false-branch (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(false, \"n\", ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-if-false-branch"
        Position = "nested: if-false-branch (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(false, \"n\", ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-if-cond"
        Position = "nested: if-cond (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\", \"yes\", \"no\") AS ?r) }"
        Expect = [ "r=\"yes\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-if-cond"
        Position = "nested: if-cond (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\", \"yes\", \"no\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"yes\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-if-unbound-guard"
        Position = "nested: if-unbound-guard (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(BOUND(?nope), ENCODE_FOR_URI(?nope), \"none\") AS ?r) }"
        Expect = [ "r=\"none\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-if-unbound-guard"
        Position = "nested: if-unbound-guard (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(BOUND(?nope), ENCODE_FOR_URI(?nope), \"none\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"none\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-if-err-cond"
        Position = "nested: if-err-cond (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(ENCODE_FOR_URI(<urn:x>), 1, 2) AS ?r) }"
        Expect = [ "{}" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-if-err-cond"
        Position = "nested: if-err-cond (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(ENCODE_FOR_URI(<urn:x>), 1, 2) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "{}" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-coalesce-2nd"
        Position = "nested: coalesce-2nd (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(COALESCE(ENCODE_FOR_URI(?nope), ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-coalesce-2nd"
        Position = "nested: coalesce-2nd (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (COALESCE(ENCODE_FOR_URI(?nope), ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-coalesce-err"
        Position = "nested: coalesce-err (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(COALESCE(ENCODE_FOR_URI(<urn:iri>), \"err\") AS ?r) }"
        Expect = [ "r=\"err\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-coalesce-err"
        Position = "nested: coalesce-err (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (COALESCE(ENCODE_FOR_URI(<urn:iri>), \"err\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"err\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-concat-mid"
        Position = "nested: concat-mid (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(CONCAT(\"<\", ENCODE_FOR_URI(?x), \">\") AS ?r) }"
        Expect = [ "r=\"<a%20b%2Fc%3Ad>\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-concat-mid"
        Position = "nested: concat-mid (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (CONCAT(\"<\", ENCODE_FOR_URI(?x), \">\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"<a%20b%2Fc%3Ad>\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-concat-first"
        Position = "nested: concat-first (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(CONCAT(ENCODE_FOR_URI(?x), \"!\") AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad!\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-concat-first"
        Position = "nested: concat-first (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (CONCAT(ENCODE_FOR_URI(?x), \"!\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad!\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-concat-last"
        Position = "nested: concat-last (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(CONCAT(\"!\", ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"!a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-concat-last"
        Position = "nested: concat-last (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (CONCAT(\"!\", ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"!a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-iri-concat"
        Position = "nested: iri-concat (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IRI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x))) AS ?r) }"
        Expect = [ "r=<http://example.org/a%20b%2Fc%3Ad>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-iri-concat"
        Position = "nested: iri-concat (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IRI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x))) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=<http://example.org/a%20b%2Fc%3Ad>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-uri-concat"
        Position = "nested: uri-concat (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(URI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x))) AS ?r) }"
        Expect = [ "r=<http://example.org/a%20b%2Fc%3Ad>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-uri-concat"
        Position = "nested: uri-concat (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (URI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x))) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=<http://example.org/a%20b%2Fc%3Ad>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-str-iri-concat"
        Position = "nested: str-iri-concat (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STR(IRI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x)))) AS ?r) }"
        Expect = [ "r=\"http://example.org/a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-str-iri-concat"
        Position = "nested: str-iri-concat (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STR(IRI(CONCAT(\"http://example.org/\", ENCODE_FOR_URI(?x)))) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"http://example.org/a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-double"
        Position = "nested: double (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"a%2520b%252Fc%253Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-double"
        Position = "nested: double (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%2520b%252Fc%253Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-of-str"
        Position = "nested: of-str (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(STR(<urn:s1>)) AS ?r) }"
        Expect = [ "r=\"urn%3As1\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-of-str"
        Position = "nested: of-str (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(STR(<urn:s1>)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"urn%3As1\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-of-concat"
        Position = "nested: of-concat (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(CONCAT(?x, \"/\", ?x)) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad%2Fa%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-of-concat"
        Position = "nested: of-concat (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(CONCAT(?x, \"/\", ?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad%2Fa%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-of-strlang"
        Position = "nested: of-strlang (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(STRLANG(\"a b\", \"en\")) AS ?r) }"
        Expect = [ "r=\"a%20b\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-of-strlang"
        Position = "nested: of-strlang (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(STRLANG(\"a b\", \"en\")) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-of-if-exists"
        Position = "nested: of-if-exists (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(IF(EXISTS { <urn:s1> s:kind ?k }, ?x, \"n\")) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-of-if-exists"
        Position = "nested: of-if-exists (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(IF(EXISTS { <urn:s1> s:kind ?k }, ?x, \"n\")) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strlen"
        Position = "nested: strlen (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strlen"
        Position = "nested: strlen (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLEN(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strlen-lang-input"
        Position = "nested: strlen-lang-input (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(\"Los Angeles\"@en)) AS ?r) }"
        Expect = [ "r=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strlen-lang-input"
        Position = "nested: strlen-lang-input (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLEN(ENCODE_FOR_URI(\"Los Angeles\"@en)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-str-of"
        Position = "nested: str-of (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STR(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-str-of"
        Position = "nested: str-of (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STR(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-ucase"
        Position = "nested: ucase (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(UCASE(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"A%20B%2FC%3AD\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-ucase"
        Position = "nested: ucase (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (UCASE(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"A%20B%2FC%3AD\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-lcase"
        Position = "nested: lcase (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(LCASE(ENCODE_FOR_URI(\"A B\")) AS ?r) }"
        Expect = [ "r=\"a%20b\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-lcase"
        Position = "nested: lcase (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (LCASE(ENCODE_FOR_URI(\"A B\")) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-substr"
        Position = "nested: substr (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(SUBSTR(ENCODE_FOR_URI(?x), 1, 3) AS ?r) }"
        Expect = [ "r=\"a%2\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-substr"
        Position = "nested: substr (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (SUBSTR(ENCODE_FOR_URI(?x), 1, 3) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%2\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strbefore"
        Position = "nested: strbefore (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRBEFORE(ENCODE_FOR_URI(?x), \"%2F\") AS ?r) }"
        Expect = [ "r=\"a%20b\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strbefore"
        Position = "nested: strbefore (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRBEFORE(ENCODE_FOR_URI(?x), \"%2F\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strafter"
        Position = "nested: strafter (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRAFTER(ENCODE_FOR_URI(?x), \"%2F\") AS ?r) }"
        Expect = [ "r=\"c%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strafter"
        Position = "nested: strafter (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRAFTER(ENCODE_FOR_URI(?x), \"%2F\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"c%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-replace"
        Position = "nested: replace (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(REPLACE(ENCODE_FOR_URI(?x), \"%\", \"_\") AS ?r) }"
        Expect = [ "r=\"a_20b_2Fc_3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-replace"
        Position = "nested: replace (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (REPLACE(ENCODE_FOR_URI(?x), \"%\", \"_\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a_20b_2Fc_3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-contains"
        Position = "nested: contains (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(CONTAINS(ENCODE_FOR_URI(?x), \"%2F\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-contains"
        Position = "nested: contains (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (CONTAINS(ENCODE_FOR_URI(?x), \"%2F\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strstarts"
        Position = "nested: strstarts (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRSTARTS(ENCODE_FOR_URI(?x), \"a%20\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strstarts"
        Position = "nested: strstarts (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRSTARTS(ENCODE_FOR_URI(?x), \"a%20\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strends"
        Position = "nested: strends (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRENDS(ENCODE_FOR_URI(?x), \"%3Ad\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strends"
        Position = "nested: strends (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRENDS(ENCODE_FOR_URI(?x), \"%3Ad\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-regex"
        Position = "nested: regex (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(REGEX(ENCODE_FOR_URI(?x), \"^a%20b\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-regex"
        Position = "nested: regex (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (REGEX(ENCODE_FOR_URI(?x), \"^a%20b\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-lang"
        Position = "nested: lang (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(LANG(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-lang"
        Position = "nested: lang (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (LANG(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-langmatches"
        Position = "nested: langmatches (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(LANGMATCHES(LANG(ENCODE_FOR_URI(?x)), \"*\") AS ?r) }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-langmatches"
        Position = "nested: langmatches (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (LANGMATCHES(LANG(ENCODE_FOR_URI(?x)), \"*\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-datatype"
        Position = "nested: datatype (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(DATATYPE(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=<http://www.w3.org/2001/XMLSchema#string>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-datatype"
        Position = "nested: datatype (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (DATATYPE(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=<http://www.w3.org/2001/XMLSchema#string>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strlang"
        Position = "nested: strlang (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLANG(ENCODE_FOR_URI(?x), \"en\") AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strlang"
        Position = "nested: strlang (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLANG(ENCODE_FOR_URI(?x), \"en\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-strdt"
        Position = "nested: strdt (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRDT(ENCODE_FOR_URI(?x), <urn:dt>) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"^^<urn:dt>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-strdt"
        Position = "nested: strdt (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRDT(ENCODE_FOR_URI(?x), <urn:dt>) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"^^<urn:dt>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-eq"
        Position = "nested: eq (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\" AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-eq"
        Position = "nested: eq (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\" AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-neq"
        Position = "nested: neq (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) != \"a%20b%2Fc%3Ad\" AS ?r) }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-neq"
        Position = "nested: neq (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(?x) != \"a%20b%2Fc%3Ad\" AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-sameterm"
        Position = "nested: sameterm (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(SAMETERM(ENCODE_FOR_URI(?x), \"a%20b%2Fc%3Ad\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-sameterm"
        Position = "nested: sameterm (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (SAMETERM(ENCODE_FOR_URI(?x), \"a%20b%2Fc%3Ad\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-isliteral"
        Position = "nested: isliteral (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(isLITERAL(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-isliteral"
        Position = "nested: isliteral (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (isLITERAL(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-isiri"
        Position = "nested: isiri (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(isIRI(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-isiri"
        Position = "nested: isiri (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (isIRI(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-in-left"
        Position = "nested: in-left (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) IN (\"zz\", \"a%20b%2Fc%3Ad\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-in-left"
        Position = "nested: in-left (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(?x) IN (\"zz\", \"a%20b%2Fc%3Ad\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-notin-left"
        Position = "nested: notin-left (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) NOT IN (\"a%20b%2Fc%3Ad\") AS ?r) }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-notin-left"
        Position = "nested: notin-left (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(?x) NOT IN (\"a%20b%2Fc%3Ad\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-in-list-member"
        Position = "nested: in-list-member (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(\"a%20b%2Fc%3Ad\" IN (\"zz\", ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-in-list-member"
        Position = "nested: in-list-member (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (\"a%20b%2Fc%3Ad\" IN (\"zz\", ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-notin-list-member"
        Position = "nested: notin-list-member (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(\"a%20b%2Fc%3Ad\" NOT IN (\"zz\", ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-notin-list-member"
        Position = "nested: notin-list-member (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (\"a%20b%2Fc%3Ad\" NOT IN (\"zz\", ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-and"
        Position = "nested: and (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(BOUND(?x) && ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\" AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-and"
        Position = "nested: and (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (BOUND(?x) && ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\" AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-or"
        Position = "nested: or (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(ENCODE_FOR_URI(?x) = \"bad\" || ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\" AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-or"
        Position = "nested: or (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (ENCODE_FOR_URI(?x) = \"bad\" || ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\" AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-not"
        Position = "nested: not (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(!(ENCODE_FOR_URI(?x) != \"a%20b%2Fc%3Ad\") AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-not"
        Position = "nested: not (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (!(ENCODE_FOR_URI(?x) != \"a%20b%2Fc%3Ad\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-md5"
        Position = "nested: md5 (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLEN(MD5(ENCODE_FOR_URI(?x))) AS ?r) }"
        Expect = [ "r=\"32\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-md5"
        Position = "nested: md5 (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLEN(MD5(ENCODE_FOR_URI(?x))) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"32\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-add"
        Position = "nested: add (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(?x)) + STRLEN(ENCODE_FOR_URI(\"a b\")) AS ?r) }"
        Expect = [ "r=\"18\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-add"
        Position = "nested: add (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLEN(ENCODE_FOR_URI(?x)) + STRLEN(ENCODE_FOR_URI(\"a b\")) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"18\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-mul"
        Position = "nested: mul (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(?x)) * 2 AS ?r) }"
        Expect = [ "r=\"26\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-mul"
        Position = "nested: mul (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLEN(ENCODE_FOR_URI(?x)) * 2 AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"26\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-neg"
        Position = "nested: neg (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(-STRLEN(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"-13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-neg"
        Position = "nested: neg (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (-STRLEN(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"-13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-lt"
        Position = "nested: lt (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(STRLEN(ENCODE_FOR_URI(?x)) < 20 AS ?r) }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-lt"
        Position = "nested: lt (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (STRLEN(ENCODE_FOR_URI(?x)) < 20 AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-cast-string"
        Position = "nested: cast-string (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(xsd:string(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-cast-string"
        Position = "nested: cast-string (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (xsd:string(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-cast-integer"
        Position = "nested: cast-integer (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(xsd:integer(STRLEN(ENCODE_FOR_URI(?x))) AS ?r) }"
        Expect = [ "r=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-cast-integer"
        Position = "nested: cast-integer (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (xsd:integer(STRLEN(ENCODE_FOR_URI(?x))) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"13\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-xpath-upper"
        Position = "nested: xpath-upper (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(<http://www.w3.org/2005/xpath-functions#upper-case>(ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"A%20B%2FC%3AD\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-xpath-upper"
        Position = "nested: xpath-upper (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (<http://www.w3.org/2005/xpath-functions#upper-case>(ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"A%20B%2FC%3AD\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-exists-in-if"
        Position = "nested: exists-in-if (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(IF(EXISTS { <urn:s1> s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") }, \"found\", \"nf\") AS ?r) }"
        Expect = [ "r=\"found\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-exists-in-if"
        Position = "nested: exists-in-if (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (IF(EXISTS { <urn:s1> s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") }, \"found\", \"nf\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"found\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-not-exists-in-coalesce"
        Position = "nested: not-exists-in-coalesce (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(COALESCE(IF(NOT EXISTS { <urn:s1> s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") }, 1, ?nope), \"fallback\") AS ?r) }"
        Expect = [ "r=\"fallback\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-not-exists-in-coalesce"
        Position = "nested: not-exists-in-coalesce (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (COALESCE(IF(NOT EXISTS { <urn:s1> s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") }, 1, ?nope), \"fallback\") AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"fallback\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-bind-xpath-in-concat"
        Position = "nested: xpath-in-concat (BIND)"
        Kind = Unordered
        Sparql = header + "SELECT ?r WHERE { <urn:s1> s:label ?x . BIND(CONCAT(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x), \"|\", ENCODE_FOR_URI(?x)) AS ?r) }"
        Expect = [ "r=\"a%20b%2Fc%3Ad|a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "n-proj-xpath-in-concat"
        Position = "nested: xpath-in-concat (projection)"
        Kind = Unordered
        Sparql = header + "SELECT (CONCAT(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x), \"|\", ENCODE_FOR_URI(?x)) AS ?r) WHERE { <urn:s1> s:label ?x }"
        Expect = [ "r=\"a%20b%2Fc%3Ad|a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "u01"
        Position = "INSERT..WHERE BIND (spike case): graph IRI from the function"
        Kind = Update
        Sparql = header + "INSERT { GRAPH ?g { ?s <urn:out> ?x } } WHERE { ?s s:label ?x . BIND(IRI(CONCAT(\"urn:g:\", ENCODE_FOR_URI(?x))) AS ?g) }"
        Expect = [ "urn:g:a%20b%2Fc%3Ad|<urn:s1>|<urn:out>|\"a b/c:d\""; "urn:g:~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z|<urn:s2>|<urn:out>|\"~b\u00E9b\u00E9?x=1&y=#z\""; "urn:g:Los%20Angeles|<urn:s3>|<urn:out>|\"Los Angeles\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "u02"
        Position = "INSERT..WHERE FILTER"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?x } WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"Los Angeles\"@en" ]
        SortPipes = false
        Control = None }
      { Id = "u03"
        Position = "INSERT..WHERE BIND value in template"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\""; "default|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u04"
        Position = "DELETE..WHERE FILTER (second command of a set)"
        Kind = Update
        Sparql = header + "INSERT DATA { <urn:s1> <urn:out> \"a b/c:d\" . <urn:s1> <urn:out> \"zz\" } ; DELETE { ?s <urn:out> ?v } WHERE { ?s <urn:out> ?v FILTER(ENCODE_FOR_URI(?v) = \"a%20b%2Fc%3Ad\") }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"zz\"" ]
        SortPipes = false
        Control = None }
      { Id = "u05"
        Position = "DELETE WHERE shorthand (no expression position)"
        Kind = Update
        Sparql = header + "INSERT DATA { <urn:s1> <urn:out> \"x y\" } ; DELETE WHERE { ?s <urn:out> ?o }"
        Expect = [  ]
        SortPipes = false
        Control = None }
      { Id = "u06"
        Position = "DELETE/INSERT WITH <g1>, BIND"
        Kind = Update
        Sparql = header + "WITH <urn:g1> DELETE { ?s s:label ?x } INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "urn:g1|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\""; "urn:g1|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = false
        Control = None }
      { Id = "u07"
        Position = "INSERT USING <g2>, BIND"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } USING <urn:g2> WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u08"
        Position = "INSERT USING NAMED <g1> + GRAPH ?g, BIND"
        Kind = Update
        Sparql = header + "INSERT { GRAPH ?g { ?s <urn:out> ?e } } USING NAMED <urn:g1> WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }"
        Expect = [ "urn:g1|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\""; "urn:g1|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = false
        Control = None }
      { Id = "u09"
        Position = "DELETE/INSERT USING <g1>, FILTER + BIND + OPTIONAL"
        Kind = Update
        Sparql = header + "INSERT DATA { <urn:s1> <urn:out> \"old\" } ; DELETE { ?s <urn:out> ?o } INSERT { ?s <urn:out> ?e } USING <urn:g1> WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") . BIND(ENCODE_FOR_URI(?x) AS ?e) OPTIONAL { ?s <urn:out> ?o } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"old\""; "default|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\"" ]
        SortPipes = false
        Control = None }
      { Id = "u10"
        Position = "OPTIONAL with FILTER+BIND inside"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:next ?n . OPTIONAL { ?n s:label ?l2 . BIND(ENCODE_FOR_URI(?l2) AS ?e) } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s2>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u11"
        Position = "OPTIONAL implicit left-join filter"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?k } WHERE { ?s s:label ?x . OPTIONAL { ?s s:kind ?k . FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"k1\"" ]
        SortPipes = false
        Control = None }
      { Id = "u12"
        Position = "UNION branches"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"a%20b%2Fc%3Ad\") . BIND(\"A\" AS ?e) } UNION { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") . BIND(ENCODE_FOR_URI(?y) AS ?e) } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"A\""; "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u13"
        Position = "MINUS with FILTER and BIND"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"left\" } WHERE { ?s s:label ?x MINUS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"left\""; "default|<urn:s2>|<urn:out>|\"left\"" ]
        SortPipes = false
        Control = None }
      { Id = "u14"
        Position = "GRAPH ?g with BIND"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { GRAPH ?g { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\""; "default|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u15"
        Position = "nested group"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { { { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } FILTER(?e = \"Los%20Angeles\") } }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u16"
        Position = "FILTER EXISTS with BIND inside"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"has-LA\" } WHERE { ?s s:label ?x FILTER EXISTS { ?s s:label ?y . BIND(ENCODE_FOR_URI(?y) AS ?z) FILTER(?z = \"Los%20Angeles\") } }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"has-LA\"" ]
        SortPipes = false
        Control = None }
      { Id = "u17"
        Position = "FILTER NOT EXISTS with FILTER inside"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"not-LA\" } WHERE { ?s s:label ?x FILTER NOT EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"not-LA\""; "default|<urn:s2>|<urn:out>|\"not-LA\"" ]
        SortPipes = false
        Control = None }
      { Id = "u18"
        Position = "EXISTS inside BIND"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?b } WHERE { ?s s:label ?x . BIND(EXISTS { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"a%20b%2Fc%3Ad\") } AS ?b) }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"true\"^^<http://www.w3.org/2001/XMLSchema#boolean>"; "default|<urn:s2>|<urn:out>|\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>"; "default|<urn:s3>|<urn:out>|\"false\"^^<http://www.w3.org/2001/XMLSchema#boolean>" ]
        SortPipes = false
        Control = None }
      { Id = "u19"
        Position = "sub-query projection"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { { SELECT ?s (ENCODE_FOR_URI(?x) AS ?e) WHERE { ?s s:label ?x } } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\""; "default|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u20"
        Position = "sub-query BIND"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { { SELECT ?s ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } } }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"a%20b%2Fc%3Ad\""; "default|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u21"
        Position = "sub-query FILTER"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"la\" } WHERE { { SELECT ?s WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) = \"Los%20Angeles\") } } }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"la\"" ]
        SortPipes = false
        Control = None }
      { Id = "u22"
        Position = "sub-query GROUP_CONCAT"
        Kind = Update
        Sparql = header + "INSERT { <urn:agg> <urn:out> ?g } WHERE { { SELECT (GROUP_CONCAT(ENCODE_FOR_URI(?x); SEPARATOR=\"|\") AS ?g) WHERE { ?s s:label ?x } } }"
        Expect = [ "default|<urn:agg>|<urn:out>|\"Los%20Angeles|a%20b%2Fc%3Ad|~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\"" ]
        SortPipes = true
        Control = None }
      { Id = "u23"
        Position = "sub-query GROUP BY + HAVING"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?c } WHERE { { SELECT ?s (COUNT(?x) AS ?c) WHERE { ?s s:label ?x } GROUP BY ?s HAVING (ENCODE_FOR_URI(SAMPLE(?x)) = \"Los%20Angeles\") } }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"1\"^^<http://www.w3.org/2001/XMLSchema#integer>" ]
        SortPipes = false
        Control = None }
      { Id = "u24"
        Position = "sub-query ORDER BY + LIMIT"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"first\" } WHERE { { SELECT ?s WHERE { ?s s:label ?x } ORDER BY DESC(ENCODE_FOR_URI(?x)) LIMIT 1 } }"
        Expect = [ "default|<urn:s2>|<urn:out>|\"first\"" ]
        SortPipes = false
        Control = None }
      { Id = "u25"
        Position = "sub-query inside EXISTS"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"ex\" } WHERE { ?s s:label ?x FILTER EXISTS { SELECT ?s WHERE { ?s s:label ?y FILTER(ENCODE_FOR_URI(?y) = \"Los%20Angeles\") } } }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"ex\"" ]
        SortPipes = false
        Control = None }
      { Id = "u26"
        Position = "VALUES + BIND"
        Kind = Update
        Sparql = header + "INSERT { <urn:v> <urn:out> ?e } WHERE { { VALUES ?x { \"a b/c:d\" \"q r\" } } BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "default|<urn:v>|<urn:out>|\"a%20b%2Fc%3Ad\""; "default|<urn:v>|<urn:out>|\"q%20r\"" ]
        SortPipes = false
        Control = None }
      { Id = "u27"
        Position = "nested functions IF/COALESCE/CONCAT/IRI"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?r ; <urn:out2> ?u } WHERE { ?s s:label ?x . BIND(IF(BOUND(?x), COALESCE(ENCODE_FOR_URI(?nope), CONCAT(\"<\", ENCODE_FOR_URI(?x), \">\")), \"none\") AS ?r) . BIND(IRI(CONCAT(\"urn:enc:\", ENCODE_FOR_URI(?x))) AS ?u) }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"<a%20b%2Fc%3Ad>\""; "default|<urn:s1>|<urn:out2>|<urn:enc:a%20b%2Fc%3Ad>"; "default|<urn:s2>|<urn:out>|\"<~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z>\""; "default|<urn:s2>|<urn:out2>|<urn:enc:~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z>"; "default|<urn:s3>|<urn:out>|\"<Los%20Angeles>\""; "default|<urn:s3>|<urn:out2>|<urn:enc:Los%20Angeles>" ]
        SortPipes = false
        Control = None }
      { Id = "u28"
        Position = "IN / NOT IN in FILTER"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> \"in\" } WHERE { ?s s:label ?x FILTER(ENCODE_FOR_URI(?x) IN (\"Los%20Angeles\", \"zz\") && ENCODE_FOR_URI(?x) NOT IN (\"nope\")) }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"in\"" ]
        SortPipes = false
        Control = None }
      { Id = "u29"
        Position = "xpath form: BIND and FILTER"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:label ?x . BIND(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) AS ?e) FILTER(<http://www.w3.org/2005/xpath-functions#encode-for-uri>(?x) = \"Los%20Angeles\") }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u30"
        Position = "property path + BIND"
        Kind = Update
        Sparql = header + "INSERT { ?o <urn:out> ?e } WHERE { <urn:s1> s:next+ ?o . ?o s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "default|<urn:s2>|<urn:out>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u31"
        Position = "two commands, second reads the first's output"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?x } WHERE { ?s s:label ?x } ; INSERT { ?s <urn:out2> ?e } WHERE { ?s <urn:out> ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) }"
        Expect = [ "default|<urn:s1>|<urn:out>|\"a b/c:d\""; "default|<urn:s2>|<urn:out>|\"~b\u00E9b\u00E9?x=1&y=#z\""; "default|<urn:s3>|<urn:out>|\"Los Angeles\"@en"; "default|<urn:s1>|<urn:out2>|\"a%20b%2Fc%3Ad\""; "default|<urn:s2>|<urn:out2>|\"~b%C3%A9b%C3%A9%3Fx%3D1%26y%3D%23z\""; "default|<urn:s3>|<urn:out2>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None }
      { Id = "u32"
        Position = "error in BIND: unbound template variable inserts nothing"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { ?s s:next ?n . BIND(ENCODE_FOR_URI(?n) AS ?e) }"
        Expect = [  ]
        SortPipes = false
        Control = None }
      { Id = "u33"
        Position = "FILTER on graph name via STR"
        Kind = Update
        Sparql = header + "INSERT DATA { GRAPH <urn:g:one/x> { <urn:s1> <urn:out> \"v\" } } ; DELETE { GRAPH ?g { ?s <urn:out> ?v } } WHERE { GRAPH ?g { ?s <urn:out> ?v } FILTER(ENCODE_FOR_URI(STR(?g)) = \"urn%3Ag%3Aone%2Fx\") }"
        Expect = [  ]
        SortPipes = false
        Control = None }
      { Id = "u34"
        Position = "sub-query with BIND, ORDER BY, LIMIT"
        Kind = Update
        Sparql = header + "INSERT { ?s <urn:out> ?e } WHERE { { SELECT ?s ?e WHERE { ?s s:label ?x . BIND(ENCODE_FOR_URI(?x) AS ?e) } ORDER BY ?e LIMIT 1 } }"
        Expect = [ "default|<urn:s3>|<urn:out>|\"Los%20Angeles\"" ]
        SortPipes = false
        Control = None } ]
