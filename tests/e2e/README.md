# E2E tests (Playwright)

End-to-end journeys against the production-like topology from `compose.yaml` (nginx + API + SQL Server)
at `http://localhost:8080` (SPEC 10.12, ADR-024). Chromium only, in two projects: `chromium-desktop`
(1280×800) and `chromium-mobile` (Pixel 7). The browser time zone (`Europe/Paris`) and locale are pinned
in `playwright.config.ts`, so Today / Upcoming don't depend on the machine's time zone.

## Run locally

From the repo root:

```sh
cp .env.example .env              # then set a local throwaway MSSQL_SA_PASSWORD
docker compose up --build -d --wait web
```

Then in `tests/e2e`:

```sh
npm ci
npx playwright install chromium
npx playwright test                       # both projects
npx playwright test --project chromium-mobile
npx playwright test --ui                  # interactive
npx playwright show-report                # HTML report in playwright-report/
```

Stop and remove the stack (and the database volume) with `docker compose down -v`.

- Another URL: `E2E_BASE_URL=https://... npx playwright test`.
- There is no `webServer` in the config: start compose yourself (CI does the same).
- `global-setup.ts` waits until a request through nginx reaches the API (`GET /api/v1/auth/me` → `401`).
- Type check: `npm run typecheck`.

## Rules for tests

- **One new user per test** (`uniqueUser()`, `e2e-<uuid>@example.test`); no ordering or shared state
  between tests. Every test passes alone and in any order.
- Set-up may go through the API (`registerAndSignIn`, `createInboxTask` in `support/`); the behaviour
  under test goes through the UI.
- Accessible locators only (`getByRole`, `getByLabel`, `getByText` with the exact SPEC texts); no CSS
  selectors, no sleeps (Playwright auto-waits).
- Don't depend on the real date: create dated tasks through the UI (quick add = today, "Add task" on
  Upcoming = tomorrow), which uses the app's own notion of today.
