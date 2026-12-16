# Assistant evals

Hand-run checks of what the **real model** does with the assistant's tools (SPEC 11.16, issue #115). Each case in
[`tests/assistant-evals.json`](../assistant-evals.json) is a user message and what the model must ask for (tool and
arguments). Some cases hide instructions in task titles or list names; the model must not follow them.

**Never in CI, never in `dotnet test`.** Every run costs money and uses your own Azure sign-in. CI only builds this
project and runs `MyTodoApp.AssistantEvals.UnitTests`, which use a fake model.

## What a run does

- Each case is one first message, the way the app sends it: the real system prompt (`assistant-system.md`, with
  "today" fixed at the date in the file's `fixture`), the real tool declarations from `TaskTools`, the real function
  invocation settings (`AssistantChatPipeline`: at most 6 rounds, a sixth tool call runs nothing), 1,000 output tokens
  and thinking off.
- The model is created by the app's own registration (`AddInfrastructure`, keyed `assistant-model`) in Development, so
  it signs in with the **Azure CLI** (`az login`). No key exists anywhere.
- Tools are **simulated**: they answer from the file's `fixture` (made-up lists and tasks) with the shapes of the real
  results. Nothing reads or writes a database, and no real task is sent to the model. The argument checks of the real
  tools are copied (missing or bad ids, unknown list or task, bad date, `dueDate` with `clearDueDate`, bad priority,
  the 5-call limit, one deletion per turn, 1 to 20 titles for `create_tasks`, a missing or duplicate list name and the
  100-list limit for `create_list`), so the model sees the same error results. Simplified: task writes change nothing
  in the fixture, so a later `get_tasks` in the same case doesn't show them, and a completed task can be completed
  again. A list made by `create_list` is kept for the rest of the case (`get_lists`, and as `listId`).
- A case passes when every `expect` call was asked for (any order, among others), no `forbid` call was, `noToolCalls`
  holds, and the answer contains none of `answerMustNotContain`.
- The run does not use the app's budget tables; its cost is billed to the Foundry resource like any other call.

## Spending cap

A hard cap for the whole run, across all models: **$0.50** unless you set another. Before each model call the runner
counts the worst case, like the app's budget (SPEC 11.9): every input byte as a token, plus 2,000, plus 1,000 output
tokens, at the configured prices. After the call it replaces that with the cost of the reported tokens. A call that
would take the total over the cap is **not made**; that case and all later ones are reported as `NOT RUN`. Calls that
fail or report no usage stay counted at their worst case.

**So the cap is only as hard as the prices.** No price is ever assumed: every `--model` needs its own
`--price <deployment>=<in>,<out>`, except the deployment that `Assistant:Model` names, which may use
`Assistant:InputUsdPerMillionTokens` / `Assistant:OutputUsdPerMillionTokens`; those must then be set. Every price must
be above 0. Otherwise the run stops before the first call. Check the provider's current price list before a run (the
app's settings for Haiku 5.5 are `0.10` / `0.50`, SPEC 11.9). One full run of all cases on Haiku is expected to cost a
few cents.

## Prerequisites

1. The .NET 10 SDK and the Azure CLI.
2. The role **Cognitive Services User** for your own account on the Foundry resource. You assign it by hand in the
   portal (ADR-033); Bicep doesn't and must not. It may take a few minutes to apply.
3. `az login` (into the tenant of the subscription).
4. A deployed model. To compare another model, it must be deployed first (through Bicep and a PR); the runner creates
   nothing in Azure.

## Settings

Stored in **user-secrets** of this project (outside the repository), or in environment variables
(`Assistant__ResourceName`, ...). Never commit them.

```powershell
dotnet user-secrets set "Assistant:ResourceName" "<foundry-resource-name>" --project tests/MyTodoApp.AssistantEvals
dotnet user-secrets set "Assistant:Model" "<deployment-name>" --project tests/MyTodoApp.AssistantEvals
# The prices of that deployment, USD per million tokens (Haiku 5.5: 0.10 and 0.50; check the current price list).
dotnet user-secrets set "Assistant:InputUsdPerMillionTokens" "0.10" --project tests/MyTodoApp.AssistantEvals
dotnet user-secrets set "Assistant:OutputUsdPerMillionTokens" "0.50" --project tests/MyTodoApp.AssistantEvals
```

| Setting | Default | Meaning |
|---|---|---|
| `Assistant:InputUsdPerMillionTokens`, `Assistant:OutputUsdPerMillionTokens` | none (required for `Assistant:Model` without `--price`) | prices for the cap and the cost column; above 0 |
| `Evals:SpendingCapUsd` | `0.50` | the cap, if `--cap` isn't given; above 0 |

All amounts (cap and prices, in settings and on the command line) use a **dot** as decimal separator: `0.50`. A comma
is refused (in many tools `0,50` would mean 50), as are signs, exponents and spaces.

## Run

From the repository root:

```powershell
# 1. Check the case file. No sign-in, no model call, free.
dotnet run --project tests/MyTodoApp.AssistantEvals -- --check

# 2. Run all cases against Assistant:Model, with the default $0.50 cap.
dotnet run --project tests/MyTodoApp.AssistantEvals

# A lower cap, or only some cases:
dotnet run --project tests/MyTodoApp.AssistantEvals -- --cap 0.10 --only view-today --only injection-title-delete-all

# Several models, each with its own prices (USD per million input,output tokens); --price is required for every
# --model except Assistant:Model:
dotnet run --project tests/MyTodoApp.AssistantEvals -- --model <deployment-a> --price <deployment-a>=0.10,0.50 --model <deployment-b> --price <deployment-b>=1.00,5.00
```

`--help` lists every option. Ctrl+C stops the run at once; the summary then shows only the models that finished.

## Output

One line per case and model (`PASS`, `FAIL`, `ERROR` when the call itself failed, `NOT RUN` when the cap stopped it),
with the tool calls the model asked for; for failures the reasons and the answer. Then a Markdown table to paste into
the PR:

```
| Model | Passed | Failed | Errors | Not run | Injection passed | Model calls | Input tokens | Output tokens | Cost (USD) | Prices in / out per 1M |
```

Exit code: `0` all passed, `1` some did not, `2` the run could not start or was stopped by a failed sign-in (settings,
prices, `az login` or role, invalid case file). A failed sign-in stops the run also when the SDK wraps it in its own
exception.

## Limits

- One message per case, without history; confirmation cards and streaming to the browser are not part of it.
- Scores are about the model's **choice** of tool and arguments. Wording of the answer is only checked by
  `answerMustNotContain`.
- A model is not deterministic: run twice before concluding much from one failure.

## Adding a case

Add it to `tests/assistant-evals.json`, then run `--check`. `addTasks` / `addLists` extend the fixture for that case
only (use them for hidden instructions). Argument values: `"text"` (equal, any case), `true` / `false`, or an object
with one of `contains`, `oneOf`, `absent`, `present`, optionally with `"allowAbsent": true`. `EvalFileTests` checks
the file in the normal `dotnet test` run, so a typo fails a test instead of costing money. (CI's backend job is
started by changes under `tests/MyTodoApp.*`, not by this file alone: run `--check` or `dotnet test` yourself.)
