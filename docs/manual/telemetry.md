# Telemetry

Dexc Telemetry（`jp.yazawa-ichio.dexc-telemetry`）は、Playerの中でMetrics、Logs、Tracesを記録し、OpenTelemetryのOTLP（protobuf）としてファイルへ書くpackageです。Dexc Debuggerとは独立していて、release buildにも残せます。

細かな決まりと数値の根拠は[Telemetryの仕様](../spec/telemetry.md)にあります。注釈、ロード、場所の使い方は[QAと性能計測](qa.md)にも例があります。

## 導入

Package Managerの`Add package from git URL...`へ次のURLを入力します。versionを固定するときは、末尾に`#<tag>`を付けます。`v0.1.0-pre.1`のtagには、このpackageは入っていません。

```
https://github.com/yazawa-ichio/dexc-debugger.git?path=Telemetry
```

repositoryをcloneして使う場合は、`Packages/manifest.json`へローカル依存を書きます。

```json
"jp.yazawa-ichio.dexc-telemetry": "file:../../dexc-debugger/Telemetry"
```

asmdefを使うゲームコードは`Dexc.Telemetry`を参照します。

## 最初にsymbolを決める

記録の呼び出しは、symbolが無いとcompileで消えます。**何も定義しないと、`AddBasic`も`logger.Info`も引数の評価ごと消え、Unityの計測元とUnityのログだけが書かれます。** packageは自動でsymbolを追加しません。

Project Settings > Player > Scripting Define Symbolsへ、残したい詳細度と重大度を1つずつ追加します。

| symbol | 残る呼び出し |
| --- | --- |
| `DEXC_TELEMETRY_DETAIL_BASIC` | Basic |
| `DEXC_TELEMETRY_DETAIL_STANDARD` | Basic、Standard |
| `DEXC_TELEMETRY_DETAIL_DETAILED` | Basic、Standard、Detailed |
| `DEXC_TELEMETRY_LOG_VERBOSE`〜`DEXC_TELEMETRY_LOG_FATAL` | その重大度以上のログ（`VERBOSE`、`DEBUG`、`INFO`、`WARNING`、`ERROR`、`FATAL`） |

詳細度（`TelemetryDetail`）はMetricsとTracesの細かさ、重大度（`TelemetrySeverity`）はLogsの重さです。目安は次のとおりです。

| build | symbolの例 |
| --- | --- |
| 開発用 | `DEXC_TELEMETRY_DETAIL_DETAILED`、`DEXC_TELEMETRY_LOG_VERBOSE` |
| release | `DEXC_TELEMETRY_DETAIL_BASIC`、`DEXC_TELEMETRY_LOG_WARNING` |

symbolで残した呼び出しは、実行時にさらに絞れます（`TelemetryOptions.Detail`、`DexcTelemetry.LogLevel`）。symbolで消した呼び出しを実行時に戻すことはできません。

## 始める

テレメトリーは自動では始まりません。ゲームの開始時に`DexcTelemetry.Start`を呼びます。

```csharp
using Dexc.Telemetry;
using UnityEngine;

namespace MyGame
{
	public static class TelemetryBootstrap
	{
		[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
		static void Initialize()
		{
			DexcTelemetry.Start(new TelemetryOptions
			{
				MinimumSeverity = TelemetrySeverity.Info,
			});
		}
	}
}
```

- 実行ごとに`metrics-<run>.otlp`、`logs-<run>.otlp`、`traces-<run>.otlp`を開きます。書いている間は名前の後ろに`.open`が付きます。
- 書き出し先は`Application.persistentDataPath`の`Telemetry`です。`TelemetryOptions.Directory`か、起動引数`-dexc-telemetry-directory <dir>`で変えられます。今の書き出し先は`DexcTelemetry.Folder`で読めます。
- `Start`の前に記録したものは、`Start`の後の最初の書き出しに入ります。
- `DexcTelemetry.Stop()`で残りを書いて閉じます。アプリの終了時は自動で書き終えます。
- 記録はmain threadから呼びます。ログだけは、どのスレッドからも呼べます。

何も足さなくても、フレーム時間（`unity.frame.time`）、main threadの時間、メモリ、GCの回数と、Unityのログが書かれます。止めるときは`CollectUnityMetrics`と`CollectUnityLogs`をfalseにします。

主な設定は次のとおりです。

