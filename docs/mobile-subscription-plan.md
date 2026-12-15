# Plan: MyTodoApp mobile app and a paid AI assistant

> For the owner and the coding agents. Read it together with `CLAUDE.md`, `docs/SPEC.md`, `docs/DECISIONS.md` and `docs/LEARNINGS.md`.
> **Status: proposal (2026-12-14). No issues and no code until the owner approves this plan** (the same process as v2: plan PR → owner approval → issues). The decisions below that are not yet the owner's are recorded as **Proposed** ADR-034, ADR-035 and ADR-036.
> Store rules and prices were read online on **2026-12-14**; sources are at the end. Anything not checked there is marked **to verify**.

## Goal

1. A **MyTodoApp mobile app** for iOS and Android with the same account, lists, tasks, views and AI assistant as the web app, against the same API.
2. A **paid plan for the AI assistant**: everyone gets a small free allowance; a subscription bought **in the mobile app** gives a larger one.

The web app stays as it is (PWA, cookie sign-in) and gains no payment provider.

## Words used in this plan

| Term | Meaning |
|---|---|
| **IAP** (in-app purchase) | Buying inside an app through the store's own checkout: Apple's *In-App Purchase* (StoreKit) and Google *Play Billing*. The store takes the money, handles VAT in most countries, and pays the developer minus its fee. Not the same as Apple Pay / Google Pay, which are card wallets for physical goods and services. |
| **Auto-renewable subscription** | An IAP that charges again every period (e.g. monthly) until the user cancels in the store. |
| **Entitlement** | "What this user may use right now", e.g. *plus until 2027-01-14*. The app and API ask for the entitlement, not for payments. |
| **Receipt / transaction** | The store's signed proof of a purchase. It must be **checked on our server** (server-side verification), never trusted from the app. |
| **Server notifications** | The store calls our server when something changes: renewal, cancellation, failed payment, refund. Apple: *App Store Server Notifications*. Google: *Real-time developer notifications* (RTDN), delivered through **Google Cloud Pub/Sub** (a Google message queue that pushes to a URL). |
| **Webhook** | An HTTPS endpoint of ours that another service calls with such a notification. |
| **Grace period / billing retry** | When a renewal payment fails, the store keeps trying for some days; the user may keep access during a *grace period*. |
| **Restore** | Re-reading the user's purchases from the store (new phone, reinstall). Apple requires a way to restore. |
| **Steering** | Telling users inside an app to pay somewhere else (e.g. on the web). Restricted by the stores; see Q1. |
| **MTR** | RevenueCat's "monthly tracked revenue": what users paid in a month, before the store fee. |

## Decisions already made (owner, 2026-12-14)

1. **React Native without Expo** (bare React Native CLI), iOS and Android. The iOS `.ipa` is built by the owner's own pipeline, as for the owner's other apps. No Expo EAS.
2. **Reuse** from the web app where possible: TypeScript types, API calls, TanStack Query hooks and logic (dates, the stream reader) through a **shared package**. The UI is rewritten (React Native has no DOM or CSS). Feature folders mirror the web app.
3. **What is paid: using the AI assistant.** Payments **only in the mobile apps**, through App Store In-App Purchase and Google Play Billing (not Apple Pay / Google Pay). **No payment provider on the web.**
4. **RevenueCat or our own implementation:** not decided yet; compared fairly in Q8.

## What exists today (what this plan builds on)

