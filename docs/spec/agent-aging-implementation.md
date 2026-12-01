# エージェントによる自動エージング 実装設計（案）

未承認の案である。[概念設計](agent-aging.md)が定めた概念と規則を、実現する手段を定める。

- 概念設計に無い規則、概念、機能は、足さない。この文書の各項目は、概念設計の節か、利用者の決定にたどれる。
- 概念設計のままでは、手段を1つに決められなかった箇所は、利用者が決めた。決定は、9章に並べる。
- 設定の値、通信と記録の項目の細部、内部のクラスの分け方は、実装して動かしながら決める。この文書では決めない。
- どの内容も、コードを読んで決めたものであり、実行では確かめていない。

## 1. 構成

### 1.1 パッケージとアセンブリ（概念設計 1章、6.4）

汎用の機能は、新しいパッケージ Dexc Aging（`jp.yazawa-ichio.dexc-aging`）にまとめる。

| 置き場所 | アセンブリ | 動く場所 | 内容 |
| --- | --- | --- | --- |
| `Aging/Runtime` | `Dexc.Aging` | ゲームの中 | 実行部。定義が実装する interface を含む |
| `Aging/Backends/ILRuntime` | `Dexc.Aging.Backend.ILRuntime` | ゲームの中 | ILRuntime が定義のクラスを呼ぶためのアダプター（3.6） |
| `Aging/Tools~/Control` | `Dexc.Aging.Control`（.NET の実行ファイル） | ゲームの外 | 統制部 |
| `Aging/Tools~/Analyzer` | Roslyn の Analyzer | ゲームの外 | 提出時の静的検査（3.5） |
| `Aging/Skills~` | — | — | おおもとのスキルと、スキルを作るスキルの原本（5.10） |

- `Dexc.Aging` は、`Dexc.Autopilot`、Dexc 本体（`Dexc.Runtime`）、Input System を参照する。Dexc 本体を参照することは、利用者が決めた。uGUI と UI Toolkit、Dexc QA、Dexc Telemetry は、Version Defines による任意の参照にする（概念設計 6.4 の「どちらもなくても動作する」）。
- アダプターを別のアセンブリにするのは、ILRuntime の型を参照するためである。既存の Autopilot が、VM ごとの実装を `Backends` に分けているのと同じ形にする。
- 統制部は、既存のダッシュボード（`Dexc.Autopilot.Dashboard`）とコンパイラ（`Dexc.Autopilot.Compiler`）を参照し、ワークスペースごとに1つ動かす。可視化と、質問を人とエージェントへ回す仕組みに、既存のものを使うためである（概念設計 10.1）。統制部が既存のダッシュボードの機能を含むので、既存のダッシュボードを別に動かす必要は無い。
- 定義（エージェントが書く C#）は、ビルドに含めない。統制部がコンパイルし、実行中のゲームに読み込ませる（概念設計 6.1）。定義を動かす VM は、ILRuntime である。

### 1.2 ワークスペースの配置（概念設計 5.6、5.11）

既存の Autopilot のワークスペースに、次のものを加える。

| 場所 | 内容 | Git |
| --- | --- | --- |
| `Aging/Common/`、`Aging/Builds/<name>/` | 採用された定義のソース。1ファイルに1定義。重ね方は、既存の Bot と同じ | 入れる |
| `Aging/approvals.json` | 人が承認した定義の、相対パス | 入れる |
| `Aging/aging.json` | 設定（エージェントの起動コマンド、軽量エージェントの方式、制限時間など） | 入れる |
| `Aging/store/` | 統制部が保存するもの（依頼、実行結果、目標の進捗、検証の状態、取り込んだ実行の記録） | 入れない |
| `.state/<name>/aging/` | 実行部が書く実行の記録と、スクリーンショット | 入れない |
| `.state/<name>/eval.jsonl` | スニペットの本文と、実行した時刻（6章の行8） | 入れない |

- プロジェクトに蓄積するものは、採用された定義と、その承認である。その場かぎりのコード（スニペット）は、`Aging/` には入らない。この分け方は、利用者が決めた。
- `Aging/store/` は、統制部とゲームを起動し直しても残す（概念設計 5.11）。`.state/` は、作り直せるものと、その起動の間だけ意味を持つものの置き場所である。どちらも、運用者が Git の対象から外す。

## 2. アプリの組み込み（概念設計 6.3）

アプリは、次の型を実装する。どれも、ビルドに含まれるコンパイル済みのコードである。

| 概念設計 6.3 の項目 | 手段 |
| --- | --- |
| ゲームの型への参照（必須） | `AgingContext<TContext>` を継承した型（`TContext`）を1つ作り、ゲームの型を公開する。定義は、この型を通してゲームを読む |
| ゲームの操作に使う仮想デバイス（必須） | Input System の仮想の `Gamepad` を作り、`AgingRunner<TContext>` に渡す。ライブラリが、このデバイスの状態を直接書く。アプリは、入力を変換する型を実装しない |
| 初期状態に戻す手段（必須） | 起動引数 `-dexc-aging-reset` を受けたら、保存データを初期化してから始める。統制部は、この引数を付けて起動し直す（Editor では、Play Mode を始め直す） |
| 定義の interface を呼ぶための登録（必須） | `new ILRuntimeBackend(new AgingILRuntimeSetup<TContext>())`（3.6、6章の行6） |
| 一時停止の手段（任意） | `IAgingPause` の実装 |
| ショートカットに使うデバッグ機能（任意） | Dexc 本体のデバッグメニューのコマンドとして登録する。定義は、コマンドのクラスを、そのまま指定する（3.2）。ライブラリの側に、包む型は無い |
| 処理の完了を知らせるイベントや、処理の ID（任意） | 完了の回数と、処理の ID を、`TContext` の読み取り専用の値として公開する。定義は、それを状態値として読む |
| UI のルートの通知と、UI の構造のデータ（任意） | `IAgingUISource` の実装。表示している UI のルートごとに、要素（役割、表示している文字列、値、有効かどうか、登録されているイベントの名前、位置を求めるための実体）を渡す。ルートが開いた、閉じたことは、下のゲームの出来事の通知で知らせる |
| ゲームの出来事の通知（任意） | Dexc 本体の `DebugNotice.Notify` を、ゲームのコードから呼ぶ（6.2） |
| Inspector への登録（任意） | 既存の Dexc 本体の Inspector に、ゲームの対象を登録する。実行部は、検知のときに、登録された対象の内容を記録に添える（4.7） |

```csharp
namespace Dexc.Aging
{
	/// <summary>The game as definitions see it. The game derives it and adds its own members.</summary>
	public abstract class AgingContext<TContext>
		where TContext : AgingContext<TContext>
	{
		// ポリシーのパラメーター（概念設計 3.2）
		public bool Flag(AgingParameter parameter);
		public float Number(AgingParameter parameter);
		public int Choice(AgingParameter parameter);
		public bool Succeeds(AgingParameter parameter);

		// 実行状態（概念設計 3.5、4.6）
		public int Failures(IAgingFlow<TContext> flow);
		public float Seconds(IAgingFlow<TContext> flow);

		// スコープを持つ変数（概念設計 3.4）
		public AgingVariables Global { get; }
		public AgingVariables Goal { get; }
		public AgingVariables Flow { get; }

		// 「どれでもよい」選び方（概念設計 5.11）。乱数シードに基づいて、0 以上 count 未満を返す
		public int Any(int count);
	}

	/// <summary>The variables of one scope. The runner keeps their values.</summary>
	public sealed class AgingVariables
	{
		public int Get(AgingVariable variable);

		public void Set(AgingVariable variable, int value);
	}

	public interface IAgingPause
	{
		void Pause();

		void Resume();
	}

	public interface IAgingUISource
	{
		void Collect(AgingUIList list);
	}

	public sealed class AgingUIList
	{
		/// <summary>Starts the elements of one UI root the game shows.</summary>
		public void Root(object root);

		/// <summary>Starts the elements of one dialog the game shows, with its kind.</summary>
		public void Dialog(object root, Dexc.DebugDialogKind kind);

		public void Add(AgingUIRole role, string text, string value, bool isEnabled, string eventName, object target);
	}

	public sealed class AgingUIElement
	{
		public AgingUIRole Role { get; }

		/// <summary>The text it shows.</summary>
		public string Text { get; }

		public string Value { get; }

		public bool IsEnabled { get; }

		/// <summary>The name of the event the game registered on it. Null when the game gave none.</summary>
		public string EventName { get; }

		/// <summary>What its position is taken from: a uGUI component or a UI Toolkit element.</summary>
		public object Target { get; }
	}

	public sealed class AgingRunner<TContext> : IAutopilotHost, IDisposable
		where TContext : AgingContext<TContext>
	{
		/// <summary>The gamepad is the virtual device the game added to the Input System.</summary>
		public AgingRunner(TContext context, Gamepad gamepad, params IAutopilotBackend[] backends);

		public IAgingPause Pause { get; set; }

		public IAgingUISource UISource { get; set; }

		/// <summary>Adds the operations the control side calls to the server the game opened.</summary>
		public void Attach(AutopilotServer server);

		public void Tick();
	}
}
```

- 実行部の主体は `AgingRunner<TContext>` である。アプリが、`TContext`、仮想の `Gamepad`、VM のバックエンドと、任意の項目を渡して作り、毎フレーム呼ぶ（4.1）。
- 仮想の `Gamepad` は、アプリが、Input System に足したものである。ゲームは、実際のゲームパッドと同じ経路で、それを読む（概念設計 6.3）。
- アプリが `IAgingUISource` を渡さない場合は、ライブラリが、uGUI と UI Toolkit の要素を自分で調べる（4.2）。

## 3. 定義の形（概念設計 3.4、6.2）

### 3.1 共通の形

- 1つのファイルに、1つの定義を書く（概念設計 5.6）。1つの定義は、1つの `public sealed` なクラスである。定義の名前は、クラスの名前である。
- 定義の種類は、**計算を持つもの**と、**宣言だけのもの**に分かれる。interface にするのは、計算を持つ種類だけである。
  - **計算を持つ種類**（状態値、場面、識別の規則、選択規則の条件、処理フロー、目標）は、種類の interface を実装する。計算（条件の評価、状態値の読み取り、入力の値の計算）は、interface のメソッドで、引数は `TContext` である。識別の規則だけは、列挙された要素を、2つ目の引数に取る。宣言は、interface のプロパティである。
  - **宣言だけの種類**（UI のルートで決まる場面、ゲーム固有の操作、区切り、解消フロー、戦略、パラメーター、ポリシー、ミッション、変数、誘導、禁止と承認）は、interface を実装しない。ライブラリのデータの型を、読み取り専用のプロパティ1つで公開する。