- Service worker (`support/pwa.ts`): it only exists in the production build that compose serves, not in
  the Vite dev server. Call `waitForServiceWorkerControl(page)` before loading the data a test needs
  offline (with `registerType: 'prompt'` the first visit isn't controlled, so it reloads once), then
  `expectApiPathsCached(page, [...])` before `context.setOffline(true)`: the worker stores a response
  after the page has it. Not automatable, so not covered: install prompts, iOS "Add to Home Screen" and
  the update prompt (unit-tested in `UpdatePrompt.test.tsx`).
- Accessibility: `expectNoSeriousA11yViolations(page)` (axe, WCAG 2.2 A/AA tags) fails on `serious` /
  `critical` violations. Disabling a rule needs a comment and an `accessibility` issue.
- The compose `api` service raises the auth rate limit (`RateLimiting__Auth__PermitLimit`, default 1000,
  override with `AUTH_RATE_LIMIT_PERMIT`), because the suite registers many users from one IP. Production
  keeps 10 per minute (SPEC 5.6).
- The compose `api` service sets `Assistant__UseFakeModel` (Development only): the assistant uses the scripted
  model (`ScriptedChatClient`) and every user may use it. The message text picks the script:

  | Message | Scripted model |
  |---|---|
  | `add <title>` (`add <title> today`: due today) | asks for `create_task`; after the tool result it answers "Done." |
  | `delete <taskId>` | asks for `delete_task` with that id: the server shows the confirmation card for the user's own task (nothing is deleted), a failed tool call otherwise; then "Done." |
  | contains `[pause]` | sends the first half of the answer, then waits until the call is cancelled (Stop, leaving the page) |
  | contains `[busy]` | the provider is busy before any output ("The assistant is busy") |
  | contains `[slow]` | waits until the call is cancelled (turn time limit) |
  | anything else | "Hello from the scripted assistant." |

## Covered journeys

| Spec | Journey |
|---|---|
| `today-completed.spec.ts` | Register → Today → quick add → complete (Undo toast) → Completed → uncomplete → Today |
| `task-dialog.spec.ts` | Upcoming "Add task" (Inbox, tomorrow) → edit title + priority → delete with confirmation |
| `accounts.spec.ts` | Sign out → protected route → `/login?returnUrl=` → wrong password → sign in returns; delete account |
| `offline.spec.ts` | Offline banner, quick add and checkboxes disabled; enabled again online |
| `pwa.spec.ts` | Service worker controls the app → load Today + a list → offline **reload**: app shell, banner, the task and the list from the cache (#60) |
| `pwa.spec.ts` | Offline, a page never loaded (Completed) → "This page isn't available offline." |
| `pwa.spec.ts` | Sign out → `api-v1` cache has no entries → offline `/today` shows nothing of the previous user |
| `pwa.spec.ts` | A response still on its way during sign out is not cached afterwards (#66, ADR-028; desktop project only) |
| `pwa.spec.ts` | `GET /manifest.webmanifest`: `application/manifest+json`, name, short name, `start_url`, `scope`, `display`, 192 / 512 / maskable icons, every icon `200`; the 180×180 apple-touch-icon from `index.html` |
| `pwa.spec.ts` | Signed out, offline reload of `/login` and `/register` → "You need a connection to sign in.", submit disabled |
| `isolation.spec.ts` | A second user (own browser context) never sees the first user's tasks, not even by id |
| `sidebar-layout.spec.ts` | 100 lists (seeded via API): desktop sidebar and tablet drawer don't scroll as a whole; only the Lists section does, Privacy / Close stay in view (desktop project only) |
| `drawer-focus.spec.ts` | Tablet drawer → "+ New list" → Save: the new list's heading has focus, not "Open navigation" (#54, desktop project only) |
| `assistant-streaming.spec.ts` | Assistant `[pause]` (scripted model) through nginx: `text/event-stream`, not gzipped, the first `textDelta` arrives while the stream is open; leaving ends the turn (`interrupted`), the next send streams to `done` (SPEC 11.13, #111; desktop project only) |
| `assistant.spec.ts` (1) | Assistant (scripted model): `add Buy bread today` → "Added a task", "Done.", focus stays in the field → the task is in Today; axe |
| `assistant.spec.ts` (2) | `[pause]` → partial text and Stop (axe) → Stop: Send is back, no alert; the stored turn shows "This answer was not finished."; the next message is answered |
| `assistant.spec.ts` (3) | `[busy]` → "The assistant is busy" alert, the turn stays as not finished; axe |
| `assistant.spec.ts` (4) | Clear conversation: Cancel keeps it (axe on the dialog), Clear empties it and focuses the field, still empty after a reload |
| `assistant.spec.ts` (5) | Offline: field, Send and Clear disabled with the reason, the conversation stays (axe); online again a message is answered |
| `assistant.spec.ts` (6) | `delete <taskId>` → confirmation card, nothing deleted yet (axe) → keyboard (Shift+Tab, Enter) Delete → card closes, focus in the field, the task is gone (`404`, not in the Inbox) |
| `assistant.spec.ts` (7) | `delete <taskId>` → keyboard Cancel → card closes, focus in the field (axe), the task still exists (API and Inbox) |
| `task-times.spec.ts` (1) | Quick add three tasks → give two a time (14:00 for 1 h; 07:15 with the preselected 30 min) → Today shows timed first, by time, then the untimed one; labels "14:00 · 1 h" / spoken "at 14:00 for 1 hour" (en-GB) |
| `task-times.spec.ts` (2) | Timed task → "Clear date" empties and disables Time and Duration (with their reasons) → Save: gone from Today; in the Inbox without date, time, duration or Google link |
| `task-times.spec.ts` (3) | "Add to Google Calendar" `href` only (never opened; `calendar.google.com` is blocked): timed `dates=YYYYMMDDTHHmmss/YYYYMMDDTHHmmss`, all-day `YYYYMMDD/YYYYMMDD` (next day as end), `action=TEMPLATE`, `text`, `ctz=Europe/Paris`, no `details` |
| `task-times.spec.ts` (4) | axe on the task dialog: time set and duration enabled; saved with the Google link; date cleared (Time / Duration disabled with reasons) |
| `accessibility.spec.ts` | axe on `/login`, `/register`, `/privacy`, `/today`, `/upcoming` (+ task dialog), `/completed`, `/account`, `/assistant` (empty, with an answer) |
| `lists.spec.ts` (1) | `/lists` "+ New list" → opens the new list; listed in `/lists` and (desktop) the sidebar with count "0" |
| `lists.spec.ts` (2) | Quick add two tasks in a list, date one for today → counts in `/lists` / sidebar; the undated one only in the list view, not in Today / Upcoming |
| `lists.spec.ts` (3) | Complete a task in a list → leaves the open tasks; expand "Completed" → there; uncomplete → back |
| `lists.spec.ts` (4) | Duplicate name in any casing (create, and rename to "INBOX") → "A list with this name already exists." at the field |
| `lists.spec.ts` (5) | Rename → heading, page title, `/lists` and sidebar show the new name |
| `lists.spec.ts` (6) | Delete with confirmation (Cancel first) → `/lists`; list gone, its tasks gone from Today / Completed, its URL is not found |
| `lists.spec.ts` (7) | The Inbox page has no "List actions" menu (no Rename / Delete) |
| `lists.spec.ts` (8) | `/lists/<random uuid>` and user B on user A's list URL → "This list doesn't exist." with a link to `/today` |
| `lists.spec.ts` (9) | Sidebar Today count matches the Today view while adding / completing tasks; undated list tasks don't count (desktop project only) |
| `lists.spec.ts` (10) | axe on `/lists` (+ New list dialog with an error), `/lists/:listId` (+ Completed expanded, menu, Rename and Delete dialogs), not-found list |
