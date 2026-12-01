---
name: dexc-aging-setup
description: Prepare a project's skills for Dexc Aging - copy the base skills into the workspace and generate the project's own skill from the game's integration code. Use when asked to set up or refresh the Dexc Aging skills of a project, after the library was updated or the game's integration changed, or when the skill check fails.
---

# Preparing the skills of a project for Dexc Aging

Agents that write definitions need two things no general skill can hold: how definitions reach *this* game, and where things are in *this* workspace. You generate that as a small skill from the game's integration code, so that nobody writes it by hand and it can be checked.

## Steps

1. **Copy the base skills.** Copy `dexc-aging-author`, `dexc-aging-lead` and `features.json` from the library's `Aging/Skills~` into the workspace's `Aging/Skills`. They are copies: never edit them there. If one is wrong, the original in the library is what changes.

2. **Read the integration.** Find where the game creates its `AgingRunner<TContext>`. From there read:
   - the context type (`TContext`, derived from `AgingContext<TContext>`) and the members it exposes to definitions;
   - the virtual gamepad it passes, and which of its controls the game reads;
   - whether it gives an `IAgingUISource`, and which UI root types and dialog kinds that reports;
   - whether it gives an `IAgingPause`;
   - which calls to `DebugNotice.Notify` the game makes (the category and the value of each);
   - the commands it registers with the Dexc debug menu;
   - how it returns to its initial state (`-dexc-aging-reset`).

3. **Write `Aging/Skills/dexc-aging-project/SKILL.md`.** State those facts, each with the file it was read from. Keep it to the connection: the entry points the integration exposes, and where definitions and records are in the workspace.

4. **Write `Aging/Skills/dexc-aging-project/facts.json`** beside it, listing every type, member, file and command the skill names, so that the check can confirm they exist:

   ```json
   {
     "types": [{ "name": "Game.Aging.GameContext", "members": ["Game", "Pad"] }],
     "files": ["Aging/Common"],
     "commands": ["dotnet"]
   }
   ```

   Type names are metadata names (`Namespace.Outer+Nested`). File paths are relative to the workspace.

5. **Run the check**: `Dexc.Aging.Control skills --build <name>`. Fix what it reports and run it again.

6. **Tell the operator to read the project's skill.** The check confirms that what the skill names exists. Whether it describes it rightly is for a person to read.

## What does not go into the project's skill

- **Knowledge of the game's content**: its scenes, what its operations do, how to get through it. That is what definitions are for. A fact written in a skill is never compiled, checked or verified, and a skill that carries such facts becomes the place agents put them in place of definitions. The line: the skill ends at the entry points the integration exposes. Which member of which game type means "the stage is cleared" is for the author to find in the game's code and to write as a state value.
- **Missions, goals and policy values.** Every role reads the skills, and an agent that writes a definition is not told what the run is for.
- **Anything the library does not do.** `features.json` lists what is usable and what is not there yet; do not describe a way to do the second.
- **Credentials, and anything true of one machine only.** The control side issues a credential for each request.
