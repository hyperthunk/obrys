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
- **Never commit, merge, tag or push** without the maintainer's go-ahead. Do not mark a decision record Accepted yourself.
- **Mark before you touch.** Before the first edit of a slice, set its row on the slice board of its unit's status record to `building <day>`, run `vyd work build`, and commit that alone.
- **Know who is here.** Before the first edit in a checkout, run `vyd here`.
- **Ask the board, not the branches.** `vyd board` says where every unit and slice is across every branch.

## Where things are

| Root | Owns |
|---|---|
| `ontology/` | the applied ontology only: sources, shapes, schemes, examples and their documentation |
| `src/` | the application's projects. `Obrys.Domain` depends on no web or storage library |
| `tests/` | one test project for each source project |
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

## Code

- The domain project holds the logic and depends on nothing that serves pages or stores data. A handler is thin and calls it.
- No string concatenation into SPARQL. Use a parameterised query.
- Time is an input. No reading of the clock in a guard, an ordering key or an identity.
- A function that claims determinism is tested with a permutation and a repeat.
- Each component validates what it receives.

## A public repository

- Nothing that identifies a person, an organisation or a deployment, outside what the project itself names.
- No credentials, private hostnames, internal URLs or private repository paths, in files, commit messages or notes.
- Notes true of one machine belong in that person's own configuration, never here.
- Examples use invented data and `example.org` hosts.
- AI-assisted contributions are disclosed as [GENAI_CONTRIBUTION.md](GENAI_CONTRIBUTION.md) requires.