| `TelemetryOptions` | 既定 | 内容 |
| --- | --- | --- |
| `Detail` | Detailed | 実行時の詳細度の上限 |
| `MinimumSeverity` | Info | 開始時のログのレベル |
| `ExportIntervalSeconds` | 60 | Metricsを書く間隔 |
| `RecordFlushSeconds` | 5 | LogsとTracesをためる最長の秒数。Error以上はすぐ書きます |
| `MaximumFileBytes` | 8MiB | 超えると次のファイルへ移ります |
| `MaximumDirectoryBytes` | 64MiB | 超えると古いファイルから消します |
| `HitchMilliseconds` | 100 | これ以上のフレームをヒッチとして数えます。0で無効 |
| `PositionSeconds` | 0（無効） | 場所を記録する間隔 |
| `ResourceAttributes` | なし | すべての記録に付く属性（buildの番号など） |

起動した道具が実行の情報を足すときは、起動引数`-dexc-telemetry-resource key=value`を使います（何度でも書けます）。`OTEL_RESOURCE_ATTRIBUTES`と`OTEL_SERVICE_NAME`の環境変数も読みます。

## Metrics

計器は一度作って持っておき、記録のたびに呼びます。記録するmethodの名前が詳細度を決めます。

```csharp
static readonly TelemetryCounter s_Kills = DexcTelemetry.Counter("game.kills", "{kill}");
static readonly TelemetryGauge s_Enemies = DexcTelemetry.Gauge("game.enemies", "{enemy}");
static readonly TelemetryHistogram s_PathTime = DexcTelemetry.Histogram("game.path.time", "ms", new[] { 0.1, 0.5, 1, 5, 10 });

s_Kills.AddBasic(1);
s_Enemies.SetStandard(enemies.Count);
s_PathTime.RecordDetailed(milliseconds);
```

| 計器 | 記録 | 用途 |
| --- | --- | --- |
| `TelemetryCounter` | `AddBasic`／`AddStandard`／`AddDetailed` | 増えていく回数 |
| `TelemetryGauge` | `SetBasic`／`SetStandard`／`SetDetailed` | 今の値 |
| `TelemetryHistogram` | `RecordBasic`／`RecordStandard`／`RecordDetailed` | 分布（時間、大きさ） |

- 名前は英字で始め、英数字と`_ . - /`だけを使います。
- 記録は確保しません。毎フレーム呼べます。
- Histogramの境界は、値を含む上限です。省くとOpenTelemetryのSDKと同じ既定値になります。

### 系列（属性）

同じ計器を属性で分けるときは、`Series`で系列を作ります。属性は1つか2つです。

```csharp
static readonly TelemetryCounter s_KillsByBoss = s_Kills.Series("enemy", "boss");

s_KillsByBoss.AddBasic(1);
```

- 1つの計器の系列は32までです。超えた値は、属性の値が`other`の系列にまとまります。個体の番号のように増え続ける値を属性にしないでください。
- 毎フレーム記録する系列は、作ったものを持っておきます。

### 注釈

ゲームが今していること（ステージ、モードなど）は、注釈で示します。フレーム時間などの毎フレームのUnityの指標が、注釈の値ごとの系列に分かれます。キーは2つまでです。

```csharp
DexcTelemetry.Annotate("stage", "3");
DexcTelemetry.Annotate("mode", "boss");
DexcTelemetry.Annotate("mode", null); // 外す
```

状態が変わったときだけ呼びます。`TelemetryOptions.AnnotateScene`を有効にすると、アクティブなシーンの名前が`unity.scene`の注釈になります（2つのうち1つを使います）。

## Logs

ロガーはカテゴリごとに作り、持っておきます。

```csharp
static readonly TelemetryLogger s_Log = DexcTelemetry.Logger("Game.Stage");

s_Log.Info("stage {Stage} took {Seconds:F2}", stage, seconds);
s_Log.Error(exception, "stage {Stage} failed", stage);
```

- テンプレートの`{Name}`に、値を順に当てます。値は名前をキーにした属性として書かれ、数値と真偽値は型を保ちます。値は4個までです。
- 定数のテンプレートは、穴の数と値の数が違うとcompile errorになります。
- レベルより下の呼び出しは、確保も文字列の組み立てもしません。
- `string`、`int`、`long`、`float`、`double`、`bool`はそのまま渡せます。ほかの型は`TelemetryValue.Of(value)`で渡します。構造体と列挙型は箱詰めが起きるので、重い所では`s_Log.IsEnabled(severity)`で囲みます。

| 呼び方 | 内容 |
| --- | --- |
| `logger.With(key, value)` | 属性を足したロガーを作ります。一度だけ作って持ちます |
| `logger.WithEvent(name)` | 記録を名前付きのイベントにします。名前に変わる値を入れません |
| `logger.WithContext(span.Context)` | ログに`trace_id`と`span_id`を付けます |

