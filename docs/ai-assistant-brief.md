# Brief: AI Assistant feature for MyTodoApp

> For the coding agents and the owner. Read this together with `CLAUDE.md`, `docs/SPEC.md`, `docs/DECISIONS.md` and `docs/LEARNINGS.md`.
> **No code and no issues until the owner approves the docs PR** (see "Order of work").
> Updated 2026-12-01 with the owner's decisions and the provider check, and with what the docs PR settles. **`docs/SPEC.md` section 11 has the exact contract; where this brief is shorter, the SPEC wins.** "Changed by the docs PR" (end) lists every change to the first version of this brief.

## Goal

Add an in-app AI assistant. The user chats with it ("add buy milk to Groceries for Friday", "what's due today?", "mark the dentist task done") and it acts through the app's existing use cases. Web first; a React Native app will use the same backend later.

## Who writes what

The owner writes the **core** to learn it: tools, engine, `SendMessage`, and the streaming endpoint (marked **Owner** below). Agents explain, answer questions and review there, and write core code **only when the owner asks**. Agents write the rest. Every PR gets the reviewer and the `agent-review` status.

## Decisions (recorded as ADR-031 and ADR-032)

1. **.NET only**, inside the existing API. No Python, LangChain, LangGraph or separate AI service.
2. **Microsoft.Extensions.AI** (`IChatClient` with function invocation) as the AI abstraction. No Semantic Kernel or other agent framework without the owner's approval.
3. **Tools call existing Application handlers directly**, not the HTTP API.
4. **The agent acts as the current user.** Tools never take a `userId`; the user comes from `ICurrentUser`.
5. **Tasks are deleted only after Confirm.** `delete_task` never deletes. It emits `confirmationRequired`; Confirm calls the existing `DELETE /api/v1/tasks/{id}`. Lists can't be deleted by chat.
6. **`IAssistantEngine`** hides the engine. No configuration switch until a second engine exists.
7. **Client-agnostic contract.** `/api/v1` is the version; clients ignore unknown event types.
8. **Transport:** SSE over a streamed `POST`. Test React Native streaming before the mobile app.
9. **Sign-in:** the existing cookie. Endpoints use `RequireAuthorization()` and `ICurrentUser` only, so tokens can be added with the mobile app.
10. **Time zone:** IANA id in the request body, validated like the existing `timeZone` parameter.
11. **Chat storage:** one conversation per user, last 50 messages stored, last 20 sent to the model, a Clear action, deleted with the account.
12. **Budgets** (see below). **Access:** only the owner at first, by user id in configuration (off by default). Open to everyone only after email verification exists.
13. **Provider (decided by the owner, 2026-12-01):** Claude Haiku 5.5 through Microsoft Foundry **for now**, knowing that EU processing is not guaranteed. To be reconsidered before opening to other users. Fallback: Azure OpenAI. **Not confirmed yet:** the Azure subscription's offer and billing country.

## Provider check (2026-12-01, documentation plus a local compile; nothing created in Azure)

| Question | Result |
|---|---|
| `IChatClient` on the Foundry client | **Compiles** with `Anthropic.Foundry` 1.0.0 and `Microsoft.Extensions.AI` 11.0.1 on .NET 10, including function invocation; in the review of the docs PR also with 10.11.1 and EF Core 10.0.15. No real call was made; streaming, tools and usage against Foundry are untested |
| No stored key | Documented: Entra ID, scope `https://ai.azure.com/.default`, role `Cognitive Services User`; the C# credential class accepts an Azure `TokenCredential` |
| Region | France Central offers no Claude model. Sweden Central lists Haiku 5.5 only as Anthropic-hosted Global Standard |
| **Where data is processed** | **Not guaranteed in the EU.** For Anthropic-hosted models, data may be processed outside Azure and outside the region. Claude has no EU data zone |
| Subscription | Paid pay-as-you-go needed. Free trial, student, credit-only and CSP subscriptions are excluded. **Owner to check the subscription's offer** |
| Quota (pay-as-you-go) | 40 requests, 40,000 input and 8,000 output tokens per minute for the whole subscription |
| Bicep | Documented, including automatic Marketplace acceptance (organization name, country, industry are required inputs). Exact resource schema not read |
| Price | Claude API: $0.10 input / $0.50 output per million tokens up to 100K prompt tokens. That Foundry charges the same is inferred |
| Fallback | Small Azure OpenAI models are listed in France Central (Global Standard). EU Data Zone availability and prices were not confirmed |

## Architecture

```
React chat page (features/assistant)
   │  POST /api/v1/assistant/messages  (SSE response)
   ▼
Api/Assistant/  ── auth, access, rate limit, streams AssistantEvents
   ▼
Application/Assistant/SendMessage/  ── loads history, calls IAssistantEngine, saves messages
   ▼
DotNetAssistantEngine (IChatClient + tools) ◄──► LLM (managed identity)
   │                          └─ budget check around every model call
   ▼
Tools ──► existing handlers (CreateTask, GetTodayTasks, ...) ──► Azure SQL
```

