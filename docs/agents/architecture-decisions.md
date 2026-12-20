# Architecture decisions

Architecture decision records (ADRs) keep the reason behind a decision next to the code it shaped. They live in
[`docs/decisions/`](../decisions/), one numbered file per decision.

## When a change needs an ADR

Write an ADR, or ask whether one is needed, before you implement a change that:

- changes how events are stored: the table shape, the columns, `data`'s format, IDs, or times;
- changes the conflict, upcasting, or versioning rules;
- changes the public API in a way that grain authors must adapt to;
- adds a package, a supported database, or a log-consistency provider;
- adds a runtime dependency that ships with the packages;
- changes the security model: grants, roles, credentials, or what Cairn may do at runtime;
- goes against `docs/design.md`, or against a rule in these guides;
- asks for a change to the shared licence allow-list (in `escendit/keystone`).

A bug fix, a refactor, a test, or a change inside an existing decision doesn't need one.

An agent never decides an architecture question alone. It writes the ADR as **Proposed**, and a maintainer accepts or
rejects it in review. In an unattended run, a change that needs an ADR nobody asked for is a reason to stop (see
[Git → Unattended runs](git.md#unattended-runs)).

## Writing one

- File name: `docs/decisions/NNNN-<kebab-case-title>.md`, numbered from `0001`, never reused.
- Use the template in [`docs/decisions/README.md`](../decisions/README.md), and add the ADR to the list there.
- The ADR and the change it decides go in the same PR, or the ADR goes first in its own `docs(adr): …` PR.
- Keep it short: the context, the decision, the alternatives considered and why they lost, and the consequences.
- Examples use neutral names, and an ADR never describes a particular deployment.

## Changing one

- An accepted ADR isn't edited, except to fix a typo or a link, or to change its status.
- To change a decision, write a new ADR that supersedes the old one, and set the old one's status to
  `Superseded by NNNN`.
- When an ADR changes a rule, the guide that holds the rule changes in the same PR and links to the ADR.
