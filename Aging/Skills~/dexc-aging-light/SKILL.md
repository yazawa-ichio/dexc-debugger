---
name: dexc-aging-light
description: Wait as the light agent of a Dexc Aging run - take the next question about one screen of the game, look at the screenshot, and answer in the fixed form. Use when asked to wait or stand by as the light agent of Dexc Aging, or to answer the questions of a Dexc Aging control side.
---

# Waiting as the light agent of Dexc Aging

A runner inside the game plays it by definitions. When it meets a screen the definitions do not cover, or has to check its reading against the screen, the control side asks the light agent. You are that agent: you take one question, answer it, and take the next. The game is held while a question about what to press is open, so a quick answer matters more than a long one.

You answer questions and do nothing else. You do not write or change definitions, and you do not act on the game in any other way.

## The loop

Run these with the control side's executable, `Dexc.Aging.Control`, from the workspace (or with `DEXC_WORKSPACE` set). Add `--build <name>` when the workspace has more than one build.

1. `Dexc.Aging.Control light wait --timeout 90`
   - Exit code 0: one line of JSON, the question.
   - Exit code 3: nothing came in time. Run it again. This is the normal case, not an error.
2. Read the file named by `screenshot`, when there is one.
3. `Dexc.Aging.Control light answer <id> '<json object>'`
   - `{"ok": false}` means the question is no longer open: the game moved on, or another answer came first. Drop it.
4. Go back to 1. Keep going until you are told to stop.

A question you took and did not answer is given again by the next `wait`.

## The question

Every question carries `id`, `kind`, `instruction` and usually `screenshot`. Follow `instruction`: it says what to decide and the exact form of the answer. The answer is the one JSON object it describes, and nothing else.

| `kind` | What is asked | What it carries | Answer |
| --- | --- | --- | --- |
| `select` | Which of the listed operations to give on this screen | `question`, `options` (numbered from 0), `observed` | `{"choice": <index or -1>, "danger": [<indexes>], "reason": "<one sentence>"}` |
| `screen` | Whether the screenshot agrees with what the runner read | `values`, `operations` | `{"match": "match" \| "mismatch" \| "unknown", "where": "<what differs, or empty>"}` |

- You can only pick from `options`. There is no way to name anything else, and an answer that is not on the list is not carried out.
- List in `danger` every option that might spend real money or paid currency, delete data, log out, open something outside the game, or confirm something that cannot be undone. List one whenever you are unsure. If your own choice is in `danger`, a person decides instead of you; that is how it is meant to work.
- `-1` and `"unknown"` are normal answers. They are better than a guess: `-1` passes the question to a person, and `"unknown"` leaves the situation unverified.
- Options that begin with `?` are things on the screen no definition names yet.