## Folder layout

Shared types of a feature go in `<Feature>/Common/` (SPEC 10.3).

```
Domain/Assistant/            AssistantTurn.cs, AssistantUsage.cs, AssistantAppUsage.cs,
                             AssistantLimitReachedException.cs
Application/Assistant/
  Common/                    IAssistantEngine.cs, AssistantEvent.cs, DotNetAssistantEngine.cs,
                             TaskTools.cs, IAssistantBudget.cs, IAssistantAccess.cs,
                             assistant-system.md (embedded)
  SendMessage/               SendMessageCommand.cs, SendMessageHandler.cs
  GetConversation/  ClearConversation/  GetAssistantStatus/
Infrastructure/Assistant/    IChatClient pipeline, budget client, EF configurations
Api/Assistant/               AssistantEndpoints.cs, SendMessage/...
frontend/src/features/assistant/
```

- Not `ChatMessage`: that name belongs to Microsoft.Extensions.AI.
- Application references only `Microsoft.Extensions.AI.Abstractions` (it contains `IChatClient`, `ChatMessage` and `AIFunctionFactory`). The pipeline with `UseFunctionInvocation()` is built in Infrastructure.
- `SendMessageHandler` is `ICommandHandler<SendMessageCommand, IAsyncEnumerable<AssistantEvent>>`: checks first, then the stream (no exception to the interface needed).

## Event contract (v1; exact JSON in SPEC 11.5)

| Event | Payload |
|---|---|
| `textDelta` | `{ text }` |
| `toolCalled` | `{ tool, status }` |
| `confirmationRequired` | `{ action: "deleteTask", taskId, summary }`. The **server** checks ownership and writes `summary` from the stored task, never from model text |
| `dataChanged` | `{ resources }`. Sent as soon as a tool changed data, even if the turn fails later |
| `error` | `{ title, detail }`, no internal messages. Before the stream starts, errors are normal ProblemDetails responses |
| `done` | `{ turnId }` |

## Tools (v1; arguments and results in SPEC 11.6)

| Tool | Calls | Notes |
|---|---|---|
| `get_lists` | `GetTaskLists` | |
| `get_tasks` | `GetTodayTasks`, `GetUpcomingTasks`, `GetCompletedTasks`, `GetListTasks` | a view, or a list (needed for open tasks without a date) |
| `create_task` | `CreateTask` | no list given → Inbox; unknown list → the assistant asks |
| `update_task` | `GetTask` + `UpdateTask` | reads first, because `UpdateTask` replaces every field |
| `complete_task` | `CompleteTask` | |
| `delete_task` | `GetTask` | emits `confirmationRequired` only |

- Tool results: at most 50 tasks and only the fields needed (id, title, due date, priority, list); say when there are more. Notes are sent only when asked for, for at most 10 tasks.
- Domain exceptions and bad values become short tool results the model can explain; unexpected ones end the turn at once with a generic `error` and are logged (needs `MaximumConsecutiveErrorsPerRequest = 0` and optional parameters, SPEC 11.6).

## Rules