- 宣言は、ゲームを読まずに返せる。制御プログラムは、読み込みのときに、宣言から構造を読み取り、検査する（概念設計 3.4）。
- **ほかの定義の参照**は、コンストラクターの引数で受け取り、`readonly` のフィールドに持つ。引数の型は、相手の定義のクラスである。定義が参照するほかの定義（概念設計 3.4）は、コンストラクターの引数として、ソースから読み取れる。
- **持てるフィールド**は、コンストラクターで受け取った定義と、自分の宣言を入れる、読み取り専用のものだけである。概念設計 3.4 が、関数の外での値の保持を許さないためである。
- **複数の定義が使う計算**は、状態値として定義する。それ以外の共有のコードは、共有用のファイル（`Aging/Common/Shared/` の `static` なクラス）に置く。共有用のファイルは、それを使う定義の依存に含め、その変更は、それを使うすべての定義の変更として扱う（概念設計 5.6）。
- **エントリー**は、統制部がコンパイルのときに生成する。定義のオブジェクトを、依存される定義から順に `new` で作り、`AgingSet<TContext>.Add` に、名前と相対パスを添えて渡す。実行部は、既存の `IAutopilotModule.Invoke` で、エントリーを1回呼ぶ。

```csharp
// 計算を持つ種類: interface を実装する
public sealed class StageIndex : IAgingValue<StealthContext, int>
{
	public bool ChangesOverTime => false;

	public int Read(StealthContext context) => context.Game.m_CurrentStageIndex;
}

public sealed class ExitDirection : IAgingValue<StealthContext, Vector2>
{
	public bool ChangesOverTime => true;

	public Vector2 Read(StealthContext context) => context.DirectionToExit;
}

// 宣言だけの種類: データの型を、プロパティ1つで公開する
public sealed class StageAdvanced
{
	public StageAdvanced(StageIndex index) =>
		Boundary = new AgingBoundary<StealthContext>(AgingChange<StealthContext>.Of(index, AgingDirection.Increase));

	public AgingBoundary<StealthContext> Boundary { get; }
}

// ゲーム固有の操作: 仮想デバイスのどのコントロールに、どの値を入れるか
public sealed class MoveToExit
{
	public MoveToExit(ExitDirection direction, StageAdvanced advanced) =>
		Operation = new AgingOperation<StealthContext>(
			AgingReaction<StealthContext>.Reaches(advanced.Boundary),
			AgingInput<StealthContext>.LeftStick(direction));

	public AgingOperation<StealthContext> Operation { get; }
}

public sealed class StageRunning : IAgingScene<StealthContext>
{
	private readonly MoveToExit m_MoveToExit;

	public StageRunning(MoveToExit moveToExit) => m_MoveToExit = moveToExit;

	public AgingSceneKind Kind => AgingSceneKind.RealTime;

	public AgingAction<StealthContext>[] Guaranteed => new[] { AgingAction<StealthContext>.Do(m_MoveToExit.Operation) };

	public bool IsActive(StealthContext context) => context.Game.State == StealthStageState.Running;

	public bool IsAccepting(StealthContext context) => context.Game.State == StealthStageState.Running;

	public int Variant(StealthContext context) => 0;
}

// 統制部が生成するエントリー
public static class AgingEntry
{
	public static void Declare(AgingSet<StealthContext> set)
	{
		var stageIndex = new StageIndex();
		set.Add(stageIndex, "StageIndex", "Common/StageIndex.cs");
		var exitDirection = new ExitDirection();
		set.Add(exitDirection, "ExitDirection", "Common/ExitDirection.cs");
		var stageAdvanced = new StageAdvanced(stageIndex);
		set.Add(stageAdvanced.Boundary, "StageAdvanced", "Common/StageAdvanced.cs");
		var moveToExit = new MoveToExit(exitDirection, stageAdvanced);
		set.Add(moveToExit.Operation, "MoveToExit", "Common/MoveToExit.cs");
		var stageRunning = new StageRunning(moveToExit);
		set.Add(stageRunning, "StageRunning", "Common/StageRunning.cs");
	}
}
```

`AgingSet<TContext>.Add(definition, name, path)` は、種類ごとのオーバーロードを持つ。`DirectionToExit` は、アプリの `TContext` が公開する値を、仮に置いたものである。

### 3.2 種類ごとの形

**計算を持つ種類（interface は6つ）**

| 種類（概念設計） | interface | 宣言（プロパティ） | 計算（メソッド） |
| --- | --- | --- | --- |
| 状態値（3.1） | `IAgingValue<TContext, T>` | 時間の経過で変化するか | 読み取り |
| 場面（3.1） | `IAgingScene<TContext>` | 種類、必ず実行できる操作 | アクティブか、入力を受け付けているか、構造キーを分ける値 |
| 識別の規則（3.4、UI 要素の操作） | `IAgingElement<TContext>` | 動作（押す、値を入力する、項目を選ぶ）、期待する反応、二重に効く恐れ | 列挙された要素が対象かどうか、入力する値 |
| 選択規則の条件（3.2） | `IAgingCondition<TContext>` | — | 成立するか |
| 処理フロー（3.2） | `IAgingFlow<TContext>` | 達成する区切り、場面ごとの選択規則、ショートカットの手順、制限 | 前提条件 |
| 目標の固定する部分（3.2） | `IAgingGoal<TContext>` | 不変条件、制限 | 達成条件、進捗の根拠 |

```csharp
namespace Dexc.Aging
{
	public interface IAgingValue<TContext, T>
	{
		bool ChangesOverTime { get; }

		T Read(TContext context);
	}

	public interface IAgingScene<TContext>
	{
		AgingSceneKind Kind { get; }

		/// <summary>Operations that can always run in the scene. Empty for a scene that takes no input.</summary>
		AgingAction<TContext>[] Guaranteed { get; }

		bool IsActive(TContext context);

		bool IsAccepting(TContext context);

		/// <summary>A value that splits the structure key within the scene. Zero when it needs no split.</summary>
		int Variant(TContext context);
	}

	public interface IAgingElement<TContext>
	{
		AgingUIAction Action { get; }

		AgingReaction<TContext> Expects { get; }

		bool TakesEffectTwice { get; }

		bool Matches(TContext context, AgingUIElement element);

		/// <summary>The text to enter or the item to select. Null for a press.</summary>
		string Value(TContext context);
	}

	public interface IAgingCondition<TContext>
	{
		bool Holds(TContext context);
	}

	public interface IAgingFlow<TContext>
	{
		AgingBoundary<TContext> Boundary { get; }

		/// <summary>Rows for each scene it passes, in the order they are tried. The first row's scene is where it starts.</summary>
		AgingRule<TContext>[] Rules { get; }

		/// <summary>Rows that reach the same boundary by a shortcut. Null when it has none.</summary>
		AgingRule<TContext>[] Shortcut { get; }

		float LimitSeconds { get; }

		int LimitOperations { get; }

		bool Requires(TContext context);
	}

	public interface IAgingGoal<TContext>
	{
		IAgingCondition<TContext>[] Invariants { get; }

		float LimitSeconds { get; }

		bool IsAchieved(TContext context);

		/// <summary>A number that grows as the goal gets closer. The goal stalls while it does not grow.</summary>
		float Progress(TContext context);
	}
}
```

**宣言だけの種類（ライブラリのデータの型）**

| 種類（概念設計） | データの型 | 持つもの |
| --- | --- | --- |
| ゲーム固有の操作（3.1） | `AgingOperation<TContext>` | 仮想デバイスへの入力、実行できる条件、期待する反応、二重に効く恐れ、結果が複数ありうるか |
| 区切り（データの更新。3.1） | `AgingBoundary<TContext>` | 完了を示す変化、付随する変化、自律的に起きるか |
| UI のルートで決まる場面（3.1） | `AgingUIScene<TContext>` | UI のルートの型 |
| 解消フロー（3.2） | `AgingResolveFlow<TContext>` | 対象の場面、またはダイアログの種類。選択規則、制限 |
| 目標の戦略の部分（3.2） | `AgingStrategy<TContext>` | 対象の目標、フローの選択規則、再試行 |
| パラメーター（3.2） | `AgingParameter` | 型、範囲、既定値、意味 |
| ポリシー（3.2） | `AgingPolicy<TContext>` | パラメーターの値、起こりうる結果、得られるはずの結果 |
| ミッション（3.2） | `AgingMission<TContext>` | 種類、目標とポリシーの組と必須の内容、ショートカットを使ってよい範囲、予算 |
| 変数（3.4） | `AgingVariable` | 初めの値 |
| 誘導（3.2） | `AgingGuidance<TContext>` | 有効である条件、受け付ける操作 |
| 禁止、承認が必要（3.2） | `AgingRestriction<TContext>` | 種類、対象の操作 |

宣言の中で使う値は、次の型で作る。どれも、値と、定義への参照を持つだけである。

| 型 | 作り方 | 内容 |
| --- | --- | --- |
| `AgingInput<TContext>` | `Press(button)`、`Hold(button)`、`LeftStick(value)`、`RightStick(value)` | 仮想デバイスへの入力の1つ。どのコントロールに、どの値を入れるか |
| `AgingAction<TContext>` | `Do(operation)`、`Do(element)`、`Command(command)`、`Run(flow)`、`Wait(until, seconds)` | 選ぶもの。ゲーム固有の操作、UI 要素の操作、Dexc 本体のデバッグメニューのコマンド、子フローまたはフロー、「待つ」 |
| `AgingRule<TContext>` | `In(scene, condition, action)`、`In(scene, action)`、`When(condition, action)`、`Ask(condition, question, importance, options)` | 選択規則の1行（3.3） |
| `AgingOption<TContext>` | `new AgingOption<TContext>(label, action)` | 「判断を仰ぐ」行の選択肢 |
| `AgingReaction<TContext>` | `SceneChanges()`、`Changes(change)`、`Reaches(boundary)`、`Nothing()` | 期待する反応（概念設計 3.1 の4つ） |
| `AgingChange<TContext>` | `Of(value, direction)`。状態値の型ごとのオーバーロード | 状態値の変化（増える、減る、変わる） |
| `AgingSetting` | `Fixed(parameter, value)`、`Spread(parameter, mean, deviation)`、`Rate(parameter, rate)` | パラメーターの値。固定の値か、分布 |
| `AgingExpectation<TContext>` | `new AgingExpectation<TContext>(action, rate)` | 得られるはずの結果。その操作が成立する割合 |
| `AgingMissionEntry<TContext>` | `new AgingMissionEntry<TContext>(strategy, policy, requirement, limitScale)` | 目標とポリシーの組。必須の内容（達成、実行）と、ポリシーごとの制限 |

