# Plan: task times, durations and calendars

> **Status: plan only, 2026-12-14 (revised 2026-12-15 after the review of #158).** Nothing is built and **no issues exist until the owner approves this plan** and answers the open questions. The contract is in [SPEC §12](SPEC.md#12-planned-task-times-durations-and-calendars-not-built), the decision in [ADR-037](DECISIONS.md) (Proposed).

## Goal

Tasks get an optional **time** and **duration**, so they can be real time blocks in a calendar. Two ways into a calendar, neither needs Google sign-in, OAuth or a Google review:

1. **"Add to Google Calendar"** on a task: a link that opens Google Calendar with the event filled in. The user presses Save. It is a copy (later changes don't reach it).
2. **A private calendar link (ICS feed)** that Google Calendar, Outlook or Apple Calendar subscribe to. Open tasks with a due date appear there automatically, read-only, updated whenever the calendar app refreshes (slowly, see below).

The assistant can set and change date, time and duration; the owner writes those tool changes (ADR-031).

## Owner decisions already made (2026-12-14)

- Optional **time and duration**; the date stays optional; a time needs a date.
- **Both** calendar options, no Google sign-in.
- The assistant can set/change date, time, duration: **owner** writes the tools, in a separate issue.
- Agents write everything else.

## The most important point: calendar polling could take the whole app down

The database runs on the Azure SQL **free offer**: **100,000 vCore-seconds a month**, auto-pause after a **fixed 15 minutes**, and when the allowance is used up it **pauses until the 1st of next month** (our setting, never billed). Then **the whole app is down for every user**, not only the calendar.

Each time something wakes the paused database it stays online at least 15 minutes at its minimum of 0.5 vCore: about **450 vCore-seconds per wake**. About **220 such wakes a month (about 7 a day) use up the allowance**. Calendar apps poll a subscribed link on their own schedule:

| Calendar app | Polls about every | Wakes a month (one link) |
|---|---|---|
| Outlook.com | 3 hours (Microsoft) | about 240: **more than the whole allowance** |
| Outlook on the web, work or school | 6 hours (Microsoft) | about 120 |
| Google Calendar | not documented (often reported 12 to 24 h) | about 30 to 60 |
| Apple Calendar | user's choice, down to every 5 or 15 minutes (to verify) | SQL never pauses |

Providers also keep polling links that were deleted or replaced. So a feed that reads the database **is not safe even for the owner alone**. The plan therefore serves the feed without touching the database (Q8).

## The main choices, in plain words

| Question | Recommendation | Why |
|---|---|---|
| How is the time stored? | As a **wall-clock time** ("09:30") with no zone, next to the date (`TimeOnly`). | It means what the user typed, wherever they are, and Today/Upcoming keep working by date (ADR-013). A deliberate exception to "store times as UTC", which is about instants. |
| Where does the time zone come from, for calendars? | The **browser** for the Google button; the **calendar link** stores the zone of the browser that created it (changeable). | The calendar server fetches without a browser; the feed is the only thing that needs a zone. |
| How does the feed write times? | In **UTC**, with explicit rules for DST gaps and overlaps. | Valid ICS without writing out time zone rules. |
| How is the feed served? | A **ready-made file per link in Azure Blob Storage**, rewritten when your tasks change; a calendar refresh only reads that file. | Never wakes the database (see above). |
| Duration? | 5 min to 24 h, optional. If missing, calendars use **30 min**; the dialog preselects 30 min when you set a time. | Proper time blocks by default. |
| Order within a day? | **Timed first** (by time), then untimed. | The more specific first, like "no due date last" today. |
| What is in the feed? | **Open** tasks with a due date, from a year ago on, max 1,000; **title only, no notes**. | Small, private, done tasks leave the calendar. |
| Secret link? | 256-bit random token, **only its hash stored**, in the query string, shown **once**; "Get a new link" and "Delete link". | Can't be guessed; a database leak doesn't expose links; our logs don't record query strings (nginx's error log does, so the feed route gets a quieter one). |
| Package for ICS? | **None**, written by hand (~150 lines with tests). | The format we need is small. |

## Open questions (owner): options and a recommendation each

**Q1. Storing the time.** (a) wall-clock `TimeOnly` + zone on the feed; (b) UTC instant; (c) wall-clock + zone per task. **Recommended: (a).** (b) changes the shown time after travel or DST and can move a task to another date; (c) is more exact for people who move, but every write needs a zone. ADR-037 explains. When built, the `CLAUDE.md` line "Store times as UTC" needs your small edit (instants UTC; due dates and times wall-clock).

**Q2. Default duration.** (a) store `null`, calendars use 30 min, dialog preselects 30 min; (b) require a duration with every time; (c) default 60 min. **Recommended: (a).**

**Q3. Order within a day.** (a) timed first, by time, then untimed; (b) untimed first (like all-day events at the top of a calendar day). **Recommended: (a).**

**Q4. Completed tasks in the feed.** (a) not included; (b) included, title prefixed with "✓". **Recommended: (a).**

**Q5. Per-list calendar links.** (a) table and API now, list-menu UI in a small follow-up issue in the same batch; (b) one link for all lists only; (c) per-list only. **Recommended: (a).**

**Q6. Show the link only once?** (a) store only the hash: shown once, "Get a new link" if lost; (b) store it encrypted so the Account page can show it again. **Recommended: (a).**

**Q7. Feed window and size.** Open dated tasks from **365 days ago** on, at most **1,000** events. **Recommended:** as written.

**Q8. How to keep calendar polling from using up the database allowance** (see the section above).
- **(a) Ready-made files in Blob Storage** (recommended). The API writes each link's ICS file to a new storage account (France Central, no keys, managed identity only) after every change of that user's tasks or lists; a calendar refresh reads only the file; a deleted link is simply a missing file (`404`, no database). Needs: a new Azure resource in Bicep; **you widen the deploy identity's role condition once more** (`Storage Blob Data Contributor`, only for the API identity, a new ADR like ADR-033); **your approval of the NuGet package `Azure.Storage.Blobs`** (MIT, Microsoft). Storage cost: cents a month. Trade-offs: a failed write leaves the file one change behind; no "last used" on the Account page.
  - **Racing writes are designed out** (SPEC 12.5 rules P, C, D): changes may only overwrite a file that exists, never create one; only "Create" and "Get a new link" make files and then check the link still exists; every deletion removes files before and after the database change, and deleting the account removes every file marked with your user id. So a deleted link or a deleted account's tasks can't come back through a write that was already under way. Each race gets a test.
  - **Container cost:** each calendar refresh wakes the web and API containers. Hourly or slower refreshes stay roughly in Azure's free monthly grant; one **Apple Calendar link set to every 5 minutes keeps both containers running around the clock: about $34 a month** (every 15 minutes about $9). The Calendar dialog asks Apple users to choose hourly; we can't enforce it.
- **(b) Read the database, but only for you, behind a switch, plus an alert** on the remaining free allowance. Not safe on its own: one Outlook.com subscription alone (about 240 wakes) is more than the allowance, and an alert only tells you shortly before the app goes down.
- **(c) A much lower per-link rate limit in memory** (e.g. 4 an hour, `429` before any database access). Doesn't work here: the limiter's memory is lost every time the API scales to zero, which happens between polls; and `404` for a deleted link still needs a database lookup to know the link is gone.
- **(d) Leave the free offer or keep the database online:** costs money every month; against your rule "never bill over the limit" (ADR-017).
- **(e) No feed, only the Google button:** if you don't want a new Azure resource.

**Recommended: (a), plus a switch `CalendarFeeds:AllowedUsers` (you first; removing someone stops their links at once) and the alert from (b) for the whole app.** In the phases below no real link can be created before the files, the switch and the nginx log fix are deployed. If you say no to (a), the recommendation is (e).

**Q9. `TaskTools.update_task` and new fields (ADR-031).** Only matters if Q12 is (b): then `update_task` would wipe a time when the assistant renames a task. (a) the agent backend issue adds a few lines in `TaskTools` that copy the stored time and duration through, with your OK in that issue; (b) you make that change first and the agent issue waits for it. **Recommended: Q12 (a), which makes this question go away;** otherwise Q9 (a).

**Q10. `create_tasks` (#153/#154) and times.** (a) no time or duration for batches; (b) one shared time and duration for all. **Recommended: (a).** #156 needs no change.

**Q11. Notes in "Add to Google Calendar".** (a) no notes (title, date, time only); (b) notes as the event's description. **Recommended: (a).**

**Q12. What `PUT /tasks/{id}` does when `dueTime` / `durationMinutes` are missing.** Old app versions don't send them: a PWA tab until it reloads, and the planned store apps (PR #157) **for months**. (a) missing = **keep** the stored value, explicit `null` = clear; (b) missing = `null` (clears the time on every edit by an old client). **Recommended: (a).** The server can tell "missing" from `null` while reading the request, without a new package. SPEC 4.6 (13) says "All properties must be present"; these two fields become the stated exception (a note in 4.6 points to 12.4).

### The simpler alternative: only the Google button (Q8 (e))

If the feed's cost and complexity aren't worth it, keep only **"Add to Google Calendar"** (with times and durations) and drop the feed.
- **You avoid:** the storage account and its Bicep, widening the deploy identity's role condition again, the `Azure.Storage.Blobs` package, the anonymous endpoint and its secret links, the nginx change, the snapshot rules and race tests, the container cost of polling, the privacy text about links, and 9 of the 17 issues (3 to 10 and 13; the alert, issue 2, is worth having anyway).
- **You lose:** tasks appearing in your calendar **automatically** and staying up to date. With the button each task is copied by hand, once; later changes (new date, done, deleted) don't reach the calendar, and there is nothing for Outlook or Apple Calendar (Google only). Time and duration in the app and the assistant are unaffected.
- The feed can still be added later; nothing in phases 1 and 3 blocks it.

## Phases and proposed issues

Each row is one issue = one PR. "Who" = the label. **No real calendar link can be created before issues 2 to 8 are deployed** (the switch is off by default; the Account section appears only when the switch includes the user), and the table's dependencies enforce that through issue 9.

| # | Phase | Proposed issue title | Who | Depends on |
|---|---|---|---|---|
| 1 | 1 | Frontend: "Add to Google Calendar" link for dated tasks (all-day) | frontend | - |
| 2 | 2 | DevOps: alert on the database's remaining free allowance (whole app, needed anyway) | devops | - |
| 3 | 2 | **Owner step + ADR:** widen the deploy identity's role condition for `Storage Blob Data Contributor` (API identity only); approve the package `Azure.Storage.Blobs`; optionally approve the Azurite image (not recommended: compose uses an in-memory store) | **owner** | Q8 = (a) |
| 4 | 2 | DevOps: storage account + role assignment in Bicep; nginx `location` for the feed route with `error_log ... crit`; ARCHITECTURE.md | devops | 3 |
| 5 | 2 | Backend: ICS writer (pure, all-day events) and `ICalendarFeedStore` (Blob implementation with `If-Match` / `If-None-Match`, in-memory implementation for tests and compose) | backend | 3 |
| 6 | 2 | Backend: CalendarFeed entity, migration (`.HasFilter(null)`), switch, endpoints 26-30 with rules C and D, list and account deletion (rule D, metadata sweep) | backend | 5 |
| 7 | 2 | Backend: snapshot publisher (rule P) and its triggers in every task and list handler (incl. `CreateTasks`, list deletion); race tests for regenerate, link delete, list delete, account delete | backend | 6 |
| 8 | 2 | Backend: anonymous endpoint 31 reading the blob only (switch via metadata), rate limit, ETag, `HEAD`, no token in logs | backend | 4, 6 |
| 9 | 2 | Frontend: "Calendar" section on the Account page (create, copy, regenerate, delete, time zone, Apple hourly hint); service worker excludes `calendar-feeds`; Privacy page + SPEC 7.8 | frontend | 2, 4, 7, 8 |
| 10 | 2 | Frontend: per-list calendar link in the list menu (Q5) | frontend | 9 |
| 11 | 3 | Backend: `dueTime` and `durationMinutes` in domain, migration, create/update (Q12), DTOs, sorting | backend | - |
| 12 | 3 | Frontend: time and duration in the task dialog, rows, sorting and cache | frontend | 11 |
| 13 | 4 | Backend: timed events in the ICS feed (UTC conversion, explicit DST rules) | backend | 7, 11 |
| 14 | 4 | Frontend: "Add to Google Calendar" with time and duration | frontend | 1, 12 |
| 15 | 5 | Assistant: date, time and duration in `get_tasks`, `create_task`, `update_task` + prompt notes + SPEC 11.6/11.15 | **owner** | 11 |
| 16 | 6 | Assistant evals: cases for times and durations (after #155 and 15) | backend | 15 |
| 17 | 6 | E2E: timed task order in Today; calendar link fetched through nginx without a cookie, then deleted | frontend | 9, 12, 13 |

After issue 9, the owner adds their own id to `CalendarFeeds:AllowedUsers`, subscribes a test calendar, and watches the free-allowance metric and the container cost for a while; everyone else (`*`) only after that and after the privacy page is live. Phase 1 and phase 3 can start at any time. If Q12 is (b), issue 11 also copies times through in `TaskTools` (Q9). Every PR follows CLAUDE.md (tests, reviewer, `agent-review`, the owner merges) and moves its part of SPEC §12 into the sections it changes. **If you choose the simpler alternative (Q8 (e)), only issues 1, 2, 11, 12, 14, 15, 16 and 17 (without the link journey) remain.**

## Related open work

- **PR #156 / #153 (`CreateTasks` handler):** unaffected by Q10 (a). Issue 7 adds the snapshot rewrite after it, like after every task change.
- **#154 (`create_tasks` tool, owner):** unaffected by Q10 (a). Issue 15 is separate and can come after it.
- **PR #155 (evals runner, #115):** issue 16 adds cases once it is merged.
- **PR #157 (mobile + subscription plan):** proposes ADR-034 to ADR-036; this plan uses ADR-037. Both PRs change the SPEC status line, section 8 **and the end of `docs/DECISIONS.md`** (both append after ADR-033): small merge conflicts for whichever merges second. If this one merges first, ADR-037 stands before 034–036 in the file (harmless). The store apps are why Q12 recommends "missing = keep".

## Risks

- **Racing snapshot writes** bringing back a revoked link or a deleted account's data: designed out by rules P, C, D (SPEC 12.5), each race tested.
- **Container cost** of frequent polling (Apple every 5 minutes about $34 a month): the UI asks for hourly; watch the Azure budget alert.

- **Database allowance** (Q8): handled by serving the feed from Blob Storage; the alert covers any other cause.
- **Slow calendar refresh** we can't control (Outlook about every 3 h or 6 h, sometimes more than 24 h; Google undocumented). The UI says so; the Google button is instant.
- **A leaked link shows task titles** until it is replaced. Mitigation: shown once, easy to regenerate.
- **Stale feed** if a blob write fails: the next change fixes it.
- **Google changes the template link** (undocumented): the button breaks, nothing else.
- **Cold start:** a calendar server may give up while the API wakes (seconds, no database); it retries at its next refresh.

## To verify during the work

- Google's real refresh interval (subscribe a test account after issue 9 and note when changes appear); whether Google reads `REFRESH-INTERVAL` / `X-PUBLISHED-TTL`.
- That Google accepts a feed URL with a query string, and that a `webcal://` link opens Apple Calendar and Outlook.
- Apple Calendar's shortest refresh interval.
- The exact Azure Monitor metric name for the free allowance, and whether minimum memory raises the cost of a wake above 0.5 vCore.
- How often each calendar app really polls (the container cost depends on it).
- Whether Container Apps ingress logs reach our workspace (they would contain the query string).
- The Google template parameters in a real browser (issues 1 and 14).

## Sources

Listed with dates in [SPEC §12.11](SPEC.md#1211-sources): RFC 5545, RFC 7986, Microsoft Learn on the SQL free tier (100,000 vCore-seconds, fixed 15-minute auto-pause), the community reference for Google's template link (checked 2026-08-19), Google Calendar Help (no interval stated), Microsoft Support for Outlook (about 3 h for Outlook.com, about 6 h for work or school accounts, can exceed 24 h). Read 2026-12-14 and 2026-12-15.
