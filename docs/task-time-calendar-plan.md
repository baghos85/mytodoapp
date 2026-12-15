# Plan: task times, durations and "Add to Google Calendar"

> **Status: approved by the owner 2026-12-15 (all recommendations; answers below).** Issues #159 to #165. Built so far: the backend (#160) and times and durations in the UI (#161). The contract is in [SPEC §12](SPEC.md#12-task-times-durations-and-add-to-google-calendar-partly-built) and the sections it points to, the decision in [ADR-037](DECISIONS.md) (Accepted).

## Goal

Tasks get an optional **time** and **duration**, so they can be real time blocks. An **"Add to Google Calendar"** button on a task opens Google Calendar with the event filled in (all-day without a time); the user presses Save. It is a copy: later changes don't reach Google. No Google sign-in, OAuth or Google review. The assistant can set and change date, time and duration; the owner writes those tool changes (ADR-031).

## Owner decisions already made

- 2026-12-14: optional **time and duration**; the date stays optional; a time needs a date.
- 2026-12-14: the assistant can set/change date, time, duration: the **owner** writes the tools, in a separate issue. Agents write everything else.
- **2026-12-15: Google button only, no calendar feed for now.** A subscribable ICS link was planned and reviewed in the earlier commits of PR #158; the owner deferred it because of the secret-link risk, the polling cost (up to about $33.50 a month when a calendar polls every 5 minutes; about $0 for hours-long polling) and the extra storage account, role, package, anonymous endpoint and write rules. ADR-037 summarises what a future version would need.

## Owner answers (2026-12-15)

All recommendations:
- **Q1 (a):** wall-clock `TimeOnly`, no time zone stored.
- **Q2 (a):** duration `null` when not given; the Google button uses 30 minutes; the dialog preselects 30 minutes.
- **Q3 (a):** within a day, timed tasks first (by time), then untimed.
- **Q12 (a):** in `PUT /tasks/{id}` a missing `dueTime` / `durationMinutes` keeps the stored value, an explicit `null` clears it, and clears cascade to missing dependent fields. Built in #160.
- **Q9:** not needed (follows from Q12 (a)); `TaskTools` is unchanged until the owner's issue #163.
- **Q10 (a):** no times in `create_tasks`.
- **Q11 (a):** no notes in the Google link.

## The main choices, in plain words

| Question | Recommendation | Why |
|---|---|---|
| How is the time stored? | As a **wall-clock time** ("09:30") with no zone, next to the date (`TimeOnly`). | It means what the user typed, wherever they are, and Today/Upcoming keep working by date (ADR-013). A deliberate exception to "store times as UTC", which is about instants. |
| Does the server need the user's time zone? | **No.** | Without a feed, nothing places a time on an absolute timeline without a browser. The Google link uses the browser's zone (`ctz`), and Google handles DST. Today/Upcoming keep getting the zone per request, as now. |
| Duration? | 5 min to 24 h, optional. If missing, the Google button uses **30 min**; the dialog preselects 30 min when you set a time. | Proper time blocks by default. |
| Order within a day? | **Timed first** (by time), then untimed. | The more specific first, like "no due date last" today. |
| What goes to Google? | Title, date, time and duration; **no notes**. Only when the user presses the button. | Private text stays with us. |

## Open questions (owner): options and a recommendation each (answered 2026-12-15, see above)

**Q1. Storing the time.** (a) wall-clock `TimeOnly`, no zone stored; (b) UTC instant; (c) wall-clock + a zone per task or per user. **Recommended: (a).** (b) changes the shown time after travel or DST and can move a task to another date. (c) was needed only for the calendar feed (a calendar server fetches without a browser); without the feed nothing uses a stored zone, so it isn't worth storing. When built, the `CLAUDE.md` line "Store times as UTC" needs your small edit (instants UTC; due dates and times wall-clock).

**Q2. Default duration.** (a) store `null`, the Google button uses 30 min, the dialog preselects 30 min; (b) require a duration with every time; (c) default 60 min. **Recommended: (a).**

**Q3. Order within a day.** (a) timed first, by time, then untimed; (b) untimed first (like all-day events at the top of a calendar day). **Recommended: (a).**

