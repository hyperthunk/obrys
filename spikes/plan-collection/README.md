<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Spike: a plan's build, decisions and memory, before and after the plan's own collections

Written by an agent on 2026-12-09, for the [plan collection's Validation Pack](../../docs/developer/validation/plan-collection.md), which records the figures and what they mean.

## Question

Do `TermSet` and `TermMap`, the plan's own collections in `Obrys.Eligibility` built after the maintainer's decision of 2026-12-09 on [map-candidates](../map-candidates/README.md), make a decision faster than `Set` and `Map` did, and what do they do to a plan's build and the memory it holds?

## Method

`Program.fs` holds map-candidates' `plan` measure as it was, with its data from `plan-copy`: a scheme of members in a tree six wide under `c/0`, three triples a member, and a hierarchical condition that requires `c/0`, so a decision walks from the member to the root. Each run loads the scheme, builds the plan twice to warm and checks that the two are equal with equal hashes, times seven builds, or three at a million, then decides 100,000 members chosen at random from one plan and checks each is Permitted. It reports the median build, the collector's pauses during a build, the time and the bytes allocated a decision, the plan's held bytes a member, and the peak working set. It also compiles the store's sources, as map-candidates does, so the plan is built by `eligibilityPlan` from a copy as a deployment builds it.

It is a spike of its own, and not a change to map-candidates, since that spike builds only with the third-party library cloned beside it, which the maintainer's decision keeps out.

`all-plan --variants name=program,...` runs each size five times for each variant, each run in a process of its own, the variants in turn and their order reversed on every other run, so a drift of the machine falls on each alike. A variant is a build of this program against one version of `Obrys.Eligibility`, `before` from `main` and `after` from this branch. The program file is the same in both. A size whose estimate, plan-copy's 2,600 bytes a triple and 1,000 bytes a member, is over the share of the memory free is skipped and says so.

A wrong result fails a run, and a time never does.

## Run

```bash
# in a worktree at main, with this folder copied in, and again in this branch's worktree
cd spikes/plan-collection
dotnet build -c Release
# from either, naming both builds
dotnet bin/Release/net10.0/PlanCollection.dll all-plan --variants before=<main's build>/PlanCollection.dll,after=<this build>/PlanCollection.dll --sizes 10000,100000 --runs 5
dotnet bin/Release/net10.0/PlanCollection.dll all-plan --variants before=...,after=... --sizes 1000000 --runs 5 --share 0.75
```
