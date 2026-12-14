# Plan: task times, durations and calendars

> **Status: plan only, 2026-12-14.** Nothing is built and **no issues exist until the owner approves this plan** and answers the open questions. The contract is in [SPEC §12](SPEC.md#12-planned-task-times-durations-and-calendars-not-built), the decision in [ADR-037](DECISIONS.md) (Proposed).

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

## The main choices, in plain words

| Question | Recommendation | Why |
|---|---|---|
| How is the time stored? | As a **wall-clock time** ("09:30") with no zone, next to the date (`TimeOnly`). | It means what the user typed, wherever they are, and Today/Upcoming keep working by date (ADR-013). |
| Where does the time zone come from, for calendars? | The **browser** for the Google button; the **calendar link** stores the zone of the browser that created it (changeable). | The calendar server fetches without a browser, so the zone must be stored somewhere; the feed is the only thing that needs it. |
| How does the feed write times? | In **UTC** (`...Z`), converted on every fetch. | Valid ICS without writing out time zone rules (`VTIMEZONE`); DST handled by .NET's time zone data. |
| Duration? | 5 min to 24 h, optional. If missing, calendars use **30 min**; the dialog preselects 30 min when you set a time. | Proper time blocks by default, no forced choice for the assistant. |
| Order within a day? | **Timed first** (by time), then untimed. | The more specific first, like "no due date last" today. |
| What is in the feed? | **Open** tasks with a due date, from a year ago on, max 1,000; **title only, no notes**. | Small, private, and done tasks leave the calendar. |
| Secret link? | 256-bit random token, **only its hash stored**, in the query string, shown **once**; "Get a new link" and "Delete link". | Can't be guessed; a database leak doesn't expose links; our logs don't record query strings. |
| Package for ICS? | **None**, written by hand (~150 lines with tests). | CLAUDE.md: ask before packages; the format we need is small. |

## Open questions (owner): options and a recommendation each

**Q1. Storing the time.** (a) wall-clock `TimeOnly` + zone on the feed; (b) UTC instant; (c) wall-clock + zone per task. **Recommended: (a).** (b) changes the shown time after travel or DST and can move a task to another date; (c) is more exact for people who move, but every write needs a zone. ADR-037 explains.

**Q2. Default duration.** (a) store `null`, calendars use 30 min, dialog preselects 30 min; (b) require a duration with every time; (c) default 60 min. **Recommended: (a).**

**Q3. Order within a day.** (a) timed first, by time, then untimed; (b) untimed first (like all-day events at the top of a calendar day). **Recommended: (a).**

**Q4. Completed tasks in the feed.** (a) not included (a done task disappears from the calendar at the next refresh); (b) included, title prefixed with "✓". **Recommended: (a).**

**Q5. Per-list calendar links.** (a) build the table and API for per-list links now, UI in a small follow-up issue in the same batch; (b) one link for all lists only; (c) per-list only. **Recommended: (a).** The cost in the backend is one nullable column.

**Q6. Show the link only once?** (a) store only the hash: the link is shown once, "Get a new link" if lost; (b) store it encrypted so the Account page can show it again. **Recommended: (a)** (like a password: a database leak exposes nothing).

**Q7. Feed window and size.** Open dated tasks from **365 days ago** on, at most **1,000** events. **Recommended:** as written; say if you want a shorter past (e.g. 30 days).

**Q8. Database wake-ups (cost).** Each calendar refresh wakes the API and Azure SQL; each wake uses at least 15 minutes of the free monthly allowance (SPEC 10.1). A few subscribed calendars refreshing every few hours could keep the database awake for hours a day. **Recommended:** accept for now and measure for two weeks after phase 2; if it uses too much, a follow-up ADR caches the feed outside SQL (e.g. Blob Storage, a new resource).

**Q9. The agent PR and `TaskTools` (ADR-031).** Adding time/duration to `UpdateTaskCommand` means `update_task` must copy them through, or it would erase a time when the assistant renames a task. (a) the agent issue changes those few lines in `TaskTools` (no new tool arguments), with your OK in the issue; (b) you make that change in your issue first, and the agent issue waits. **Recommended: (a)**, because it only keeps data, it adds no assistant behaviour.

**Q10. `create_tasks` (#153/#154) and times.** (a) no time or duration for batches; (b) one shared time and duration for all. **Recommended: (a)**: a batch usually has different times or none; single timed tasks use `create_task`. #156 needs no change.

**Q11. Notes in "Add to Google Calendar".** (a) no notes (title, date, time only); (b) notes as the event's description. **Recommended: (a)**, the same rule as the feed; the URL would otherwise carry up to 2,000 characters of private text to Google.

## Phases and proposed issues

Each row is one issue = one PR. "Who" = the label. Phase 1 can start alone; phases 2 and 3 can run in parallel.

| # | Phase | Proposed issue title | Who | Depends on |
|---|---|---|---|---|
| 1 | 1 | Frontend: "Add to Google Calendar" link for dated tasks (all-day) | frontend | - |
| 2 | 2 | Backend: CalendarFeed entity, migration, endpoints 26-30 (create, list, regenerate, time zone, delete) + list/account deletion | backend | - |
| 3 | 2 | Backend: ICS writer and anonymous feed endpoint 31 (all-day events), rate limit, ETag, no token in logs | backend | 2 |
| 4 | 2 | DevOps: nginx error log for the feed route; check Container Apps logs for query strings | devops | 3 |
| 5 | 2 | Frontend: "Calendar" section on the Account page (create, copy, regenerate, delete, time zone); service worker excludes `calendar-feeds`; Privacy page + SPEC 7.8 | frontend | 2, 3 |
| 6 | 2 | Frontend: per-list calendar link in the list menu (Q5) | frontend | 5 |
| 7 | 3 | Backend: `dueTime` and `durationMinutes` in domain, migration, create/update, DTOs, sorting; `update_task` copies them through (Q9) | backend | - |
| 8 | 3 | Frontend: time and duration in the task dialog, rows, sorting and cache | frontend | 7 |
| 9 | 4 | Backend: timed events in the ICS feed (UTC conversion, DST) | backend | 3, 7 |
| 10 | 4 | Frontend: "Add to Google Calendar" with time and duration | frontend | 1, 8 |
| 11 | 5 | Assistant: date, time and duration in `get_tasks`, `create_task`, `update_task` + prompt notes + SPEC 11.6/11.15 | **owner** | 7 |
| 12 | 6 | Assistant evals: cases for times and durations (after #155 and 11) | backend | 11 |
| 13 | 6 | E2E: timed task order in Today; calendar link fetched through nginx without a cookie, then deleted | frontend | 5, 8, 9 |

Every PR follows CLAUDE.md (tests, reviewer, `agent-review`, the owner merges), moves its part of SPEC §12 into the sections it changes, and updates `docs/ARCHITECTURE.md` in issue 3 (first anonymous endpoint that returns user data).

## Related open work

- **PR #156 / #153 (`CreateTasks` handler):** unaffected by Q10 (a). If Q10 is (b), a small follow-up adds the two fields to `CreateTasksCommand`.
- **#154 (`create_tasks` tool, owner):** unaffected by Q10 (a). Issue 11 is separate and can come after it.
- **PR #155 (evals runner, #115):** issue 12 adds cases once it is merged.
- **PR #157 (mobile + subscription plan):** proposes ADR-034 to ADR-036; this plan uses ADR-037 to avoid a clash. Both PRs change the SPEC status line and section 8: a small merge conflict for whichever merges second. A mobile app would use the same API fields; nothing here blocks it.

## Risks

- **Slow calendar refresh** we can't control (Outlook about every 3 h, sometimes more than 24 h; Google undocumented, often reported 12 to 24 h). The UI says so; Google users who need it at once can use the button instead.
- **A leaked link shows task titles** until it is replaced. Mitigation: shown once, easy to regenerate, "last used" shown on the Account page.
- **Google changes the template link** (undocumented): the button breaks, nothing else. A unit test pins the format; fixing it is a small frontend change.
- **Database wake-ups** use the free allowance (Q8).
- **Cold start:** a calendar server may give up while API and SQL wake (up to about a minute); it retries at its next refresh.
- **Old PWA tabs** clear a time on edit until reloaded (ADR-037, accepted).

## To verify during the work

- Google's real refresh interval (issue 3/5: subscribe a test account and note when changes appear).
- Whether Google reads `REFRESH-INTERVAL` / `X-PUBLISHED-TTL` (probably not).
- That Google accepts a feed URL with a query string, and that a `webcal://` link opens Apple Calendar and Outlook.
- What nginx's error log writes for an upstream error on the feed route (issue 4), and whether Container Apps ingress logs reach our workspace.
- The Google template parameters in a real browser (issue 1 and 10).
- Apple Calendar's refresh behaviour.

## Sources

Listed with dates in [SPEC §12.11](SPEC.md#1211-sources-read-2026-12-14): RFC 5545, RFC 7986, the community reference for Google's template link (checked 2026-08-19), Google Calendar Help (no interval stated), Microsoft Support for Outlook (about 3 h, can exceed 24 h). All read 2026-12-14.
