# New Chat Session Prompt — FFXIV Launcher Enhancer

Paste this into a new ChatGPT conversation when continuing development:

---
We are continuing development of **FFXIV Launcher Enhancer**.

Repository: https://github.com/sif941025/FFXIVLauncherEnhancer  
Branch (verify before use): `main`

Before proposing or editing anything:
1. Read `AI_CONTEXT.md`.
2. Read `docs/HANDOFF.md`, `docs/ARCHITECTURE.md`, `docs/DEVELOPMENT.md` and `docs/ROADMAP.md`.
3. Verify current branch HEAD, app/installer version, recent commits, open PRs and latest GitHub Actions run. The handoff can be stale.
4. Inspect the actual current source for the task. Do not rely on old chat history.
5. Summarize verified current state and identify the single next task before changing code.

Preserve all existing functionality and user data. Treat password/OTP storage, process identity verification, Stable/Beta isolation and rollback, and Dalamud profile isolation as security-critical invariants. Do not remove or broadly refactor code without tracing dependencies and explaining the impact.

After the task, update `docs/HANDOFF.md`, `docs/ROADMAP.md` and changelog as appropriate. Report exact branch, commit/PR, changed files, build/test evidence and remaining manual Windows tests.
---