列挙型は、次の9つである。`AgingSceneKind`（入力待ち型、リアルタイム型、非操作型）、`AgingUIAction`（押す、値を入力する、項目を選ぶ）、`AgingUIRole`（UI 要素の役割）、`AgingDirection`（増える、減る、変わる）、`AgingParameterType`（真偽、数値、列挙、成功させる割合）、`AgingMissionKind`（攻略、探索、負荷、検証）、`AgingRequirement`（達成、実行）、`AgingRestrictionKind`（禁止、承認が必要）、`AgingImportance`（判断の重要度）。

- **ゲーム固有の操作の入力**は、人が操作するときと同じく、仮想デバイスのコントロールと、その値の組で書く（概念設計 3.1）。ボタンは、Input System の `GamepadButton` で指す。スティックの値は、`Vector2` の状態値で与える。入力の値の計算（概念設計 3.4）は、この状態値の読み取りである。ゲームごとの入力の型と、アプリによる変換は、持たない。
- **出し続ける入力**（`Hold`、`LeftStick`、`RightStick`）を持つ操作が、概念設計 3.1 の「次に操作を選ぶ時点まで入力を出し続ける操作」である。`Press` は、押して離す。
- **仮想デバイス**は、`Gamepad` から始める。キーボードとマウスが要るゲームが出たら、同じ形で、ライブラリに足す。
- **状態値の型**は、`bool`、`int`、`long`、`float`、`string`、`UnityEngine.Vector2`、`UnityEngine.Vector3` の7つから始める。アダプターを、型ごとに用意する必要があり（3.6）、値を記録に書き、前後を比べる処理も、型ごとに要るためである。ゲームの列挙型は、`int` に変換して返す。足りない型は、ライブラリに足す。
- **UI の場面**は、計算を書かずに、UI のルートの型だけで定義できる（`AgingUIScene<TContext>.Of<TRoot>()`）。アプリが渡した UI のルート（2章の `IAgingUISource`）の中に、その型のルートがあれば、アクティブである。それが最も手前のルートであれば、入力を受け付けている。種類は入力待ち型で、必ず実行できる操作は宣言しない。選択規則の行と、解消フローの対象には、`IAgingScene<TContext>` と同じように書ける。ルートの型で分けられない画面と、UI のルートが無いゲームの状態（戦闘、移動など）は、`IAgingScene<TContext>` で書く。
- **ダイアログの割り込み**は、ダイアログの種類（Dexc 本体の `DebugDialogKind`。通常、確認、エラー）を対象にした解消フローで、まとめて処理できる。アプリが `AgingUIList.Dialog(root, kind)` で渡したダイアログは、場面の定義が無くても、既知の場面として扱い、その種類の解消フローが処理する。そのダイアログの場面を対象にした解消フローがあれば、そちらを使う。
- **非操作型の場面**は、操作を出さないので、`Guaranteed` を空にする（概念設計 3.1）。
- **画面の識別の規則**（概念設計 3.6、6.3、9.3）は、場面の `Variant` で書く。同じ構造キーで遷移先が分かれる「識別の不足」を、場面の中を分ける値で解消するためである。対象の識別の規則は、`IAgingElement<TContext>` で書く。
- **「場面の終了」と「場面への到達」の区切り**（概念設計 3.1）は、場面から決まるので、定義にしない。解消フローは、対象の場面の終了を、移動フローは、場面への到達を、区切りにする。
- **ゲーム固有の操作が属する場面**（概念設計 3.1）は、その操作を選ぶ選択規則の行の場面である。1つの操作を、2つの場面の行に置くことは、読み込みのときの検査で止める。
- **ショートカット**（概念設計 3.2）は、処理フローの `Shortcut` の行で書く。デバッグ機能は、Dexc 本体のデバッグメニューのコマンドである。行の中で、コマンドのオブジェクトを作り、`AgingAction<TContext>.Command(command)` に渡す。`Command` は、Dexc 本体のコマンドの基底の型ごとのオーバーロードを持つ。ゲームのオート機能は、通常の操作として、行に書く。
- **禁止と承認の対象**は、ゲーム固有の操作と、識別の規則で指す。定義のない要素（購入のボタンなど）を対象にするときは、その要素の識別の規則を書く。
- **パラメーター**は、それを参照する定義と一緒に宣言する（概念設計 3.2）。共通のパラメーター（反応の遅れ、入力の間隔）は、ライブラリが、`AgingCommon.ReactionDelay` と `AgingCommon.InputInterval` として持つ。
- **目標を2つの定義に分ける**のは、戦略の部分を統括エージェントが変えても、人が承認した固定する部分のファイルが変わらず、承認をやり直さずに済むようにするためである（概念設計 3.2、5.6）。制限と進捗の根拠は、固定する部分に置く（概念設計 3.2）。
- **検証の範囲**（概念設計 3.2 のミッション）は、宣言を置かない。
- **分布で指定した値**は、目標とポリシーの組を実行し始めるたびに抽選する（概念設計 3.2）。「成功させる割合」は、操作を実行するたびに抽選する（概念設計 4.7）。

### 3.3 選択規則の行（概念設計 3.2、4.6）

- 選択規則は、`AgingRule<TContext>` の並びである。上から順に評価し、最初に条件が成立した行を選ぶ。条件の無い行（`In(scene, action)`）は、必ず成立する。
- 条件は、`IAgingCondition<TContext>` を実装した、名前を持つクラスである。定義のクラスの中に、入れ子のクラスとして書く。複数の定義が使う条件は、真偽の状態値として定義し（概念設計 5.6）、条件のクラスから読む。
- 行は、条件のクラスの名前で記録する。可視化で、成立している条件を、その名前で示す（概念設計 5.12）。
- フローの行は、場面を持つ。戦略の行は、場面を持たない（`When`）。「判断を仰ぐ」行（`Ask`）は、問い合わせの文と、重要度と、選択肢を持つ。

```csharp
public sealed class ClearFirstStage : IAgingFlow<StealthContext>
{
	private readonly StageRunning m_Running;
	private readonly StageAdvanced m_Advanced;
	private readonly MoveToExit m_MoveToExit;

	public ClearFirstStage(StageRunning running, StageAdvanced advanced, MoveToExit moveToExit)
	{
		m_Running = running;
		m_Advanced = advanced;
		m_MoveToExit = moveToExit;
	}

	public AgingBoundary<StealthContext> Boundary => m_Advanced.Boundary;

	public AgingRule<StealthContext>[] Rules => new[]
	{
		AgingRule<StealthContext>.In(m_Running, new GuardIsClose(), AgingAction<StealthContext>.Wait(new GuardHasLeft(), 5f)),
		AgingRule<StealthContext>.In(m_Running, AgingAction<StealthContext>.Do(m_MoveToExit.Operation)),
	};

	// デバッグ機能は、Dexc 本体のコマンドを、そのまま指定する
	public AgingRule<StealthContext>[] Shortcut => new[]
	{
		AgingRule<StealthContext>.In(m_Running, AgingAction<StealthContext>.Command(new NextStealthStageCommand())),
	};

	public float LimitSeconds => 120f;

	public int LimitOperations => 0;

	public bool Requires(StealthContext context) => context.Game.m_CurrentStageIndex == 0;

	private sealed class GuardIsClose : IAgingCondition<StealthContext>
	{
		public bool Holds(StealthContext context) => context.NearestGuardDistance < 3f;
	}

	private sealed class GuardHasLeft : IAgingCondition<StealthContext>
	{
		public bool Holds(StealthContext context) => context.NearestGuardDistance >= 3f;
	}
}
```

`NearestGuardDistance` は、アプリの `TContext` が公開する値を、仮に置いたものである。`NextStealthStageCommand` は、サンプルのゲームが Dexc 本体に登録している、既存のコマンドである。

### 3.4 定義が読めるもの（概念設計 3.4）

計算に許されるのは、ゲームの状態の読み取り、ポリシーのパラメーターと実行状態の参照、計算だけである。

| 読むもの | 読み方 |
| --- | --- |
| ゲームの状態 | `TContext` を通して、ゲームの型を読む |
| ほかの状態値 | コンストラクターで受け取った状態値の `Read(context)` を呼ぶ |
| ポリシーのパラメーター | `context.Flag(parameter)` など（2章） |
| 実行状態（連続して失敗した回数、フローの経過時間） | `context.Failures(flow)` など（2章） |
| 変数 | `context.Flow.Get(variable)` で読み、`context.Flow.Set(variable, value)` で書く。スコープは、`Global`、`Goal`、`Flow` から選ぶ |

### 3.5 提出時の静的検査（概念設計 5.1）

統制部は、提出物を、Roslyn の Analyzer を付けてコンパイルする。Analyzer は、次のことをエラーにする。

| 止めること | 概念設計の根拠 |
| --- | --- |
| ローカル変数のほかへの代入、インクリメント。ゲームのメンバーを `ref` や `out` で渡すこと。ショートカットの行で作ったコマンドの入力への代入は、除く | 3.4（ゲームの状態の変更） |
| `UnityEngine.InputSystem`、`UnityEngine.Input` の使用。ボタンを指す列挙型 `GamepadButton` は、除く | 3.4（入力デバイスへの直接のアクセス） |
| `async`、`yield`、スレッド、タイマー | 3.4（待機や繰り返しによる実行の継続） |
| `System.IO`、`System.Net` の使用 | 3.4（ファイルやネットワークへのアクセス） |
| `System.Reflection`、`typeof`、`GetType`、`dynamic` | 3.4（リフレクション） |
| 静的なフィールド。3.1 で許したもののほかのフィールドと、書き換えられるプロパティ。コンストラクターの本体の、フィールドと読み取り専用のプロパティへの代入のほかの文 | 3.4（関数の外での値の保持） |
| ラムダ、メソッドグループ、LINQ など、delegate を作る書き方 | 9.1（IL2CPP と AOT に由来する制限は、既存の Autopilot の仕様に従う）。既存の実行の仕組みでは動かない書き方（3.6）を、提出の時点で知らせる |
| 1つのファイルの最上位のクラスが、定義のクラス（種類の interface を実装したクラスか、データの型のプロパティを1つ公開するクラス）の、ちょうど1つでないこと。入れ子のクラスが、選択規則の条件でないこと。基底クラスを持つこと | 5.6（1ファイルに1定義） |
| 依頼の対象でないファイルの変更（差分の検査。Analyzer ではなく、統制部が行う） | 5.1（依頼の対象以外の変更） |

