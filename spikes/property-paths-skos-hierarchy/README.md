<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: SPARQL 1.1 property paths over a SKOS hierarchy on dotNetRDF

**Run:** 2026-12-05, dotNetRdf.Core 3.5.2 (Leviathan, in memory), .NET SDK 10.0.404, Linux. Written by an agent.
**For:** [OB-KDR-006](../../docs/architecture/decisions/OB-KDR-006-dotnetrdf.md), whose decision 7 has us read the engine's departures from SPARQL 1.1 before a compiled query runs on it.

## Question

Does the Leviathan engine in `dotNetRdf.Core` 3.5.2 evaluate the SPARQL 1.1 property paths we need to walk a SKOS hierarchy as the specification says, in every position a path can take, and where it does not, what is the smallest query that shows it and what rewrite avoids it.

## Method

| File | Holds |
|---|---|
| `Data.cs` | the invented data, as lists. Concepts such as `ex:Technology`, `ex:Database` and `ex:RelationalDatabase`, 50 assets, and three datasets built from them |
| `Oracle.cs` | the expected relation of each path form, as hand-written closure tables checked against a breadth-first walk of the edge lists in a self test |
| `Cases.cs` | the matrix of path forms by position, and the hand-written cases with their own expected rows |
| `Engine.cs` | parsing, running with a time limit, the four modes, the read-back of printed queries |
| `Repro.cs` | the minimal reproduction of each defect, with the rewrites tried |
| `Size.cs` | the generated tree of about 2,000 concepts and 5,000 assets |
| `Program.cs` | the harness and the report. It also writes `results.txt`, which git ignores |

```bash
dotnet run --project spikes/property-paths-skos-hierarchy
```

The data holds a chain of 6 `skos:broader` edges, a tree, a diamond, a cycle with a node feeding into it, a self-loop, a concept with no broader, a sub-property of `skos:broader` used in data, a `skos:broadMatch` and a `skos:exactMatch` from a deployment concept to a shipped one, and 50 assets. Assets 1 to 41 are typed by concepts at different depths, assets 40 and 41 by a concept joined to nothing and assets 42 to 50 by none. There are three datasets. `FLAT` holds everything in the default graph. `SPLIT` holds the scheme in `<urn:g:scheme>`, the assets in `<urn:g:assets>` and one decoy `skos:broader` triple in the default graph. `SPLITU` is `SPLIT` with the dataset's union default graph switched on.

