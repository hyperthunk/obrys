// SPDX-License-Identifier: MPL-2.0
using Microsoft.FSharp.Collections;
using Obrys.Eligibility;
using VDS.RDF;
using ETerm = Obrys.Eligibility.Term;

/// <summary>
/// The condition the evaluations decide, and the oracle that says what each decision must be without reading the dataset. A hierarchical condition with one required concept and no exclusion, constrained by a contract whose bound scheme is the model's scheme. A candidate is permitted where the required concept is it or above it by skos:broader, and denied otherwise.
/// The authoring edit moves one concept, with a single parent, between a parent under the required concept (even versions) and one outside it (odd versions), so the decisions for its subtree change with each edit.
/// </summary>
sealed class Eligible
{
    public const string Elg = "https://www.nebularis.org/neuro-semantic/lattice/eligibility#";
    public const string Voc = "https://www.nebularis.org/neuro-semantic/lattice/vocabulary#";
    public static readonly ETerm CandidateConcept = ETerm.NewIri(Elg + "candidateConcept");
    public static readonly DateTimeOffset At = new(2026, 3, 1, 0, 0, 0, TimeSpan.Zero);

    public readonly string ConditionIri, ContractIri, SchemeIri;
    public readonly ETerm Condition;
    public readonly ResolutionContext Context = new(At, SetModule.Empty<ETerm>());
    public readonly int Required, Moved, InsideParent, OutsideParent;
    readonly bool[][] _permitted;

    Eligible(string condition, string contract, string scheme, int required, int moved, int inside, int outside, bool[][] permitted)
    {
        ConditionIri = condition; ContractIri = contract; SchemeIri = scheme;
        Condition = ETerm.NewIri(condition);
        Required = required; Moved = moved; InsideParent = inside; OutsideParent = outside;
        _permitted = permitted;
    }

    public int ParentIn(long version) => version % 2 == 0 ? InsideParent : OutsideParent;

    /// <summary>Whether the oracle permits a concept at a version of the vocabulary.</summary>
    public bool Permitted(long version, int concept) => _permitted[version % 2 == 0 ? 0 : 1][concept];

    public IEnumerable<Triple> ConditionTriples()
    {
        INode U(string iri) => new UriNode(new Uri(iri));
        yield return new Triple(U(ConditionIri), U(Elg + "matchStrategy"), U(Elg + "HierarchicalMatch"));
        yield return new Triple(U(ConditionIri), U(Elg + "constrainedByContract"), U(ContractIri));
        yield return new Triple(U(ConditionIri), U(Elg + "requiredConcept"), U(Model.Ex + "concept/" + Required));
        yield return new Triple(U(ContractIri), U(Voc + "boundScheme"), U(SchemeIri));
    }

    static bool[] Under(int[][] parents, int required)
    {
        var n = parents.Length;
        var kids = new List<int>[n];
        for (var c = 0; c < n; c++) kids[c] = [];
        for (var c = 0; c < n; c++) foreach (var p in parents[c]) kids[p].Add(c);
        var seen = new bool[n];
        var q = new Queue<int>();
        seen[required] = true; q.Enqueue(required);
        while (q.Count > 0) foreach (var k in kids[q.Dequeue()]) if (!seen[k]) { seen[k] = true; q.Enqueue(k); }
        return seen;
    }

    public static Eligible ForModel(Model m)
    {
        var required = m.LevelStart[2];
        var original = Under(m.Parents, required);
        // the first concept of level 5 with one parent, under the required concept, and the first concept of level 4 outside it
        var moved = Enumerable.Range(m.LevelStart[5], Model.LevelSizes[5]).First(c => m.Parents[c].Length == 1 && original[c]);
        var inside = m.Parents[moved][0];
        var outside = Enumerable.Range(m.LevelStart[4], Model.LevelSizes[4]).First(c => !original[c]);
        var states = new bool[2][];
        foreach (var (state, parent) in new[] { (0, inside), (1, outside) })
        {
            var parents = (int[][])m.Parents.Clone();
            parents[moved] = [parent];
            states[state] = Under(parents, required);
        }
        return new Eligible(Model.Ex + "condition/1", Model.Ex + "contract/1", Model.Ex + "scheme/1", required, moved, inside, outside, states);
    }

    /// <summary>A scheme of members only, for the plan step. Member k is under member (k - 1) / 6, a tree six wide. Member 1 is required.</summary>
    public static Eligible ForScheme(int members, string scheme)
    {
        var parents = new int[members][];
        parents[0] = [];
        for (var k = 1; k < members; k++) parents[k] = [(k - 1) / 6];
        var under = Under(parents, 1);
        return new Eligible(Model.Ex + "condition/scheme", Model.Ex + "contract/scheme", scheme, 1, 0, 0, 0, [under, under]);
    }

    public static bool IsPermitted(Decision d) => d.IsPermitted;
    public static bool IsDenied(Decision d) => d.IsDenied;

    public static string Describe(Decision d) => d.IsPermitted ? "Permitted" : d.IsDenied ? "Denied" : "Undetermined";
}
