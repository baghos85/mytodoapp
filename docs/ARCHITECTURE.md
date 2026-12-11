# MyTodoApp: Architecture Overview

A one-page map of how the app is built and where each detail is written down. This page **links** to the sources and doesn't repeat them: the full architecture is in [SPEC §10](SPEC.md#10-architecture), the reasons are in [DECISIONS.md](DECISIONS.md), and the code is in `infra/` and `.github/workflows/`. If this page and a source disagree, the source is right; fix this page.

## 1. The big picture

```
Browser (React SPA + service worker)
   │  HTTPS, one origin
   ▼
ca-mytodoapp-web     nginx, external ingress
   ├─ /         → static SPA
   └─ /api/*    → reverse proxy ──► ca-mytodoapp-api   ASP.NET Core .NET 10, internal ingress only
                                         │  managed identity (no passwords)
                                         ▼
                                  Azure SQL serverless, free offer (Entra-only auth)

caj-mytodoapp-migrate   Container Apps Job: runs EF Core migrations before each new version goes live
acrmytodoapp<sfx>       container images (tagged with the commit SHA)
log-mytodoapp           logs from all containers
aif-mytodoapp-<sfx>     Foundry: Claude Haiku 5.5 for the AI assistant, Sweden Central, no keys
```

Everything is in resource group **`rg-mytodoapp`** (France Central), except the Foundry resource: same resource group, Sweden Central (ADR-032). Full diagram and resource table: [SPEC §10.1](SPEC.md#101-runtime-overview).

**How a request flows:** the browser only ever talks to the web container. nginx serves the SPA and forwards `/api/*` to the API over the environment's internal network. The API signs users in with an ASP.NET Core Identity cookie, which stays first-party because there is only one origin. The API reads and writes Azure SQL with its own managed identity. Details: [SPEC §10.2](SPEC.md#102-request-and-auth-flow).

## 2. Key decisions

| Topic | In one line | Read |
|---|---|---|
| Stack and hosting | .NET 10 + React + Azure SQL on Azure Container Apps; API and web in separate containers | ADR-001 |
| Backend structure | Clean Architecture + light CQRS (own handler interfaces, no MediatR), `<Feature>/<Action>/` folders | ADR-002, [SPEC §10.3](SPEC.md#103-backend-solution-structure) |
| One origin | nginx proxies the API; API has internal ingress only; no CORS | ADR-009 |
| Azure resources | names, sizes, scale to zero, SQL free offer, one identity per app | ADR-017 |
| Migrations | EF Core bundle run by a separate job, so the API needs no schema rights | ADR-018, [SPEC §10.5](SPEC.md#105-database-migrations-adr-018) |
| SQL access | Entra-only, managed identities, admin group; no passwords | ADR-019, [SPEC §10.6](SPEC.md#106-azure-sql-authentication-adr-019) |
| Deploying | only GitHub Actions with OIDC, trusted for `main` only | ADR-005 |
| CI/CD shape | `ci-ok` as single required check; deploy order core → images → apps → migrate → API → web → smoke test | ADR-023, [SPEC §10.10](SPEC.md#1010-cicd-adr-023) |
| Local development | `docker compose up` reproduces the production layout | ADR-024 |
| AI assistant (v2) | tool loop inside our API with Microsoft.Extensions.AI; Claude Haiku through Foundry | ADR-031, ADR-032, [SPEC §11](SPEC.md#11-v2-ai-assistant-planned-not-built-yet) |

## 3. How we got here

| When | Step | Where to look |
|---|---|---|
| 2026-11-27 | The owner chose the idea, stack, hosting and region | [SETUP_PLAN.md](../SETUP_PLAN.md) "Project Info" |
| 2026-11-27 | Phase 1: resource group, budget alert, OIDC identity for GitHub Actions (the last manual Azure steps) | SETUP_PLAN Phase 1, ADR-005 |
| 2026-11-27 | Phase 2–3: `CLAUDE.md`, agents, guardrails, first ADRs (001–008) | SETUP_PLAN Phase 2–3, PR #1 |
| 2026-11-27 | Phase 4: architect wrote the spec (PR #2, #3) and the architecture with ADR-009 to ADR-025 (PR #4); the owner reviewed and answered open questions (PR #15) | SPEC §1–10 |
| 2026-11-27 | Phase 5: devops agent wrote Bicep, Dockerfiles and workflows; first deployment | PR #16, #17 |
| 2026-11-28 → 2026-12-01 | Phase 6: agents built v1 through issues and PRs; v1 deployed | SETUP_PLAN Phase 6 |
| 2026-12-01 → | v2: AI assistant planned (PR #99) and being built (issues #101–#116) | ADR-031, ADR-032, [ai-assistant-brief.md](ai-assistant-brief.md) |

## 4. Suggested reading order

1. **This page**, for the map.
2. [SPEC §10.1](SPEC.md#101-runtime-overview) and [§10.2](SPEC.md#102-request-and-auth-flow): what runs where, and how a request gets through.
3. ADR-009, ADR-017, ADR-018, ADR-019, ADR-023 in [DECISIONS.md](DECISIONS.md): why it is built this way, and the alternatives we turned down.
4. The code: [infra/core.bicep](../infra/core.bicep) (shared resources), [infra/apps.bicep](../infra/apps.bicep) (apps and job), [infra/modules/](../infra/modules/), then [deploy.yml](../.github/workflows/deploy.yml) to see the order.
5. [SPEC §10.3](SPEC.md#103-backend-solution-structure) and [§10.8](SPEC.md#108-frontend-architecture) when working on application code.
6. [LEARNINGS.md](LEARNINGS.md): mistakes we made, so we don't repeat them.

## Keeping this page current

Update this page in the same PR when an ADR changes the big picture: a new Azure resource, a new container, a change to the request flow or the deploy order, or a new phase. Smaller changes belong only in SPEC and DECISIONS.