- ゲームのメソッドの呼び出しは、止めない。読み取りのために呼ぶ必要があるためである。呼んだメソッドがゲームの状態を変えることは、実行時の監視（4.8）で見つける。概念設計 5.1 が「検査を回避する間接的な書き方を、完全には排除できない」とした範囲である。

### 3.6 VM の境界

定義のクラスは、ILRuntime の中にだけ存在する。ライブラリが interface を通して定義を呼ぶために、interface ごとのアダプター（その interface を実装したコンパイル済みのクラス。呼ばれたら、解釈実行のメソッドへ転送する）を、`Dexc.Aging.Backend.ILRuntime` に1度だけ書く。既存の `IAsyncStateMachineAdaptor` と同じ形である。

ILRuntime の制約から、定義の書き方に、次の2つの制限が付く。

- 定義のクラスと条件のクラスが実装するコンパイル済みの interface は、1つだけである。基底クラスは持てない。ILRuntime が、解釈実行のクラス1つにつき、アダプターを1つしか付けないためである。そのため、種類の interface は、ほかの interface を継承しない。
- 定義の中から、コンパイル済みのコードへ delegate を渡す書き方（LINQ など）は、動かない。ILRuntime は、渡す delegate の形ごとに登録を必要とする（既存の Autopilot の仕様）。ライブラリは、定義から delegate を受け取らないので、登録を持たない。

次の3点は、コードを読んだ範囲の推定である。実装の最初に確かめる（7章の段階1）。

- 同じ定義のオブジェクトを、コンパイル済みの側へ何度渡しても、同じアダプターのオブジェクトが渡ること。ライブラリは、これで、定義の同一性を判定する。
- `TContext` を型引数に持つアダプターを、種類ごとに1度書くだけで済むこと。
- IL2CPP の Player で、アダプターを通した呼び出しが動くこと。

## 4. 実行部（概念設計 6.4）

### 4.1 主体と、制御の1周期（概念設計 4.2）

- 実行部の主体は `AgingRunner<TContext>` である。既存の `IAutopilotHost` を実装し、既存の受け口（`AutopilotServer`）に渡す。定義の読み込みは、既存の経路（`load:<vm>`）を使う。
- アプリは、毎フレーム、`AgingRunner<TContext>.Tick` を1回呼ぶ。`Tick` は、概念設計 4.2 の13の手順を進める。期待する反応を待つ間は、手順が、フレームをまたぐ。
- 1回の `Tick` の中では、定義の計算を先に呼び、ゲームに触れる処理（仮想デバイスへの書き込み、一時停止、コマンドの実行）を、最後に行う。計算の前後の状態値を比べる監視（4.8）を、ゲームに触れる処理と分けるためである。
- 操作を選ぶ時点は、場面の種類で決まる（概念設計 3.1）。入力待ち型では、入力の準備が完了した時点である。リアルタイム型では、設定の間隔ごとと、状況が変わった時点である。非操作型の場面と、準備が未完了の場面では、操作を出さずに待ち、制限時間を超えたら検知する。
- 既存の受け口が持てるホストは、1つである。`AgingRunner<TContext>` を渡した受け口では、Bot を動かす `AutopilotRunner<TContext>` は使わない。

### 4.2 観測（概念設計 3.1、3.5）

| 対象 | 手段 |
| --- | --- |
| 状態値 | 周期ごとに、定義ごとの読み取りを1回呼ぶ。前の周期の値を持ち、差分を求める。出し続ける入力の値に使う状態値は、出している間、毎フレーム読む（4.3） |
| 変数 | 実行部が、スコープごとに値を持つ。グローバルは、実行部が動いている間である。目標は、目標とポリシーの組を実行している間である。フローは、そのフローを実行している間で、割り込みの間も残り、フローが終わると消える |
| 場面 | UI のルートで決まる場面は、アプリが渡したルートの一覧と、型を照らして判定する。定義の計算は呼ばない。一覧を取り直すのは、UI の変化の通知（6.2）を受けたときである。それ以外の場面は、場面ごとに、アクティブかどうかと、入力を受け付けているかどうかを呼ぶ。入力を受け付けていて、必ず実行できる操作が実行できる場面を、その場面と判定する。0個なら未知、2個以上なら重複である。入力を受け付ける条件は成立しているが、必ず実行できる操作がまだ実行できない場面は、準備が未完了として待つ |
| UI 要素の列挙 | アプリが `IAgingUISource` を渡していれば、それを呼んで、要素の一覧を得る。渡していなければ、ライブラリが調べる。uGUI は、有効な `Selectable` の一覧から、UI Toolkit は、`UIDocument` の要素の木から、有効で、表示されていて、ほかの要素に隠れていない要素を得る |
| 列挙を行う時点 | ゲームの出来事の通知（6.2）を受けた周期と、操作を選ぶ周期に行う。毎フレームは行わない。通知が無いゲームでは、一定の間隔でも行う |
| ゲームの出来事の通知 | Dexc 本体の `DebugNotice` の通知を受け取る。ダイアログの種類と、通知の値は、記録に書き、問い合わせに添える |
| 探索用の構造キー | 入力を受け付けている場面、アクティブな場面、有効な誘導、実行できる操作の種類の集合と、場面の `Variant` から作る |
| 安定の判定 | 入力を行わない間、構造キーが、設定の時間、変化しないことで判定する |

- 識別の規則（`IAgingElement<TContext>`）は、列挙された要素のうち、どれが対象かを答える。対象が見つかった規則が、その周期に実行できる UI 要素の操作になる。どの規則にも当たらない要素は、定義のない操作として扱う（概念設計 3.1）。
- Dexc の実行時のメニューは、ゲームの UI ではないので、列挙に含めない。

### 4.3 操作の実行と、結果の判定（概念設計 3.1）

- **ゲーム固有の操作**は、操作が持つ入力を、ライブラリが、仮想の `Gamepad` の状態として書く。出し続ける入力は、次に操作を選ぶ時点まで、毎フレーム、入力の値に使う状態値を読んで書く。`Press` は、押した状態を書いた後に、離した状態を書く。
- **UI 要素の操作**は、ライブラリが持つ仮想のポインター（Input System の `Mouse` のデバイス）で、要素の位置を押す。値の入力は、押してフォーカスを移した後に、UI の部品の入力の処理へ文字を渡し、その経路で入力したことを記録に書く（概念設計 1章）。
- **「待つ」**は、条件が成立するか、時間が過ぎるまで、入力を出さない。
- **デバッグメニューのコマンド**は、Dexc 本体の公開の API で実行する。通常の入力と区別して記録する（概念設計 5.10）。
- **結果**は、概念設計 3.1 の6つ（発行した、受理された、処理中、反応なし、実行不可、判定不能）で持つ。期待する反応（`Expects`）が、設定の時間の中で観測されたら「受理された」、観測されなければ「反応なし」とする。アプリが処理中を通知している間（6.2）は「処理中」とする。通知が無い場合は、発行の後に、非操作型の場面（通信中など）に移っている間を「処理中」とする。処理中に、ダイアログの通知を受けた場合と、既知の場面が入力を受け付けた場合は、待ち続けず、割り込みとして処理する。期待する反応を待つ間に、割り込みが起きた場合と、観測できなくなった場合は「判定不能」とする。定義のない操作は、構造キーが変化したかどうかだけを観測する。
- ゲーム固有の操作は、属する場面が入力を受け付けなくなったら、終える。
- 結果が確定していない操作は、再発行しない。実行の直前に、選んだ操作がまだ実行できることと、対象が同じであることを確かめ直す（概念設計 4.2 の手順8）。

### 4.4 区切りの観測（概念設計 3.1）

- **データの更新**は、`Completes` の変化が観測された周期に、1回と数える。
- **帰属。** アプリが、処理の ID や完了の回数を公開していて、区切りがそれを `Completes` に含む場合は、それで、実行中のフローの操作によるものかを確かめる。公開していない場合は、区切りが、フローの操作の発行の後、その結果が確定するまでの間に観測されたことで、その操作によるものとする。`IsAutonomous` の区切りと、割り込みの間に観測された区切りは、処理の ID などで確かめられなければ、「帰属不明」と記録し、成功の根拠にしない。
- **場面の終了**と**場面への到達**は、場面の判定の結果の変化から観測する。
- 区切りごとに、観測の時点と根拠を記録する。同じ根拠を、2回数えない。

### 4.5 フロー、割り込み、制御権（概念設計 3.2、5.2）

- 実行中のフローは、スタックで持つ。目標が選んだフローの上に、子フロー、移動フロー、割り込みの解消フローが、始まった順に積まれる。
- フローは、宣言した区切りが観測されたら、次に入力の準備が完了した時点で終える。終了結果は、概念設計 3.2 の4つ（成功、未達、続行不能、判定不能）で持つ。
- **割り込み。** 入力を受け付けている場面が、実行中のフローの選択規則に無い既知の場面であれば、実行中のフローの制御権を失効させ、出し続けている入力を解除し（仮想の `Gamepad` に、何も入力していない状態を書く）、その場面の解消フローに制御権を移す。その場面を対象にした解消フローが無く、場面が、アプリが種類を付けて渡したダイアログであれば、その種類の解消フローに移す。解消フローが終わったら、中断していたフローを、概念設計 3.2 の5項目で再評価する。
- **移動フロー**は、遷移の記録から求めた経路を、順に実行する（4.9）。目標が選んだフローの開始する場面まで経路が無い場合は、入力を受け付けている場面の解消フローが、制御権を持つ。
- **制御権を持つ主体**は、概念設計 5.2 の5つ（フロー、解消フロー、軽量エージェント、人、制御プログラムによる探索）である。実行部は、今の主体を1つだけ持ち、主体でないものが選んだ操作は発行しない。主体が移るときと、失効するときは、出し続けている入力を解除する。
- **AI の回答**は、問い合わせの ID、実行のセッション、観測の時点、対象が、発行時と一致する場合にだけ実行する。定義の組を切り替えたときは、未回答の問い合わせを破棄する。一致しない回答は、実行せず、破棄したことを記録する。
- リアルタイム型の場面で、一時停止の手段（`IAgingPause`）が無い場合は、AI への問い合わせも、軽量エージェントへの制御権の移動も行わない。
- 既存のマシンと状態からは、条件で選び、割り込まれたら状態を保って戻る考え方と、スコープを持つ変数を引き継ぐ（概念設計 10.1）。既存の `Shared`、`Machine`、`State` の Blackboard に当たるものが、`Global`、`Goal`、`Flow` の変数である。キーは、文字列ではなく、変数の定義にする。既存のマシンの型は、関数を受け取る形なので、使わない。

