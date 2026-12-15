# Architecture Decision Records

Why the project is the way it is. Agents: read this before starting work, and add a new ADR when you make (or the owner approves) a significant choice.
Never rewrite an accepted ADR. To change a decision, add a new ADR that **supersedes** it and update the old one's status.

Format: `## ADR-NNN: Title` → **Status** (Proposed / Accepted / Superseded by ADR-NNN), **Context**, **Decision**, **Consequences**.

---

## ADR-001: Technology stack and hosting
**Status:** Accepted (2026-11-27)

**Context:** A TODO PWA with user accounts, built entirely by AI agents, deployed to Azure. The owner is experienced with .NET and Azure SQL.

**Decision:**
- Backend: ASP.NET Core on **.NET 10 (LTS)**, EF Core, xUnit.
- Frontend: React + TypeScript (strict) + Vite, React Router, TanStack Query; Vitest + React Testing Library; Playwright for E2E.
- Database: **Azure SQL** (serverless tier with auto-pause).
- Hosting: **Azure Container Apps**, with the API and frontend as separate containers in resource group `rg-mytodoapp`, region **France Central**.

**Consequences:** One familiar, well-supported stack. Scale-to-zero and serverless SQL keep idle cost low, but there are cold starts after idle periods (acceptable for this app).

---

## ADR-002: Clean Architecture + light CQRS, organized by feature
**Status:** Accepted (2026-11-27)

**Context:** We need clear boundaries that agents can follow reliably, while keeping each feature easy to find. MediatR and AutoMapper moved to commercial licenses.

**Decision:**
- Four projects: Domain, Application, Infrastructure, Api, with dependencies pointing inward only.
- **Light CQRS:** our own `ICommandHandler<TCommand, TResult>` / `IQueryHandler<TQuery, TResult>`, one handler per use case, injected directly into endpoints. No mediator or pipeline behaviors. One database and one `DbContext`.
- Folders: **`<Feature>/<Action>/`** in Application and Api (and their tests), **`<Feature>/`** in Domain and Infrastructure.
- **No MediatR, AutoMapper or other commercial-licensed packages**; map by hand.

**Consequences:** One issue usually maps to one Action folder. More files per feature than a single-project app, so `CLAUDE.md` documents exactly where each file goes.

- *Update (2026-11-29, architect, from the reviews of #9–#11):* code shared by several actions of one feature (DTOs, mappings, sort orders, shared request validation, shared test data) goes in **`<Feature>/Common/`** of every project that uses `<Feature>/<Action>/` folders (Application, Api and their tests), e.g. `Application/Tasks/Common/`, `Api/Tasks/Common/`. The feature root keeps only the group wiring (`<Feature>Endpoints.cs` and what it applies). Single-action code stays in its action folder. The `CLAUDE.md` example is updated separately because `CLAUDE.md` needs the owner's approval (issue #47). See SPEC 10.3.

---

## ADR-003: Minimal APIs, built-in validation, ProblemDetails
**Status:** Accepted (2026-11-27)

**Decision:**
- **Minimal APIs** with `MapGroup` per feature and `TypedResults`, plus built-in OpenAPI.
- **Built-in .NET 10 validation** (`AddValidation()` + DataAnnotations, `IValidatableObject` for complex rules). No FluentValidation.
- Errors are **ProblemDetails (RFC 9457)**. Domain exceptions are mapped by one global `IExceptionHandler`. Unexpected errors return a generic 500 with no stack trace.

**Consequences:** No extra validation package, and less expressive than FluentValidation for complex rules. Rules that need the database live in handlers.

---

## ADR-004: Monorepo layout
**Status:** Accepted (2026-11-27)

**Decision:** One repository: `src/backend`, `src/frontend`, `tests/`, `infra/`, `.github/workflows/`, `docs/`.

**Consequences:** Every agent can see the whole system (e.g. the frontend agent can read backend DTOs to confirm the contract). A feature touching API and UI can still be one issue and one PR. CI uses path filters so only affected parts build.

---

## ADR-005: Deployment only through GitHub Actions with OIDC
**Status:** Accepted (2026-11-27)

**Context:** "Never deploy manually." The pipeline needs Azure access without stored passwords.

**Decision:**
- Entra app registration **`gh-mytodoapp-deploy`** with a federated credential trusting only `repo:baghos85/mytodoapp:ref:refs/heads/main`.
  - *Update (2026-11-27):* GitHub now issues OIDC subjects with immutable ids: `repo:<owner>@<ownerId>/<repo>@<repoId>:ref:refs/heads/main`. The first deployment failed with `AADSTS700213` (no matching federated identity record). The owner added a second federated credential **`gh-main-immutable`** with that subject format; the original credential is kept. Both still trust only `main`.
- Roles, scoped to `rg-mytodoapp` only: **Contributor**, plus **Role Based Access Control Administrator** with a condition that allows assigning or removing **only the AcrPull role** (so Bicep can let the container apps pull images).
  - *Update (2026-12-11):* widened once to also allow `Cognitive Services User`, only for the API identity (ADR-033).
- GitHub repo secrets: `AZURE_CLIENT_ID`, `AZURE_TENANT_ID`, `AZURE_SUBSCRIPTION_ID` (identifiers, not passwords).
- Agents and humans never run `az deployment ... create`; the agent permission rules block it.

**Consequences:** No long-lived credentials. PR workflows can't reach Azure (CI doesn't need it). If Bicep ever needs another role assignment, the condition must be widened deliberately via a new ADR.

---

## ADR-006: Public repo with branch protection; approval rules over time
**Status:** Accepted (2026-11-27)

**Context:** Branch protection is not available for private repos on GitHub Free. While agents run locally they use the owner's GitHub login, so every PR is authored by the owner, and GitHub doesn't let authors approve their own PRs.

**Decision:**
- The repo is **public**, with secret scanning and push protection enabled.
- `main` is protected: PR required, applies to admins, no force pushes, no deletion, conversations must be resolved, stale approvals dismissed.
- **Required approvals: 0 for now.** The owner's approval is the act of merging (agents are blocked from `gh pr merge`).
- Required CI status checks are added once `ci.yml` exists (Phase 5).
- **Phase 7:** once PRs are authored by a GitHub App, set required approvals to **1** so nothing merges without the owner's review.

**How to let the reviewer agent approve PRs later (if wanted):**
1. The reviewer needs its **own GitHub identity**, different from the PR author: a second GitHub App, a machine-user account, or (in Actions) a separate App token.
2. Remove the `gh pr review * --approve*` deny rules from `.claude/settings.json` and update `reviewer.md` to approve on a ✅ verdict.
3. To keep the owner's final say on sensitive areas, add `CODEOWNERS` (e.g. `infra/` and `.github/workflows/` owned by the owner) and enable "Require review from Code Owners".
4. Keep "Allow GitHub Actions to create and approve pull requests" **off** unless a GitHub App is not used.

**Consequences:** Code and issues are publicly visible (no secrets are stored in the repo). Until Phase 7 the approval gate is a process rule (only the owner merges), not a GitHub-enforced review.

---

## ADR-007: Reviewer agent gives verdicts, never approves or merges
**Status:** Accepted (2026-11-27)

**Decision:** The reviewer runs checks and posts **one PR comment** with a ✅ / ❌ verdict and findings. It has no Edit/Write tools and is blocked from `gh pr review --approve` and `gh pr merge`. After 3 review rounds with open ❌ items it adds the `needs-human` label and stops.

**Consequences:** The owner stays the single gate to `main`. See ADR-006 for how to change this later.

---

## ADR-008: MCP servers: Azure (read-only) and Playwright; no GitHub MCP
**Status:** Accepted (2026-11-27)

**Decision:**
- **Azure MCP** with `--read-only`, so agents can inspect resources and logs but never change them.
- **Playwright MCP**, so agents can open the app in a real browser to verify UI changes.
- **No GitHub MCP**: the `gh` CLI (already authenticated) covers issues, PRs and labels without an extra token.
- Agents that need MCP tools (frontend-dev, devops, reviewer) don't restrict their tool list; the reviewer uses `disallowedTools` to stay read-only.

**Consequences:** One less credential to manage. If structured GitHub access is needed later, add the GitHub MCP with a fine-grained token stored only in an environment variable.

---

## ADR-009: Same origin: nginx reverse proxy and internal-only API ingress
**Status:** Accepted (2026-11-27)

**Context:** API and frontend run as separate containers (ADR-001). On different origins the auth cookie would be third-party (blocked by Safari and increasingly Chrome) and CORS would be needed.