**Q12. What `PUT /tasks/{id}` does when `dueTime` / `durationMinutes` are missing.** Old app versions don't send them: a PWA tab until it reloads, and the planned store apps (PR #157) for months. (a) missing = **keep** the stored value, explicit `null` = clear; (b) missing = `null` (clears the time on every edit by an old client). **Recommended: (a).** The server can tell "missing" from `null` while reading the request, without a new package. SPEC 4.6 (13) says "All properties must be present"; these two fields become the stated exception (a note in 4.6 points to 12.4). **Also recommended with (a): an explicit clear cascades to dependent fields that are missing** from the request: clearing the date also clears time and duration, clearing the time also clears the duration; values sent in the same request still win and are validated. The assistant's `clearDueDate` / `clearDueTime` follow the same rule.

**Q9. `TaskTools.update_task` (ADR-031).** Only matters if Q12 is (b): then `update_task` would wipe a time when the assistant renames a task. (a) the agent backend issue adds a few lines in `TaskTools` that copy the stored time and duration through, with your OK in that issue; (b) you make that change first and the agent issue waits. **Recommended: Q12 (a), which makes this question go away;** otherwise Q9 (a).

**Q10. `create_tasks` (#153/#154) and times.** (a) no time or duration for batches; (b) one shared time and duration for all. **Recommended: (a).** #156 needs no change.

**Q11. Notes in "Add to Google Calendar".** (a) no notes (title, date, time only); (b) notes as the event's description. **Recommended: (a)**: the URL would otherwise carry up to 2,000 characters of private text to Google.

(Q4 to Q8 were about the calendar feed and are gone with it. The numbers are kept so the PR discussion stays readable.)

## Phases and proposed issues

Each row is one issue = one PR. "Who" = the label. Issue 1 can start at once; issue 2 can run in parallel.

| # | Phase | Proposed issue title | Who | Depends on |
|---|---|---|---|---|
| 1 | 1 | Frontend: "Add to Google Calendar" link for dated tasks (all-day); privacy page sentence about the button | frontend | - |
| 2 | 2 | Backend: `dueTime` and `durationMinutes` in domain, migration, create/update (Q12 incl. the clear cascade, with its integration test), DTOs, sorting | backend | - |
| 3 | 2 | Frontend: time and duration in the task dialog, rows, sorting and cache; privacy page "due times and durations" | frontend | 2 |
| 4 | 3 | Frontend: "Add to Google Calendar" with time and duration | frontend | 1, 3 |
| 5 | 4 | Assistant: date, time and duration in `get_tasks`, `create_task`, `update_task` (`clearDueDate` / `clearDueTime` cascade as in SPEC 12.4) + prompt notes + SPEC 11.6/11.15 | **owner** | 2 |
| 6 | 5 | Assistant evals: cases for times and durations | backend | #155, 5 |
| 7 | 5 | E2E: set a time and duration, see order and label in Today; the Google button's link | frontend | 3, 4 |

If Q12 is (b), issue 2 also copies times through in `TaskTools` (Q9). Every PR follows CLAUDE.md (tests, reviewer, `agent-review`, the owner merges) and moves its part of SPEC §12 into the sections it changes. `docs/ARCHITECTURE.md` doesn't change (no new resource, container or flow).

## Related open work

- **PR #156 / #153 (`CreateTasks` handler):** unaffected by Q10 (a).
- **#154 (`create_tasks` tool, owner):** unaffected by Q10 (a). Issue 5 is separate and can come after it.
- **PR #155 (evals runner, #115):** issue 6 adds cases once it is merged.
- **PR #157 (mobile + subscription plan):** proposes ADR-034 to ADR-036; this plan uses ADR-037. Both PRs change the SPEC status line, section 8 and the end of `docs/DECISIONS.md`: small merge conflicts for whichever merges second. If this one merges first, ADR-037 stands before 034–036 in the file (harmless). The store apps are why Q12 recommends "missing = keep".

## Risks

- **Google changes the template link** (it is undocumented): the button breaks, nothing else. A unit test pins the format; fixing it is a small frontend change.
- **Old app versions** clear times on edit, only if Q12 is (b).
- **Expectation:** users may expect the calendar to update when they change the task. The button's help text says it adds a copy.

## To verify during the work

- The Google template parameters in a real browser, on desktop and Android (issues 1 and 4).

## Sources

Listed in [SPEC §12.10](SPEC.md#1210-sources): the community reference for Google's template link (checked against the live editor 2026-08-19, read 2026-12-14) and RFC 5545 §3.6.1 (exclusive end date for all-day events). Sources for the deferred feed (SQL free tier, Container Apps billing and prices, Outlook refresh intervals) are cited in ADR-037 and the history of PR #158.
