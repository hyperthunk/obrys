<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Sketch: the working agreement for Obrys

**Status:** proposed 2026-12-04, for the maintainer's review. Nothing here binds until it is moved into `AGENTS.md`.

## 1. Why

`AGENTS.md` was written on the first day as a minimum. It names Validation Packs and states no rule for them, it says nothing of tests beyond determinism, and it is silent on the security of what we ship. Obrys will hold an organisation's architecture, its policies and its exceptions, which makes it a target and makes a wrong answer costly. The agreement should say how we work to that standard.

It is based on LATTICE's, which has been used for longer. Section 2 lists what carries over unchanged, and sections 3 to 8 are what Obrys adds or changes.

## 2. What carries over from LATTICE

- Write, then hand off, by default. Autonomous mode on the maintainer's word.
- Never claim a check passed unless it ran. Read all of what a command printed.
- Never read a secret into a tool's output.
- Pause for a design decision, and record a conflict between two rules as a pending decision.
- Never commit, merge, tag or push without the maintainer's go-ahead. Never mark a decision record Accepted.
- Mark before you touch, know who is here, ask the board.
- The writing rules, the modelling rules and the public-repository rules, as `AGENTS.md` has them now.
- Ask the index before a decision and report its misses.

## 3. Evidence for a slice

1. **Every slice has a Validation Pack**, `docs/developer/validation/<slice>.md`. It lists each command run with its real result, the figures before and after where a figure matters, each seeded fault and what caught it, and what was not shown.
2. **Continuous integration is the evidence for Windows.** A slice is `built` only when the workflow has passed on both systems at a named commit, which the pack records.
3. **A check is proved once by a seeded fault.** A check that has never been seen to fail is not yet a check.
4. **A hook or a check is never skipped** without the pack saying which and why.

## 4. Tests

OB-KDR-005 decides the stack. The agreement adds the rules a developer follows.

1. A law is a property, and a component with state has a model. An example alone is accepted only where no law exists, and the test says so.
2. A fault found in review or in use gets a test that fails before the fix.
3. A property's failure is reported with its seed, and the seed is kept in the test that pins it.
4. A test never reads the clock, the network or a random source it did not seed.
5. No test is skipped, disabled or loosened to get a passing run.

## 5. Code

These join the rules `AGENTS.md` has under Code.

1. **No null crosses a boundary.** OB-KDR-003's addendum states the rule and a test holds it.
2. **The layer rule is a test**, as it is now.
3. **Illegal states are not representable** where the type system can say so. A value is parsed into its type at the edge and trusted inside.
4. **A refusal is a value**, never an exception used for control. An exception means a fault.
5. **Generated files are never edited.** They are regenerated, and a check compares them (OB-KDR-004).

## 6. Hardening

1. **A dependency is a decision.** A new package in a source project needs a decision record that names its publisher, its maintainers, its transitive packages and its advisory history. A test package needs the maintainer's word and a line in the pack. The default answer is the framework's own library.
2. **Versions are central and locked.** Restore runs in locked mode everywhere but the one command that moves a version.
3. **Advisories are watched.** Dependabot opens updates for packages and actions. The workflow fails on a package with a known advisory, through the SDK's own audit. An advisory with no fix is recorded as technical debt with what exposes us to it.
4. **Actions are pinned by commit**, and a workflow has the least permission it needs.
5. **Code scanning runs on every change.** A finding is fixed or dismissed with a written reason, never left.
6. **Every input is hostile.** Each component validates what it receives. Markup is encoded by default. A query is parameterised. A file name, a path or an IRI from a request is never joined into a path or a query.
7. **Authorisation is decided below the web layer**, and a page shows only what the application layer returned for that principal.
8. **A secret is never in the repository, a log or an error page.** Configuration that is secret comes from the host.
9. **A threat model is kept**, one document, revised when a slice adds a way in, a store or a kind of principal. A slice that adds one says so in its pack.
10. **What we publish is traceable.** Builds are deterministic, and a release carries a list of its components.

## 7. Load, performance and penetration tests

1. **Harnesses live in the repository** and run with one command on a developer's machine. Continuous integration only calls them.
2. **A performance check fails on a wrong result, never on a time.** Times are recorded and compared with a baseline measured in the same run on the same machine, since a shared runner's absolute times are not repeatable.
3. **They run on a schedule and on request**, never on each change.
4. **Dynamic scanning runs against the application started from a build**, on a schedule. A penetration test by a person is planned before the first release that holds real data, and its findings enter the registers as debt.

## 8. Open questions

**WA-Q1. Where do the load and performance runs execute?** (a) GitHub Actions on a schedule, with relative comparison. (b) A second service. (c) A machine of our own registered as a runner. Leaning (a) now, and (c) only if absolute figures are needed, restricted to scheduled runs on `main`, since a runner of our own on a public repository must never run a contributor's change. A second service adds credentials and a supply chain to watch for no steadier hardware.

**WA-Q2. Which load driver?** One written in F# on the framework's HTTP client keeps the dependency rule. A third-party driver gives more for a decision record's cost.

**WA-Q3. Does a hook run the quick checks before a commit**, as LATTICE's do, or is the workflow enough while the repository is small?

**WA-Q4. A repository catalogue.** Вивід has one. Obrys's tools and documents would name folders through it. .NET code gets a file it needs through its project file, as content or an embedded resource, so it needs no catalogue at run time. Whether any test needs a generated file of paths is not yet shown.

**WA-Q5. Skills.** LATTICE keeps its procedures in skills. Obrys takes Вивід's domains for the general ones. Which of its own it needs is for a later slice.