**Decision:**
- The browser talks only to the web container (`ca-mytodoapp-web`). Its nginx serves the SPA and reverse-proxies `/api/*` to the API's internal FQDN. The API app (`ca-mytodoapp-api`) has **internal-only ingress**.
- nginx sets `Host` to the upstream (Container Apps routes by Host) and passes the original host, client IP and scheme in `X-Forwarded-Host/-For/-Proto`; the API uses `ForwardedHeaders` middleware with a fixed `ForwardLimit`.
- **No CORS** in the API. The frontend uses a configurable base URL (`VITE_API_BASE_URL`, default `/api/v1`); locally the Vite dev-server proxy forwards `/api`.

**Consequences:** First-party `SameSite=Strict` cookie, no CORS, smaller attack surface. nginx is on every API request (small latency, proxy timeouts must cover cold starts). The API can't be called directly from the internet, so `/health` is probed by the platform only. See SPEC 7.1, 10.2.
- *Update (2026-11-29, #32):* the "fixed `ForwardLimit`" was 2, but each Container Apps ingress appends to `X-Forwarded-For` (documented), so the API sees 3 trusted entries (client, external ingress, nginx), and 2 resolved to the external ingress IP, which put all users into a few shared rate-limit windows. Now `ForwardLimit = 3` **and** `KnownIPNetworks` lists only private/Container Apps ranges, so the middleware stops at the first public address whatever the exact hop count; spoofed leading entries are still ignored. See SPEC 10.2.

---

## ADR-010: Authentication: ASP.NET Core Identity, cookie-only in v1, scheme-agnostic API
**Status:** Accepted (2026-11-27)

**Context:** We need accounts with email + password and a secure browser session; a mobile client might come later.

**Decision:**
- ASP.NET Core Identity (`IdentityUser<Guid>`) in the app's database. Only `register` and `login` of `MapIdentityApi` are exposed under `/api/v1/auth`, plus our own `logout`, `GET me` and `DELETE me`; other Identity endpoints return 404.
- **Cookie only** in v1: `MyTodoApp.Auth`, `HttpOnly`, `Secure`, `SameSite=Strict`, 14-day sliding expiry. No antiforgery tokens (same origin + `SameSite=Strict` + JSON-only bodies + no CORS). `401`/`403` instead of redirects.
- **Scheme agnostic:** endpoints use only `RequireAuthorization()`; Application code gets the user only via `ICurrentUser`; no code reads cookies directly. Bearer tokens (Identity bearer or JWT via OIDC) can be added later beside the cookie.

**Consequences:** No token handling in the SPA (no XSS-stealable tokens). Bearer login is unsupported in v1. Adding mobile auth later is configuration + a new ADR, not a rewrite.
- *See ADR-036 (proposed, 2026-12-14): bearer tokens beside the cookie for the mobile app.*
- *Update (2026-11-30, owner decision of 2026-11-28, #31):* cookies stay **stateless** in v1 (no server-side session store or revocation list). Sign-out deletes the cookie on that device; a cookie copied earlier stays valid, and because the expiry is 14-day **sliding**, a copy that keeps being used is renewed indefinitely until the security stamp changes (e.g. password/stamp change) or the account is deleted. `SecurityStampValidatorOptions.ValidationInterval` is **5 minutes** (default 30), so at that point the cookie stops working within 5 minutes, at the cost of one user lookup per signed-in user every 5 minutes. Revisit with a server-side session store if real revocation is needed. See SPEC 7.2.

---

## ADR-011: Open registration with rate limiting and lockout
**Status:** Accepted (2026-11-27)

**Decision:** Anyone can register. `register`, `login` and `DELETE /auth/me` share the built-in rate limiter policy: fixed window, **10 requests/minute per client IP** → `429` with `Retry-After`. Identity lockout: 5 failed logins → 5 minutes. Limits are configurable so tests can raise them.

**Consequences:** No invite flow to build. No email confirmation, so registration reveals whether an email exists (accepted v1 limitation, SPEC 7.2). Rate limiting depends on a correct client IP behind two proxies (ADR-009).

---

## ADR-012: Every task belongs to a list; Inbox created at registration
**Status:** Accepted (2026-11-27)

**Decision:** `TodoTask.ListId` is required. Each user gets an **Inbox** list (`IsDefault = true`), created in the same transaction as the user; it can't be renamed or deleted. Deleting another list deletes its tasks.

**Consequences:** One simple invariant (no list-less tasks), an obvious home for quick-add in Today. Because `MapIdentityApi`'s register can't be extended, the Inbox is added by the `DbContext` when a new user is saved (ADR-021).

---

## ADR-013: Due dates as DateOnly; "today" from the browser's IANA time zone
**Status:** Accepted (2026-11-27)

**Decision:** `DueDate` is `DateOnly` (SQL `date`, JSON `YYYY-MM-DD`), no due times. Today/Upcoming endpoints take a required `timeZone` query parameter (IANA id from `Intl.DateTimeFormat().resolvedOptions().timeZone`); the server computes `today` from `TimeProvider` in that zone. Today includes overdue; Upcoming has no horizon. Timestamps are UTC.

**Consequences:** No stored user time zone and no DST edge cases for dates. The runtime image must include ICU + tzdata. The frontend must never parse date-only strings with `new Date()`.

---

## ADR-014: GDPR: account deletion and privacy page in v1, export later
**Status:** Accepted (2026-11-27)

**Decision:** Self-service account deletion confirmed with the current password: hard delete of tasks, lists and the user in one transaction, then sign-out. Public `/privacy` page. Azure SQL point-in-time backup retention **7 days**, stated in the privacy notice. Data stays in France Central. Logs contain no emails or task/list content. Data export is a future item.

- *Update (2026-11-27, owner decision on #18):* Azure keeps the backup files needed for point-in-time restore for up to a week longer than the retention period, so the privacy notice now says **"backups are deleted automatically within about 14 days"** (7-day PITR window plus up to a week of backup-file retention). The technical setting stays **7-day PITR**.

**Consequences:** Deleted data disappears from backups within about 14 days. Infra must keep PITR retention (and backup storage location) consistent with the privacy notice; if PITR retention changes, the notice changes in the same PR.

---

## ADR-015: Data and API conventions: Guid v7, denormalised owner, string enums, caps instead of pagination
**Status:** Accepted (2026-11-27)

**Decision:**
- Ids are `Guid.CreateVersion7()`. `TodoTask` carries a denormalised `UserId` (FK with `NoAction`, avoiding multiple cascade paths) so every query filters on the owner directly.
- Enums are serialised as camelCase strings, stored as int.
- No pagination in v1: collections are wrapped (`{ items, truncated }`), max 100 lists per user, max 500 tasks per response.

**Consequences:** Simple ownership filters and index-friendly ids. Pagination can be added later without breaking clients. Code must keep `TodoTask.UserId` equal to the list's `UserId`.
- 2026-11-28: The per-user list cap is a soft pre-check; concurrent creates may slightly exceed it.
- 2026-11-29: The final `id` sort tie-breaker (SPEC 5.4) is SQL Server `uniqueidentifier` order, not the order of the UUID strings. Deterministic on the server, but clients can't reproduce it exactly; the frontend's optimistic re-sort approximates it with string comparison and the next refetch wins. Not worth a computed sort column in v1 (ties need equal due date, priority and `createdAt` to the tick).

---

## ADR-016: Read-only offline PWA; health probe without database
**Status:** Accepted (2026-11-27)

**Decision:**
- vite-plugin-pwa (Workbox), prompt-to-update. App shell precached; `GET /api/v1/*` runtime-cached with NetworkFirst (10 s timeout, 100 entries, 7 days). No offline editing or background sync; mutating controls are disabled offline. Caches are cleared on sign-out, account deletion and `401`.
- `/health` does not query the database, so probes don't keep Azure SQL serverless awake.

**Consequences:** Simple, safe offline story with no conflict resolution. A DB outage is not visible in the health probe; it shows up as API errors and logs.

---

## ADR-017: Azure resource topology, naming and sizing
**Status:** Accepted (2026-11-27)

**Context:** The devops agent needs exact resource names and cost-efficient settings (CLAUDE.md: scale to zero, serverless SQL).

**Decision:**
- In `rg-mytodoapp` (France Central): `log-mytodoapp` (30-day retention), `cae-mytodoapp` (Consumption, no VNet), `acrmytodoapp<sfx>` (Basic, admin user off), `ca-mytodoapp-web`, `ca-mytodoapp-api`, `caj-mytodoapp-migrate`, `sql-mytodoapp-<sfx>` / `sqldb-mytodoapp`, identities `id-mytodoapp-{web,api,migrate}`. `<sfx>` = `take(uniqueString(resourceGroup().id), 6)` only for globally unique names.
- One user-assigned identity per app, each with AcrPull only (plus SQL rights per ADR-019).
- Both apps: min replicas 0, max 2, 0.25 vCPU / 0.5 GiB. SQL: serverless GP_S_Gen5, max 2 vCores, free-offer defaults for size (32 GB) and auto-pause (fixed 15 min), PITR 7 days, **Local** backup redundancy (backups stay in France Central).
- SQL uses the **Azure SQL Database free offer** (owner decision, step 4.3): `useFreeLimit: true`, `freeLimitExhaustionBehavior: 'AutoPause'`. When the monthly free allowance is used up, the database auto-pauses until the next month; usage over the limit is **never billed** (`BillOverUsage` is not allowed).
- Images tagged with the commit SHA.

**Alternatives:** One shared identity for all apps (simpler, but the web app would hold SQL-capable credentials); a VNet with private endpoints (more secure, costs more and adds complexity); regular billed serverless SQL, or the free offer with bill-over-usage (no monthly outage, but costs money).

**Consequences:** Near-zero idle cost; cold starts after idle. Bicep is split into `core.bicep` and `apps.bicep` (ADR-023). With the free offer, if the allowance runs out the app is **unavailable until the month resets** (API calls that need the database fail; migrations fail too), while `/health` and `/healthz` stay green because they don't touch the database (ADR-016), so it is visible only as API errors in the logs. The free offer is limited per subscription; if it can't be used, the devops agent asks the owner instead of falling back to a billed tier (SPEC 10.1).

---

## ADR-018: Database migrations: EF Core bundle run by a Container Apps Job
**Status:** Accepted (2026-11-27)

**Context:** Migrations must run in Azure on each deployment. The deploy identity (ADR-005) has no SQL data-plane access, the API connects with Entra-only managed identity, and SQL serverless may need ~1 minute to resume.

**Decision:**
- `deploy.yml` builds a `mytodoapp-migrate` image containing a self-contained EF Core migration bundle (plus `go-sqlcmd` for the idempotent API-user grant, ADR-019), and runs it as the manual-trigger Container Apps Job `caj-mytodoapp-migrate` with its own identity `id-mytodoapp-migrate`.
- Order: push images → update job image → run job and wait → only then switch the API and web apps to the new image. A failed migration stops the deployment while the old version keeps serving.
- Migrations must be **backward compatible** with the previous API version (expand/contract).

**Alternatives:** (a) API migrates at start-up: simplest, but the internet-facing API would need DDL rights, start-up waits for SQL resume, and replicas race. (b) Bundle run from the GitHub runner: needs SQL firewall openings for runner IPs and data-plane rights for the CI identity. (c) Idempotent SQL script: same problems as (b).

**Consequences:** API stays least-privileged (no DDL). One extra image and job to maintain. Starting the job uses `az containerapp job start` (allowed by Contributor).

---

## ADR-019: Azure SQL: Entra-only auth, per-app managed identities, admin group
**Status:** Accepted (2026-11-27)

**Context:** No passwords (CLAUDE.md). Someone must be SQL Entra admin, and the API's database user must be created.

**Decision:**
- `azureADOnlyAuthentication: true`. Entra admin = security group **`sg-mytodoapp-sql-admins`** (owner + `id-mytodoapp-migrate`); its object id comes from GitHub variable `SQL_ADMIN_GROUP_OBJECT_ID`.
- `id-mytodoapp-api` gets `db_datareader` + `db_datawriter` only. The migration job creates/grants it on every run with an idempotent script (`infra/sql/grant-api-user.sql`): `CREATE USER [id-mytodoapp-api] WITH SID = <sid from the API identity's client id>, TYPE = E`. This does no Entra lookup, so the SQL server needs no "Directory Readers" role. The job gets `API_DB_USER`, `API_CLIENT_ID` (client id, not principal id), `SQL_SERVER`, `SQL_DATABASE` and `SQL_CLIENT_ID` (its own client id for the `sqlcmd` login).
  - *Update (2026-11-27):* the original text said `FROM EXTERNAL PROVIDER WITH OBJECT_ID = <principal id>` avoids Directory Readers. That is wrong: `FROM EXTERNAL PROVIDER` (with or without `OBJECT_ID`) validates the principal in Entra and needs the server identity in Directory Readers when a service principal runs it. The SID form with the **client id** (as the CREATE USER docs require for managed identities) is what the code does; don't switch back.
- Connection strings use `Authentication=Active Directory Managed Identity;User Id=<client id>` (no secret).
- Network: public endpoint with only the "Allow Azure services" rule; no client-IP rules.
- One-time owner steps (agreed by the owner in step 4.3; an owner action in Phase 5 before the first deployment): create the group, add yourself, set the variable; after the first deployment, add `id-mytodoapp-migrate` to the group and re-run the deployment.
  - *Note:* a managed identity's new group membership can take **several hours** to apply, because its tokens are cached (no forced refresh). A re-run right after adding it may still fail; wait and re-run later. If this becomes painful, alternative 2 below avoids it (needs a new ADR).

**Alternatives:** (1) Owner as the only Entra admin and a one-time manual SQL script to create both identities' users: fewer automated admin rights, but a manual data-plane step that needs a client firewall rule. (2) `id-mytodoapp-migrate` as the direct Entra admin: zero manual steps, but the owner has no direct DB access without a Bicep change.

**Consequences:** Fully automated after the one-time setup; the migrate identity is effectively server admin, so the job image must come only from our ACR via the pipeline. "Allow Azure services" admits connections from any Azure tenant to the endpoint (authentication still required); private networking is a later option.

---

## ADR-020: Persist Data Protection keys in Azure SQL
**Status:** Accepted (2026-11-27)

**Context:** The Identity cookie is encrypted with ASP.NET Core Data Protection keys. By default they live in the container's file system, which is lost on every restart, scale-from-zero and new revision, so all users would be signed out constantly and replicas couldn't read each other's cookies.

**Decision:** `AddDataProtection().SetApplicationName("MyTodoApp").PersistKeysToDbContext<AppDbContext>()` (package `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`); keys in table `DataProtectionKeys`.

**Alternatives:** Azure Blob Storage + Key Vault key wrapping (keys encrypted at rest with a KV key; two more resources and RBAC assignments, which the deploy identity can't create today per ADR-005).

**Consequences:** Sessions survive restarts and scaling with no new resources. Keys are protected by database access control and TDE, not by a separate key; Key Vault wrapping can be added later.
- *Update (2026-11-29, #28):* the framework preloads the key ring in a hosted service before the server listens, so with SQL auto-paused the API's start-up (and `/health`, ADR-016) waited for the resume (44 s measured on Azure, 65 s locally with SQL unreachable; startup probe budget 60 s). The preload is removed (`RemoveDataProtectionStartupPreload()`, called last in `Program.cs` because `AddAuthentication()` re-adds it; matched by the internal type name and guarded by a test). Keys load on the first request that writes or reads a cookie.

---

## ADR-021: Backend composition details
**Status:** Accepted (2026-11-27)

**Context:** ADR-002 sets the layers; agents need the concrete wiring to be consistent.

**Decision:**
- `IAppDbContext` (Application) exposes `DbSet<TaskList>`, `DbSet<TodoTask>` and `SaveChangesAsync`; Application references the base `Microsoft.EntityFrameworkCore` package (no provider) for LINQ async operators.
- `AppDbContext : IdentityUserContext<User, Guid>` (no role tables) in Infrastructure; `User : IdentityUser<Guid>` lives in Infrastructure; Domain entities hold `UserId` as a plain `Guid`. Users are reached through `IIdentityService`.
- **Inbox creation:** `AppDbContext.SaveChangesAsync` adds `TaskList.CreateInbox(...)` for each newly added `User` (same `SaveChanges`, same transaction).
- **Handler registration** by reflection scanning in `AddApplication()` (no Scrutor), verified by a unit test.
- `ICurrentUser` implemented in Api from claims. `TimeProvider` injected everywhere (no custom `IClock`).
- Explicit ownership filters in each query; no global query filters.
- `EnableRetryOnFailure` for SQL; explicit transactions via the execution strategy.

**Alternatives:** Explicit handler registration (clearer, but every PR edits the same file); a custom register endpoint instead of `MapIdentityApi` for the Inbox (more code to own); global query filters (less repetition, hidden behaviour).

**Consequences:** Adding a use case = add folder + handler, nothing else. The Inbox rule is enforced for any code path that creates users.

---

## ADR-022: Test databases and deterministic time
**Status:** Accepted (2026-11-27)

**Context:** CLAUDE.md requires handler unit tests and endpoint integration tests that are deterministic. Behaviour that matters (case-insensitive unique names, cascades, filtered unique index, migrations, `DateOnly` mapping) is SQL Server-specific.

**Decision:**
- **API integration tests: SQL Server in Docker via Testcontainers** (`Testcontainers.MsSql`): one container per test assembly, a fresh migrated database per test class, each test uses its own users.
- **Handler unit tests: the real `AppDbContext` on SQLite in-memory** (`Microsoft.EntityFrameworkCore.Sqlite`): fast, relational, no Docker. SQL Server-specific behaviour is asserted only in integration tests.
- Time: a hand-written `FixedTimeProvider : TimeProvider` per test project (no `Microsoft.Extensions.TimeProvider.Testing` package). No assertion or mocking library.

**Alternatives:** SQLite for integration tests too (no Docker, but case sensitivity, cascade and index behaviour differ, so it would pass tests that fail in production); EF Core InMemory provider for handler tests (not relational, no `ExecuteDelete`, no constraints).

**Consequences:** Docker is required to run integration tests locally (Docker Desktop) and is available on GitHub `ubuntu-latest` runners. First run downloads the SQL Server image (~1.5 GB); the container start adds ~15–30 s per test run.

---

## ADR-023: CI/CD workflow shape
**Status:** Accepted (2026-11-27)

**Decision:**
- `ci.yml` always runs on PRs; a `changes` job (plain `git diff`, no third-party action) decides which jobs run (backend, frontend, infra, images, e2e). An aggregate **`ci-ok`** job is the single required status check, so skipped jobs never block a PR.
- `deploy.yml` on push to `main` (docs-only changes ignored) and `workflow_dispatch`: deploy `infra/core.bicep` → build/push images (SHA tags) → deploy `infra/apps.bicep` (job with new image, apps with current images) → run migration job → update API, then web → smoke test (`/healthz` 200, `/api/v1/auth/me` 401, and for API and web the latest revision is the ready, active, healthy one running this run's image tag).
- No GitHub `environment:` on the deploy job, because it would change the OIDC subject away from `ref:refs/heads/main` (ADR-005).

**Alternatives:** Path filters on the workflow trigger (simpler, but required checks would stay "pending" on PRs that don't match); a single Bicep file with placeholder images on the first deployment (fragile probes and ordering).

**Consequences:** Migrations always run before new code serves traffic. Two Bicep entry files to maintain. Adding approval gates via GitHub environments later needs a new federated credential.

---

## ADR-024: Local development with docker compose
**Status:** Accepted (2026-11-27)

**Decision:** `compose.yaml` at the repo root with `sql` (SQL Server 2022 Developer container), `migrate`, `api` and `web`; `docker compose up --build` reproduces the production topology at `http://localhost:8080` and is what Playwright runs against. Inner loop: compose `sql` + `migrate`, `dotnet run` for the API (user-secrets connection string) and `npm run dev` with the Vite proxy. The local SA password lives in a git-ignored `.env` (`.env.example` committed).

**Alternatives:** LocalDB (Windows only, doesn't work in CI or containers).

**Consequences:** Same engine locally, in CI and close to Azure SQL. Docker Desktop is required on the owner's machine.

---

## ADR-025: Package and image baseline
**Status:** Accepted (2026-11-27)

**Context:** CLAUDE.md: ask before adding any NuGet/npm package and record why. This is the baseline the agents may use without asking again; anything else still needs approval.

**Decision:**
- **NuGet (runtime):** `Microsoft.EntityFrameworkCore` (Application), `Microsoft.EntityFrameworkCore.SqlServer`, `Microsoft.EntityFrameworkCore.Design` (private assets), `Microsoft.AspNetCore.Identity.EntityFrameworkCore`, `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore` (Infrastructure), `Microsoft.AspNetCore.OpenApi` (Api). Tool: `dotnet-ef` (local tool manifest).
- **NuGet (tests):** `xunit.v3`, `xunit.runner.visualstudio`, `Microsoft.NET.Test.Sdk`, `Microsoft.AspNetCore.Mvc.Testing`, `Microsoft.EntityFrameworkCore.Sqlite`, `Testcontainers.MsSql`.
- **npm (runtime):** `react`, `react-dom`, `react-router`, `@tanstack/react-query`, `vite-plugin-pwa` (+ `workbox-window`).
- **npm (dev):** `typescript`, `vite`, `@vitejs/plugin-react`, `eslint`, `@eslint/js`, `typescript-eslint`, `eslint-plugin-react-hooks`, `eslint-plugin-react-refresh`, `eslint-plugin-jsx-a11y`, `prettier`, `eslint-config-prettier`, `vitest`, `jsdom`, `@testing-library/react`, `@testing-library/user-event`, `@testing-library/jest-dom`, `@playwright/test`, `@axe-core/playwright`.
- **Images/tools:** `mcr.microsoft.com/dotnet/{sdk,aspnet,runtime-deps}:10.0`, `node:24-alpine`, `nginxinc/nginx-unprivileged:stable-alpine`, `mcr.microsoft.com/mssql/server:2022-latest`, `go-sqlcmd` (in the migrate image).
- Deliberately **not** used: MediatR, AutoMapper, FluentValidation, FluentAssertions (commercial from v8), Moq, Scrutor, UI component libraries, CSS-in-JS, MSW (may be proposed later).

**Consequences:** All baseline packages are MIT/Apache and maintained by Microsoft or large communities. Version bumps within these packages need no ADR.

**Update (2026-11-27, owner decision, #12):**

- Approved as explicit npm dev dependencies: `@types/react`, `@types/react-dom`, `@testing-library/dom` (peer of `@testing-library/react`) and `workbox-build` (peer of `vite-plugin-pwa`; build-time only, so `vite-plugin-pwa` is also a dev dependency).
- Rule widened: this ADR also pre-approves (a) `@types/*` packages for approved libraries and (b) required peer dependencies of approved packages. Anything else still needs approval.
- `eslint` and `@eslint/js` are pinned to 9.x because `eslint-plugin-jsx-a11y` (6.10.2) only supports ESLint ≤ 9; move to 10 once jsx-a11y supports it.

---

## ADR-026: Enum-like string inputs are case-sensitive
**Status:** Accepted (2026-11-30, owner confirmation)

**Context:** The API accepted `priority` in any casing (`"High"` worked, `TaskFieldValidation` lower-cases the input) but `status` only in lower case (`?status=OPEN` is `400`). The contract (SPEC 4.2, 4.6) lists the values in lower case only, and responses always use lower case. Two rules for the same kind of input confuse clients and reviewers.

**Decision:** `priority` (request bodies) and `status` (query string) accept **exactly** the lower-case values in the contract. Any other casing (`"High"`, `OPEN`) or a numeric string (`"2"`) is a `400` keyed by the field (`errors.priority`, `errors.status`); a JSON number for `priority` (`"priority": 2`) fails request binding and is a `400` without a field key (SPEC 10.3 Errors). Future enum-like inputs follow the same rule. Recorded in SPEC 4.1.

**Scope:** enum-like values only. `timeZone` is an IANA id resolved by the runtime (SPEC 4.7, 10.3), not enum-like, and is **not** covered by this rule.

**Alternatives:** Case-insensitive for both (more forgiving, but a second accepted spelling becomes part of the contract forever and every new client and test has to cover it).

**Consequences:** The backend drops the case-insensitive priority parsing (a small, technically breaking change; the only client, our frontend, already sends lower case). Integration tests assert that `"High"` and `OPEN` are rejected.

---

## ADR-027: Task lists carry a completed-task count
**Status:** Accepted (2026-11-30, owner decision on SPEC §9 Q1)

**Context:** The list page shows a collapsed "Completed (n)" section that loads `status=completed` only when expanded, and the list delete confirmation says "its <n> tasks" (deleting a list deletes open and completed tasks). `TaskListDto` only had `openTaskCount`, so `n` was unknown until the section was expanded. Interim frontend behaviour (option (c)): no count before expanding, and "all its tasks" in the confirmation.

**Decision:** Add `completedTaskCount: integer` to `TaskListDto` (SPEC 4.2): the exact number of tasks in the list with `isCompleted = true`, computed as a subquery in the list projection like `openTaskCount`, and `0` for a newly created list. The frontend shows it in "Completed (n)" and uses `openTaskCount + completedTaskCount` in the delete confirmation (SPEC 6.3).

**Alternatives:** (b) load `status=completed` together with the open tasks when the list page opens (one more request per page view, and the count would cap at "500+"); (c) keep no count (vaguer UI, the confirmation can't say how much is deleted).

**Consequences:** Additive, non-breaking contract change; no migration (the `(ListId, IsCompleted)` index serves both counts). One more subquery per list in `GET /task-lists` and `GET /task-lists/{id}`. Task mutations already invalidate `['lists']`, so the count stays fresh without new cache rules.

---

## ADR-028: The service worker caches an API response only for the session it was requested in
**Status:** Accepted (2026-11-30, #66)

**Context:** On sign-out, account deletion and `401`, `clearClientData()` deletes `api-v1` (SPEC 7.2, ADR-016). Cancelling the queries aborts the page's fetch, but not the service worker's own network fetch, so Workbox `NetworkFirst` can still receive a `200` the server sent while the session was valid and `cache.put` it after the cache was deleted. The previous user's data was then served offline on the same device (#66). Deleting `api-v1` once more later only narrows the window (a slow response or cold start, SPEC 7.4, can arrive at any time).

**Decision:** An **API cache session** marker. The page's `deleteApiCache()` (used by `clearClientData()`, sign-in and `GET /auth/me` → `401`) first writes a new random id to the marker (`/__api-v1-session` in the `api-v1-session` cache), then deletes `api-v1`. A Workbox plugin on the `api-v1` route (`src/shared/pwa/apiCacheSessionPlugin.ts`) reads the marker when a request starts (`handlerWillStart`), does not store the response if the marker changed since (`cacheWillUpdate`), and removes the entry it just wrote if the marker changed during the write (`cacheDidUpdate`). Because the page writes the marker before deleting the cache, either the page's delete or the plugin's after-write check sees every write, so no ordering of the two leaves an entry behind. If the marker can't be read, nothing is stored.

A request that starts after the new marker is cached normally: after sign-out and account deletion the server has already removed the cookie, and after a `401` the session is invalid, so it can't return the previous user's data.

**Alternatives:** (a) delete `api-v1` again after in-flight requests settle: a timing workaround, the page can't see when the service worker's fetches end; (b) `postMessage` "signed out" to the service worker and drop caching until the next sign-in: needs a custom service worker (`injectManifest`) or an imported script for the message listener, state in the worker that is lost when it is stopped, and a signal for "signed in again"; a marker in Cache Storage survives worker restarts and works with `generateSW`.

**Consequences:** Stays on `generateSW`; no new package. One small extra cache (`api-v1-session`, one entry) that is never deleted. Each API `GET` costs up to three extra Cache Storage reads in the worker; the first is awaited before the network fetch, which adds a little latency, and must stay there (read in parallel with the fetch, a request sent with the old cookie could record the new session and be stored). Workbox's `ExpirationPlugin.cacheDidUpdate` runs before the session plugin and opens `api-v1` unconditionally, so a sign-out during a write can leave an **empty** `api-v1`; it holds no user data. A post-build check (`scripts/check-sw.mjs`, part of `npm run check:bundle`) fails if `dist/sw.js` lacks the plugin. Plugin callbacks are written into `sw.js` by their source, so they must be self-contained (only globals and literals); the unit tests run them rebuilt from their source.

---

## ADR-029: No database cascades between our tables; delete by primary key
**Status:** Accepted (2026-11-30, #70)

**Context:** `DELETE /auth/me` took seconds under parallel load and stalled other users' writes (#70). SQL Server runs `ON DELETE CASCADE` (it was on `TaskLists.UserId` and `Tasks.ListId`) as a **serializable** range scan, even when the explicit deletes had already removed the child rows. Its `RangeX-X` / `RangeS-U` key-range locks cover the gap up to the next key, which belongs to another user, so their inserts waited (`LCK_M_RIn_NL`). In addition, `DELETE TaskLists WHERE UserId = @id` ran as a clustered index scan on a small table, taking `U` locks on every user's lists. Two concurrent account deletions deadlocked on these locks. SQL Server detects deadlocks only every ~5 s, and EF's retrying execution strategy then retried with back-off, so the HTTP responses showed no errors, only multi-second latency. Reads were not affected (read committed snapshot is on).

**Decision:** `TaskLists.UserId` and `Tasks.ListId` become `NoAction` (like `Tasks.UserId`). The application deletes children explicitly, **by primary key**: account deletion loads the user's tasks and lists, removes them through the change tracker (one `DELETE ... WHERE Id = @p` per row) and then deletes the Identity user, in one transaction. List deletion removes the list's tasks and the list in one `SaveChanges`. Every `DELETE` is then a clustered index seek that locks only the deleted rows. Identity's claims/logins/tokens cascades stay (tables unused in v1; while empty, the cascades took no key locks in the measurement).

**Alternatives:** (a) keep the cascades and only add or force indexes: the range locks come from the cascade itself and every FK already had a leading-column index, so this wouldn't help; (b) set-based `ExecuteDelete` by `UserId`: one statement, but on small tables the optimizer picks scans that lock other users' rows; (c) a lower lock timeout or a different isolation level: cascades ignore the session isolation level.

**Consequences:** A forgotten child delete fails with a foreign key error (547) instead of silently cascading; `AppDbContextSqlServerTests` pins this. Deleting a list or account loads the rows it deletes (bounded: 100 lists per user; tasks are per list/user). If the same user adds a task on another device during their own account or list deletion, the delete fails with 547 (500) and the user retries; previously the cascade made the concurrent insert fail instead. **Migration `RemoveTaskAndListCascades` is not fully backward compatible (SPEC 10.5):** between the migration job and the new revision taking traffic, the old revision's list deletion of a non-empty list fails with 500 (it relied on the cascade). Old account deletion still works (it deleted tasks and lists explicitly). `DeletionLockingTests` pin "no key-range locks" and "doesn't wait for another user's locks".

- *Update (2026-11-30, reviews of #73 and #77, owner decision):* replaces these parts of the text above:
  - **A lost race is a `409`, not 547 → `500`, and is not retried.** Both deletions run in `AppDbContext.ExecuteInTransactionAsync`. If the same user's other device changes the data meanwhile, everything is rolled back and the answer is `409` "This changed on another device. Please check and try again.". A lost race is exactly one of these, after the request read the rows: a row added that still references what is deleted (547 on one of our `NoAction` foreign keys), a row deleted meanwhile (0 rows, `DbUpdateConcurrencyException`), or a changed user row (Identity's `ConcurrencyFailure`). Any other 547 stays a `500`.
  - **Not detected:** a task moved to another list, a task edit or a list rename in the same window, because lists and tasks have no concurrency token (last write wins, SPEC 3.4) and the task deletes go by id. The answer is `204` and the rows are deleted; a task moved out of the list being deleted (e.g. to the Inbox) is deleted with it (measured in the round-2 review of #77). The owner accepted this for now (2026-11-30).
  - **Transient SQL errors (deadlocks included) are still retried by the execution strategy.** The re-run reloads the data, so it also deletes a task added since the first attempt.
  - **Why no retry:** the user confirmed deleting what they saw ("its 5 tasks"). A retry with a fresh load would also delete a task another device added since, unasked. The `409` only covers the cases listed above, after the request read the rows: a task added after the dialog opened but before that is still deleted (the request doesn't carry the confirmed count).
  - **A forgotten child delete now reaches the client as that `409`.** So that such a bug stays visible, the `ConflictException` keeps its cause and `ExceptionHandler` logs it at Warning (with the foreign key name, without user data).
  - **The deletes are not "bounded".** Lists are capped at 100 per user, tasks are not (SPEC 3.4 caps only responses). Tasks are therefore no longer loaded: only their ids are read, and `DeleteTasksAsync` deletes key-only stubs in chunks of 500, sent by EF in batches of `DELETE ... WHERE Id = @p`. Cost grows linearly with the number of tasks.
  - **Why not `DELETE ... WHERE UserId = @u AND Id IN (...)` in chunks:** tried and rejected. One plan with 5 ids was a seek, but with 1,200 tasks in a small table it was planned as a clustered index scan, waited on another user's locked rows (`LCK_M_U`) and failed `DeletionLockingTests` intermittently (4 of 5 runs of the class). The waiting tests now run with 5 and 1,200 tasks, the lock-snapshot tests with 5 and 6,000 (more than the 5,000-lock escalation threshold; no escalation).
  - **Assumption: read committed snapshot is on**, so reading the ids takes no row locks and readers don't wait for a deletion. It is the Azure SQL default, and EF's SQL Server provider turns it on when it creates a database elsewhere (compose, integration tests). Nothing in this repository sets it explicitly.
  - **Corrections to the evidence:** the 11–16 s stalls of #70 were never reproduced at that length (maximum 6.0 s locally). The deadlocks and lock waits were measured, but that they caused those stalls is an inference. The timings (e.g. 500 tasks in about 1.2 s) are from the #73 version and were not measured again for #77.
  - The §10.5 deploy window described above was specific to the #73 deployment and does not apply to this change (no migration).
- *Update (2026-11-30, #80):* single-task writes and list rename have the same races (measured: all `500`). Outside a transaction, `AppDbContext.SaveChangesAsync` turns them into the normal `404` (SPEC 4.1, 10.4), with the cause logged at Warning. Deleting a task that another device already deleted is a `404` too. List and account deletion keep their `409`.
- *Update (2026-11-30, #83, owner decision):* creating a list when the account no longer exists was a `500` (547 on `FK_TaskLists_AspNetUsers_UserId`), with or without a race. The same translation makes it a `401` (`AccountNotFoundException`), like `GET` and `DELETE /auth/me`; the cookie is not removed, as there. Creating a task then stays a `404` (its list is gone).

---

## ADR-030: The reviewer's verdict is a required commit status
**Status:** Accepted (2026-11-30, owner decision)

**Context:** Merging deploys to production. GitHub showed PRs as ready once CI passed, because the reviewer agent's verdict was only a comment. #73, #76, #84 and #85 were merged before their review had passed. GitHub approvals don't help: all agents use the owner's account, and authors can't approve their own PRs.

**Decision:** The reviewer posts its verdict as the commit status `agent-review` on the commit it reviewed (`.claude/scripts/agent-review.mjs`, which refuses a commit that is no longer the PR's head). The owner makes it a required check on `main`, next to `ci-ok`. A new commit has no status, so it needs a new verdict. One exception: the coordinator may repeat a `success` on a merge commit whose first parent has that `success`, whose second parent is on `main`, which merged without conflicts or other edits, and whose `ci-ok` is green. This adds to ADR-007 (verdict as a comment) and ADR-023 (`ci-ok` stays the only required CI check).

**Alternatives:** (a) a label checked by a workflow: can be set from the GitHub page, but needs a workflow that removes it on every push; (b) a second GitHub account or App for the reviewer: real separation, more to set up and more secrets; (c) draft PRs until the review passes, or waiting for the coordinator's message: nothing blocks the merge.

**Consequences:** No workflow, package or secret. It prevents accidents, it is not a security boundary: every agent could set the status with the owner's account. Branch rules apply to the owner too, so an emergency merge needs the status set by hand with the script, or the check removed in the settings. With "up to date" also required, merging one PR means updating the other open ones and setting their status again.

- *Update (2026-12-01, review of #86):* alternative (c) is inaccurate about drafts. GitHub does block merging a draft; the gap is that anyone with write access can mark it ready in one click, and a new push does not make it a draft again.

---

## ADR-031: AI assistant: tool loop in our API with Microsoft.Extensions.AI
**Status:** Accepted (2026-12-01, owner; effective with the docs PR #99). Provider, region and data location: ADR-032.

**Context:** v2 adds a chat that works with the user's tasks (`docs/ai-assistant-brief.md`, SPEC 11; nothing is built yet). The owner wants the plainest design that is safe, and writes the core to learn it.

**Decision:**
- **.NET only, inside the existing API**, with **`Microsoft.Extensions.AI`** (`IChatClient` with function invocation). We host the tool loop. `IAssistantEngine` hides the engine; no configuration switch until a second engine exists.
- **Tools call the existing handlers** as the current user (`ICurrentUser`, never a user id argument), each call in its own DI scope: handlers share one `AppDbContext`, and a failed save would otherwise break the next one.
- **Deleting needs a click:** `delete_task` only asks; Confirm calls `DELETE /api/v1/tasks/{id}`. The next turn learns the result because the server checks whether the task still exists.
- **SSE over a streamed `POST`**, client-agnostic events, existing cookie, IANA time zone in the body.
- **Stored conversation:** one per user, one row per turn (message + answer), 25 turns (50 messages) stored and 10 (20 messages) sent. Unique indexes give "one turn at a time" and "a resend never runs twice" across replicas. No tool arguments or results are stored.
- **Streaming handler:** `ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>`: the checks are awaited, then the stream is returned. The handler interface needs **no exception**; what is special is only that the result is produced while it is read, inside the request's scope.
- **Budgets:** monthly, in nano-dollars, per user and app-wide; reserve the worst case with a conditional `UPDATE`, settle the difference (SPEC 11.9). Failed and cancelled calls keep their reservation, except a busy provider before any output (refunded). One per-user limit of $2 while only the owner has access; before others, back to about $0.10 plus an owner limit. A per-user rate limit of 10 per minute. **Access:** by user id in configuration, off by default; `403` when not allowed, the UI hides it.
- **The model's reach:** it edits and completes tasks without asking; only deletion is confirmed. In the first version stored notes are never sent to it and can't be changed by it.
- **Who writes what:** the owner writes tools, engine, `SendMessage`, the streaming endpoint, and the AI client and connection (registration, options, Azure credential, Foundry Bicep with guidance); agents explain step by step and review there, and write this code only when asked. Agents write tables, budget storage and budget client, rate limit, frontend, E2E and evals. The parts meet at `IChatClient` (SPEC 11.2). Every PR gets the reviewer and `agent-review`.
- **Packages (approved by the owner, 2026-12-01):**
  | Package | Project | License (read from the nuspec) | Why |
  |---|---|---|---|
  | `Microsoft.Extensions.AI.Abstractions` | Application | MIT | `IChatClient`, `ChatMessage`, `AIFunctionFactory` |
  | `Microsoft.Extensions.AI` | Infrastructure | MIT | function invocation pipeline |
  | `Anthropic.Foundry` 1.0.0 | Infrastructure | Apache-2.0 | Claude on Foundry. Brings `Anthropic` (Apache-2.0) and `Azure.Identity` (MIT; already in the app through `Microsoft.Data.SqlClient`) |

  Version: **10.11.x** for both Microsoft packages, because on .NET 10 the 11.x line brings 11.0 versions of `Microsoft.Extensions.*` into the app. Compile-checked in the review of the docs PR: 10.11.1 restores and compiles with `Anthropic.Foundry` 1.0.0 and EF Core 10.0.15, without any 11.x package. No npm package. Application Insights and OpenTelemetry are postponed.

**Alternatives:**
- *Claude Managed Agents* (the provider hosts loop and conversation): the conversation would live at the provider and tie us to it, and the owner would not learn the loop. Anthropic's documentation lists it as not supported for Claude in Microsoft Foundry.
- *The Anthropic SDK's own tool runner:* also in our process, but Anthropic-specific types would reach the core, and changing the provider (ADR-032) would mean rewriting it.
- *A hand-written loop on `IChatClient`:* small and very visible, one package less; but it is code we own for what the library does. The library needs several settings to be safe here (SPEC 11.6), so it is a close call: the owner chose the library provisionally and may revisit it after the first steps. It can replace the library behind `IAssistantEngine` without a contract change.
- *Semantic Kernel, LangChain/LangGraph, a Python service:* more to learn, deploy and secure for six tools.
- *Conversation and message tables with a lock column:* needs lock and clean-up code and can hold half a turn.
- *Deleting directly by chat:* a wrong or tricked model could destroy data. *A confirm endpoint for the chat:* a second deletion path, or a client report we would have to trust.
- *A rate limiter policy instead of an endpoint filter:* the limiter runs before authentication, so it can't see the user.

**Consequences:** One deployable, all rules stay in the handlers. The model can still create and change the user's tasks wrongly. Most cancelled or failed calls keep their reservation, so failures cost allowance. The per-user rate limit counts per replica. The turn time limits are not hard when SQL is slow (accepted, SPEC 11.7). The conversation is personal data: privacy page, account deletion and logging rules change with it. `CLAUDE.md` needs small edits by the owner (listed in the PR).

---

## ADR-032: AI provider: Claude Haiku 5.5 through Microsoft Foundry, in Sweden Central, for now
**Status:** Accepted (2026-12-01, owner, knowing the data location; effective with the docs PR #99)

**Context:** The app stores everything in France Central and says so (ADR-014, SPEC 7.8). The provider check in the brief (documentation, plus a local compile) found: no Claude model in France Central; in Sweden Central Haiku 5.5 as Global Standard. **EU processing is not guaranteed.** *Correction (2026-12-01):* the check first found only the Anthropic-hosted version there, because Microsoft's region table didn't list the other one. For this subscription Azure lists version 1 **and** version 2 in Sweden Central, both Global Standard, version 2 with its own quota named `...claude-haiku-5-5.Azure`. Microsoft's documentation calls version 1 "hosted on Anthropic infrastructure" and version 2 "hosted on Azure".

**Decision:**
- **Claude Haiku 5.5 through Microsoft Foundry "for now"**, with managed identity (`id-mytodoapp-api`, role `Cognitive Services User`), no key. **Version 2 (hosted on Azure), Global Standard, version pinned, no automatic upgrade.** That version 2 of Haiku 5.5 is the Azure-hosted one for our deployment is to be **confirmed at deployment**. To be **reconsidered before the assistant opens to other users**, which also needs email verification first.
- **Exception to "everything in France Central":** the Foundry resource is in `rg-mytodoapp`, region **Sweden Central**. Database and stored conversation stay in France Central.
- The privacy page says that chat and looked-up tasks may be processed outside the EU, **before** anyone is allowed (SPEC 11.15).
- **Role assignment:** the deploy identity may only assign AcrPull (ADR-005). The owner agreed to widen that condition once to AcrPull **and** `Cognitive Services User`, the latter **only for the API identity** (such conditions can name principal ids, per the documentation); Bicep then assigns the role on the Foundry resource only. The owner makes this change; the steps are part of the infrastructure issue. Until then ADR-005 is unchanged.
- **`disableLocalAuth: true`** on the Foundry resource, if Foundry supports it: `Cognitive Services User` also allows listing the account keys (Azure built-in role documentation); with local authentication off, keys are not accepted (to be confirmed in the infrastructure issue).
- **Where data goes (documentation, 2026-12-01):** for the Azure-hosted version Microsoft says prompts and outputs are processed on Azure infrastructure and never leave Azure; Anthropic is the seller and operator and an independent data processor. Anthropic says it stores retained content (including content flagged by its safety systems) on Azure, and operational data without content outside Azure. Global Standard is **not bound to the EU** (the only data zone for Claude is the US).
- The Claude deployment needs an organization name, country and industry (Marketplace terms). They must not be in the public repository: GitHub secrets and `@secure()` parameters (owner, 2026-12-01).

**Alternatives:** Small Azure OpenAI models (listed in France Central as Global Standard; EU Data Zone and prices not confirmed): the fallback, and the first option to look at when reconsidering. The Claude API directly: not chosen, because it would add a provider outside Azure and, as far as we know, a stored key. Assigning the role by hand: no wider condition, but a manual step outside Bicep.

**Consequences:** For allowed users, chat and looked-up tasks may be processed outside the EU, unlike everything else in the app. The quota is shared by the whole subscription, per model and version: Microsoft's table says 40 requests, 40,000 input and 8,000 output tokens per minute by default, while Azure reports a limit of 80 (unit not stated) for this subscription. Either limits how many people can chat at once. **Checked without deploying** (read with `az`, 2026-12-01): the offer is a paid Pay-As-You-Go one, the billing country is on the supported lists, and the Cognitive Services provider is registered. **The first deployment is still the proof.** **Not verified:** that version 2 is Azure-hosted for us, retention period and training terms as they apply to Foundry, a spending limit, the exact Bicep schema, whether Marketplace acceptance needs subscription rights that the deploy identity (scoped to the resource group) doesn't have, and any real call (streaming, tools, usage reporting).

*Update (2026-12-11, #140):* deployed by `deploy.yml` with Bicep and read back with `az`: version 2 of `claude-haiku-5-5`, format Anthropic, Global Standard, capacity 20, `NoAutoUpgrade`, state Succeeded, in Sweden Central; Microsoft's model table defines version 2 as hosted on Azure. `disableLocalAuth` is `true` on the account. The Marketplace terms were signed through `modelProviderData` by the deploy identity with resource-group rights only, and capacity 20 fit the quota. Not yet proven: a real call (no keys, streaming, tools, usage reporting).

*Update (2026-12-14, #116):* the owner verified in the Foundry portal that the deployment is version 2, Global Standard, which Microsoft's documentation defines as hosted on Azure. Retention and training were checked against Anthropic's terms: no training on customer content (Commercial Terms, section B); deleted within 30 days, flagged content up to 2 years. These are Anthropic's general terms: no Foundry-specific retention period is published. Both are no longer "Not verified"; the privacy page states them (SPEC 11.15).

---

## ADR-033: The deploy identity may also assign Cognitive Services User, only to the API identity
**Status:** Accepted (2026-12-11, owner; made by the owner in the portal, as agreed in ADR-032)

**Context:** The API calls Claude on Foundry with its managed identity (ADR-032), which needs the role `Cognitive Services User` on the Foundry resource. The deploy identity `gh-mytodoapp-deploy` could only assign AcrPull (ADR-005), so Bicep could not create that assignment. ADR-005 says the condition is widened only deliberately, through a new ADR.

**Decision:**
- The condition on the deploy identity's `Role Based Access Control Administrator` assignment (scope `rg-mytodoapp`) now allows, for both creating and removing role assignments: **AcrPull** for any principal (unchanged), **or** `Cognitive Services User` (`a97b65f3-24c7-4388-baec-2e87135dc908`) **only when the principal is the API identity** `id-mytodoapp-api`. Written in the advanced condition editor (code view); the portal's templates can't express a role limited to one principal next to an unlimited one, and the visual builder can't display it.
- The principal id is in the condition in Azure only, never in the repository.
- Bicep assigns the role on the Foundry resource only.
- **Exception to Bicep-only:** the owner gives their own account `Cognitive Services User` on the Foundry resource by hand, for local runs and evals with `az login`. The deploy identity may not assign it to the owner, and the owner's object id stays out of the repository.

**Alternatives:** Assigning the API's role by hand: a manual step outside Bicep and lost if the resource is recreated. The template "Constrain roles and principals": one principal list for all roles, so AcrPull would be limited too, or the new role could go to the web and migrate identities. A wider role such as `Azure AI User` or `Azure AI Developer`: more than calling the model needs.

**Consequences:** The deploy identity still cannot assign any other role, nor this role to anyone but the API identity. **Accepted limit:** the condition checks role and principal, not scope, so a Bicep change could give the API identity this role on the whole resource group; every Bicep change goes through a PR and review. If `id-mytodoapp-api` is ever recreated, its principal id changes and the owner must update the condition. The owner's own assignment is a manual step to repeat if the Foundry resource is recreated.

---

## ADR-034: Mobile app in bare React Native with a shared TypeScript package
**Status:** Proposed (2026-12-14; plan in `docs/mobile-subscription-plan.md`, waiting for the owner)

**Context:** The owner wants iOS and Android apps with the same features as the web app, against the same API (decisions of 2026-12-14). React Native has no DOM or CSS, so the UI can't be shared, but types, API calls, query hooks and logic can.

**Decision (proposed):**
- **Bare React Native CLI, no Expo** (owner, 2026-12-14). iOS builds by the owner's own pipeline; Android: owner to decide (plan Q9). No native builds in GitHub Actions; CI runs lint, typecheck and Jest for the app.
- Layout: `src/mobile/` (feature folders as in the web app) and `src/client-core/` (`@mytodoapp/client-core`: types, API calls over an injectable transport, query keys and options, hooks without UI, dates, SSE parser, texts). The web app consumes the package too.
- Consumption through **npm workspaces**, if a spike proves Metro, autolinking and the web Docker build work with it; otherwise TypeScript paths plus bundler aliases.
- The mobile app calls the public URL through nginx (ADR-009); no CORS and no topology change.

**Alternatives:** Expo (owner: no). Flutter or native apps (no code shared with the web). A wrapped PWA (store review risk, no in-app purchase). Copying code into the app (two copies to keep in sync).

**Consequences:** The web Docker build context moves to include `src/client-core`; compose, CI and deploy change with it, without behaviour change. New npm packages need approval (plan Q9). The API URL is fixed in each app build, so the custom domain (#46) should be settled before the first store release.

---

## ADR-035: Paid AI assistant: in-app purchases only, our own entitlement table, budgets per plan
**Status:** Proposed (2026-12-14; plan in `docs/mobile-subscription-plan.md`, waiting for the owner)

**Context:** The owner decided (2026-12-14) that using the AI assistant is what is paid, and that payments happen **only in the mobile apps** through App Store In-App Purchase and Google Play Billing, with **no payment provider on the web**. The budget code already looks limits up in one place (`IAssistantAccess`, SPEC 11.9) so plans can be added.

**Decision (proposed):**
- Plans `free` (small monthly allowance for everyone, once the assistant is open) and `plus` (an auto-renewable monthly subscription, bought in the app). The allowance stays per UTC month (SPEC 11.9).
- The entitlement belongs to the **MyTodoApp account** and applies on web, iOS and Android (Apple 3.1.3(b) allows this direction). The apps never mention buying elsewhere; the web may point to the apps.
- **Our own `Subscriptions` table is the source of truth** for the API. The assistant reads only this table, never a store or service during a chat. It is updated from verified server notifications (webhooks) and from a sync call after purchase or restore; webhook bodies are never trusted alone.
- App-wide limits: a **free pool** cap and a higher **hard cap** for all usage (plan Q2).
- **RevenueCat recommended** for store verification and notifications (free up to $2,500 monthly tracked revenue, then 1%, read 2026-12-14; whether on all of it or only above $2,500: to verify), behind our table; the alternative is our own implementation (plan Q8). Package approval follows the owner's choice.
- New secrets go GitHub secret → `@secure()` Bicep parameter → Container Apps secret, as for `AllowedUsers`.

**Alternatives:** Web payments (owner: no). Unlocking only on the platform of purchase (arguably against the spirit of Apple 3.1.2(a), and more complex). Asking RevenueCat or the stores during each chat (a runtime dependency and latency on every turn).

**Consequences:** Opening the assistant to everyone (email verification, consent, ADR-032 reconsidered) comes first. Store accounts, fees (about 15% at our size) and review rules apply. If RevenueCat is chosen, a US-based processor is added to the privacy page and store labels. Account deletion shows that a store subscription keeps billing until cancelled in the store. SPEC 7.8 and 11.9 / 11.11 change when accepted.

---

## ADR-036: Mobile sign-in with Identity bearer tokens beside the cookie
**Status:** Proposed (2026-12-14; plan in `docs/mobile-subscription-plan.md`, waiting for the owner). Would supersede the "cookie only" part of ADR-010 once accepted.

**Context:** ADR-010 keeps v1 cookie-only but scheme-agnostic so a mobile client can be added "with configuration + a new ADR". The mobile app (ADR-034) needs sign-in that fits secure device storage.

**Decision (proposed):**
- Enable ASP.NET Core Identity's **bearer tokens** (`MapIdentityApi` login without `useCookies`, and `/refresh`) **beside** the cookie. A policy scheme picks bearer when an `Authorization: Bearer` header is present, otherwise the cookie. The web keeps the cookie exactly as now.
- The mobile app stores the refresh token in the iOS Keychain / Android Keystore and keeps the access token in memory; on `401` it refreshes once, then signs out.
- Endpoints and handlers don't change (`RequireAuthorization()`, `ICurrentUser`). Login and refresh share the `auth` rate limit.

**Alternatives:** Own JWT with a refresh-token table (revocable, but more code and a new package). An OpenID Connect server or Entra External ID (more to run and learn). Cookies in the native app (no secure storage).

**Consequences:** The tokens are Identity's own format, not JWT (Microsoft: meant for simple scenarios). Sign-out doesn't revoke them on the server; a copied refresh token stays valid until it expires (14 days by default) or, **to verify**, the security stamp changes, like today's cookie (SPEC 7.2). An issued **access token** is not re-checked and stays valid until it expires (1 hour by default), against 5 minutes for the cookie; a shorter `BearerTokenExpiration` (e.g. 15 minutes) is to be tried in the spike. SPEC 4.4, 7.1, 8 and 10.2 change when accepted.

---

## ADR-037: Task times and durations as local wall-clock time; calendars only through an "Add to Google Calendar" link
**Status:** Accepted (owner, 2026-12-15: all recommendations of `docs/task-time-calendar-plan.md`, answers recorded there). Proposed 2026-12-14 by the architect, revised 2026-12-15 after the owner's decision to defer the calendar feed. The backend part is built (#160); the rest follows in #159 and #161 to #165. *Numbering:* PR #157 proposes ADR-034 to ADR-036 and also appends to the end of this file; whichever PR merges second resolves that conflict, and if this one merges first, ADR-037 stands before 034–036 in the file (harmless).

**Context:** The owner wants tasks to get an optional **time and duration**, so that they can become real time blocks in a calendar, without any Google sign-in, OAuth or Google app review. The assistant must be able to set and change date, time and duration; the owner writes the tool changes (ADR-031). Today, due dates are `DateOnly` and "today" is computed per request from the browser's IANA time zone; no time zone is stored (ADR-013).

**Decision:**
1. **Time is a local wall-clock time, stored without a time zone.** `TodoTask` gets `DueTime` (`TimeOnly?`, SQL `time(0)`, minutes only) and `DurationMinutes` (`int?`, 5 to 1,440). A time needs a date; a duration needs a time; `null` duration means "not given" (30 minutes where a length is needed). The app shows the time as entered ("09:30") in every time zone, like the date. Rules live in the domain (`TodoTask.Create` / `Update`). The server never converts the time, so it needs **no stored time zone**.
   - **Deliberate exception to `CLAUDE.md` "Store times as UTC":** that rule is about instants (`CreatedAt`, `UpdatedAt`, `CompletedAt`, assistant and usage timestamps), which stay UTC. A due time is a wall-clock value like the due date (ADR-013). `CLAUDE.md` was not changed by the planning PR; with the backend issue (#160) the owner updates the line, e.g. "Store instants as UTC; due dates and due times are local wall-clock values (ADR-013, ADR-037)".
2. **"Add to Google Calendar"** is a plain link built in the frontend from the saved task (`https://calendar.google.com/calendar/render?action=TEMPLATE&text=...&dates=...&ctz=<browser zone>`): all-day without a time, a time block with one (duration or 30 minutes). No backend, no Google API, no notes. It is a copy; later changes don't reach Google.
3. **Contract changes are additive** (`dueTime` as `"HH:mm"`, `durationMinutes`). For `PUT /tasks/{id}`, "missing = keep the stored value, explicit `null` = clear" for these two properties only, and explicit clears cascade to missing dependent fields (plan Q12 (a), chosen), because old app versions (PWA tabs for hours, the store apps of PR #157 for months) don't send them.
4. **Sorting:** within one date, timed tasks come first, by time; then untimed ones; then priority and creation time as today (SPEC 5.4).
5. **Assistant:** the owner adds `dueTime` / `durationMinutes` (and clear flags) to `create_task` and `update_task`; `create_tasks` (#154) gets **no** time.

**Alternatives:**
- *Store a UTC instant* (`DueAt`): exact for one zone, but the wall-clock meaning is lost: after travel or a DST change "dentist at 10:00" shows 09:00 or 11:00, and a task's date could change with the zone, which breaks Today/Upcoming (ADR-013 compares dates). Rejected.
- *Store a zone per task or per user:* only needed to place times on an absolute timeline without a browser, which nothing does now (the Google link uses the browser's zone). Can be added later without changing the stored wall-clock time.
- **A private, subscribable calendar feed (ICS link), deferred by the owner (2026-12-15).** Planned and reviewed in the earlier commits of PR #158. Why not now:
  - *Cost:* calendar apps poll on their own schedule (Outlook.com about every 3 h, Outlook on the web about every 6 h, Apple down to every 5 min). A feed read from SQL wakes the free-offer database each time (≥ about 450 of 100,000 vCore-seconds a month per wake; about 220 wakes use up the month and **pause the database for every user until the 1st**, SPEC 10.1). Even served without SQL, a 5-minute poll keeps the web and API containers awake: about **$33.50 a month** at active rates (hours-long polling: about $0).
  - *Risk:* a secret link that shows task titles to anyone who has it, copies kept by the calendar provider after revocation.
  - *Infrastructure and complexity:* a storage account, a wider role condition for the deploy identity, the `Azure.Storage.Blobs` package, an anonymous endpoint, nginx log changes.
  - *A future version would need at least:* ICS snapshots in Blob Storage written on change (never read SQL on a fetch); write rules so a file never outlives its row (overwrite only with `If-Match`, create only on create/regenerate then re-check, delete before and after commit); a concurrency token on the feed row (`TokenHash`) for same-row races (found in the third review); a per-user switch checked at fetch time; and an alert on the remaining free allowance. Revisit with a new ADR.
- *Google Calendar API with OAuth* (real sync): needs Google sign-in and Google's verification; ruled out by the owner.

**Consequences:**
- Migration: two nullable columns on `Tasks`; additive, backward compatible (SPEC 10.5). No new Azure resource, package or endpoint.
- **Old clients:** with Q12 "missing = keep" (chosen), old app versions can't clear a time by accident. The update request tells "missing" from `null` with property setters that record that the property was in the body (no new package), and `UpdateTaskCommand` carries a small `Optional<T>` (Domain/Common) whose default means "keep", so callers that don't know about times, like the assistant's `update_task`, keep them unchanged.
- **Old cached responses** (service worker, up to 7 days) have no `dueTime`; the frontend reads a missing field as `null`.
- Calendar entries are one-off copies in Google only; nothing appears automatically, and Outlook and Apple users get nothing (accepted by the owner).
- The Google template link is not documented by Google (parameters from a community reference checked against the live editor on 2026-08-19); if Google changes it, the button breaks but nothing else does.
- The privacy page says what the button sends to Google, and the assistant section mentions times.