### 4.6 制約と、ポリシーのパラメーター（概念設計 3.2）

- 操作を決めるときは、概念設計 3.2 の順（禁止、承認が必要、誘導、解消フローの選択規則、フローの選択規則）で適用する。禁止された操作は、どの主体の一覧にも載せない。承認が必要な操作は、人の承認の問い合わせを発行し、承認した対象と、実行する対象が一致するときにだけ実行する。
- 統制部は、目標とポリシーの組を割り当てるときに、パラメーターの値（固定の値か、分布）と、乱数シードを渡す。実行部は、分布から抽選した値を、定義に渡し、記録する。定義の側では、乱数を使わない。
- `Succeeds(parameter)` は、実行部が、操作を実行するたびに抽選した結果を返す。「外す」と決めた実行で、期待する反応が無かった場合は、「意図した失敗」として記録する。
- パラメーターが参照された回数を数える。一度も参照されなかったパラメーターは、未使用として表示する。
- ポリシーが `MayFail` に挙げた操作の「反応なし」と、フローの未達は、記録はするが、「操作に反応がない」と「フローの連続失敗」の検知で数えない。「意図した失敗」も同じである（概念設計 5.3）。
- `Expects` は、「成功させる」と決めた実行のうち、成立した割合で判定する。設定の回数での割合が、宣言を下回ったら、「ポリシーからの逸脱」を検知する。
- 共通のパラメーター（反応の遅れ、入力の間隔）は、ライブラリが宣言し、操作の実行に適用する。

### 4.7 検知と、問い合わせの発行（概念設計 5.3、5.4）

- 検知は、概念設計 5.3 の12項目を、表の条件のとおりに評価する。検知したら、記録に、検知の項目、その時点の状態値、UI 要素の一覧、スクリーンショット、Dexc 本体の Inspector に登録された対象の内容を書く。
- 問い合わせ（画面照合、操作の選択、判断）は、実行部が記録として発行し、統制部が回答者へ回す（5.3）。操作の選択の問い合わせには、選ばせてよい操作の一覧を添える。禁止された操作は、一覧に含めない。
- スクリーンショットは、概念設計 5.4 の時点（状況を初めて観測したとき、検知が発生したとき、フローが終了したとき、一定の間隔）に、実行部が撮る。
- 製品の検査（例外、エラーログ、性能の基準値）は、Dexc QA と Dexc Telemetry が導入されていれば、それらが行う（概念設計 5.3、6.4）。

### 4.8 実行時の監視と、上限（概念設計 5.1）

- **読み取りの監視。** 周期の計算をすべて呼んだ後に、状態値を読み直し、周期の初めの値と比べる。時間の経過で変化すると宣言していない値が変わっていたら、違反として記録し、その周期に呼んだ定義の名前を記録に書く。
- **命令数の上限。** 計算の1回の呼び出しごとに、命令数の上限を掛ける（6.1 の行1）。
- **定義の例外。** 計算の呼び出しごとに、例外を捕まえる。例外が出たら、その定義に不備の印を付け、実行中のフローを続行不能で終える。進行の全体は止めない（6.1 の行2）。

### 4.9 遷移の記録と、経路の探索（概念設計 3.6）

- 操作の結果が確定するたびに、操作前の構造キー、操作、成立していた条件、結果、操作後の構造キー、観測された区切りを、遷移として記録する。
- 場面から場面への経路は、データの更新を伴わない遷移をたどって求める。戻れない遷移は、一方向として記録し、区別する。経路が通れなければ、求め直す。連続して失敗した遷移は、経路から外し、ビルドの変更、条件の成立、一定時間の経過で戻す。
- 同じ構造キーで、同じ操作の遷移先が異なる場合は、概念設計 3.6 の3つ（条件の違い、正当な非決定性、識別の不足）に分ける。正当な非決定性は、操作の `MayVary` で宣言する。
- 探索の範囲は、「観測済み」「未到達」「禁止または対象外」「不明」に分けて記録する。
- 遷移の記録は、ビルドごとに持つ。統制部が保存し、起動のときに実行部へ渡す。前のビルドの遷移と定義は、新しいビルドでは、仮説として使い、検証し直す。

### 4.10 統制部との通信と、実行の記録

- 通信は、既存の受け口の、1接続1行の要求と、JSON 1行の応答を使う。自動エージングの操作は、`aging:` で始まる名前にし、受け口に、ほかのパッケージが操作を足すための口を加える（6.1）。

| 操作 | 内容 |
| --- | --- |
| `aging:state` | 進行の状態の要約を返す。応答していることの確認にも使う |
| `aging:assign` | 実行する目標とポリシーの組、パラメーターの値、乱数シード、制限、遷移の記録を渡す |
| `aging:answer` | 問い合わせへの回答を渡す |
| `aging:directive` | 指示（5.8）を渡す |

- 実行の記録は、実行部が、起動引数 `-dexc-aging-directory` で受け取ったフォルダーに、1行1件の JSON として追記する。記録するのは、場面の変化、操作と結果、区切り、フローと目標の開始と終わり、制御権の移動、検知、問い合わせと回答、指示、パラメーターの抽選、遷移、撮影、監視の違反である。統制部は、同じマシンの上で、このファイルを読む。ファイルに書くのは、ゲームが応答しなくなっても、直前までの記録を残すためである。
- **宣言の検査。** 読み込みのときに、宣言が、概念設計の規則に合うことを確かめる。確かめるのは、解消フローが、場面ごとと、ダイアログの種類ごとに、1つであること、子フローの区切りが、親フローの通過する場面の中で起きるものであること、1つの操作が1つの場面に属すること、入力待ち型とリアルタイム型の場面が、必ず実行できる操作を持つことである。
- **定義の組の切り替え。** 新しい定義の組は、今の組を残したまま読み込み、宣言を読み取って検査する。検査に通ったら、安全な時点（フローが終わり、結果が確定していない操作が無い時点）で切り替える。検査に通らなければ、今の組を使い続ける（6.1 の行4、行5）。

## 5. 統制部（概念設計 6.4）

統制部は、一定の間隔で、`aging:state` を呼び、実行の記録を読み、次の各項を進める。エージェントの応答を待つ処理は、すべて統制部で行う。

### 5.1 ミッションの進行と、結果の記録（概念設計 3.2、5.10）

- 人が承認したミッションの、目標とポリシーの組を、順に実行部へ割り当てる。組が終わるたびに、結果を記録する。
- 結果は、概念設計 5.10 の4つ（プレイ目標の達成、製品の検証結果、実行手段の正常性、復旧の結果）を、独立して記録する。区分は、5.10 の7つである。結果には、ビルド、使ったミッションとポリシーと目標、乱数シードを紐付ける（概念設計 5.6）。
- 最初に発生した失敗は、後の成功で消さない。ショートカットで通過した処理は、検証済みとしない。
- 検知の後の目標の扱いは、概念設計 5.5 の3つ（進行を続ける、判定を保留する、停止する）に分ける。判定を保留した目標の結果は、未検証とする。停止した目標は保留し、ほかの目標を進める。すべての目標が保留になったら、進行を止め、人に通知する。
- 検証のミッションの実行中は、定義の組を切り替えない。切り替えた場合は、別の実行として記録する。
- 必須とした組に、未実行、保留、未検証のものがある間は、ミッションを完了としない。目標を最後まで達成したら、乱数シードを変えて、ミッションを繰り返す（概念設計 5.11）。
- ミッションの種類ごとの進め方と、成功の判定は、概念設計 5.10 の表のとおりにする。

### 5.2 予算、監視、復旧、保存（概念設計 5.11）

- 上限は、操作、フロー、子フロー、目標、割り込み、問い合わせ、依頼の修正のそれぞれに持つ。下位の上限に達していなくても、上位の上限に達したら、上位が打ち切る。同じ問い合わせの繰り返しと、同じ失敗からの依頼の再発行にも、回数の上限を持つ。値は、設定に置く。
- ゲームの外から、プロセスの生存、`aging:state` の応答と、その期限、入力の制御が生きていることを監視する。応答しなくなったら、可能な範囲で証拠を取り、止めて、起動し直す。Editor では、Play Mode を終えて、始め直す（概念設計 9.1）。
- 起動し直した後は、実行部が、ゲームの状態を観測し直す。以前の処理が続いているとは仮定しない。
- 依頼、実行結果、目標の進捗、採用している定義、中断の理由を、`Aging/store/` に保存する。ゲームの状態は、保存しない。

### 5.3 問い合わせの振り分け（概念設計 5.4）

- 実行の記録から、未回答の問い合わせを読み、種類に応じて回答者へ回す。画面照合と、操作の選択は、軽量エージェントへ回す。判断は、重要度に応じて、軽量エージェント、統括エージェント、人へ回す。人と統括エージェントへ回す仕組みには、既存のダッシュボードのものを使う（概念設計 10.1）。
- 軽量エージェントは、待ち受けを続けるエージェントのセッションである（概念設計 6.4）。既存の `ws agent wait` と同じ形にする。セッションは、統制部のコマンド `light wait` で次の問い合わせを受け取り、`light answer` で回答して、もう一度 `light wait` を実行する。問い合わせは、回答されるまで残る。受け取っただけでは消えないので、セッションが途中で止まっても、次の `light wait` が同じ問い合わせを受け取る。
- 問い合わせには、指示の文、回答の形式、選択肢、観測、スクリーンショットのファイルのパスを入れる。指示の文と回答の形式は、統制部が固定する。待ち方と答え方は、スキル `dexc-aging-light` に書く。
- 任意の経路として、統制部がモデルの API を直接呼び出す方式を持つ。より早い応答が要る場合に使う。接続先は設定に、鍵は環境変数に置く。2つの方式は、統制部の中の1つの interface の後ろに置き、回答の扱い（古い回答の破棄、危険の可能性の振り分け）は同じである。方式は、設定（`Aging/aging.json` の `light.mode`）で選ぶ。既定は、待ち受けである。
- 操作の選択の問い合わせでは、軽量エージェントに、定義にない操作の危険の可能性（課金、削除、外部への遷移、取り消せない確定）も答えさせる。可能性があるものは、人の承認へ回す。軽量エージェントに選ばせてよい範囲は、人が設定に書く（概念設計 3.2）。
- 回答は、記録する。同じ問い合わせに、同じ回答が続いたら、定義に取り込む依頼を発行する。プレイ方針に当たる判断の回答は、ポリシーのパラメーターとして取り込む案を作り、人の承認で反映する。画面照合の「判断できない」は、未検証として扱う。問い合わせの回数が上限に達したら、目標を保留する。

