# Git

How changes get to `main`: branches, pull requests, signed commits, commit messages, and what an agent does when it
works without a human watching.

## Branches and pull requests

- Never commit to `main`. Work on a branch and open a pull request. The `main` ruleset requires one, and blocks
  force-pushes, deletion, and merge commits (linear history).
- PRs are squash-merged through the merge queue, so the **PR title becomes the commit header on `main`**. It follows
  [Commit messages](#commit-messages) like every commit in the PR.
- One logical change per PR. Split unrelated work, even when it's small.
- The PR description:
  - references the issue: `Closes #12`, or `Refs #12` for partial work;
  - says what changed and why, in a few sentences;
  - lists the commands you ran and their results (see [Commands](commands.md)), including tests that couldn't run
    and why (for example, no container runtime);
  - explains every changed test expectation;
  - has a **Security** section when the change is security-relevant (see
    [Security → Rules for agents](security.md#rules-for-agents)).
- Don't commit local tool state: `.kandev/`, `.claude/settings.local.json`, `.env` files, IDE folders, test results,
  coverage reports, binlogs, or benchmark artifacts.
- Don't rewrite published history on a shared branch without explicit approval. Force-pushing your own PR branch,
  for example after `git rebase --autosquash`, is fine.

## Signed commits

Every commit is signed (GPG or SSH: `git commit -S`, or `commit.gpgsign=true`). The `main` ruleset requires signed
commits.

- Never turn signing off to get a commit through: no `--no-gpg-sign`, no `-c commit.gpgsign=false`.
- If signing fails (no key, a locked agent, a missing pinentry), stop and say so. Don't commit unsigned and plan to
  fix it later.

## Agent commits

- **In an interactive session**, an agent commits as the person running it, signed with their key, and adds a
  `Co-Authored-By:` footer for the agent.
- **In an unattended run**, an agent commits and pushes through the organization's GitHub App, never through a
  personal account or a personal token. Commits the app creates through the GitHub API are signed by GitHub and
  attributed to the app, so the run needs no signing key of its own.
- An agent never merges its own PR, approves it, or asks for a ruleset bypass. A human reviews and merges.

## Unattended runs

An unattended run has no one to ask. So when it reaches a point where these guides say "ask" or "stop", it stops:

- the requirement is ambiguous, or the guides don't cover the case;
- a command it needs isn't in [Commands](commands.md);
- getting green would mean lowering a gate (see [Security → Rules for agents](security.md#rules-for-agents));
- it can't sign or push through the GitHub App;
- it found a vulnerability or a committed secret (see [`SECURITY.md`](../../SECURITY.md));
- the change would need a new dependency, a workflow change, or an ADR that nobody asked for.

To stop:

1. Don't push anything that doesn't meet these guides. Work that does can be pushed to its branch, and the PR opened
   as a draft.
2. Leave a report where the person who started the run will see it (the PR description, or the task or issue that
   started the run): what's done, what isn't, what blocked it, and the question that would unblock it. A
   vulnerability is reported privately, never in that report.
3. End the run. Don't retry the same step until it passes, and don't work around the block.

## Commit messages

Every PR title and every commit in a PR follows
[Conventional Commits 1.0.0](https://www.conventionalcommits.org/en/v1.0.0/).

```text
<type>(<scope>)!: <summary>
```

- `<type>` is one of the types below. `(<scope>)` is optional. `!` marks a breaking change.
- One space after the colon. The summary is in the imperative mood ("add", not "added" or "adds"), starts with a
  lower-case letter or a digit, and has no trailing period.
- **The first line is 72 characters or fewer**, with no trailing whitespace.
- The body explains *why*. Reference the issue there (`Closes #9`, `Refs #2`), and add `BREAKING CHANGE: …` and
  `Co-Authored-By:` footers when needed.

| Type | Use for |
| --- | --- |
| `feat` | A new feature or public API |
| `fix` | A bug fix, including bugs a review finds |
| `refactor` | A code change with no behaviour change, including review clean-ups |
| `perf` | A performance improvement |
| `style` | Formatting only |
| `test` | Adding or changing tests only |
| `docs` | Documentation only, including these guides |
| `build` | Build configuration, packaging, and dependencies (`Directory.*.props`, lock files) |
| `ci` | CI workflows and the scripts they run |
| `chore` | Anything else that doesn't change the packages or their tests |
| `revert` | Reverting an earlier commit |

- **Scopes are free-form:** one lower-case scope of ASCII letters, digits, and single hyphens, starting with a
  letter, such as `feat(journal): …` or `fix(upcaster-chain): …`. No empty `()`, and no lists such as `(a,b)`.
- Revert with `revert: <original summary>`, not git's default `Revert "…"`.
- `review:` and `qa:` aren't types. Use `test:` for test-only changes, `refactor:` for clean-ups with no behaviour
  change, and `fix:` when a review finds a bug.
- A `fix` starts with a regression test (see [Testing](testing.md)). A `perf` PR needs measured before and after
  numbers (see [Performance](performance.md)).
- Squash `fixup!`, `squash!`, and `amend!` commits (`git rebase -i --autosquash`) before the PR is merged. The strict
  check rejects them.
- **Renovate** runs through the organization preset, with semantic commits (`chore(deps): …`, `fix(deps): …`). Its
  titles can be longer than 72 characters, so a PR opened by `renovate[bot]` is exempt from the length limit, and
  only from that. The exemption depends on the PR author, which GitHub sets, never on the message text or the commit
  author.

Keep the type table in sync with `TYPES` in `scripts/check-commit-message.sh`. Its tests read the table above and
fail if they drift.

To check a message by hand, or to install the `commit-msg` hook, see [Commands](commands.md#commit-messages). Which
checks block a merge today is in [Security → Gate status](security.md#gate-status).
