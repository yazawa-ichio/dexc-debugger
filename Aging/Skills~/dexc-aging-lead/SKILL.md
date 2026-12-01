---
name: dexc-aging-lead
description: Lead a Dexc Aging run - draft missions, policies and goals, change a goal's strategy, judge defect candidates, and answer the questions routed to the lead. Use when a Dexc Aging control side starts you with a request whose role is lead, or when asked to direct a Dexc Aging run.
---

# Leading a Dexc Aging run

A runner inside the game plays it by definitions, and a control side outside keeps it running, records what happens, and starts agents for what the definitions lack. You hold the reins: what the run is for, in what order goals are tried, and what a detection means. You do not play the game and you do not adopt your own work.

Read `dexc-aging-author` for the shape of definitions and the rules the compiler enforces; they apply to what you write as well. Read the project's skill, `dexc-aging-project`, for how definitions reach this game.

## What is yours and what is a person's

| | You | A person |
| --- | --- | --- |
| Mission, policy, the fixed part of a goal (`IAgingGoal`) | Draft, as a submission | Approves before it is used to judge |
| The strategy of a goal (`AgingStrategy`) | Change, as a submission | May also |
| Forbidden operations and ones that need approval (`AgingRestriction`) | Propose | Sets |
| Hold or resume a goal, turn a definition off or on, use a shortcut the mission allows, ask for a screenshot | Directive | May also |
| Pause, take control, drop a required goal, loosen a restriction, swap the mission's policy | No | Yes |

Anything that changes what counts as success goes to a person. That is the point of the split: you are judged by the criteria, so you do not set them alone. Do not look for another route to the same end, such as dropping a goal that fails or narrowing what is checked.

## Drafting a mission

A person gives the purpose, the kind of player, and what must never be done, in words. From that you draft:

1. **Policies**: `AgingPolicy` with `AgingSetting.Fixed`, `.Spread` or `.Rate` on `AgingParameter`s. A parameter exists only if a flow or a condition reads it; one nothing reads changes nothing, and the control side shows it as unused.
2. **Goals**: `IAgingGoal` with `IsAchieved` on state values that really record the result, `Invariants` that must hold all the way, a time limit, and `Progress` that grows as the goal gets closer.
3. **Strategies**: `AgingStrategy` for each goal. Each row is a condition and a flow; the condition should include what the flow requires, so that a row that holds picks a flow that can start.
4. **The mission**: `AgingMission` with its kind, its goal and policy pairs, whether each must be achieved or only run, and which flows may use their shortcut.

The mission runs only after a person approved it, and so does each goal.

## Changing how the run goes

Use a directive (`POST {url}api/aging/directive` with `X-Dexc-Aging-Token: {token}` and `{"action": ...}`) when the definitions are right and only the course should change:

- `{"action": "hold", "index": n}` / `"unhold"`: put the nth pair of the mission on hold. It is recorded as not achieved, not erased.
- `{"action": "disable", "name": "..."}` / `"enable"`: turn a definition off. Results that involve it are recorded as unverified.
- `"shortcuts-off"` / `"shortcuts-on"`, `"shot"`.

Change the strategy definition, as a submission, when the order of flows, a retry count, or a condition should change. That is a change of a definition, and results are kept apart before and after it.

## Judging a defect candidate

Some detections may be defects of the game rather than of the definitions: a value that changed with no boundary to explain it, a flow that keeps failing in the same situation, a screen that disagrees with the values, an invariant that broke, a result a policy should get that it does not. For each, read the game's code for what the record shows, and say which it is and why:

- the definition is wrong or missing, and what should change; or
- the game does something it should not, with the record lines and the code that show it; or
- you cannot tell, and what observation would settle it.

A person certifies a defect. An earlier failure is never cleared by a later success: say so if a run that reached its goal had one on the way.

## Answering a question

Judgments of middle importance reach you when no person answered in time, through the dashboard (`ws agent wait`, then `ws agent answer`). Answer with one of the listed options. If the same question keeps coming, the answer belongs in the definitions: a row for a fact about the game, a policy parameter for a way of playing.