### 5.4 依頼と、エージェントの起動（概念設計 5.5）

- 検知から依頼を作り、概念設計 5.5 の8つの状態で管理する。依頼の内容、状態、成果物は、`Aging/store/` に保存する。同じ検知からの依頼は1つにまとめ、同じ対象への依頼は、同時に1つだけにする。
- 依頼ごとに、運用者が設定した起動コマンドで、コーディングエージェントを起動する。起動のときに、依頼の内容のファイル、その依頼専用の作業フォルダー、使うスキルの名前、期限付きの認証情報を渡す。エージェントが終了したら、作業フォルダーの中身だけを、提出物として受け取る。期限までに終わらなければ、プロセスを止め、再試行に数える。
- 統括エージェントへの問い合わせと、ミッションや目標の案の作成も、同じ方法で起動する。人が文章で発行した依頼は、統括エージェントへ渡す。
- エージェントが追加の観測（指定した状態値の記録、次に遭遇したときのスクリーンショット）を求めた場合は、指示として実行部へ渡す。
- 目標のほかの定義を作るエージェントには、目的の全体を渡さない。スニペットの実行も、手段として渡さない（概念設計 5.1）。
- 切り離せない変更は、依存する複数の依頼を1つの組にし、依存の順に処理して、組として検証し、採用する。作業中に、依存する定義が採用で変わった提出物は、採用せず、評価し直す。再試行の上限か期限に達した依頼は、打ち切り、人に通知する。
- 新しいゲームでは、定義が空の状態から始める（概念設計 6.5）。実行部は、割り当てを持たずに動き、未知の場面を検知する。軽量エージェントが操作を選んで進め、その記録から、依頼を発行する。依頼は、依存の順（状態値と場面、次に区切り、最後にフロー）に発行する。承認されたミッションが無い間は、割り当てを持たずに動かす。設定（`Aging/aging.json` の `idle`）に戦略の定義の名前を書いておくと、その間、統制部が、その戦略を割り当てる（任意）。戦闘が起きれば戦闘をするなど、次のミッションが来るまで生き残るための行動に使う。
- 人が最初に用意するのは、文章で書いた目的、プレイヤー像、禁止操作である。ミッションとポリシーの案は、それを受けて、統括エージェントが作る。
- 不具合の候補は、統括エージェントに、定義の不足かゲームの不具合かを判断させ、人が認定する。分類できないものは、未判定として、証拠を残す（概念設計 5.3）。

### 5.5 提出物の検査と、採用（概念設計 5.1、5.6）

1. **差分の検査。** 提出物が、依頼の対象のファイルだけを変えていることを確かめる。
2. **コンパイル。** 採用済みの定義に提出物を重ね、エントリーを生成し、Analyzer（3.5）を付けてコンパイルする。コンパイルには、既存のコンパイラを、統制部の中で使う。
3. **宣言の検査。** 実行部に読み込ませ、宣言を読み取らせる（4.10）。
4. **分類。** ミッション、ポリシー、目標の固定する部分、禁止と承認が必要の制約の変更は、人の承認を必要とする（概念設計 3.2、5.6、5.8）。判定基準（目標の達成条件、不変条件、データの更新の区切り）と、それが依存する定義に触れる変更は、判定に影響する変更で、同じく人の承認を必要とする。禁止と承認が必要の制約が、対象として参照する定義（ゲーム固有の操作、識別の規則）と、それが依存する定義に触れる変更も、人の承認を必要とする。依存は、コンストラクターの引数と、共有用のファイルをたどって求める。それ以外は、手段の変更である。
5. **実行検証。** 自然な再遭遇を待つか、検証のための実行（初期状態から、状況を作りに行く）を行う。合否は 5.6 で判定する。期限までに検証できなかった定義は、未検証のままにし、判定に使わない。
6. **採用。** 合格した手段の変更は、`Aging/Common/`（または `Aging/Builds/<name>/`）に書き、採用したことを記録する。判定に影響する変更は、人の承認を待ち、承認されたら、`Aging/approvals.json` に、相対パスを書く。
7. **元に戻す。** 実行検証に失敗したら、以前の定義の組を読み込ませる。

- 定義の段階（概念設計 5.6 の6つ）は、定義ごとに、`Aging/store/` に持つ。
- 承認されていない定義の、判定基準による結果は、「未承認の基準による結果」として区別する。統制部は、定義を採用した時点を記録し、結果を、その前と後に分ける。判定に影響する変更を採用したら、それより後の結果は、未検証から始める。

### 5.6 受け入れ検証（概念設計 5.7）

- 合否は、概念設計 5.7 の表のとおりに、実行の記録から判定する。対象ごとに、成立することの確認と、誤って成立しないことの確認の、両方の観測が揃うまで、合格としない。
- 「操作をせずに待機する間、区切りが観測されない」の観測は、検証中のフローを始める前に、実行部が、開始する場面で、設定の時間、操作を出さずに待って得る。
- 独立した観測元が無い状態値の結果には、「独立した根拠がない」と書く。

### 5.7 権限（概念設計 5.8）

- 統制部は、役割ごとに、別の認証情報を発行する。人のものは、起動のときに作り、ページのアドレスと一緒に示す。統括エージェントと、定義作成エージェントのものは、起動のたびに作り、期限を付けて渡す。待ち受けの軽量エージェントのものは、起動のときに作り、`light wait` が読むファイル（`Aging/store/`）に書く。この認証情報でできるのは、問い合わせの受け取りと回答だけである。
- 統制部の HTTP の口は、認証情報の役割で、操作を受け付けるかどうかを決め、役割とともに記録する。承認、禁止の設定、ミッションの確定は、人の認証情報を必要とする。
- 同じマシンでシェルを使えるエージェントに対する分離は、運用者の責任範囲である。

### 5.8 指示（概念設計 5.9）

- 概念設計 5.9 の表の手段を、統制部の HTTP の口で受け付け、役割を確かめ、記録する。
- 目標の保留と再開、ポリシーの実行の順序、戦略の順序と探索の優先度は、統制部が、割り当ての決め方に反映する。定義の有効と無効、一時停止と再開、制御権の取得と返却、ショートカットの使用は、`aging:directive` で実行部へ渡す。
- 選択規則、再試行、ポリシーのパラメーターの値の変更、必須の目標の削除、検証の範囲の縮小、ポリシーの差し替え、制約の緩和は、内容が定義の中にある。これらは、定義の変更として受け付ける（概念設計 5.9）。提出物と同じく、5.5 の検査と、分類に応じた承認を通す。結果は、変更の前と後に分かれる。
- 無効にした定義に関わる結果は、未検証として記録する。保留や無効化で、元の目標や、失敗の履歴を、集計から消さない。

### 5.9 可視化（概念設計 5.12）

- 既存のダッシュボードに、自動エージングのページを足す。表示するのは、概念設計 5.12 の8項目である。内容は、`aging:state` と、実行の記録と、`Aging/store/` から作る。
- 目標の選択規則で、成立している条件は、条件のクラスの名前で示す。

### 5.10 スキル（概念設計 6.6）

- おおもとのスキルと、スキルを作るスキルの原本を、`Aging/Skills~` に置く。プロジェクトには、その写しを置く。プロジェクト固有のスキルは、エージェントが、スキルを作るスキルに従って生成する。
- スキルの検査は、統制部が、ミッションを開始するときに行う。確かめるのは、概念設計 6.6 の2点（「使える」とした機能がライブラリに存在する、プロジェクト固有のスキルが挙げた事実が存在する）である。不合格なら、ミッションを開始せず、運用者に通知する。
- 運用者向けの手順書を、ライブラリのマニュアルとして書く。スキルの形式は、スキルと手順書が持つ。

## 6. 既存実装の変更

### 6.1 概念設計 10.2 の9行

| 行 | 既存の動作 | 変更 |
| --- | --- | --- |
| 1 | 命令数の上限を、読み込んでからの累計で数えている | 同梱の ILRuntime を、コンパイル済みの側からの呼び出し（`AppDomain.BeginInvoke`）ごとに、上限を数え直すように直す。アダプターを通した呼び出しも、この経路を通る |
| 2 | 定義の中で例外が起きると、定義の全体を止める | 既存のコードは変えない。`AgingRunner<TContext>` が、計算の呼び出しごとに例外を捕まえる（4.8） |
| 3 | 受け口は起動引数があるときだけ開き、道具は自分が起動した Player だけを相手にする | Editor では、道具がプロジェクトの `Temp` に書いた起動ファイルから、引数を読む。道具は、Editor の Play Mode を、ビルドの1つとして扱う |
| 4 | 新しい定義を検証する前に、今の定義を捨てる | 既存のコードは変えない。`AgingRunner<TContext>` が、今の組を残したまま読み込む（4.10） |
| 5 | 読み込みの要求を受けたフレームで、すぐに切り替える | 同じく、`AgingRunner<TContext>` が、安全な時点まで切り替えを待つ（4.10） |
| 6 | 定義を、ビルダーに渡す関数として受け取る形しか無い | `ILRuntimeBackend` に、読み込みのたびに呼ぶ準備の口（`IILRuntimeSetup`）を足す。`AgingILRuntimeSetup<TContext>` が、それを実装し、定義の interface のアダプターを登録する（3.6） |
| 7 | エージェントへ渡す項目の列が、メモリの上にだけある | 既存のコードは変えない。統制部が、依頼を `Aging/store/` に保存する（5.4） |
| 8 | スニペットの実行を使っても、記録が残らない | 道具の `ws eval` が、スニペットの本文を `.state/<name>/eval.jsonl` に書く。統制部は、それを読み、スニペットを実行した間の結果を、検証済みとしない |
| 9 | 応答しない Player を、動いているものとして扱う | 統制部が、`aging:state` の応答の期限で判定する（5.2） |

