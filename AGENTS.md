<!-- SPDX-License-Identifier: CC-BY-SA-4.0 -->

# Obrys: instructions for AI agents

These rules apply to every task in this repository. `CLAUDE.md` imports this file.

## The contract

We work iteratively. The agent suggests what to build next, and the maintainer verifies the approach along the way.

- **Default mode, unless told otherwise.** Write, then hand off. Do not run build or test commands to validate a change. End the turn with the exact commands to run and what a pass looks like.
- **Autonomous mode, only when the maintainer says so.** Run the checks yourself and report their real results.
- **Never claim a check passed** unless it ran and passed. Say "authored, not yet run" and give the command.
- **Read what a command printed, all of it.** Every figure, version and verdict in a handoff comes from output that was read in full.
- **Never read a secret into a tool's output.** Never print, search or read whole a file that holds a credential.
- **Pause for design decisions.** Do not make an architecture or modelling decision alone. Present the options and their consequences and wait for the answer.
- **When two rules conflict for a change, stop and ask the maintainer**, and record the conflict in `docs/developer/pending-design-decisions.md`.
- **Never commit, merge, tag or push** without the maintainer's go-ahead. Do not mark a decision record Accepted yourself.
- **Mark before you touch.** Before the first edit of a slice, set its row on the slice board of its unit's status record to `building <day>`, run `vyd work build`, and commit that alone.
- **Know who is here.** Before the first edit in a checkout, run `vyd here`.
- **Ask the board, not the branches.** `vyd board` says where every unit and slice is across every branch.
- **A sketch may be removed once its content has moved.** Where most of a sketch was written to be moved or copied into another document, it can be deleted when that is done. The maintainer decides each time, never the developer.

## Where things are

| Root | Owns |
|---|---|
| `ontology/` | the applied ontology only: sources, shapes, schemes, examples and their documentation |
| `src/` | the application's projects. `Obrys.Domain` depends on no web or storage library |
| `tests/` | one test project for each source project |
| `tools/` | scripts that set up and check a checkout. Nothing here ships |
| `spikes/` | experiments that answer a question before a decision, each with a README. Outside the solution, and nothing depends on one |
| `docs/architecture/decisions/` | decision records, `OB-KDR-nnn` |
| `docs/developer/` | sketches, plans, status records, review requests, Validation Packs and the registers |
| `LICENSES/` | the text of each licence a file's SPDX header or `REUSE.toml` names |

Do not add a directory at the root, or a new kind of directory anywhere, without an accepted decision record.

LATTICE's tree is fetched at the release `lattice.pin` names, into a folder git ignores, and its ontologies and compilers are used from there. Never copy a LATTICE file into this repository, and never edit a fetched one.

## Asking the knowledge index

The knowledge index and the work board are Вивід's, `vyd`, bound by `vyvid.toml` at the root. Ask the index before a decision and before searching the files, read what answers, and report the misses at a handoff with `vyd misses --near`. The index also answers from LATTICE's registers and ontology terms at the commit `vyvid.toml` pins.

## Writing

Every piece of text, in documents, code comments, commit messages and replies:

- no newlines inside a paragraph for formatting
- no semicolons. Use periods or commas
- colons sparingly, never to join two clauses or to lead into an explanation
- concise. Say a thing once and cross-reference it
- no superlatives for emphasis, no "it's not X, it's Y" reframes, no formulaic transitions, no meta-commentary
- introduce an example as an example
- think critically, and present an argument as a hypothesis where it is not settled
- name a thing by the term LATTICE or this repository already uses for it
- write as the team. Decisions and actions are ours

## Modelling

- Model reality first, then simplify, and record any drift forced by usability.
- A judgement, such as whether a control is met, is evaluated from facts and never authored.
- A type from a source system is a concept in a scheme unless it has properties or constraints of its own. Only then is it a class.
- A fact mastered in another system is a copy with its source as evidence, and the graph says so.
- Weigh the runtime with the meaning. A term written at runtime costs storage, reads and contention, so keep stored data to what correctness needs.

## Evidence for a slice

