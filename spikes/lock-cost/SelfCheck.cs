// SPDX-License-Identifier: MPL-2.0
using Microsoft.FSharp.Collections;
using Obrys.Eligibility;
using VDS.RDF;

/// <summary>The checks run before any measurement, and the seeded faults that show the run's checks can fail.</summary>
static class SelfCheck
{
    const long Seed = 20261206;

    public static bool Run(Action<string> say, bool quiet = false)
    {
        var failed = 0;
        void C(string n, bool ok) { if (!quiet || !ok) say($"  {(ok ? "pass" : "FAIL")}  {n}"); if (!ok) failed++; }
        if (!quiet) say("self checks");
        Histogram.SelfCheck(C);
        Sizing.SelfCheck(C);

        var m = new Model(Seed, 50_000);
        var w = World.Load(m);
        C("the dataset holds the model, the condition and the control graph", w.TotalTriples() == m.Total + 4 + (Model.AssetGraphs + 1) + 1);
        C("the generator is a pure function of the seed", new Model(Seed, 50_000).Quads().Take(2000).SequenceEqual(m.Quads().Take(2000)));
        C("the edited concept's decision differs between the two versions", w.Elig.Permitted(0, w.Elig.Moved) != w.Elig.Permitted(1, w.Elig.Moved));

        bool Agrees(Plan plan, long version, out int wrong)
        {
            wrong = 0;
            for (var c = 0; c < m.Concepts; c++)
            {
                var term = Obrys.Eligibility.Term.NewIri(Model.Ex + "concept/" + c);
                var d = Evaluation.decide(plan, ListModule.OfSeq(new[] { new Fact(term, Eligible.CandidateConcept, term) }));
                if (w.Elig.Permitted(version, c) ? !d.IsPermitted : !d.IsDenied) wrong++;
            }
            return wrong == 0;
        }
        var v0 = w.BuildPlan(out _);
        C($"the plan at version 0 decides every one of {m.Concepts:N0} concepts as the oracle does", v0.Version == 0 && Agrees(v0.Plan, 0, out _));
        w.EditVocabulary(1, out _);
        var v1 = w.BuildPlan(out _);
        C("after one edit the plan is at version 1 and decides every concept as the oracle does", v1.Version == 1 && Agrees(v1.Plan, 1, out _));
        Agrees(v0.Plan, 1, out var stale);
        C($"seeded fault: the plan of version 0 checked against version 1's oracle is caught ({stale} concepts differ)", stale > 0);
        w.EditVocabulary(2, out _);
        C("a second edit brings the vocabulary back to the first state", w.BuildPlan(out _) is var v2 && v2.Version == 2 && Agrees(v2.Plan, 2, out _));

        var (statuses, classes) = w.Lookup(17, out _);
        C("a lookup finds one status and the class the model gives", statuses == 1 && classes.Count == 1 && ((IUriNode)classes[0]).Uri.AbsoluteUri == Model.ConceptIri(m.ConceptOf(17))[1..^1]);
        C("SPARQL finds an asset's ten triples across the live graphs", w.AssetRows(17, out _) == Model.TriplesPerAsset);
        C("SPARQL counts the assets of three sites as the model does", Enumerable.Range(0, 3).All(s => w.SiteCount(s, out _) == w.BaseBySite[s]));
        w.SetStatus(17, 3, out _);
        var after = w.Store[World.U(m.AssetGraph(17)[1..^1])].GetTriplesWithSubjectPredicate(World.U(Model.AssetIri(17)[1..^1]), World.Status).ToList();
        C("a status update leaves one status, the one written", after.Count == 1 && ((IUriNode)after[0].Object).Uri.AbsoluteUri == Model.Ex + "status/3");

        var import = w.BuildImport(m.Assets, 100);
        C("an import of 100 assets is 1,000 triples", import.Triples.Count == 1000);
        w.Store.Add(new Graph(World.Import));
        C("an import graph that is not listed is not seen", w.ImportVisible(out _) == 0);
        w.Merge(import, list: false, out _);
        C("a merge into an existing graph copies the triples, and an unlisted graph stays unseen", !ReferenceEquals(w.Store[World.Import], import) && w.Store[World.Import].Triples.Count == 1000 && w.ImportVisible(out _) == 0);
        w.Publish(World.Import, out _);
        C("one listing triple makes the import live", w.ImportVisible(out _) == 1000 && w.SiteCount(0, out _) == w.BaseBySite[0] + w.ImportBySite(m.Assets, 100)[0]);
        w.DropImport();
        C("dropping the import returns the dataset to its size", w.ImportVisible(out _) == 0 && w.TotalTriples() == m.Total + 4 + (Model.AssetGraphs + 1) + 1);
        var built = w.BuildImport(m.Assets, 10);
        w.Merge(built, list: true, out _);
        C("a merge under a new name adopts the built graph and copies nothing", ReferenceEquals(w.Store[World.Import], built));
        w.DropImport();

        var s = World.ForScheme(1000);
        var plan = s.BuildPlan(out _);
        var leaf = Obrys.Eligibility.Term.NewIri(Model.Ex + "concept/999");
        C("the plan step's scheme of 1,000 members decides a leaf as the oracle does", Evaluation.decide(plan.Plan, ListModule.OfSeq(new[] { new Fact(leaf, Eligible.CandidateConcept, leaf) })).IsPermitted == s.Elig.Permitted(0, 999));

        if (!quiet) say(failed == 0 ? "self checks: all pass" : $"self checks: {failed} FAILED");
        return failed == 0;
    }

    /// <summary>Runs workloads with a fault seeded, and passes only where each run's check fails.</summary>
    public static bool SeededFaults(Options o, Action<string> say)
    {
        var quick = o with { Seconds = 3 };
        var m = new Model(Seed, 50_000);
        var readers = Environment.ProcessorCount;
        var caught = 0; var faults = 0;
        void Expect(string what, int code) { faults++; if (code != 0) caught++; say($"  {(code != 0 ? "caught" : "NOT CAUGHT")}  {what}"); }

        say("seeded faults, each must make its run's check fail");
        var w = World.Load(m);
        Expect("batches checked against the promise of one entry, which no reader may see part of",
            Workloads.Import(w, quick, readers, "batches", 200_000, _ => { }, "fault", promiseOverride: true));
        foreach (var v in new[] { "one-entry", "batches" })
        {
            w = World.Load(m);
            w.Gate.NoLock = true;
            Expect($"an import ({v}) with readers that take no lock",
                Workloads.Import(w, quick, readers, v, 200_000, say, $"fault {v} with no lock"));
        }
        w = World.Load(m);
        Expect("interactive with each status change split into a delete and an insert, two writes with the lock released between",
            Workloads.Interactive(w, quick with { WriteEveryMs = 1 }, readers, say, "fault interactive with split writes", splitWrites: true));
        say(caught == faults ? $"seeded faults: {caught} of {faults} caught" : $"seeded faults: only {caught} of {faults} caught");
        return caught == faults;
    }
}