- 受け口には、ほかのパッケージが、接頭辞（`aging`）ごとの操作を足すための口（`IAutopilotOperations`）を加える。
- 既存の Bot の API（`When`、`Step`、`Goto` に関数を渡す形）は、変えない。

```csharp
// Dexc.Autopilot.Backend.ILRuntime
public interface IILRuntimeSetup
{
	void Prepare(ILRuntime.Runtime.Enviorment.AppDomain domain);
}

public sealed class ILRuntimeBackend : IAutopilotBackend
{
	public ILRuntimeBackend(IILRuntimeSetup setup);
}

// Dexc.Autopilot
public interface IAutopilotOperations
{
	/// <summary>Handles one operation whose name starts with the prefix it was added under.</summary>
	IDictionary<string, object> Handle(string operation, byte[] payload);
}

public sealed class AutopilotServer : IDisposable
{
	public void AddOperations(string prefix, IAutopilotOperations operations);
}
```

`ILRuntimeBackend` の既存のコンストラクターは、残す。

### 6.2 Dexc 本体: ゲームの出来事の通知（概念設計 6.3）

ゲームのコードから呼ぶ通知の口を、Dexc 本体（`Dexc.Runtime`）に足す。通知の呼び出しは、Dexc の無効のビルドでは、呼び出しごと消える（既存の `Conditional("DEXC_DEBUGGER")` の扱い）。

```csharp
namespace Dexc
{
	public enum DebugDialogKind
	{
		Normal,
		Confirmation,
		Error,
	}

	public interface IDebugNoticeListener
	{
		void OnNotice<T>(string category, T notice);
	}

	public static class DebugNotice
	{
		public const string Dialog = "Dialog";
		public const string Scene = "Scene";
		public const string UI = "UI";
		public const string BusyBegan = "BusyBegan";
		public const string BusyEnded = "BusyEnded";

		[Conditional("DEXC_DEBUGGER")]
		public static void Notify<T>(string category, T notice);

		public static void AddListener(string category, IDebugNoticeListener listener);

		public static void RemoveListener(string category, IDebugNoticeListener listener);
	}
}
```

- 通知は、カテゴリーと、値の組である。カテゴリーは、何の種類の出来事かを表す。値は、その中身（どのシーンか、など）を表し、型はゲームが決める。この形は、利用者が決めた（`Notify<T>(string category, T notice)`。カテゴリーが種類で、値が中身）。
- 聞き手は、カテゴリーごとに登録する。値の型はゲームが決めるので、聞き手は、総称のメソッドで受け取る。
- ゲームは、自分のカテゴリーで、自分の出来事を通知できる。実行部は、Dexc 本体が定数で持つ、次の5つのカテゴリーだけを聞く。

| カテゴリー | 呼び出しの例 | 実行部の扱い |
| --- | --- | --- |
| `Dialog` | `DebugNotice.Notify(DebugNotice.Dialog, DebugDialogKind.Error)`。ダイアログを表示する前に呼ぶ。値は、ダイアログの種類 | 割り込みとして扱う。種類を記録に書く |
| `Scene` | `DebugNotice.Notify(DebugNotice.Scene, "Stage1")` | UI を調べ直す。値を記録に書く |
| `UI` | `DebugNotice.Notify(DebugNotice.UI, "Inventory")` | UI を調べ直す |
| `BusyBegan`、`BusyEnded` | `DebugNotice.Notify(DebugNotice.BusyBegan, "SceneLoad")` と、終わりの `BusyEnded` | 始まりから終わりまでを、処理中とする。値を記録に書く |

- 記録には、値を文字列にしたもの（`ToString()`）を書く。
- 処理中を、始まりと終わりの2つのカテゴリーに分けることと、ダイアログの値を種類だけにすることは、私が出した案を、利用者が認めた。
- 聞き手の一覧は、Dexc 本体のルート（`DexcRoot`）に、カテゴリーごとに持つ。
- 通知を Dexc 本体に置くことは、利用者の「本体を参照する」という決定からの、私の読み方である。

### 6.3 ストリッピング

- 定義が使うゲームやエンジンのメンバーが、ストリッピングで消えていることは、稀な場合として扱う。消えていた場合は、運用者が、ゲームのプロジェクトの `link.xml` に足して、ビルドし直す。ライブラリは、そのための仕組みを持たない。この扱いは、利用者が決めた。
- `Dexc.Aging` の公開のメンバーは、定義の側からしか呼ばれないものが多い。既存の `AutopilotKeepAssembly` の属性で、アセンブリの全体を残す。

## 7. 実装の順序

確認は Editor から始め、IL2CPP の Player での確認は、最後にまとめる（概念設計 9.1）。各段階は、その段階だけで動かして確かめる。

| 段階 | 作るもの | 確かめること |
| --- | --- | --- |
| 0 | 6.1 の行1、行3、行6、行8 と、受け口に操作を足す口 | 既存の Bot が、変更の前と同じに動く。Editor の Play Mode に、道具から接続できる |
| 1 | 定義の interface、アダプター、エントリー、定義の読み込み | 3.6 の、確かめていない3点のうち、Editor で確かめられる2点。サンプルのゲームの状態値と場面が、Editor で読める |
| 2 | 観測（4.2、4.4）と、実行の記録（4.10）。Dexc 本体の通知（6.2） | 人がサンプルのゲームを操作している間に、場面の切り替わりと区切りが、記録に正しく書かれる |
| 3 | 操作の実行、フロー、割り込み、制御権、制約、パラメーター、目標、検知（4.3、4.5〜4.8） | Editor で、サンプルのゲームの目標が、人の操作なしに達成で終わる。UI 要素の操作は、テスト用の画面で確かめる |
| 4 | 統制部の、ミッションの進行、結果、監視と復旧、可視化（5.1、5.2、5.9） | ミッションが、最後まで進む。問い合わせには、人が答える |
| 5 | 提出物の検査、採用、受け入れ検証、権限、指示（5.5〜5.8、3.5） | 人が提出した定義が、検査、検証、採用、承認、元に戻す処理を、規則のとおりに通る |
| 6 | 軽量エージェント、依頼とエージェントの起動、スキル（5.3、5.4、5.10） | 概念設計 4.5 の流れ（未知の場面、問い合わせ、依頼、提出、検証、採用）が、通しで進む |
| 7 | 遷移の記録、経路の探索、移動フロー、探索のミッション（4.9） | テスト用の画面で、場面から場面への経路が求まり、移動フローで到達できる |
| 8 | IL2CPP の Player での確認 | 3.6 の3点目。命令数の上限。観測と記録の費用 |

## 8. 型の数

公開の型は、次のとおりである。

| 置き場所 | 数 | 内訳 |
| --- | --- | --- |
| `Dexc.Aging`（定義から見える型） | 39 | 種類の interface 6、種類のデータの型 11、宣言の値の型 9、列挙型 9、`AgingUIElement`、`AgingSet<TContext>`、`AgingCommon`、`AgingVariables` |
| `Dexc.Aging`（アプリから見える型） | 5 | `AgingRunner<TContext>`、`AgingContext<TContext>`、`IAgingPause`、`IAgingUISource`、`AgingUIList` |
| `Dexc.Aging.Backend.ILRuntime` | 1 | `AgingILRuntimeSetup<TContext>`。アダプターは、種類の interface ごとに1つで、公開しない |
| Dexc 本体と、既存の Autopilot に足す型 | 5 | `DebugNotice`、`IDebugNoticeListener`、`DebugDialogKind`、`IILRuntimeSetup`、`IAutopilotOperations` |

interface は、定義の計算を、制御プログラムが呼ぶための口である。計算を持つ6つの種類だけが持つ。宣言だけの11の種類は、データの型である。アプリが実装する interface は、任意の2つ（`IAgingPause`、`IAgingUISource`）だけである。

統制部の内部の型は、この文書では決めない。

## 9. 利用者が決めた点

この文書が、仮の扱いを置いている点は、無い。

次の点は、概念設計のままでは手段を1つに決められなかったので、利用者が決めた（2026-11-30）。概念設計に反映してある。番号は、[概念設計について決まった点](agent-aging-concept-issues.md)のものである。

| 番号 | 決定 | この文書の箇所 |
| --- | --- | --- |
| P01 | 非操作型の場面は、必ず実行できる操作を宣言しない | 3.2 |
| P02 | 入力を受け付ける条件は成立しているが、必ず実行できる操作がまだ実行できない場面は、準備が未完了として待つ | 4.2 |
| P03 | 「処理中」は、アプリのコードから設定できるようにする。処理中にエラーのダイアログが出る場合に、注意する | 4.3、6.2 |
| P05 | 検証の範囲は、宣言を置かない | 3.2 |
| P06 | 目標の制限と進捗の根拠は、固定する部分に置く | 3.2 |
| P07 | 分布で指定した値は、目標とポリシーの組を実行し始めるたびに抽選する | 3.2 |
| P29 | 概念設計 5.9 の手段のうち、内容が定義の中にあるものは、定義の変更として行う | 5.8 |
| P31 | 製品の検査は、Dexc QA と Dexc Telemetry が導入されていれば、それらが行う | 4.7 |
| P34 | 承認されたミッションが無い間は、割り当てを持たずに動かす。任意で、生き残るための行動を行わせる | 5.4 |
| P37 | 変数にスコープを作り、グローバルの文脈を持つ | 2章、3.4、4.2、4.5 |

次の7点は、利用者の決定と指摘を、私が読んだものである。