- **Every slice has a Validation Pack**, `docs/developer/validation/<slice>.md`. It lists each command run with its real result, the figures before and after where a figure matters, each seeded fault and what caught it, and what was not shown.
- **Continuous integration is the evidence for Windows.** A slice is `built` only when the workflow has passed on both systems at a commit the pack names.
- **A check is proved once by a seeded fault.** A check that has never been seen to fail is not yet a check.
- **A hook or a check is never skipped** without the pack saying which and why.

## Tests

OB-KDR-005 decides the stack.

- A law is a property, and a component that holds state has a model. An example alone is accepted only where no law exists, and the test says so.
- A model of any size has its own shrinker, so that a failure is reported as a short sequence.
- A fault found in review or in use gets a test that fails before the fix.
- A property's failure is reported with its seed, and the seed is kept in the test that pins it.
- A test never reads the clock, the network or a random source it did not seed.
- No test is skipped, disabled or loosened to get a passing run.
- A function that claims determinism is tested with a permutation and a repeat.

## Code

- **Functional by default.** F# code is written as expressions over immutable values, with `Result` for a refusal and an option for an absent value, and no `.Value` or `List.head` on a value that may be empty. Mutation is allowed in three places. The first is a hot path where it is plainly or measurably cheaper, kept local to a function whose signature is pure and given a one-line comment saying why. The second is the boundary with dotNetRDF or a .NET API that is imperative by design, contained and not disguised. The third is test code whose shape the framework fixes. A clearer imperative form is not replaced by a more abstract functional one.
- The domain project holds the logic and depends on nothing that serves pages or stores data. A handler is thin and calls it.
- The web layer and publication depend on the application layer alone, and a test holds them to it (OB-KDR-003).
- No null crosses a boundary. No public F# signature admits one, an absent value is an option and a refusal is a result (OB-KDR-003's addendum).
- Illegal states are not representable where the type system can say so. A value is parsed into its type at the edge and trusted inside.
- A refusal is a value, never an exception used for control. An exception means a fault.
- No string concatenation into SPARQL. Use a parameterised query.
- Time is an input. No reading of the clock in a guard, an ordering key or an identity.
- Each component validates what it receives.
- A generated file is never edited. It is regenerated, and a check compares it (OB-KDR-004).

## Hardening

Obrys holds an organisation's architecture, its policies and its exceptions. It is built as a target.

- **A dependency is a decision.** A new package in a source project needs a decision record that names its publisher, its maintainers, its transitive packages and its advisory history. A test package needs the maintainer's word and a line in the pack. The default answer is the framework's own library.
- **Versions are central and locked.** Restore runs in locked mode everywhere but the one command that moves a version.
- **Advisories are watched.** Dependabot opens updates for packages and actions, and the workflow fails on a package with a known advisory. An advisory with no fix is recorded as technical debt with what exposes us to it.
- **Actions are pinned by commit**, and a workflow has the least permission it needs.
- **Code scanning runs on every change.** A finding is fixed or dismissed with a written reason, never left.
- **Every input is hostile.** Markup is encoded by default. A file name, a path or an IRI from a request is never joined into a path or a query.
- **Authorisation is decided below the web layer**, and a page shows only what the application layer returned for that principal.
- **A secret is never in the repository, a log or an error page.** Configuration that is secret comes from the host.
- **A threat model is kept**, one document, revised when a slice adds a way in, a store or a kind of principal. A slice that adds one says so in its pack.
- **What we publish is traceable.** Builds are deterministic, and a release carries a list of its components.

## Load, performance and penetration tests

- A harness lives in the repository and runs with one command on a developer's machine. Continuous integration only calls it.
- A performance check fails on a wrong result, never on a time. Times are recorded and compared with a baseline measured in the same run on the same machine.
- They run on the repository host's runners, on a schedule and on request, never on each change. A machine of our own is registered as a runner only for scheduled runs on `main`, and never runs a contributor's change.
- Dynamic scanning runs against the application started from a build, on a schedule. A penetration test by a person is planned before the first release that holds real data, and its findings enter the registers as debt.

## A public repository

- Nothing that identifies a person, an organisation or a deployment, outside what the project itself names.
- No credentials, private hostnames, internal URLs or private repository paths, in files, commit messages or notes.
- Notes true of one machine belong in that person's own configuration, never here.
- Examples use invented data and `example.org` hosts.
- AI-assisted contributions are disclosed as [GENAI_CONTRIBUTION.md](GENAI_CONTRIBUTION.md) requires.
