# Learnings

One line per lesson: what went wrong → what fixed it / rule to follow. Newest at the bottom.
Agents: read this before starting work, and add to it whenever the owner corrects you or something fails (see `CLAUDE.md` → Learning loop).

- 2026-11-27: `winget install` failed with `0x8a15003b` (msstore source error) → use `--source winget`, or `winget source remove msstore`.
- 2026-11-27: `git push` failed in the agent shell ("could not read Username") → run `gh auth setup-git` once so git uses the gh login.
- 2026-11-27: `/agents` wizard no longer exists → verify agents by checking they're listed as available agent types, or by reading `.claude/agents/`.
- 2026-11-27: MCP servers timed out (30s) on first start while `npx` downloaded them → pre-warm with `npx -y <pkg>@latest --version`, then reconnect via `/mcp`.
- 2026-11-27: `gh api --input` returned "Problems parsing JSON" → PowerShell 5.1 `Set-Content -Encoding utf8` writes a BOM; use `[IO.File]::WriteAllText(path, json, (New-Object System.Text.UTF8Encoding($false)))`.
- 2026-11-27: Migrate image build failed: `tar -xj` needs `bzip2`, which `dotnet/sdk:10.0` doesn't have → install tools a build stage needs explicitly; don't assume they're in the base image.
- 2026-11-27: First deploy failed with `AADSTS700213`: GitHub's OIDC subject now includes owner/repo ids → add a federated credential with the immutable-id subject (see ADR-005).
- 2026-11-27: SETUP_PLAN boxes for Phase 5 were left unticked because ticking was deferred to "a later PR" → tick a step's box in the same PR that completes it (or the PR right after a [HUMAN] step); never defer.
- 2026-11-27: The Agent tool's `isolation: "worktree"` refused to start on Windows (`c:\` vs `C:/` path mismatch) → the coordinator creates worktrees under `.worktrees/<name>` with `git worktree add` and tells each agent to use absolute paths there, one command at a time.
- 2026-11-27: Restore failed with NU1507 (central package management + extra NuGet sources on the dev machine) → the repo `nuget.config` clears sources and uses nuget.org only; don't remove it.
- 2026-11-27: `dotnet test` failed with xunit.v3 4.x ("VSTest target is no longer supported") because 4.x uses Microsoft.Testing.Platform v2 → stay on xunit.v3 3.x + xunit.runner.visualstudio 3.x while CI runs `dotnet test MyTodoApp.slnx` in VSTest mode.
- 2026-11-27: `UseStatusCodePages()` would have broken the deploy smoke test (it accepts `/api/v1/auth/me` only as 401 or an empty-body 404) → check `deploy.yml` smoke expectations before changing response shapes of unmatched routes.
- 2026-11-27: Review found malformed JSON / non-JSON bodies became 500 (`BadHttpRequestException` fell into the catch-all; 415 is set without throwing) → map `BadHttpRequestException` to its `StatusCode`, set `ThrowOnBadRequest = true` everywhere, and test binding errors with a test-only body endpoint.
- 2026-11-28: CS1503 in `DesignTimeDbContextFactory`: an extension on the non-generic `DbContextOptionsBuilder` returns an untyped builder, so `.Options` isn't `DbContextOptions<T>` → keep the typed `DbContextOptionsBuilder<T>` in a variable and read `.Options` from it.
- 2026-11-28: Migrate image build failed with NETSDK1004 (no `project.assets.json`): `dotnet ef migrations bundle` builds but doesn't restore → run `dotnet restore` on the startup project first in the Dockerfile stage.
- 2026-11-27: `npm install` failed (ERESOLVE): `eslint-plugin-jsx-a11y` 6.10.2 only supports ESLint ≤ 9 → check plugin peer ranges before bumping ESLint; keep `eslint`/`@eslint/js` on 9 until jsx-a11y supports 10.
- 2026-11-28: `prettier --check` failed on every frontend file after main gained a root `.editorconfig` (`indent_size = 4`), which Prettier reads → set `tabWidth`/`endOfLine` explicitly in `src/frontend/.prettierrc.json` so backend editor settings can't change frontend formatting.
- 2026-11-28: `vitest run` failed every suite with "Vitest failed to find the runner" when started via `npm --prefix c:\...` (lowercase drive; Vitest loaded twice) → on Windows run frontend npm scripts with an upper-case drive letter (`C:\...`).
- 2026-11-28: Review of #24 found offline mutations would be paused and replayed (TanStack v5 default `networkMode: 'online'` for mutations) → set mutation defaults explicitly (`networkMode: 'always'`, `retry: false`) and check library defaults against SPEC 7.5 / ADR-016 for both queries and mutations.
- 2026-11-28: `DELETE /auth/me` returned `errors.Password` (built-in `AddValidation()` keys errors by the C# property name and ignores the JSON naming policy, `[JsonPropertyName]` and endpoint filters) → `ValidationErrorKeys.ToCamelCase` in `CustomizeProblemDetails` camelCases all validation keys; Identity endpoints opt out (their keys are error codes). Assert the exact `errors` key names in tests.
- 2026-11-28: CI `dotnet format --verify-no-changes` failed on Linux (WHITESPACE) though it passed on Windows: comments between chained calls (`})` // comment `.Validate(...)`) or inside an argument list, in CRLF files → put comments on their own statement lines, not inside expressions/call chains.