- **Inspector の使い方。** 「状態を知る」ために使う、という決定を、検知のときに、登録された対象の内容を記録に添えること（4.7）として実現した。定義の状態値の元には、していない。Inspector の読み取りが、型付きではないためである。
- **通知の置き場所。** Dexc 本体に置いた（6.2）。
- **変数のスコープ。** 「変数にスコープを作る。グローバルの文脈を作る」という決定を、グローバル、目標、フローの3つのスコープとして実現した。値の型は、整数だけである。
- **interface を持つ種類。** interface が多すぎる、という指摘を受けて、interface を、計算を持つ6つの種類に絞った。宣言だけの種類は、データの型にした（3.1、3.2）。
- **入力の指定の形。** 入力は、人間の入力をなぞる方針である、という指摘を受けて、ゲーム固有の操作の interface と、アプリが入力を変換する型を、無くした。操作は、仮想デバイスのコントロールと値の組を持つデータにした（3.2、4.3）。コントロールを、Input System の `GamepadButton` と、左右のスティックで指すことと、仮想デバイスを `Gamepad` から始めることは、私が選んだ手段である。
- **デバッグ機能の呼び出し。** ショートカットの interface は要らない、デバッグ機能の呼び出しの形がおかしい、という指摘を受けて、ショートカットの interface と、包む型を、無くした。デバッグ機能は、Dexc 本体のデバッグメニューのコマンドを、行の中でそのまま指定する（3.2、4.3）。Dexc 本体のコマンドでないデバッグ機能を呼ぶ経路は、持たない。
- **UI の場面の簡単な判定。** UI は数が多く、割り込みもそれと組になるので、より簡単な判定が欲しい、という指摘を受けて、UI のルートの型だけで決まる場面と、ダイアログの種類を対象にした解消フローを足した（3.2、4.2、4.5）。ルートを型で見分けることと、UI のルートで決まる場面には、必ず実行できる操作を宣言させないことは、私が選んだ手段である。

## 10. 実装の状態（2026-11-30）

7章の段階0から段階8までを、一度、最後まで実装した。この章は、実装した結果を、確かめた範囲と一緒に書く。上の各章と食い違う箇所は、この章が、実装の実際である。

### 10.1 置き場所

| 置き場所 | 内容 |
| --- | --- |
| `Aging/Runtime` | 実行部（`Dexc.Aging`）。定義の型、`AgingRunner<TContext>`、入力の書き込み、UI の列挙 |
| `Aging/Backends/ILRuntime` | 定義の interface のアダプター（`AgingILRuntimeSetup<TContext>`） |
| `Aging/Tools~/Analyzer` | 提出時の静的検査（`AgingAnalyzer`、規則 AGE001〜AGE008） |
| `Aging/Tools~/Control` | 統制部（`Dexc.Aging.Control`）。`run`、`compile`、`skills`、`init`、`light wait`、`light answer` |
| `Aging/Tools~/Control.Tests` | 統制部のテスト |
| `Aging/Skills~` | おおもとのスキル（`dexc-aging-author`、`dexc-aging-lead`、`dexc-aging-light`）、スキルを作るスキル（`dexc-aging-setup`）、`features.json` |
| `Assets/Samples/StealthStageDemo/Aging~/Common` | サンプルのゲームの定義（17個と、共有用の1ファイル） |
| `Assets/Tests/Aging`、`Assets/Tests/AgingPlay` | 実行部の EditMode のテストと、サンプルを動かす PlayMode のテスト |

### 10.2 確かめたこと

| 確かめたこと | 方法 | 結果 |
| --- | --- | --- |
| 3.6 の前提の1点目と2点目（同じ定義には同じアダプターのオブジェクトが渡る。`TContext` を型引数に持つアダプターを、種類ごとに1度書けば済む） | EditMode。定義をコンパイルして ILRuntime に読み込み、interface を通して呼ぶ | 成り立った |
| 定義の読み込み、宣言の検査、観測、区切り、フロー、割り込み、制約（禁止）、問い合わせ、指示 | EditMode（`Assets/Tests/Aging`、17件） | 合格 |
| 受け口の変更（Editor の起動ファイル、操作を足す口）と、既存の Bot | EditMode（12件） | 合格 |
| サンプルのゲームの目標が、人の操作なしに達成で終わる | PlayMode。仮想の `Gamepad` を通して、サンプルの第1ステージをクリアする | 合格 |
| 静的検査の8つの規則、エントリーの生成、判定に影響する定義の特定 | .NET のテスト | 合格 |
| ミッションの進行、結果の記録、依頼、提出物の検査、実行検証、採用、承認、元に戻す処理、問い合わせの振り分け、復旧、権限 | .NET のテスト。ゲームの代わりに、応答と記録を返す偽のゲームを使う | 合格（統制部のテストは、合わせて32件） |
| IL2CPP の Player で、統制部からミッションを実行する（3.6 の3点目） | IL2CPP（ストリッピングは High）の Player を、統制部（`Dexc.Aging.Control run`）から起動し、サンプルの定義を読み込ませて、承認済みのミッションを1回実行する | 合格。目標は 5.8 秒で達成で終わり、結果の区分は「達成」と記録された。アダプターを通した呼び出しは、IL2CPP で動いた |

### 10.3 実装したが、動かして確かめていないこと

- **エージェントの起動。** 起動コマンドでコーディングエージェントを起動し、作業フォルダーから提出物を受け取る経路は、実装した。実際のエージェントを起動する確認は、していない。テストでは、人が提出する経路（`SubmitAsHuman`）で、検査から採用までを確かめた。
- **軽量エージェント。** 待ち受けの方式は、統制部のテストで、問い合わせの受け取り、回答、HTTP の口の役割の区別までを確かめた。実際のエージェントのセッション（軽いモデル）に待ち受けをさせる確認と、コマンド `light wait`、`light answer` を実行する確認は、していない。任意の経路であるモデルの API の呼び出し（Anthropic の公式の C# の SDK）は、コンパイルまでしか確かめていない。
- **UI 要素の操作。** uGUI と UI Toolkit の列挙、仮想のポインターで押す処理、値の入力は、実装した。実際の UI を相手にした確認は、していない。サンプルのゲームに、UI の場面が無いためである。EditMode のテストは、アプリが渡した UI の情報と、押す処理の代わりの口を使っている。
- **Editor の Play Mode を、統制部から動かすこと。** `ws add --play-mode` と、起動ファイルの読み取りは、実装した。統制部から、開いている Editor の Play Mode に実際に接続する確認は、していない。
- **可視化のページ。** ブラウザーで開いて確かめていない。
- **経路の探索と、探索のミッション。** 実装した。テストは、していない。

Player での確認で、直すべき点が2つ見つかった。どちらも、まだ直していない。

- 統制部を止めた後に `ws stop` を呼んだが、ヘッドレスで起動した Player のプロセスが、一覧に残り続けた（1回）。強制終了は「実行中のインスタンスが無い」と返り、スレッドは1つだった。終了の途中で止まっているように見えるが、原因は確かめていない。
- 定義を読み込む前の最初のフレームで、「未知の場面」を1回検知する。定義がまだ無いためで、新しいゲームでは意図した動作だが、定義がある場合は、読み込みが済むまで検知を出さないほうがよい。

### 10.4 実装していないこと

| 設計の箇所 | 実装していないこと |
| --- | --- |
| 1.1 | 統制部は、既存のダッシュボードを内に含まない。別のプロセスとして、自分のページ（既定のポートは 7893）を持つ。重要度が中の判断は、実行部が既存の `decisions` の形で公開するので、既存のダッシュボードを別に動かしていれば、そちらで回答できる |
| 4.2 | Dexc の実行時のメニューを、UI の列挙から外す処理 |
| 4.7 | 検知の記録に、Dexc 本体の Inspector に登録された対象の内容を添えること |
| 5.4 | 複数の依頼を1つの組にする処理。1つの依頼が、新しいファイルを複数足すことは、できる |
| 5.6 | 選択規則の条件が、成立する場合と成立しない場合の両方で観測されたかの確認。状態値の、独立した観測元との照合 |
| 5.7 | エージェントの認証情報の範囲を、依頼ごとに細かく分けること。役割（人、統括、定義作成）の区別と、期限は、ある |
| 5.2 | Editor で、Play Mode を終えて始め直す復旧。Player は、止めて起動し直す |

### 10.5 設計から変えた点

- **`AgingRunner<TContext>` は、`IAutopilotOperations` も実装する。** `Attach(server)` は、自分を、`aging` の接頭辞の操作として足す。操作には、`aging:transitions` を足した。
- **手前の UI のルートが、入力を取る。** アプリが渡した UI のルートのうち、最も手前のものが、ダイアログであるか、`AgingUIScene<TContext>` の定義を持つ場合は、条件で書いた場面（`IAgingScene<TContext>`）の「入力を受け付けている」を、成立させない。条件で書いた場面の側が、自分を覆う画面をすべて知っている必要を、無くすためである。
- **非操作型の場面は、割り込みにしない。** 誰も操作できないので、解消フローを探さない。出し続けていた入力を解除して、場面が終わるのを待つ。
- **定義が1つも無い状態でも、実行部は観測する。** 新しいゲームで、未知の場面を検知するためである（5.4）。
- **軽量エージェントの設定。** `Aging/aging.json` の `light.mode` に、方式を書く。`wait`（既定）は待ち受け、`api` はモデルの API の直接の呼び出し、`off` は軽量エージェントなしで、問い合わせは人に回る。`api` の場合は、モデル（既定は `claude-haiku-5-5`）、鍵を持つ環境変数の名前、接続先（任意）も書く。実装した API の経路は Anthropic のものだけで、ほかのサービスの経路は実装していない。回答が「判断できない」の場合、モデルが回答を断った場合、回答を読み取れなかった場合は、人に回す。
- **待ち受けのセッションがいない間。** 軽量エージェントへの問い合わせは、開いたままになり、統制部のページに表示される。操作の選択の問い合わせが開いている間、ゲームは待つ。概念設計 5.2 の軽量エージェントの上限のうち、時間の上限は、実行部に実装していない。
- **スキルの検査。** おおもとのスキルは、使える機能の一覧を `features.json` に持つ。プロジェクト固有のスキルは、挙げた型、メンバー、ファイル、コマンドを `facts.json` に持つ。統制部は、この2つを読んで、存在を確かめる。エージェントの起動コマンドを設定していない場合は、検査を行わない。
- **アプリの asmdef。** `new ILRuntimeBackend(new AgingILRuntimeSetup<TContext>())` を書くアセンブリは、`Dexc.Autopilot.ILRuntime` を参照する必要がある。既存のコンストラクターの引数の型が、そのアセンブリにあるためである。
- **状態値を読む回数。** 状態値は、毎フレーム、1回読む（4.2 の「周期ごと」は、フレームごとである）。時間の経過で変化しないと宣言した値は、フレームの終わりに、もう1回読んで比べる（4.8）。観測の費用は、測っていない。