The specification text we read is [section 9.3](https://www.w3.org/TR/sparql11-query/#alternatives), [section 9.4](https://www.w3.org/TR/sparql11-query/#path-arbitrary-length) and [section 18.4](https://www.w3.org/TR/sparql11-query/#sparqlPropertyPaths), whose points the cases rely on are these.

- `*` and `+` return distinct nodes (ALP), and `?` is a set. `/` is a join and `|` a union, so both keep duplicates.
- With a constant at one end, the zero-length match of `*` and `?` is that term itself, whether or not the graph holds it. With both ends variables, the zero-length pairs are over `nodes(G)`, the subjects and objects of the active graph.
- `VALUES` is joined with the pattern. A term in a `VALUES` row that is not in `nodes(G)` therefore has no partner among the zero-length pairs of a pattern with both ends variables.
- `+` from a node includes the node itself when a path of one step or more leads back to it.

The path forms, each in 12 positions on `FLAT`.

| Id | Path | Id | Path |
|---|---|---|---|
| F1 | `skos:broader*` | F7 | `(skos:broader\|skos:broadMatch\|skos:exactMatch)*` |
| F2 | `skos:broader+` | F8 | `^skos:broader*`, all descendants |
| F3 | `skos:broader?` | F9 | `!(rdf:type)` |
| F4 | `^skos:narrower` | F10 | `ex:type/skos:broader*`, an asset to an ancestor |
| F5 | `(skos:broader\|^skos:narrower)*` | F11 | `(skos:broader\|^skos:narrower)`, one step, for duplicates |
| F6 | `skos:broader/skos:broader` | | |

The positions are both ends variables (`vv`), the start bound by `VALUES`, a constant start (12 constants and `ex:Nowhere`, which appears nowhere in the data), a constant end (7 constants and `ex:Nowhere`), both ends constants as `SELECT *` (10 pairs) and as `SELECT (COUNT(*) ...)`, as `ASK`, the same with `ex:Nowhere` (`zero`), the start or the end bound by an earlier or a later triple pattern (`join`), and `INSERT ... WHERE` run through `LeviathanUpdateProcessor` (`update`, with both ends variables and with a constant at either end). Each case has an expected result set derived from the hand-written tables by selection and join alone. The engine is never asked for an expected value. Further cases inside `FILTER EXISTS`, `FILTER NOT EXISTS`, `OPTIONAL`, `MINUS`, a sub-query, `GRAPH ?g`, `GRAPH <iri>`, `FROM`, `FROM NAMED`, `BIND` before and after a path, aggregates, `GROUP BY`, `HAVING`, `ORDER BY`, `LIMIT`, the diamond, the cycle and the self-loop, the chain, the sub-property, the match links and a three-valued classification of the 50 assets are written one by one with their own expected rows.

Every case runs in four modes, all on a `LeviathanQueryProcessor` or `LeviathanUpdateProcessor` given the parsed object. `default` is the parser and the processor as they come. `no-query-opt` sets the parser's `QueryOptimisation` to false, `no-algebra-opt` sets the processor's `AlgebraOptimisation` to false and `both-off` does both. The verdict of a case is its `default` result. The other three are compared with it. Each case also runs once more from the text of `ToString()` of its parsed object, to see whether the printed text reads back to the same result. A case that does not return in 4 seconds is a FAIL, and the harness shows that it does this with a function that sleeps. No case timed out.

## Result

886 cases, 770 in the matrix and 116 written by hand. The `default` mode passes 752 and fails 134. `no-query-opt` passes 756, `no-algebra-opt` 753 and `both-off` 759. 13 cases give a different result in another mode and 6 print to a text that reads back to another result. A self test first checks the hand-written tables against a walk of the edge lists, the triple counts of the three datasets, and the time limit.

Every one of the 134 failures is explained by one of the defects D1 to D6 below, which we checked by reading each diff and not only by counting. The hang guard was never needed, and the cycle and the self-loop terminate in every case.

### Path forms by position, `default` mode

Each cell is the number of cases that pass out of the number run. `count` is `SELECT (COUNT(*) AS ?n)` over a pattern with both ends constants and fails on defect D4, which is not about paths. `zero` holds the cases with `ex:Nowhere`.

| form | path | vv | values | s-const | o-const | both | count | ask | zero | join-s-early | join-s-late | join-e-early | join-e-late | update | all |
|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|---|
| F1 | `skos:broader*` | PASS 1/1 | FAIL 0/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | FAIL 2/10 | PASS 10/10 | FAIL 9/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | FAIL 60/70 |
| F2 | `skos:broader+` | FAIL 0/1 | FAIL 0/1 | FAIL 11/12 | FAIL 6/7 | PASS 10/10 | FAIL 4/10 | FAIL 8/10 | PASS 10/10 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | FAIL 3/5 | FAIL 52/70 |
| F3 | `skos:broader?` | PASS 1/1 | FAIL 0/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | FAIL 5/10 | PASS 10/10 | FAIL 9/10 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | PASS 5/5 | FAIL 59/70 |
| F4 | `^skos:narrower` | PASS 1/1 | PASS 1/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | PASS 10/10 | PASS 10/10 | PASS 10/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | PASS 70/70 |
| F5 | `(skos:broader\|^skos:narrower)*` | PASS 1/1 | FAIL 0/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | FAIL 2/10 | PASS 10/10 | FAIL 9/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | FAIL 60/70 |
| F6 | `skos:broader/skos:broader` | PASS 1/1 | PASS 1/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | PASS 10/10 | PASS 10/10 | PASS 10/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | PASS 70/70 |
| F7 | `(skos:broader\|skos:broadMatch\|skos:exactMatch)*` | PASS 1/1 | FAIL 0/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | FAIL 2/10 | PASS 10/10 | FAIL 9/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | FAIL 60/70 |
| F8 | `^skos:broader*` | PASS 1/1 | FAIL 0/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | FAIL 4/10 | PASS 10/10 | FAIL 9/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | FAIL 62/70 |
| F9 | `!(rdf:type)` | PASS 1/1 | PASS 1/1 | FAIL 0/12 | FAIL 0/7 | PASS 10/10 | FAIL 8/10 | FAIL 2/10 | FAIL 4/10 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | FAIL 1/5 | FAIL 27/70 |
| F10 | `ex:type/skos:broader*` | PASS 1/1 | PASS 1/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | PASS 10/10 | PASS 10/10 | PASS 10/10 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 1/1 | PASS 5/5 | PASS 70/70 |
| F11 | `(skos:broader\|^skos:narrower)` | PASS 1/1 | PASS 1/1 | PASS 12/12 | PASS 7/7 | PASS 10/10 | FAIL 8/10 | PASS 10/10 | PASS 10/10 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | FAIL 0/1 | PASS 5/5 | FAIL 64/70 |

The `zero` column of F1, F3, F5, F7 and F8 fails 1 of 10 for one case, `count/Nowhere-Nowhere`. The pattern holds by the zero-length match of `ex:Nowhere` with itself, which is one solution with nothing bound, and the engine counts it as 0 (D4). F9 fails 6 of 10 in `zero`, the constant-start and constant-end cases with `ex:Nowhere`, two ASKs and two updates, all of the shape of D2.

The `count` column passes for F4, F6 and F10 for two different reasons. For F4 no pair of the ten holds, since the only `skos:narrower` edges are `Technology` to `Database` and `DiaTop` to `DiaLeft`, so every expected count is 0 and D4 is not exercised. For F6 and F10 some pairs hold (`Self-Self` and `DiaBottom-DiaTop` for F6, `a09-Technology` for F10) and the count is still right. The cause is not shown by the output. We suppose that a sequence leaves a variable of the engine's own bound, so the solution is not empty, which `empty/count-seq-diamond` is consistent with, and we did not read the engine's algebra for it.

| Reading | Forms |
|---|---|
| pass in every position | F4, F6, F10 |
| pass but for `count` (D4) and `VALUES` (D3) | F1, F5, F7, F8 |
| fail with a cause of their own | F2 (D1), F3 and F11 (D5), F9 (D2 and the join form of it) |

The other cases, by group.

| group | cases | PASS | FAIL |
|---|---|---|---|
| empty-solution | 11 | 7 | 4 |
| inside | 11 | 9 | 2 |
| bind | 5 | 5 | 0 |
| aggregate | 15 | 14 | 1 |
| duplicates | 11 | 11 | 0 |
| cycle | 15 | 10 | 5 |
| chain | 12 | 6 | 6 |
| subproperty | 8 | 8 | 0 |
| match-links | 6 | 6 | 0 |
| graph | 18 | 18 | 0 |
| three-valued | 4 | 4 | 0 |

The failures in these groups are `COUNT(*)` with no variable in the pattern (empty-solution, D4), `?c skos:broader+ ?c` and `ex:CycA skos:broader+ ?o` (inside, aggregate, cycle, D1), `VALUES` with a term outside the graph under `OPTIONAL` (inside, D3), and the sequences of three steps ending in `?` or `*` with a bound end (chain, D6). The duplicates group passes in full, so `*` and `+` give no duplicates on the diamond, `/` and `|` keep them, and `(skos:broader|skos:broader)+` gives none. The graph group passes in full, so `GRAPH ?g` and `GRAPH <iri>` count the nodes of that graph alone for zero-length, `FROM` and `FROM NAMED` are honoured, and the union default graph is searched across graphs. The three-valued group passes in full in `default` mode with `FILTER EXISTS` or `NOT EXISTS`, `OPTIONAL` with `BIND(IF(...))`, `MINUS`, and `UNION` giving 20 matching, 19 not matching and 11 undetermined assets (D8 shows the mode where two of them fail).

## Defects

Each is run by `Repro.cs` on a few triples, in all four modes. A query named R below is a rewrite we tried, and it passes unless stated.

### D1. `+` does not return the start node when a cycle or a self-loop leads back to it

Section 18.4 gives `ex:a skos:broader+ ?o` the nodes of ALP from each node one step away, so `ex:a` is in the result when `ex:a` broader `ex:b` broader `ex:a`. Affects F2 in every position and anything that uses `+` as a cycle test.

```
ex:a skos:broader ex:b . ex:b skos:broader ex:a . ex:s skos:broader ex:s .
SELECT ?o WHERE { ex:a skos:broader+ ?o }            expected ex:a, ex:b       engine ex:b
SELECT ?o WHERE { ex:s skos:broader+ ?o }            expected ex:s             engine no row
ASK { ex:s skos:broader+ ex:s }                      expected true             engine false
SELECT ?s WHERE { ?s skos:broader+ ?s }              expected ex:a, ex:b, ex:s engine ex:s
SELECT ?o WHERE { ex:a (skos:broader/skos:broader)+ ?o }  expected ex:a        engine no row
```

Rewrite. `SELECT DISTINCT ?o WHERE { ex:a skos:broader/skos:broader* ?o }`, one step and then `*`, gave the expected rows in all four queries and in the ASK. The DISTINCT is needed because `/` keeps duplicates. `*` itself is correct, so a plain `*` is the choice where the start node may be in the answer.

### D2. a negated property set ignores a constant at either end

Section 18.4 evaluates `!(p)` over the triples that match the terms or variables as written. A constant start or end restricts them. The engine returns the objects of every triple whose predicate is not in the set.

```
ex:a ex:p ex:b . ex:c ex:p ex:d . ex:a ex:q ex:e . ex:z ex:r ex:a . ex:z2 ex:r ex:a .
SELECT ?o WHERE { ex:a !(ex:q) ?o }      expected ex:b        engine ex:b, ex:d, ex:a, ex:a
SELECT ?s WHERE { ?s !(ex:q) ex:d }      expected ex:c        engine ex:a, ex:c, ex:z, ex:z2
ASK { ex:a !(ex:q) ex:d }                expected false       engine true
```

The same form multiplies the rows when it follows a pattern that binds its start. `?x ex:r ?s . ?s !(ex:q) ?o` (D2.5) gives each of two rows twice with the parser's optimisation off (`no-query-opt` and `both-off`) and the right rows in `default` and `no-algebra-opt`. That does not make `default` safe. In the matrix F9 fails in every join position in `default`, for example 223 rows where 79 are right for `join-start-early`, and D2.5 passes there only because of the names of its variables. On the same data, outside the spike, `?a ex:r ?s . ?s !(ex:q) ?o` and `?x ex:r ?s . ?s !(ex:q) ?y` give each row twice in `default`, and `?x ex:r ?t . ?t !(ex:q) ?o` does not. We did not find why the names matter. The D2.5 text should be read as a reproduction of the optimisation-off case alone.

Rewrites that pass. Filter after the path, `?s !(ex:q) ?o . FILTER(?s = ex:a)`. `VALUES ?s { ex:a } ?s !(ex:q) ?o`. A variable predicate, `ex:a ?p ?o . FILTER(?p != ex:q)`.

### D3. a `VALUES` term that is not in the graph gets a zero-length row

Section 18.4 gives the pairs of `?s p* ?o` over `nodes(G)`, and `VALUES` is joined with that, so a term outside the graph has no row. The engine substitutes the term, as it does for a constant, where the specification does match the term with itself. We hold the specification's reading as the stricter one and the engine's as a choice an implementation may make, so this is a departure to know about more than a fault.

```
ex:a ex:p ex:b .
SELECT ?s ?o WHERE { VALUES ?s { ex:z } ?s ex:p* ?o }    expected no row   engine ex:z, ex:z
SELECT ?s ?o WHERE { VALUES ?s { ex:z } ?s ex:p? ?o }    expected no row   engine ex:z, ex:z
SELECT ?o WHERE { ex:z ex:p* ?o }                          expected ex:z     engine ex:z   (passes)
```

Rewrites that pass. The path in a sub-select joined with the table, `{ SELECT ?s ?o WHERE { ?s ex:p* ?o } } VALUES ?s { ex:z }`, or a filter after the path, `?s ex:p* ?o . FILTER(?s IN (ex:z))`. It affects F1, F3, F5, F7 and F8, and the same engine behaviour shows under `OPTIONAL` with the start bound by `VALUES`.

### D4. `COUNT(*)` counts no solution whose variables are all unbound

A pattern with both ends constants has one solution with no binding when it holds. Section 18.5 counts it as 1. The engine counts 0. A plain triple pattern shows it, so it is not about paths, and it is why the `count` column fails. `SELECT *` and `ASK` give the right answer.

```
ex:a ex:p ex:b .
SELECT (COUNT(*) AS ?n) WHERE { ex:a ex:p ex:b }    expected 1   engine 0
SELECT (COUNT(*) AS ?n) WHERE { ex:a ex:p+ ex:b }   expected 1   engine 0
```

Rewrites that pass. A variable in the group, `ex:a ex:p+ ex:b . VALUES ?one { 1 }`. Or `SELECT *`, which gives one row with no binding, or `ASK`.

### D5. `?` and `|` give the wrong number of rows when the start is bound by an earlier pattern

`?` is a set and `|` is a union, so a join does not change the number of rows a node gives. The engine returns the self-loop of `?` four times and the pair found by both branches of `|` four times.

```
ex:a ex:type ex:s . ex:s skos:broader ex:s . ex:b ex:type ex:d . ex:d skos:broader ex:t . ex:t skos:narrower ex:d .
SELECT ?a ?x WHERE { ?a ex:type ?t . ?t skos:broader? ?x }
    expected (a,s) (b,d) (b,t)            engine (a,s) four times, (b,d) (b,t)
SELECT ?a ?x WHERE { ?a ex:type ?t . ?t (skos:broader|^skos:narrower) ?x }
    expected (a,s) (b,t) (b,t)            engine (a,s) (b,t) four times
```

Rewrites that pass. The path in a sub-select that is joined with the typing pattern, `{ SELECT ?t ?x WHERE { ?t skos:broader? ?x } } ?a ex:type ?t`. An explicit union for `|`, `{ ?t skos:broader ?x } UNION { ?x skos:narrower ?t }`. With the parser's optimisation off the late form `?t skos:broader? ?x . ?a ex:type ?t` is right, and the default mode reorders it into the wrong one.

### D6. a sequence of three steps or more that ends in `?` or `*` matches nodes it should not, and more than once, when the end is bound

This is TSD-90, with two further facts. The rows come back several times, and the same happens with `*` and with a `FILTER` in place of `VALUES`. With the filter it needs the algebra optimiser, which moves the filter into the pattern. `FILTER NOT EXISTS` over the same path stays wrong.

```
ex:n0 skos:broader ex:n1 . ex:n1 skos:broader ex:n2 . ex:n2 skos:broader ex:n3 . ex:n3 skos:broader ex:n4 .
SELECT ?o WHERE { VALUES ?o { ex:n1 } ex:n0 skos:broader/skos:broader/skos:broader? ?o }   expected no row   engine ex:n1 four times
SELECT ?o WHERE { VALUES ?o { ex:n3 } ex:n0 skos:broader/skos:broader/skos:broader? ?o }   expected ex:n3 once  engine ex:n3 six times
SELECT ?o WHERE { VALUES ?o { ex:n1 } ex:n0 skos:broader/skos:broader/skos:broader* ?o }   expected no row   engine ex:n1 twice
SELECT ?o WHERE { VALUES ?o { ex:n4 } ex:n0 skos:broader/skos:broader/skos:broader* ?o }   expected ex:n4 once  engine ex:n4 three times
SELECT ?s WHERE { VALUES ?s { ex:n1 ex:n2 } FILTER NOT EXISTS { ex:n0 skos:broader/skos:broader/skos:broader? ?s } }   expected ex:n1   engine no row
```

Rewrites that pass. The path in a sub-select joined with `VALUES`, `{ SELECT ?o WHERE { ex:n0 skos:broader/skos:broader/skos:broader? ?o } } VALUES ?o { ex:n1 }`. Splitting at the star, `ex:n0 skos:broader/skos:broader ?m . ?m skos:broader* ?o . VALUES ?o { ex:n4 }`, which passes for `*` and not for `?` (D6.6). `MINUS` in place of `FILTER NOT EXISTS`.

### D7. a sub-select that holds a path multiplies its rows when the algebra optimiser is off

Only `no-algebra-opt` and `both-off` show it, and only for a path in the sub-select that is joined with a pattern written before it. A plain triple pattern in the sub-select is not affected. On the 50-asset data, assets under `ex:Database` gave 78 rows where 20 are right.

```
ex:x1 ex:type ex:c . ex:x2 ex:type ex:c . ex:y ex:type ex:o . ex:c skos:broader ex:top . ex:o skos:broader ex:other .
SELECT ?a WHERE { ?a ex:type ?t . { SELECT ?t WHERE { ?t skos:broader* ex:c } } }   expected x1, x2   engine x1, x2, x1, x2
```

Rewrites that pass. The sub-select first, `FILTER EXISTS`, or no sub-select at all, `?a ex:type ?t . ?t skos:broader* ex:c`.

### D8. a `BIND` of `IF` over `BOUND` after an `OPTIONAL` stays unbound when the parser's optimisation is off

Not about paths, and it affects the three-valued classification, which passes in `default` and fails in `no-query-opt` for the `BIND(IF(...))` forms. `both-off` passes, so the algebra optimiser is part of it. We have not checked whether it is the effect TSD-100 describes.

```
ex:x a ex:Asset . ex:x ex:type ex:c . ex:y a ex:Asset .
SELECT ?a ?c WHERE { ?a a ex:Asset . OPTIONAL { ?a ex:type ?t } BIND(IF(BOUND(?t), "typed", "untyped") AS ?c) }
   expected (x,"typed") (y,"untyped")     no-query-opt gives (x) (y) with ?c unbound
```

The `UNION` form with `FILTER EXISTS` and `FILTER NOT EXISTS` avoids it, and passes in all four modes. A group of its own around the `OPTIONAL` does not avoid it.

### D9. the engine's printed text of a grouped path reads back as another path

`ToString()` loses the parentheses of a group, the inverse of a negated set, and prints `**` for a star on a star, which the parser then refuses. `SparqlFormatter.Format` keeps the groups and still loses the inverse of a negated set. Both are the printers TSD-103 reports on for other faults. A project that rewrites a query by printing it must not do so for a path of these forms, and the safe route is the one that edits the original text.

| Path as written | `ToString()` | Result of the read-back |
|---|---|---|
| `(skos:broader/skos:broader)*` | `skos:broader / skos:broader*` | other rows |
| `(skos:broader/skos:broader)+` | `skos:broader / skos:broader+` | other rows |
| `^(skos:broader/skos:broader)` | `^ skos:broader / skos:broader` | other rows |
| `(skos:broader*)*` | `skos:broader**` | parse refused |
| `!(skos:broader\|^ex:r)` | `!(skos:broader \| ex:r)` | other rows |

The other forms of the matrix, `*`, `+`, `?`, `^`, `/`, `|` between steps, a group of alternatives under `*`, `!(p)` and a sequence of two paths survive both printers, with the same rows after the read-back and the same text when printed twice.

### N1. one unbound row for `+` with a constant end, which these cases did not see

The graph API spike found that `+` with a constant end, or `^p+` with a constant start, returns one row with the variable unbound when nothing matches, and that `FILTER EXISTS` and `FILTER NOT EXISTS` over it are wrong ([graph-api-versus-sparql](../graph-api-versus-sparql/README.md)). It reproduces on a small graph outside this spike (`ex:a ex:p ex:b . ex:b ex:p ex:c`, with `?o ex:p+ ex:a`, `?o ex:p+ ex:z` and `ex:a ^ex:p+ ?o` each giving one row with nothing bound). This spike's cases missed it. The harness compares each result by a key of its rows joined with ` | ` (`Outcome.Key`), and one row with nothing bound prints as an empty string, which is the key of no row at all. A case that expects no row therefore passes when the engine gives one unbound row, and we did not check on the spike's own data whether the F2 constant-end cases receive one. The same blindness means that the `both` cases cannot tell no solution from one solution with nothing bound. A comparison by the number of rows as well as the key would have found N1. We did not re-run the matrix with that change.

## Differences between modes

The 13 cases that differ are these.

| Cases | Differ because |
|---|---|
| F3, F9 and F11 join cases with the path written before the typing pattern (6 cases, `join-start-late` and `join-end-late`) | the parser's optimiser puts the late form into the early order, where D2 or D5 shows. With `no-query-opt` the late form is right |
| F2 join cases written late (2 cases) | D1, which shows in one row more or fewer between modes |
| `in/subquery-star` | D7 |
| `chain/three-then-optional-filter` and `chain/three-then-star-filter` | D6, from the algebra optimiser moving the filter |
| `three/if-exists`, `three/optional-bound` | D8 |

Three cases pass in `default` and fail in another mode (`in/subquery-star`, `three/if-exists` and `three/optional-bound`), and eight fail in `default` and pass in another.

## Timings

An observation only, never a pass condition. Milliseconds for one run after one warm-up, the median of 5, in `default` and `both-off` as `default / both-off`, on a generated tree. The tree has 2,000 concepts to depth 8 and 5,000 assets, chosen by a seeded random number generator. Each count was checked against a count made without the engine, and all 34 checks pass. The query with both ends variables (`?t skos:broader+ ?anc`, 12,537 pairs) took 158 ms in `default` and 178 ms in `both-off`.

| target | concepts under it | assets under it | `?a ex:type/skos:broader* K` | `K ^skos:broader*/^ex:type ?a` | `?a ex:type ?t . ?t skos:broader* K` | `?t skos:broader* K . ?a ex:type ?t` |
|---|---|---|---|---|---|---|
| root (K0) | 2000 | 5000 | 54 / 49 | 33 / 36 | 34 / 56 | 18 / 14 |
| largest child of root (K1) | 1548 | 3845 | 45 / 35 | 22 / 31 | 11 / 48 | 13 / 12 |
| largest at depth 4 (K4) | 187 | 473 | 24 / 26 | 4 / 4 | 2 / 21 | 1 / 1 |
| leaf at depth 8 (K8) | 1 | 0 | 16 / 16 | 0 / 0 | 0 / 15 | 0 / 0 |

The constant at the object end costs about 16 to 54 ms whatever the subtree, which suggests it visits every typed concept. The constant at the subject end follows the size of the subtree, and 0 ms for a leaf. Nothing here is near a problem for a hierarchy of this size.

## What we could not test

- Any engine other than Leviathan on dotNetRDF, and any comparison with another store. TSD-90 has such a comparison for one of these defects.
- `SERVICE`, inference and entailment (the sub-property case is without), `CONSTRUCT` and `DESCRIBE` with a path, `DELETE ... INSERT` with `USING`, and `GRAPH` with the graph variable bound by an earlier pattern.
- Blank nodes and literals as nodes of the graph, and a path with a datatype or a language tag on a literal end.
- A graph of a size where the path forms differ in cost, and concurrent use of one dataset.
- The option to evaluate with PLINQ, the other algebra optimisers one at a time, and the effect of an index on a store that is not in memory.
- The specification's own wording in sections 9.3, 9.4 and 18.4 is our reading. The expected rows follow it, and D3 is where a reasonable reading differs from the engine's.

## The pass line

The run passes its checks when it prints all of these.

- `self test passed`, with the three dataset counts and the timeout guard.
- `mode default PASS 752 of 886`, with the 134 failures all within D1 to D6 as listed above, and no line reporting a timeout.
- the path forms table with F4, F6 and F10 passing in every position.
- in the reproductions, each defect query FAIL and each rewrite marked R PASS. D6.6 and D6.7 are marked as staying wrong, and the controls D2.4 and D3.3 PASS.
- `size checks: 34 PASS, 0 FAIL`.
- `DONE` as the last line.

Run again from the repository root on 2026-12-05 with those totals. The spike is not maintained. Once the maintainer decides what Obrys does about D1 to D6, the cases that matter can move to `tests/Obrys.Store.Tests` as the extension function spike's did.