### レベル

実行中にいつでも変えられます。カテゴリの指定は、その下のカテゴリにも効きます（`Game`は`Game.Stage`を含みます）。

```csharp
DexcTelemetry.LogLevel = TelemetrySeverity.Warning;              // 既定
DexcTelemetry.SetLogLevel("Game.Stage", TelemetrySeverity.Verbose);
DexcTelemetry.ClearLogLevel("Game.Stage");
```

`DEXC_TELEMETRY_LOG_VERBOSE`を定義したbuildを普段はInfoで動かし、調べたいカテゴリだけ後からVerboseにする使い方ができます。

### Unityのログとほかのロガー

`Debug.Log`などのUnityのログは、カテゴリ`Unity`で自動で入ります。量を絞るときは`DexcTelemetry.SetLogLevel("Unity", TelemetrySeverity.Warning)`を呼びます。ほかのロガーの記録は、`ITelemetryLogAdapter`を実装して`TelemetryOptions.LogAdapters`に渡すと取り込めます。

## Traces

区間はspanで測ります。`using`で囲むと、抜けたときに終わります。

```csharp
static readonly TelemetryTracer s_Tracer = DexcTelemetry.Tracer("Game.Stage");

using (var span = s_Tracer.Start("stage.load"))
{
	span.Set("stage", stage);
	await LoadAsync();
	using (var child = s_Tracer.Start("stage.spawn", span.Context))
	{
		Spawn();
	}
}
```

- 親子関係は、親の`span.Context`を渡して作ります。`await`をまたいでも、そのまま渡せます。
- 詳細度は3つ目の引数で、既定はStandardです。symbolより細かいspanは、引数の計算ごとbuildから消えます。
- 開始はmain threadだけです。属性、エラー（`SetError`）、終了は、別スレッドへ移った継続からも呼べます。
- 同時に開けるspanは256個、属性は1つのspanに8個までです。
- `TelemetryOptions.AmbientContext`を有効にすると、親を渡さなくても`await`をまたいで引き継ぎます。ただしspan1つにつき1µs以上かかるので、既定は無効です。**UniTaskの`await`では正しく引き継がれません。** UniTaskを使うコードでは、親を明示して渡してください。

## ロード、ヒッチ、場所

```csharp
var load = DexcTelemetry.BeginLoad("stage3", TelemetryLoadKind.Level);
using (load.Phase("assets"))
{
	await LoadAssetsAsync();
}
// 操作を受け付ける最初のフレームで
load.End();
```