- **Prompt:** includes today's date from `TimeProvider` in the user's time zone.
- **Limits per turn:** message up to 2,000 characters, 5 tool calls counted by our own code (the library's `MaximumIterationsPerRequest` counts rounds; default 40 in 11.0.1), at most 1,000 output tokens per model call, 60 seconds (not a hard limit, SPEC 11.7).
- **One turn at a time** per user. The client sends a message id; a resend must not run the turn twice.
- **Cancel:** a disconnect stops the model call; finished tool actions stay done, and the conversation stays consistent.
- **Security:** titles, notes and other tool results are data, never instructions. Chat text is shown as plain text. No credentials in code or config.
- **Logging:** tool name, status, duration and token counts. **Never prompt, message or task content, at any level** (SPEC 7.7); check that library logging and tracing don't include it.
- **Privacy:** update the Privacy page (what is sent, to whom, where it may be processed, how long chats are kept).
- **Account deletion** removes conversation, messages and usage explicitly by key (ADR-029).
- **nginx:** no buffering for the assistant route, through the response header `X-Accel-Buffering: no` (no config change). Limits: turn 60 s < nginx 120 s < Container Apps 240 s.
- **Frontend:** off when offline or not allowed; accessible; messages announced politely.

## Budgets

- Monthly per user **$0.10**, whole app **$10**, the owner's own limit set in configuration (e.g. $2). Counted as cost from reported tokens; prices in configuration.
- **Reserve** the worst case before each model call, **settle** afterwards. A cancelled stream whose usage is unknown keeps its reservation. Parallel requests must not bypass a limit.
- Over the limit: a clear message with the reset date; the rest of the app keeps working. The UI shows a percentage, not money.
- The allowance is looked up in one place, so paid plans can be added later.
- Plus a per-user rate limit on the endpoint (10 per minute) and a spending limit at the provider, if available.

## Testing

- Unit tests for each tool, the engine and `SendMessageHandler` with a fake `IChatClient`; budget tests for parallel requests.
- Integration tests: happy path, unauthenticated, not allowed, over budget, another user's tasks and chat not reachable.
- `tests/assistant-evals.json` (prompt → expected tool and arguments), run by hand against a real model with a spending cap. Not in CI.

## Packages to approve in the docs PR (ADR-031)

`Microsoft.Extensions.AI`, `Microsoft.Extensions.AI.Abstractions` (MIT), `Anthropic.Foundry` (Apache-2.0 per NuGet; it brings `Anthropic`, Apache-2.0, and `Azure.Identity`, MIT). Proposed line for the Microsoft packages: 10.11.x instead of 11.x (stays on the .NET 10 package line). Application Insights and OpenTelemetry packages are postponed.

## Order of work (one issue → one branch → one PR)

| # | Issue | Who | Done when |
|---|---|---|---|
| 1 | Docs: this brief, ADR-031, ADR-032, SPEC 11, packages | Architect | Owner approves |
| 2 | Turn table (message + answer) | Agent | Trimmed to 25 turns (50 messages); one running turn per user; deleted with the account; migration is backward compatible (SPEC 10.5) |
| 3 | Usage table and budget | Agent | Reserve and settle; limits hold with parallel requests (after 2: both add migrations) |
| 4 | Events, tools, engine | **Owner** | Fake model only; 5-call limit; delete never deletes |
| 5 | Send / Get / Clear conversation, status | **Owner** (`SendMessage`), agent (rest) | Other users' chats are never visible; a failed turn leaves a consistent conversation |
| 6 | AI client and Bicep | Agent | Managed identity, no secrets, off by default |
| 7 | Streaming endpoint (**Owner**); rate limit filter and service worker exclusion (agent) | Both | Streams through nginx; 401, 403, 429 and over-budget answers defined |
| 8 | Chat screen | Agent | Accessible, mobile, Confirm card, data refreshes |
| 9 | E2E with a fake model, Privacy page | Agent | Journeys and axe pass |
| 10 | Evals | Agent | Results by model, with cost |

Then the owner tries it before anyone else gets access.

**Learning step before 4 (Owner):** a practice console app outside this repo: one model, one fake `create_task` tool, the key (if any) in `dotnet user-secrets`.

## Settled in the docs PR

1. **Provider:** decided (Decision 13).
2. **Confirm or Cancel:** nothing is reported back. At the next message the server checks whether the task still exists and tells the model (SPEC 11.6).
3. **Foundry resource:** Sweden Central, in `rg-mytodoapp` (ADR-032). Approving the PR approves this exception.
4. **Answer limit:** 1,000 output tokens per model call. **Setting:** `Assistant:AllowedUsers` (ids, empty = off). **403**, and the UI hides the feature through the status endpoint.

## Changed by the docs PR (for the owner's approval)

| First version | Now | Why |
|---|---|---|
| Conversation and message tables (layout, issue 2) | one row per turn; 50 messages = 25 turns, 20 = 10 turns | no lock code, no half-stored turns |
| One usage type in the layout | two (per user, app-wide), plus `IAssistantBudget`, `IAssistantAccess`, `AssistantLimitReachedException` | the app total must survive account deletion; layout made complete |
| `SendMessageHandler` as an exception to `ICommandHandler` | a normal handler that returns the stream | simpler, and errors before the stream work by themselves |
| `done` with `conversationId`, `messageId` | `done` with `turnId` | one conversation per user |
| nginx: no buffering for the route, check the limits | a response header, no config change; limits checked | no second copy of the proxy settings |
| `get_tasks` without priority | with priority | "what is urgent?" can be answered |
| notes when asked for (up to 50 tasks) | notes for at most 10 tasks | notes are long |
| unexpected exceptions end the turn (no settings named) | the same, at once, with the library settings it needs; bad values are short results | the library retries by default |
| "a maximum answer length" | 1,000 output tokens per model call | was open |
| no time limit | 60 seconds per turn | below the proxy limits |
| issue 7: rate limit and nginx | rate limit **filter** and service worker exclusion | the limiter can't see the user; the worker caches GETs |
| one ADR-031 | ADR-031 and ADR-032 (provider and data location) | clearer |
| provider "if the owner accepts"; items to settle | decided and settled (above) | owner, 2026-12-01 |
| packages without a version line | 10.11.x proposed; licenses of `Anthropic` and `Azure.Identity` named; second compile check noted | stays on the .NET 10 package line |
| chat panel | chat page | simpler |
| this brief alone | SPEC 11 has the exact contract and wins | one source of truth |

SPEC 11 fills in what the first version left open. What a user or client would notice: one deletion card per turn; `toolCalled` once, after the tool ran; no heartbeats; a resend answers `409` and never runs again; reading and clearing the chat needs only sign-in; inputs over 100,000 bytes are refused; months are UTC; failed calls keep their reservation; the rate limit counts per replica.

Approving the PR approves these. Still open: the questions in the PR description.

## Out of scope for now

Python services, LangChain/LangGraph/LangSmith, voice, push messages, payments, the React Native app, multi-agent workflows, bulk operations, deleting lists.