- API: Identity **cookie only** (SPEC 7.1, ADR-010), but written to be scheme-agnostic (`RequireAuthorization()`, `ICurrentUser`), so bearer tokens are "configuration plus a new ADR".
- The API has internal ingress only; everything reaches it through nginx in the web container (ADR-009). A mobile app would call the same public URL (`https://<web host>/api/v1`). Native apps don't apply CORS, so no CORS change is needed.
- Assistant: allowed users by id (`Assistant:AllowedUsers`), **owner only** today (#150). Budgets per user and app-wide per UTC month (`UserMonthlyLimitUsd` $2, `AppMonthlyLimitUsd` $10, SPEC 11.9, 11.11). "Limits are looked up in one place (`IAssistantAccess`), so the owner limit and paid plans can be added there."
- The conditions for opening the assistant to others are already written down: email verification, lower limits, ADR-032 reconsidered (SPEC 11.11, ADR-032).
- Frontend code that could be shared (`src/frontend/src`): `features/*/types.ts`, `features/*/api.ts`, `shared/api/queryKeys.ts`, `errors.ts`, `shared/lib/dates.ts`, `features/assistant/sse.ts`, the `messages.ts` texts and parts of `hooks.ts`. **Not shareable as is:** `shared/api/client.ts` reads `import.meta.env` (Vite) and uses `credentials: 'same-origin'`; `shared/lib/connectivity.ts` and `focus.ts` use browser APIs; several `hooks.ts` import `useToast` from `shared/ui`; `features/auth` uses the router and the PWA cache. These need a small refactor first (Phase 2).

## Open questions: options and a recommendation each

The owner answers these; the answers then go into the ADRs (Accepted), the SPEC and the issues.

### Q1. Does a subscription bought in the app also unlock the assistant on the web?

- **Store rules (read 2026-12-14):**
  - Apple 3.1.3(b) *Multiplatform Services*: apps "may allow users to access content, subscriptions, or features they have acquired in your app on other platforms or your web site [...] provided those items are also available as in-app purchases within the app". Our direction (bought in the app, used on the web) is the allowed one.
  - Apple 3.1.2(a): an auto-renewable subscription "must be available across all of the user's devices".
  - Apple 3.1.1(a): outside the US storefront an app may not contain "buttons, external links, or other calls to action that direct customers to purchasing mechanisms other than in-app purchase". Since there is no web payment, the app has nothing to steer to; it must simply not mention buying anywhere else.
  - Google Play Payments policy: purchases **inside** a Play app must use Play Billing. Nothing found that restricts using a Play subscription on the web.
  - The web app is not in a store, so it **may** say "Get more in the MyTodoApp app for iOS or Android" (no store rule applies to it; Apple 3.1.3 explicitly allows communication outside the app).
- **Options:** (a) yes, the entitlement belongs to the MyTodoApp **account** and works everywhere: web, iOS, Android (also Android after buying on iOS); (b) only on the platform where it was bought.
- **Recommendation: (a).** The rules allow it (3.1.3(b)) and it fits the spirit of 3.1.2(a); mainly it is simpler (one entitlement per account) and fairer. The web shows the plan and usage, and for "upgrade" only a plain hint to the mobile apps, no link to a payment page. Cancelling and refunds happen in the store where it was bought; the app shows "Manage subscription" for that store; the web says where it was bought.

### Q2. Free tier, paid plan, price points and the app-wide cap

How the existing per-user monthly budget becomes per plan:

- **Plans:** `free` (everyone, once the assistant is open to all) and `plus` (subscription). The plan is read from **our** entitlement table (Q7) in `IAssistantAccess`, the one place the SPEC already reserves for this. A user's limit = the plan's limit; an owner override stays possible (as planned in SPEC 11.9).
- **Rough cost per turn** (estimate, with the configured prices of $0.10 input / $0.50 output per million tokens, SPEC 11.11): a turn with about 20,000 input tokens over its model calls (prompt, tool definitions, 10 turns of history, tool results) and 500 output tokens costs about **$0.0023**. Then $0.10 ≈ 40 turns, $1 ≈ 400 turns a month. **To verify** with the evals (#115) and real usage rows before fixing prices.
- **Options for free:** (a) no assistant without paying; (b) a small free allowance every month; (c) no free allowance, but a store free trial (an "introductory offer").
- **Recommendation: (b)**, about **$0.10 a month** (the value SPEC 11.9 already names "before others get access"), because the web has no way to pay and web users should still be able to try it. A store free trial can be added later.
- **Paid plan:** one monthly subscription, **Plus**, e.g. **€2.99 / $2.99** a month with about **$1.00** of AI allowance (≈ 400 turns). Store prices are chosen from the stores' price lists per country (**to verify** the exact points when creating the products). After the store fee (15%, see Q6) and VAT (prices in the EU include VAT; the store pays it), about €2.10 per month remains, more than the worst-case AI cost. An annual plan: later.
- **The month:** keep the **UTC calendar month** of SPEC 11.9 for the allowance, not the store's billing period. A new subscriber gets the Plus limit at once for the rest of the month (what they already used counts). Simple; the small advantage for someone who subscribes late in the month is accepted.
- **App-wide cap:** today one cap ($10) would stop paying users too, once free users have used it up. **Recommendation:** two limits: a **free pool** (the existing app-wide check, but counting only free-plan usage, e.g. $10) that protects against abuse, and a **hard app cap** for everything as a runaway guard, set well above expected paid use (e.g. $100), plus an Azure budget alert. Values are configuration.
- **Other limits:** the Foundry quota (capacity 20, ADR-032 update) is shared by all users and may limit how many can chat at once; watch it when opening.

### Q3. Mobile sign-in

- **Options:**
  - (a) **ASP.NET Core Identity bearer tokens** (`MapIdentityApi`'s `login` without `useCookies`, and `/refresh`). Built in, no new package. Microsoft: the tokens are "not standard JSON Web Tokens", meant "for simple scenarios"; access token 1 hour, refresh token 14 days by default; sign-out doesn't invalidate them on the server (the app must discard them). Our Data Protection keys are in SQL (ADR-020), so tokens work across replicas and restarts.
  - (b) Our own JWT access tokens plus a refresh-token table: real server-side revocation, but a new package (`Microsoft.AspNetCore.Authentication.JwtBearer`), our own token code and key handling.
  - (c) An OpenID Connect server (OpenIddict, or Entra External ID as a new Azure service): standard and powerful, but much more to learn and run, and a second identity system.
  - (d) Cookies in the native app: works technically, but the cookie store isn't the device's secure storage, and `SameSite`/CSRF reasoning no longer applies cleanly.
- **Recommendation: (a)**, beside the cookie: the web keeps cookies exactly as now; the mobile app uses bearer tokens. The API selects the scheme per request (a policy scheme: `Authorization: Bearer` → bearer, otherwise cookie). Endpoints and handlers don't change (ADR-010 prepared this). The refresh token is stored in the **iOS Keychain / Android Keystore** (package `react-native-keychain`, MIT), the access token only in memory; on `401` the app refreshes once, then signs out. Limitation, like today's cookie (SPEC 7.2): a copied refresh token stays valid until it expires or the security stamp changes; **to verify** in the spike that `/refresh` checks the security stamp, so account deletion and password reset end mobile sessions. **An issued access token is not re-checked:** it stays valid until it expires (1 hour by default; the security stamp only matters at `/refresh`), so after a password reset a copied access token works for up to 1 hour, against 5 minutes for today's cookie (`ValidationInterval`, ADR-010 update, SPEC 7.2). The Phase 0 spike should try a shorter `BearerTokenExpiration` (e.g. 15 minutes) and confirm that a deleted account already gets `401` through the existing `AccountNotFoundException` path.
- **What changes:** SPEC 4.4 (login without `useCookies` is allowed for mobile; `/refresh` exposed), 7.1, 10.2 (`AddIdentityApiEndpoints`-style bearer registration), and 8 ("bearer-token auth" and "native mobile apps" are listed as out of scope). With ADR-035 also SPEC 7.8 (data is shared "with no one, except the AI provider"; RevenueCat and the stores would be added) and 11.9 / 11.11 (limits per plan instead of per user). Proposed as **ADR-036**, which would supersede the "cookie only" part of ADR-010 once accepted. Rate limits as for login.

### Q4. Opening to everyone first (needed before any store release)

A store app is public, so the assistant must be open to everyone (with the free allowance) before the apps ship. SPEC 11.11 and ADR-032 already require:

| Item | Proposal |
|---|---|
| **Email verification** | Turn on Identity's `confirmEmail` / `resendConfirmationEmail` (now `404`). Needs **sending email**: recommendation **Azure Communication Services Email** (in Azure, Bicep, managed identity; EU data location **to verify**). New Azure resource → Bicep, ARCHITECTURE.md, and possibly a role the deploy identity can't assign today (ADR-033; **to verify**). Required before using the assistant, or before signing in at all: **owner to decide**; recommendation: before using the assistant only (less friction for the to-do part). |
| **Password reset** | `forgotPassword` / `resetPassword`, with a web page `/reset-password`. The mobile app opens the web page in the browser (no deep links in the first version). |
| **Lower limits** | Plans of Q2 replace "$2 per user". The owner keeps an override. |
| **ADR-032** | Reconsider before opening: (a) keep Claude Haiku through Foundry (processing may be outside the EU) with clear consent; (b) switch to an Azure OpenAI model in an EU data zone (fallback named in ADR-032; availability and price **to verify**). **Recommendation:** check again at that time whether Claude has an EU data zone; if not, keep (a) with explicit consent, because the owner chose it and the privacy page already explains it. |
| **Consent** | Apple 5.1.2(i): apps "must clearly disclose where personal data will be shared with third parties, including with third-party AI, and obtain explicit permission before doing so". So a one-time **"Allow the assistant to send your messages and tasks to an AI provider?"** step before the first use. Recommendation: store it per account (one timestamp column), so it applies on web and mobile alike. |
| **Privacy page** | Add: email sending provider, purchases through Apple / Google (we receive subscription status, never card data), RevenueCat if chosen (processing in the USA, Q8), consent. |
| **Store privacy labels** | Apple "App Privacy" and Google "Data safety" forms: email, user content (tasks, chat), purchases; no tracking. Owner fills them in from the privacy page. |
| **Account deletion** | Exists (A6) and must be in the mobile app (Apple 5.1.1(v)); Google also requires a **web link** to request deletion (the web `/account` page; whether a sign-in-first page is enough: **to verify**). With an active subscription, Apple asks apps to tell the user that "billing will continue through Apple" and to cancel first: the dialog shows this. |
| **Registration reveals existing emails** | Known v1 limitation (SPEC 7.2); with email confirmation it could be fixed. Not required; out of scope unless the owner wants it. |

### Q5. Store accounts, costs and review risks

| Item | Fact (source, 2026-12-14) |
|---|---|
| Apple Developer Program | **$99 a year** (Apple, "Apple Developer Program"). |
| Google Play developer account | **US$25 one-time** registration fee (Play Console Help). |
| New personal Play accounts | Accounts created after 2023-11-13 must run a **closed test with at least 12 testers for 14 days** before production access (Play Console Help). Start it early, or use the owner's existing account if it is older or an organization account (**owner to confirm**). |
| EU trader status | Apple must "verify and display trader contact information", including "an address, phone number, and email address", for traders in the EU (Digital Services Act). Selling subscriptions very likely makes the owner a trader, so this contact data becomes **public** on the App Store (**to verify**; Google has a similar requirement, **to verify**). |
| Paid apps agreement, bank, tax | Needed in App Store Connect and a Google payments profile before selling (**to verify** details for the owner's country). |
| Sign in with Apple | Only needed if we add third-party/social login (Apple 4.8 exempts apps that "exclusively" use their own account system). Not needed now. |

**Review risks** (Apple mostly): a clear description of what Plus gives before buying, with price and period, and links to the privacy policy and terms of use (3.1.2(c); we have **no terms page** yet; Apple's standard EULA may be enough, **to verify**); a **Restore purchases** button; the AI consent step (5.1.2(i)); a demo account for the reviewer; in-app account deletion; the app must not mention buying on the web (there is nothing to buy there anyway); the app must be more than a wrapped website (a real React Native UI is).

### Q6. Store fees (for Q2's numbers)

- **Apple:** App Store Small Business Program: **15%** commission on in-app purchases for developers new to the App Store or with up to $1M proceeds in the prior year (Apple, Small Business Program). Enrolment is a separate application (**owner to do**). Different EU terms exist (**to verify**, not needed for the plan).
- **Google:** for users in the EEA, UK and US: auto-renewing subscriptions **10% + 5% billing fee** when using Play Billing, **on the first $1M (USD) of annual earnings** (the like-for-like comparison with Apple's program); 2026-06-30 is the regional rollout date that splits new installs from existing installs. Elsewhere **15%** for auto-renewing subscriptions (Play Console Help, "Service fees").

So about **15% on both stores** at our size.

### Q7. Backend: entitlement storage, webhooks, assistant budget, Azure

- **Our own table is the source of truth for the API**, whichever option of Q8: `Subscriptions` (proposal): `Id`, `UserId` (FK `NoAction`, ADR-029), `Store` (`appStore` / `playStore`), `ProductId`, store's subscription id (Apple *original transaction id* / Google *purchase token*, unique), `Status`, `ExpiresAt` (UTC), `WillRenew`, `Environment` (`sandbox` / `production`), `UpdatedAt`. Plus a small table of processed notification ids, so a repeated notification is ignored (stores and RevenueCat retry). The assistant reads only this table; it never calls a store or RevenueCat during a chat.
- **Plan:** `plus` while `Status` is active or in grace and `ExpiresAt > now` (from `TimeProvider`); otherwise `free`. A refund or revoke ends it at once.
- **Linking a purchase to our account:** the app passes our user id to the store purchase (Apple `appAccountToken`, Google `obfuscatedAccountId`; with RevenueCat: our user id as *App User ID*, never the email). Open sub-question for the owner: if a second MyTodoApp account restores the same store subscription on the same phone, does it move? **Recommendation:** it stays with the first account (prevents sharing one subscription between many accounts); the app explains this.
- **Endpoints** (new group, e.g. `/api/v1/subscriptions`): `GET /me` (plan, expiry, store, for both clients), `POST /sync` (the app calls it after a purchase or restore, so the plan updates without waiting for a webhook), and one **anonymous webhook** endpoint per source. Webhooks reach the API through nginx like every other request (ADR-009); no topology change.
- **Webhook security:** never trust the body alone. With RevenueCat: a secret `Authorization` header (RevenueCat recommends it) **and** re-reading the customer from RevenueCat's API before changing anything. Own implementation: Apple notifications are signed (JWS; check the certificate chain up to Apple's root and the signature); Google Pub/Sub push carries a Google-signed token (check issuer, audience, service account), and the purchase is then read from the Google Play Developer API. Rate limit and body size limit on the webhook route.
- **Account deletion:** deletes subscription rows by key (ADR-029), shows the "billing continues, cancel in the store" notice first (Q4); notifications for unknown users are ignored and acknowledged.
- **Azure impact:** no new compute. **New secrets** (RevenueCat API key and webhook secret, or for our own implementation an App Store Server API key and Google access): recommendation **GitHub secrets → `@secure()` Bicep parameters → Container Apps secrets**, the pattern already used for `AllowedUsers` (SPEC 11.11). Key Vault would be a new resource plus a role the deploy identity can't assign today (ADR-033); later if rotation is needed. Email (Q4) is the only likely new Azure resource. Everything through Bicep and a PR.

### Q8. RevenueCat or our own implementation

Both need the same store setup by the owner: products in App Store Connect and Play Console, an Apple In-App Purchase key, a Google Cloud project with **Pub/Sub** and a service account (RevenueCat's Google setup needs these too). Both need a React Native purchase library in the app.

| | **RevenueCat** | **Own implementation** |
|---|---|---|
| Purchase and restore in the app | `react-native-purchases` (MIT, actively maintained) | `react-native-iap` (MIT; the old repository is archived and "Moved to the OpenIAP monorepo") |
| Server-side verification | done by RevenueCat | ours: Apple App Store Server API (JWT signed with our key; Apple's official server libraries exist for Swift, Java, Python and Node, **not .NET**) and Google Play Developer API (`purchases.subscriptionsv2`; NuGet `Google.Apis.AndroidPublisher.v3`, license **to verify**) |
| Renewal, cancel, refund, grace, billing retry | RevenueCat follows both stores, incl. Google RTDN via Pub/Sub (it can create the topic) | ours: a state machine over Apple's notification types and Google's RTDN types, sandbox vs production, upgrades |
| What our server gets | a webhook (retried up to 5 times over about 80 minutes) and a REST API to read the customer | the raw store notifications and APIs |
| Entitlement API | yes ("entitlements" across iOS and Android) | our table only |
| Cost (pricing page, 2026-12-14) | **free up to $2,500 MTR a month**, then **1%** of tracked revenue (on all MTR or only above $2,500: **to verify**) | no fee; our time, and ongoing upkeep when stores change APIs |
| Privacy | an extra processor: per its subprocessor list it runs on AWS and Google in the **USA**; its DPA offers Standard Contractual Clauses for EU transfers. Its SDK on the device collects purchase and some device data (**to verify** what, and whether it conflicts with SPEC 7.8 "no analytics"); privacy page and store labels must name it | no extra processor; only Apple and Google |
| Secrets we hold | RevenueCat API key and webhook secret (store keys live at RevenueCat) | Apple key (`.p8`) and Google service account access (a key file, or workload identity federation from Azure to Google Cloud, **to verify**) |
| Lock-in | medium; low if our own table stays the source of truth (Q7) | none |
| Learning value for the owner | lower | high, but this is security- and money-relevant code |

- **Packages to approve (CLAUDE.md):** either `react-native-purchases`, or `react-native-iap` plus `Google.Apis.AndroidPublisher.v3` (and possibly a JWS helper for Apple). Recorded in an ADR on approval.
- **Recommendation: RevenueCat**, behind our own `Subscriptions` table: at our size it costs nothing, it handles the hardest and least visible part (store state changes, Google Pub/Sub, refunds), and the owner has little payments experience. The cost is a US processor and an SDK to check for data collection; the table keeps a later switch to our own implementation possible without touching the assistant.

### Q9. Repository layout, shared package and CI

- **Layout (proposal):**
  ```
  src/
    backend/          (unchanged)
    frontend/         Vite web app (unchanged structure)
    mobile/           bare React Native app: src/features/<feature>/, src/shared/, ios/, android/
    client-core/      shared TypeScript package "@mytodoapp/client-core": types, api calls on an
                      injectable transport, query keys and query options, hooks without UI,
                      dates, SSE parser, message texts
  ```
  `client-core` rather than `src/shared`, so it isn't confused with `src/frontend/src/shared`.
- **How the apps consume it. Options:** (a) **npm workspaces** at the repository root (one lock file, the package is linked into both apps); (b) no workspace: a plain folder, imported through TypeScript paths plus a Vite alias and Metro `watchFolders`/`extraNodeModules`, each app keeps its own lock file; (c) copy the code (no sharing).
- **Recommendation: (a), proven by a spike first.** It's the standard way, and it resolves `react` and `@tanstack/react-query` once. **To verify** in the spike: React Native's autolinking and Metro with hoisted `node_modules` in an npm workspace on the current React Native version. If that fails, (b).
- **What it changes for the web app:** the web Docker build context becomes the repository root (or `src/`) so `client-core` is inside it; `compose.yaml`, CI `images` and `deploy.yml` follow. Phase 2 does this with **no behaviour change**, proven by the existing web tests and E2E.
- **The transport:** `client-core` exports the API functions over a small `ApiTransport` (base URL, how to authenticate, how to report connectivity). The web passes `fetch` with `credentials: 'same-origin'` and `VITE_API_BASE_URL`; mobile passes the bearer token and a build-time base URL. Hooks that today show toasts get a callback instead of importing `useToast`.
- **Streaming on mobile:** React Native's `fetch` may not expose a readable response body (**to verify**). Spike: `XMLHttpRequest` progress events, feeding the existing `SseParser` (it already accepts text in any pieces). SPEC 11.13 already notes a `ping` event "if the mobile app needs one": that would be an **Owner** change (ADR-031).
- **Mobile tools and packages to approve** (licenses **to verify** at approval, except those checked): `react-native` (MIT), React Navigation (routing), `react-native-keychain` (MIT, maintained), `@react-native-community/netinfo` (online status for TanStack's `onlineManager`), Jest + React Native Testing Library (the template's test runner; Vitest stays for the web), ESLint + Prettier with the same rules.
- **CI:** `ci.yml` gets a `mobile` job (lint, typecheck, Jest) and a `client-core` job; a change in `client-core` runs frontend **and** mobile jobs; all under `ci-ok`. **No native builds in GitHub Actions:** iOS by the owner's pipeline. **Android `.aab`: owner to decide** (the owner's pipeline as well, recommended for one signing process; or GitHub Actions with the signing key as a secret). Mobile end-to-end tests (Maestro or Detox): later.
- **Deployment rule (note for later, no change now):** once mobile is approved, the owner should add to `CLAUDE.md` "Deployment & Azure" that store releases built by the owner's pipeline are outside `deploy.yml`, so "never deploy manually" stays unambiguous.
- **API URL in the app:** fixed at build time. A later domain change (#46, parked) would need an app update, so **decide the custom domain before the first store release** (recommendation).

### Q10. Order of work and who writes what

ADR-031 stays: the owner writes the assistant core and AI connection. This plan adds **no** core work by default; agents write everything below, the owner reviews and does the store and account steps. Where a step touches the core (e.g. a `ping` event), it's marked **Owner**. The owner may take any other step to learn it (e.g. the entitlement state, if Q8 goes to our own implementation).

| Phase | Content | Who | Done when |
|---|---|---|---|
| 0 | **Spikes and accounts** (throw-away code, not merged): workspace + Metro + web Docker build; React Native streaming with the SSE parser; bearer login and `/refresh` (security stamp); owner: Apple and Google developer accounts, Small Business Program, Play closed-test plan, Google Cloud project, custom domain decision (#46) | Agents (spikes), **Owner** (accounts) | Results in the plan PR's follow-up; ADRs updated |
| 1 | **Open to everyone (web):** email sending (Bicep), email confirmation, password reset, AI consent, plans `free` with the owner override, the two app-wide limits, ADR-032 decision, Privacy page; then `Access` switched from the allow-list to "everyone with consent" | Agents; **Owner** decides ADR-032 and switches it on | The web assistant is open with the free allowance |
| 2 | **`client-core`:** move shared code, transport, web consumes it; Docker context, compose and CI | Agents | Web tests and E2E unchanged and green |
| 3 | **Bearer tokens** beside cookies; SPEC 4.4, 7.1, 10.2; integration tests for both schemes | Agents | Every endpoint works with both; 401 and refresh tested |
| 4 | **Mobile app:** bare React Native skeleton, CI job, sign-in, register, lists, tasks, views, account (incl. deletion), privacy link, offline banner (online-only data in the first version) | Agents; **Owner** builds and installs test builds | Feature parity without the assistant on both platforms |
| 5 | **Assistant on mobile:** streaming client, chat screen, consent, allowance display | Agents (**Owner** if the engine or events change) | Same journeys as web 11.14 |
| 6 | **Entitlements backend:** `Subscriptions` table, plan in `IAssistantAccess`, `GET /me`, `POST /sync`, webhook(s), secrets in Bicep, deletion notice | Agents | Integration tests with recorded sandbox notifications |
| 7 | **Purchases in the app:** paywall (what Plus gives, price, period, terms and privacy links), purchase, restore, "Manage subscription"; products set up by the owner in both stores; web shows plan and the hint to the apps | Agents; **Owner** (store products, sandbox testers) | Sandbox purchase, renewal, cancel and refund change the plan on web and mobile |
| 8 | **Store release:** privacy labels, Data safety form, screenshots, review notes, demo account, Play closed test (14 days), submission | **Owner**, agents prepare texts | Both apps approved |

Phases 2 and 3 can run in parallel with 1. Phase 8's Play closed test should **start during Phase 4**, because it takes at least 14 days.

## Related work

- Task times, durations and the "Add to Google Calendar" link (SPEC 12, ADR-037 Proposed, PR #158): if both are approved, the mobile app shows task times and durations through the same shared types and hooks, and its task screen gets the same link (opened in the browser).

## Risks

- **Store review** rejects the paywall or the AI consent flow (Q5): build them to the guideline wording, and test with TestFlight and the Play internal track first.
- **The owner's personal address and phone may become public** as an EU trader (Q5).
- **Monorepo tooling** (Metro, autolinking, hoisting) costs more time than expected: the Phase 0 spike decides before anything is moved.
- **Streaming on React Native** may need an extra package or the XHR approach; worst case a non-streamed answer on mobile (SPEC change).
- **AI costs** are estimates; real usage could be higher. The budgets are hard limits, so the risk is unhappy users, not a large bill.
- **Foundry quota** limits parallel chats once open to everyone.
- **Opening to everyone** adds abuse risk (sign-up bots using the free allowance): email verification, the free pool cap and the rate limits are the defence.
- **Data leaves the EU** (Claude processing, RevenueCat if chosen): privacy page, consent and store labels must say so.
- **Webhook security** mistakes would let someone grant themselves Plus: tests with forged and replayed notifications are acceptance criteria.

## Out of scope for this plan

Payments on the web or any web payment provider; Apple Pay / Google Pay; one-time purchases or credits; family sharing; promo codes and offers; annual plans (later); push notifications and reminders; widgets, Siri / Google Assistant; offline editing or a persisted offline cache on mobile; tablets beyond responsive layout; social login and Sign in with Apple; deep links and universal links; mobile E2E automation; Expo; changes to the assistant's tools, prompt or engine beyond what streaming on mobile needs.

## Sources (read 2026-12-14)

- Apple, App Review Guidelines (last updated 2026-10-16): <https://developer.apple.com/app-store/review/guidelines/> (3.1.1, 3.1.1(a), 3.1.2(a), 3.1.2(c), 3.1.3, 3.1.3(b), 4.8, 5.1.1(i), 5.1.1(v), 5.1.2(i))
- Apple Developer Program, $99 a year: <https://developer.apple.com/programs/>
- Apple, App Store Small Business Program (15%): <https://developer.apple.com/app-store/small-business-program/>
- Apple, Offering account deletion in your app (subscriptions): <https://developer.apple.com/support/offering-account-deletion-in-your-app/>
- Apple, EU Digital Services Act trader requirements: <https://developer.apple.com/help/app-store-connect/manage-compliance-information/manage-european-union-digital-services-act-trader-requirements/>
- Apple, App Store Server Notifications: <https://developer.apple.com/documentation/appstoreservernotifications>; App Store Server Library (Swift, Java, Python, Node): <https://developer.apple.com/documentation/appstoreserverapi/simplifying-your-implementation-by-using-the-app-store-server-library>
- Google Play, registration fee US$25: <https://support.google.com/googleplay/android-developer/answer/6112435>
- Google Play, service fees: <https://support.google.com/googleplay/android-developer/answer/112622>
- Google Play, testing requirements for new personal accounts (12 testers, 14 days): <https://support.google.com/googleplay/android-developer/answer/14151465>
- Google Play, Payments policy: <https://support.google.com/googleplay/android-developer/answer/9858738>
- Google Play, account deletion requirements (in-app path and web link): <https://support.google.com/googleplay/android-developer/answer/13327111>
- Google Play Billing, RTDN through Cloud Pub/Sub: <https://developer.android.com/google/play/billing/getting-ready>
- RevenueCat pricing (free to $2,500 MTR, then 1%): <https://www.revenuecat.com/pricing/>
- RevenueCat webhooks (authorization header, retries): <https://www.revenuecat.com/docs/integrations/webhooks>; Google server notifications (Pub/Sub): <https://www.revenuecat.com/docs/platform-resources/server-notifications/google-server-notifications>; App User IDs: <https://www.revenuecat.com/docs/customers/user-ids>
- RevenueCat DPA (Standard Contractual Clauses): <https://www.revenuecat.com/dpa/>; subprocessors (AWS, Google; USA): <https://www.revenuecat.com/subprocessors>
- GitHub: `RevenueCat/react-native-purchases` (MIT), `hyochan/react-native-iap` (MIT, archived, moved to OpenIAP), `oblador/react-native-keychain` (MIT)
- Microsoft, Identity API endpoints and bearer tokens (updated 2026-12-04): <https://learn.microsoft.com/aspnet/core/security/authentication/identity-api-authorization>
