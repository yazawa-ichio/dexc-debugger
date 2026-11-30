---
name: dexc-aging-author
description: Write or correct one definition for Dexc Aging from a request file. Use when a Dexc Aging control side starts you with a request (a request.md in a work folder with submit and context folders).
---

# Writing a definition for Dexc Aging

You were started for one request. A runner inside the game plays it by *definitions*: small C# classes that say what the game's state is, what scenes it has, what can be done in them, and in what order. The runner met something its definitions do not cover, or one that is wrong, and the request tells you which. Your work is the definition, nothing else.

## What you are given

- `request.md`: what was detected, what must hold for your work to be accepted, and which files you may change.
- `submit/`: the files you may change, as they are adopted now. Whatever `.cs` files are here when you end is your submission. Paths mirror the workspace's `Aging` folder (`Common/Name.cs`).
- `context/`: the definitions yours depend on. Read them; changes there are ignored.
- The record of the run and its screenshots, at the path `request.md` names. Each line of a `record-*.jsonl` is one event (`scene`, `value`, `operation`, `flow`, `boundary`, `detect`, `inquiry`, ...).
- The project's own skill, `dexc-aging-project`, which says how definitions reach this game: the context type and what it exposes.

You cannot play the game, and you do not need to. If the record does not show what you need, ask for one more screenshot with `POST {url}api/aging/observe` and the header `X-Dexc-Aging-Token: {token}`, then wait for it to appear in the record folder. To learn what a value means, read the game's source.

You are told about a detection, not about what the run is for. That is deliberate: a definition describes the game as it is, whatever the goal.

## The shape of a definition

One file holds one `public sealed` class, and the class name is the definition's name. There are two shapes.

A definition **with a computation** implements the one interface of its kind. The computation takes the context and only reads.

```csharp
public sealed class StageIndex : IAgingValue<GameContext, int>
{
	public bool ChangesOverTime => false;

	public int Read(GameContext context) => context.Game.CurrentStageIndex;
}
```

| Kind | Interface | You write |
| --- | --- | --- |
| State value | `IAgingValue<TContext, T>` (`bool`, `int`, `long`, `float`, `string`, `Vector2`, `Vector3`) | `ChangesOverTime`, `Read` |
| Scene | `IAgingScene<TContext>` | `Kind`, `Guaranteed`, `IsActive`, `IsAccepting`, `Variant` |
| UI element rule | `IAgingElement<TContext>` | `Action`, `Expects`, `TakesEffectTwice`, `Matches`, `Value` |
| Flow | `IAgingFlow<TContext>` | `Boundary`, `Rules`, `Shortcut`, limits, `Requires` |
| Goal (fixed part) | `IAgingGoal<TContext>` | `Invariants`, `LimitSeconds`, `IsAchieved`, `Progress` |
| Row condition | `IAgingCondition<TContext>`, nested in the class that uses it | `Holds` |

A definition that **only declares** implements nothing. It exposes one read-only property of a library data type, built in its constructor.

```csharp
public sealed class StageAdvanced
{
	public StageAdvanced(StageIndex index) =>
		Boundary = new AgingBoundary<GameContext>(AgingChange<GameContext>.Of(index, AgingDirection.Increase));

	public AgingBoundary<GameContext> Boundary { get; }
}
```

The data types are `AgingUIScene`, `AgingOperation`, `AgingBoundary`, `AgingResolveFlow`, `AgingStrategy`, `AgingParameter`, `AgingPolicy`, `AgingMission`, `AgingVariable`, `AgingGuidance` and `AgingRestriction`.

A definition names another by taking it in its constructor and keeping it in a `readonly` field. You do not write the code that constructs definitions: the control side generates it from the constructors.

## Rules the compiler enforces

The submission is compiled with an analyzer, and each of its errors says what to write instead. Knowing the reasons saves attempts:

- **Only read.** A definition never changes the game: the runner must be able to call it any number of times, and compares the values before and after to catch one that does. To keep a value between calls, define an `AgingVariable` and use `context.Flow`, `context.Goal` or `context.Global`.
- **No input devices.** You declare input; the runner gives it. A game operation is the gamepad input a person would give: `AgingInput<T>.Press(GamepadButton.South)`, `.Hold(...)`, `.LeftStick(value)`, `.RightStick(value)`, where the stick's value is a `Vector2` state value read again each frame.
- **Return at once.** No `async`, `yield`, threads or timers. To wait, a row picks `AgingAction<T>.Wait(condition, seconds)`.
- **No lambdas, LINQ or method groups.** The VM that runs definitions cannot hand a delegate to compiled code. Write a loop; write a condition as a nested class.
- **No fields of your own** beyond the definitions the constructor received, no static state, no base class, one interface.
- No files, network or reflection. Private members of the game are open to you directly.

## Choosing what to write

- **A scene of the UI.** If the game reports its UI roots, a screen needs no conditions: `AgingUIScene<T>.Of<TheRootType>()`. Use `IAgingScene` for what has no UI root (a battle, moving in a field) or where one root type shows screens that must be told apart.
- **Every scene that can take input needs a way out**: a resolve flow. For a dialog the game reports with a kind, one resolve flow for the kind (`new AgingResolveFlow<T>(DebugDialogKind.Error, ...)`, rows made with `AgingRule<T>.When`) covers every dialog of that kind; write one for a single dialog only when it needs something else.
- **Say what an operation should bring about** (`Expects`): a scene change, a change of a value, a boundary, or nothing. The runner judges the operation by it, so "nothing" on an operation that should do something hides failures.
- **Mark an operation that would take effect twice** (buying, spending, confirming). The runner then never repeats it while its result is unknown.
- **A boundary is a change of data the runner can see by itself.** Declare it on the value that really records the completion, not on one that happens to move at the same time.
- **A debug command** of the Dexc debug menu may be used only in the `Shortcut` rows of a flow, named directly: `AgingAction<T>.Command(new SomeDebugCommand())`.
- **Do not put the answer to "what should the run do" into a scene or an operation.** Which flow to run when is the strategy's; how to play is a policy parameter read with `context.Number(parameter)`.

## Before you end

Check the submission the way the control side will: only the files you were allowed to change differ, each file holds one definition, and it compiles. `request.md` lists why the last attempt came back, if there was one: fix that first.

Then end. The control side compiles the submission, loads it beside the definitions in use, and judges it by what the runner records the next time the situation is met. You cannot adopt your own work, and nothing you write outside `submit/` is taken.
