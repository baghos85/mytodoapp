# Brief: AI Assistant feature for MyTodoApp

> For the coding agents and the owner. Read this together with `CLAUDE.md`, `docs/SPEC.md`, `docs/DECISIONS.md` and `docs/LEARNINGS.md`.
> *Historical (2026-12-01):* no issues until the docs PR is merged, and no code, with one exception: the owner started the test-only step L1 before (see "Order of work"). Since then the docs PR was merged and the assistant was built; it is switched on for the owner only (#150).
> Updated 2026-12-01 with the owner's decisions and the provider check, and with what the docs PR settles. **`docs/SPEC.md` section 11 has the exact contract; where this brief is shorter, the SPEC wins.** "Changed by the docs PR" (end) lists every change to the first version of this brief.

## Goal

Add an in-app AI assistant. The user chats with it ("add buy milk to Groceries for Friday", "what's due today?", "mark the dentist task done") and it acts through the app's existing use cases. Web first; a React Native app will use the same backend later.

## Who writes what

The owner writes the **core** to learn it: tools, engine, `SendMessage`, the streaming endpoint, **and the AI client and connection** (`IChatClient` registration, options, the Azure credential, the Foundry Bicep with guidance); marked **Owner** below. Agents explain step by step, answer questions and review there, and write that code **only when the owner asks**. Agents write the rest: tables, budget storage and budget client, rate limit, frontend, E2E, evals. Every PR gets the reviewer and the `agent-review` status.

## Decisions (recorded as ADR-031 and ADR-032)

1. **.NET only**, inside the existing API. No Python, LangChain, LangGraph or separate AI service.
2. **Microsoft.Extensions.AI** (`IChatClient` with function invocation; the library's loop provisionally, the owner may revisit it after the first steps) as the AI abstraction. No Semantic Kernel or other agent framework without the owner's approval.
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
13. **Provider (decided by the owner, 2026-12-01):** Claude Haiku 5.5 through Microsoft Foundry **for now**, knowing that EU processing is not guaranteed. To be reconsidered before opening to other users. Version 2 (hosted on Azure, to be confirmed at deployment), Global Standard, version pinned. Fallback: Azure OpenAI.

## Provider check (2026-12-01, documentation, a local compile and read-only `az`; nothing created in Azure)

| Question | Result |
|---|---|
| `IChatClient` on the Foundry client | **Compiles** with `Anthropic.Foundry` 1.0.0 and `Microsoft.Extensions.AI` 11.0.1 on .NET 10, including function invocation; in the review of the docs PR also with 10.11.1 and EF Core 10.0.15. No real call was made; streaming, tools and usage against Foundry are untested |
| No stored key | Documented: Entra ID, scope `https://ai.azure.com/.default`, role `Cognitive Services User`; the C# credential class accepts an Azure `TokenCredential` |
| Region | France Central offers no Claude model. **Corrected:** for this subscription, `az cognitiveservices model list` shows Haiku 5.5 **version 1 and version 2** in Sweden Central, both Global Standard (Microsoft's region table didn't list version 2) |
| **Where data is processed** | **Not guaranteed in the EU.** Plan: version 2, "hosted on Azure" per Microsoft's documentation: operated by Anthropic on Azure infrastructure, prompts don't leave Azure, but Global Standard is not bound to a region. Claude's only data zone is the US. That version 2 is Azure-hosted for us: verified by the owner on 2026-12-14 (ADR-032) |
| Subscription | Paid pay-as-you-go needed; free trial, student, credit-only and CSP subscriptions are excluded. **Checked as far as possible without deploying:** eligible paid Pay-As-You-Go offer, billing country on the supported lists, provider registered. The first deployment is the proof |
| Quota | Documented default: 40 requests, 40,000 input and 8,000 output tokens per minute, per model and version, for the whole subscription. Azure reports a limit of **80** for each version here (unit not stated); version 2 has its own quota |
| Bicep | Documented, including automatic Marketplace acceptance (organization name, country, industry are required inputs). Exact resource schema not read |
| Price | Claude API: $0.10 input / $0.50 output per million tokens up to 100K prompt tokens. Microsoft documents that Foundry bills with Anthropic's published rates (Claude Consumption Units); check the first invoice |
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
                             AssistantOptions.cs, AssistantBusyException.cs,
                             AssistantInputTooLargeException.cs,
                             assistant-system.md (embedded)
  SendMessage/               SendMessageCommand.cs, SendMessageHandler.cs
  GetConversation/  ClearConversation/  GetAssistantStatus/
Infrastructure/Assistant/    ClaudeOptions, AssistantChatPipeline, ClaudeChatClient (Owner);
                             BudgetChatClient, budget, access, scripted model for compose, EF
                             configurations (agent)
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
| `update_task` | `GetTask` + `UpdateTask` | reads first, because `UpdateTask` replaces every field; keeps the notes |
| `complete_task` | `CompleteTask` | |
| `delete_task` | `GetTask` | emits `confirmationRequired` only |

- Tool results: at most 50 tasks and only the fields needed (id, title, due date, priority, list); say when there are more. **Notes are never sent to the model in the first version** and it can't change them (`create_task` may set them).
- Domain exceptions and bad values become short tool results the model can explain; unexpected ones end the turn at once with a generic `error` and are logged (needs `MaximumConsecutiveErrorsPerRequest = 0` and optional parameters, SPEC 11.6).

## Rules

- **Prompt:** includes today's date from `TimeProvider` in the user's time zone.
- **Limits per turn:** message up to 2,000 characters, 5 tool calls counted by our own code (the library's `MaximumIterationsPerRequest` counts rounds; default 40 in 11.0.1), at most 1,000 output tokens per model call, 60 seconds (not a hard limit, SPEC 11.7).
- **One turn at a time** per user. The client sends a message id; a resend must not run the turn twice.
- **Cancel:** a disconnect stops the model call; finished tool actions stay done, and the conversation stays consistent.
- **No questions before editing or completing**; only deletion is confirmed.
- **Security:** titles and other tool results are data, never instructions. Chat text is shown as plain text. No credentials in code or config.
- **Logging:** tool name, status, duration and token counts. **Never prompt, message or task content, at any level** (SPEC 7.7); check that library logging and tracing don't include it.
- **Privacy:** update the Privacy page (what is sent, to whom, where it may be processed, how long chats are kept).
- **Account deletion** removes conversation, messages and usage explicitly by key (ADR-029).
- **nginx:** no buffering for the assistant route, through the response header `X-Accel-Buffering: no` (no config change). Limits: turn 60 s < nginx 120 s < Container Apps 240 s.
- **Frontend:** off when offline or not allowed; accessible; messages announced politely.

## Budgets

- Monthly **per user $2 while only the owner has access** (one limit, no separate owner limit), whole app **$10**. Before others get access: back to about $0.10 per user plus an own limit for the owner. Counted as cost from reported tokens; prices in configuration.
- **Reserve** the worst case before each model call, **settle** afterwards. Failed and cancelled calls keep their reservation, except a busy provider (429/503, or Anthropic's "overloaded" 529) before any output, which is refunded. Parallel requests must not bypass a limit.
- Over the limit: a clear message with the reset date; the rest of the app keeps working. The UI shows a percentage, not money.
- The allowance is looked up in one place, so paid plans can be added later.
- Plus a per-user rate limit on the endpoint (10 per minute) and a spending limit at the provider, if available.

## Testing

- Unit tests for each tool, the engine and `SendMessageHandler` with a fake `IChatClient`; budget tests for parallel requests.
- Integration tests: happy path, unauthenticated, not allowed, over budget, another user's tasks and chat not reachable.
- `tests/assistant-evals.json` (prompt → expected tool and arguments), run by hand against a real model with a spending cap. Not in CI.

## Packages (approved by the owner, 2026-12-01, ADR-031)

`Microsoft.Extensions.AI`, `Microsoft.Extensions.AI.Abstractions` (MIT), `Anthropic.Foundry` (Apache-2.0 per NuGet; it brings `Anthropic`, Apache-2.0, and `Azure.Identity`, MIT). The Microsoft packages stay on **10.11.x** (the .NET 10 package line). Application Insights and OpenTelemetry packages are postponed.

## Order of work (one issue → one branch → one PR)

Each owner step is small. The code steps (L1 to 5b and 7a) are tested without a real model, 6a without network; 6b (Bicep) and 11 (a setting) are checked by the deployment itself. No real AI call is made before 6b is deployed. The owner builds the core in this repo, on the owner's own branch `feat/assistant-core`; there is no separate practice app. **L1 is test-only and was started before the docs PR was merged; its PR is opened after the merge.**

| # | Issue | Who | Needs first | Done when |
|---|---|---|---|---|
| 1 | Docs: this brief, ADR-031, ADR-032, SPEC 11 | Architect | | merged |
| L1 | Fake model and tool loop test: packages `Microsoft.Extensions.AI` and `.Abstractions` 10.11.1, `tests/MyTodoApp.Application.UnitTests/Assistant/Common/FakeChatClient.cs` (non-streaming first), a test of the library's tool loop. Adds the package versions and the test project's reference; later steps add the reference to Application (Abstractions) and Infrastructure when they first need it | **Owner** | (PR after 1) | Unit tests pass, no network, no production code |
| 2 | Turn table (message + answer), its `409`/`401` mapping in `AppDbContext`, deletion with the account | Agent | 1 | A trim and delete-by-id method that 5a (Clear) and 5b (trim to 25 turns = 50 messages) call; one running turn per user; migration is backward compatible (SPEC 10.5) |
| 3 | Usage tables, budget storage, budget client (`.UseAssistantBudget()`), `AssistantOptions` and the access check (`AllowedUsers`, `UseFakeModel`; not yet `ResourceName`); **the three exceptions of SPEC 11.2** and the `429` mapping; the model registration (scripted or "not configured"); usage deleted with the account; adds streaming to `FakeChatClient` if L1's is still non-streaming; a small scripted model in Infrastructure (`UseFakeModel`, for compose and integration tests) | Agent | 2 (both add migrations), L1 | Reserve, settle and refund; limits hold with parallel requests; the API starts without a model |
| 4a | Events, turn context (actions, event queue, count, time zone), tool helper, read tools (`get_lists`, `get_tasks`), `TaskTools` registration | **Owner** | L1 (packages) | Unit tests, no model at all |
| 4b | Write tools and `delete_task`, with the summary text 5a reuses | **Owner** | 4a | Delete never deletes; notes kept; 5-call limit |
| 4c | Pipeline settings, `IAssistantEngine` and engine, system prompt, their registration | **Owner** | L1, 3 (budget client, exceptions, `AssistantOptions`, streaming fake), 4b | Fake model only; every error case of SPEC 11.5 and 11.6 |
| 5a | Endpoint group; Get and Clear conversation, status | Agent | 2, 3, 4b (summary text) | Other users' chats are never visible |
| 5b | `SendMessage` | **Owner** | 2 (trim), 3 (access, budget), 4c | A failed or cancelled turn leaves a consistent conversation |
| 6a | Claude client and connection: package `Anthropic.Foundry`, `ClaudeOptions`, Azure credential (managed identity; in Development the developer's Azure CLI sign-in, for 10), registration, and the "not configured" part of the access check | **Owner** | 3, 4c | No key anywhere; off when not configured; tests without network |
| 6b | Foundry Bicep (guided), settings and secrets; includes the steps for the owner's one-time role change (ADR-032) and the owner's own role on the resource for 10, which the owner assigns **by hand** (Bicep may assign it only to the API identity, ADR-032) | **Owner** | 6a | Deployed but nobody allowed; version 2 confirmed as Azure-hosted |
| 7a | Streaming endpoint | **Owner** | 5a (group), 5b | Streams through nginx; 400, 401, 403, 409 and over-budget answers; two parallel sends: one runs |
| 7b | Rate limit filter (10 per minute), service worker exclusion | Agent | 7a | 429 with `Retry-After` |
| 8 | Chat screen | Agent | 5a, 7a | Accessible, mobile, Confirm card, data refreshes |
| 9 | E2E with the fake model in compose, Privacy page | Agent | 6b (hosting confirmed), 7b, 8 | Journeys and axe pass; the Privacy text is live **with no bracketed placeholder published** |
| 10 | Evals | Agent | 6b, 7a | Results by model, with cost |
| 11 | **Privacy check, then switch on:** no bracket left in SPEC 11.15 or on the page (hosting, retention, training); only then the owner's id in the GitHub secret | **Owner** | 6b, 9 | The owner tries it before anyone else gets access |

**The owner steps in plain words**
- **L1:** a fake model is a class that plays a script ("call this tool, then say done"). One test shows how a model asks for a tool, how the library runs it, and how the result goes back. `FakeChatClient` is the one fake for all unit tests: issue 3 only adds streaming to it, 4c, 5b and later tests reuse it. Compose and the integration tests run the real API, which can't use that test class; both use the scripted model from issue 3 (`UseFakeModel`).
- **4a:** a tool is a C# method with a description. It calls a handler we already have and returns a small result. The helper runs every tool the same way: count, fresh scope, catch expected errors, log.
- **4b:** the same for tools that change data. `delete_task` only puts a question on the screen.
- **4c:** put the library's loop around a fake model and turn what happens into our events. Each rule is one script for the fake, so one test.
- **5b:** check, store the turn, pass the engine's events on, store the result in a `finally`.
- **6a:** three small parts: an options class (resource and model names from configuration; the limits are in `AssistantOptions`), a credential (Azure proves who the API is, so there is no key), and the registration that puts Claude in as the last layer instead of the fake. The only logic is turning "provider is busy" into our own exception. Agents explain each part before it is written.
- **6b:** describe the Foundry resource, the model deployment (version pinned) and the role in Bicep, one resource at a time, each explained. Nothing is created by hand.
- **7a:** one endpoint that hands the handler's stream to `TypedResults.ServerSentEvents`.

**Where the parts meet:** function invocation (Owner) → budget client (agent) → Claude client or fake. All three are `IChatClient`; the only extra agreement is three exceptions (provider busy, monthly limit reached, input too large), created in issue 3 (table in SPEC 11.2).

## Settled in the docs PR

1. **Provider:** decided (Decision 13).
2. **Confirm or Cancel:** nothing is reported back. At the next message the server checks whether the task still exists and tells the model (SPEC 11.6).
3. **Foundry resource:** Sweden Central, in `rg-mytodoapp` (ADR-032, accepted by the owner).
4. **Answer limit:** 1,000 output tokens per model call. **Setting:** `Assistant:AllowedUsers` (ids, empty = off). **403**, and the UI hides the feature through the status endpoint.

## Changed by the docs PR (approved by the owner, 2026-12-01)

| First version | Now | Why |
|---|---|---|
| Conversation and message tables (layout, issue 2) | one row per turn; 50 messages = 25 turns, 20 = 10 turns | no lock code, no half-stored turns |
| One usage type in the layout | two (per user, app-wide), plus `IAssistantBudget`, `IAssistantAccess`, `AssistantLimitReachedException` | the app total must survive account deletion; layout made complete |
| `SendMessageHandler` as an exception to `ICommandHandler` | a normal handler that returns the stream | simpler, and errors before the stream work by themselves |
| `done` with `conversationId`, `messageId` | `done` with `turnId` | one conversation per user |
| nginx: no buffering for the route, check the limits | a response header, no config change; limits checked | no second copy of the proxy settings |
| `get_tasks` without priority | with priority | "what is urgent?" can be answered |
| notes when asked for | no notes to the model, `update_task` keeps them | owner: less data sent, nothing long can be overwritten |
| $0.10 per user plus an own limit for the owner | $2 per user while only the owner has access | owner: simpler; back to the first version before others |
| cancelled calls keep their reservation | the same for failed ones, except busy (429, 503 or 529) before any output | owner |
| owner writes tools, engine, `SendMessage`, endpoint | also the AI client, connection and Foundry Bicep; steps split smaller | owner |
| Haiku 5.5 in Sweden Central only Anthropic-hosted; 40 requests | version 2 (Azure-hosted, to be confirmed); Azure reports 80 | corrected with `az` |
| practice console app before step 4 | no separate app; L1 in this repo (fake model and tool loop test) | owner |
| library loop | library loop, provisionally | owner may revisit after the first steps |
| unexpected exceptions end the turn (no settings named) | the same, at once, with the library settings it needs; bad values are short results | the library retries by default |
| "a maximum answer length" | 1,000 output tokens per model call | was open |
| no time limit | 60 seconds per turn | below the proxy limits |
| issue 7: rate limit and nginx | rate limit **filter** and service worker exclusion | the limiter can't see the user; the worker caches GETs |
| one ADR-031 | ADR-031 and ADR-032 (provider and data location) | clearer |
| provider "if the owner accepts"; items to settle | decided and settled (above) | owner, 2026-12-01 |
| packages without a version line | 10.11.x; licenses of `Anthropic` and `Azure.Identity` named; second compile check noted | stays on the .NET 10 package line |
| chat panel | chat page | simpler |
| this brief alone | SPEC 11 has the exact contract and wins | one source of truth |

SPEC 11 fills in what the first version left open. What a user or client would notice: one deletion card per turn; `toolCalled` once, after the tool ran; no heartbeats; a resend answers `409` and never runs again; reading and clearing the chat needs only sign-in; inputs over 100,000 bytes are refused; months are UTC; the rate limit counts per replica.

The owner answered all questions on 2026-12-01. The points left open in the docs PR are confirmed too: 529 like 503, thinking off, organization details in GitHub secrets.

## Out of scope for now

Python services, LangChain/LangGraph/LangSmith, voice, push messages, payments, the React Native app, multi-agent workflows, bulk operations, deleting lists.
