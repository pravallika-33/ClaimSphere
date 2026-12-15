---
description: Full flow - design, implement, test and review a ClaimSphere change
argument-hint: <task description>
---
Run the full multi-agent flow for: $ARGUMENTS

1. Use the **architect** subagent to produce a design, small build steps and acceptance criteria. Skip this for small, well-specified changes and say so.
2. Show me the planned file changes and wait for my approval before building.
3. Use the **developer** subagent to implement it and run the matching checks from CLAUDE.md.
4. Run the **tester** and **reviewer** subagents **in parallel** on the result.
5. If tests fail or the reviewer reports a critical or high finding, send the findings back to **developer** and repeat steps 3-4. Stop after 3 rounds.
6. Finish with a plain-language summary: what changed, files changed, test commands and results, open findings, and what I should test manually. Do not commit or push.
