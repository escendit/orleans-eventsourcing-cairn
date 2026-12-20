# Vendored plugin: dotnet-test

Do not edit the files in this directory or the generated copies listed below. They are
unchanged copies of an upstream plugin, and `scripts/sync-agent-skills.sh --check` fails
in CI when they drift. To update, change `.agents/vendor.lock.json` and run
`scripts/sync-agent-skills.sh`. This file is generated.

Repository rules in `AGENTS.md` take precedence over this plugin.

| Field | Value |
|---|---|
| Repository | https://github.com/dotnet/skills |
| Path | `plugins/dotnet-test` |
| Branch | `main` |
| Commit | `be664fd4c036057473bf46a31023b243a45e00d4` |
| Source | https://github.com/dotnet/skills/tree/be664fd4c036057473bf46a31023b243a45e00d4/plugins/dotnet-test |
| License | MIT |

## Generated copies

The sync script also copies the plugin's agents and skills, unchanged, to where agents
look for them. Sources are relative to `.agents/plugins/dotnet-test`.

| Copy | Source | Change |
|---|---|---|
| `.claude/agents/code-testing-builder.md` | `agents/code-testing-builder.agent.md` | none |
| `.claude/agents/code-testing-fixer.md` | `agents/code-testing-fixer.agent.md` | none |
| `.claude/agents/code-testing-implementer.md` | `agents/code-testing-implementer.agent.md` | none |
| `.claude/agents/code-testing-linter.md` | `agents/code-testing-linter.agent.md` | none |
| `.claude/agents/code-testing-planner.md` | `agents/code-testing-planner.agent.md` | none |
| `.claude/agents/code-testing-researcher.md` | `agents/code-testing-researcher.agent.md` | none |
| `.claude/agents/code-testing-tester.md` | `agents/code-testing-tester.agent.md` | none |
| `.claude/agents/test-engineer.md` | `agents/test-engineer.agent.md` | none |
| `.claude/agents/test-quality-auditor.md` | `agents/test-quality-auditor.agent.md` | none |
| `.claude/agents/testability-migration.md` | `agents/testability-migration.agent.md` | none |
| `.agents/skills/assertion-quality/` | `skills/assertion-quality/` | adds `UPSTREAM.md` |
| `.agents/skills/code-testing-agent/` | `skills/code-testing-agent/` | adds `UPSTREAM.md` |
| `.agents/skills/code-testing-extensions/` | `skills/code-testing-extensions/` | adds `UPSTREAM.md` |
| `.agents/skills/code-testing/` | `skills/code-testing/` | adds `UPSTREAM.md` |
| `.agents/skills/coverage-analysis/` | `skills/coverage-analysis/` | adds `UPSTREAM.md` |
| `.agents/skills/crap-score/` | `skills/crap-score/` | adds `UPSTREAM.md` |
| `.agents/skills/detect-static-dependencies/` | `skills/detect-static-dependencies/` | adds `UPSTREAM.md` |
| `.agents/skills/filter-syntax/` | `skills/filter-syntax/` | adds `UPSTREAM.md` |
| `.agents/skills/find-untested-sources/` | `skills/find-untested-sources/` | adds `UPSTREAM.md` |
| `.agents/skills/generate-testability-wrappers/` | `skills/generate-testability-wrappers/` | adds `UPSTREAM.md` |
| `.agents/skills/grade-tests/` | `skills/grade-tests/` | adds `UPSTREAM.md` |
| `.agents/skills/migrate-static-to-wrapper/` | `skills/migrate-static-to-wrapper/` | adds `UPSTREAM.md` |
| `.agents/skills/mtp-hot-reload/` | `skills/mtp-hot-reload/` | adds `UPSTREAM.md` |
| `.agents/skills/platform-detection/` | `skills/platform-detection/` | adds `UPSTREAM.md` |
| `.agents/skills/run-tests/` | `skills/run-tests/` | adds `UPSTREAM.md` |
| `.agents/skills/scaffold-dotnet-test-project/` | `skills/scaffold-dotnet-test-project/` | adds `UPSTREAM.md` |
| `.agents/skills/test-analysis-extensions/` | `skills/test-analysis-extensions/` | adds `UPSTREAM.md` |
| `.agents/skills/test-anti-patterns/` | `skills/test-anti-patterns/` | adds `UPSTREAM.md` |
| `.agents/skills/test-gap-analysis/` | `skills/test-gap-analysis/` | adds `UPSTREAM.md` |
| `.agents/skills/test-smell-detection/` | `skills/test-smell-detection/` | adds `UPSTREAM.md` |
| `.agents/skills/test-tagging/` | `skills/test-tagging/` | adds `UPSTREAM.md` |
| `.agents/skills/test-value-evidence/` | `skills/test-value-evidence/` | adds `UPSTREAM.md` |
| `.agents/skills/testability-obstacle/` | `skills/testability-obstacle/` | adds `UPSTREAM.md` |
| `.agents/skills/writing-mstest-tests/` | `skills/writing-mstest-tests/` | adds `UPSTREAM.md` |

## Upstream license

```text
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```