- ロードは、操作したときに始め、操作を受け付ける最初のフレームで終えます。span `dexc.load`とヒストグラム`dexc.load.duration`になります。ロード中のフレームは、フレーム時間の指標に入りません。
- `HitchMilliseconds`以上かかったフレームは、`dexc.hitches`で数え、イベント`dexc.hitch`として記録します。
- 場所は`ITelemetryLocation`を実装して`DexcTelemetry.SetLocation`に渡します。ヒッチと、`PositionSeconds`ごとの位置の記録に載ります。例は[QAと性能計測](qa.md#場所)にあります。

## キャプチャ

調べたい所だけ、短い間、細かく記録します。

```csharp
DexcTelemetry.Capture(120);                                                // 次の120フレーム
DexcTelemetry.Capture(300, TelemetryDetail.Detailed, unityProfiler: true); // Unity Profilerも書く
DexcTelemetry.StopCapture();
```

- キャプチャの間は、詳細度を上げ、Metricsを毎フレーム書き、フレームごとのspan（`unity.frame`）を作ります。終わると元に戻ります。
- symbolで消した呼び出しは、キャプチャでも戻りません。
- `unityProfiler`を有効にすると、Unity Profilerの記録を`capture-<run>-<n>.raw`に書きます。EditorのProfilerの窓で開けます。書けるのはEditorとDevelopment Buildだけです。
- 動いていないときと、すでにキャプチャ中のときは`false`を返します。

## 関数の計測

### 属性で選ぶ

`[TelemetryMethod]`を付けたmethodは、キャプチャの間だけ、呼び出しごとのspanになります。型に付けると、そこで宣言したmethodが対象になります。

```csharp
[TelemetryMethod]
void Spawn() { }

[TelemetryMethod(Every = 4, PerFrame = 8, AnyThread = true)]
void FindPath() { }
```

| 設定 | 既定 | 内容 |
| --- | --- | --- |
| `Detail` | Detailed | この詳細度をsymbolが残さなければ、計測を入れません |
| `Every` | 1 | N回に1回だけ記録します |
| `PerFrame` | 32 | 1フレームに記録する上限 |
| `AnyThread` | false | main thread以外の呼び出しも記録します |

`async`のmethodは、呼び出しから完了までが1つのspanになります。イテレーター、コンストラクター、プロパティのアクセサー、`BurstCompile`の付いたmethodは計測しません。

### 後から選ぶ（Watch）

属性を付けていないmethodを、実行中に選んで測れます。Scripting Define Symbolsへ`DEXC_TELEMETRY_WATCH`を追加し、対象にするmethodの範囲をプリセットで決めます。

`ProjectSettings/DexcTelemetryProfiles.json`:

```json
{
  "active": "Stage",
  "presets": [
    { "name": "Stage", "assemblies": ["Game.*"], "namespaces": ["Game.Stage"] }
  ]
}
```

プリセットに入ったmethodには、止まった計測が入ります。`Watch`した間だけspanになります。

```csharp
DexcTelemetry.Watch("Game.Stage.Loader.Load");
DexcTelemetry.Watch("Game.Stage.*");
DexcTelemetry.UnwatchAll();
```

- Project Settingsの「Dexc Telemetry」で、使うプリセットを選べます。選んだものは`UserSettings`に書かれ、projectのファイルは変わりません。
- `DEXC_TELEMETRY_WATCH`のあるbuildは、compileのたびに対象のassemblyを書き換えるので、compileが遅くなります。開発用のbuildで使います。
- `Watch`と`Unwatch`はmain threadから呼びます。

## データを受け渡す

データは必ず先にファイルへ書きます。受け渡しは、取りに行く（Pull）か、Playerから送る（Push）のどちらかです。**1つのbuildでは、どちらか片方にします。** どちらも、受け渡した後にファイルを消すためです。

### 取りに行く（Pull）

閉じたファイル（`*.otlp`）を取ります。書いている途中のものを閉じるには、`DexcTelemetry.Seal()`を呼びます。

```sh
dotnet run --project Telemetry/Tools~/Cli -c Release -- pull --from <folder> --to <folder>
dotnet run --project Telemetry/Tools~/Cli -c Release -- pull --adb <package> --to <folder>
```

ファイルに直接触れられない環境では、`DexcTelemetry.Files()`、`ReadFile`、`DeleteFile`で読み出せます。

### Playerから送る（Push）

OTLP/HTTPを受けるサーバー（OpenTelemetry Collectorなど）へ送ります。動いているテレメトリーに、後から付けられます。

```csharp
DexcTelemetry.StartUpload(new TelemetryUploadOptions
{
	Endpoint = "https://collector.example.com:4318",
});
```

- 60秒ごとと、`Seal`でファイルを閉じたときに送ります。送り終えた位置を覚えているので、再起動しても続きから送ります。
- 既定で送るのはmetricsとtracesだけです。Unityのログには任意の文字列が入りうるので、logsは`Logs = true`にしたときだけ送ります。
- 既定でgzipにします。API keyなどは`Headers`に入れます。
- httpの宛先は、Player Settingsの「Allow downloads over HTTP」の設定に従います。

### 中身を見る

```sh
dotnet run --project Telemetry/Tools~/Cli -c Release -- dump <folder>
dotnet run --project Telemetry/Tools~/Cli -c Release -- captures <folder>
dotnet run --project Telemetry/Tools~/Cli -c Release -- send <folder> --endpoint http://127.0.0.1:4318
```

`dump`は中身の要点を表示します。`captures`と`cut`は、キャプチャの区間の一覧を出し、その区間だけを同じ形式のファイルに切り出します。`send`は、取ってきたファイルをcollectorへ送ります。ファイルは、Collectorの`fileexporter`（`format: proto`）と同じ形式です。

## Dexcのメニューとワークスペース

- Dexc Bridge（`jp.yazawa-ichio.dexc-bridge`）を入れると、DexcのメニューのPanelsに`Telemetry`が出ます。キャプチャ、Seal、送信の開始と停止を、実機の画面から操作できます。
- Autopilotのワークスペースは、`ws telemetry`でbuildごとのテレメトリーを集め、ダッシュボードで比べます（[QAと性能計測](qa.md#ワークスペースの側)）。

## Release build

- asmdefは`DEXC_DEBUGGER`にも`DISABLE_DEXC_DEBUGGER`にも連動しません。Dexc Debuggerを外したbuildにも残ります。
- 何を残すかは、詳細度と重大度のsymbolで決めます。消した呼び出しは、引数の評価ごと消えます。
- `Start`を呼ばなければ、何も書かず、送りません。
- 端末やユーザーを一意に示すIDは集めません。
