# Dexc Telemetry

ゲームのPlayerの中でMetrics、Logs、Tracesを記録し、OpenTelemetryのOTLP（protobuf）としてファイルへ書くpackageです。公式のSDKを使わず、毎フレームの記録と書き出しで確保しないように作ってあります。検証用のbuildだけでなく、release buildにも残せます。

Dexc Debuggerには依存しません。単体で使えます。

## 導入

1. Unity Package Managerの「Add package from git URL」へ`https://github.com/yazawa-ichio/dexc-debugger.git?path=Telemetry`を入力します。versionを固定するときは、末尾に`#<tag>`を付けます。repositoryをcloneした場合は「Add package from disk」で、このディレクトリの`package.json`を選びます。
2. Unity 6000.3で使用します。依存は`com.unity.modules.unitywebrequest`（送信）と`com.unity.nuget.mono-cecil`（IL処理）で、どちらもUnityのregistryから入ります。
3. 記録を呼ぶassemblyのScripting Define Symbolsに、残したい詳細度と重大度のsymbolを追加します。例: `DEXC_TELEMETRY_DETAIL_STANDARD`と`DEXC_TELEMETRY_LOG_INFO`。**symbolが無いと、記録の呼び出しはcompileで消えます。** packageは自動でsymbolを追加しません。
4. ゲームの開始時に`DexcTelemetry.Start()`を呼びます。自動では始まりません。

```csharp
using Dexc.Telemetry;
using UnityEngine;

public static class TelemetryBootstrap
{
	[RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
	static void Initialize()
	{
		DexcTelemetry.Start();
	}
}
```

これだけで、フレーム時間、メモリ、GCの回数、Unityのログが`Application.persistentDataPath`の`Telemetry`フォルダーへ書かれます。ゲームの値は次のように足します。

```csharp
static readonly TelemetryCounter s_Kills = DexcTelemetry.Counter("game.kills", "{kill}");
static readonly TelemetryLogger s_Log = DexcTelemetry.Logger("Game.Stage");

s_Kills.AddBasic(1);
s_Log.Info("stage {Stage} cleared in {Seconds:F1}", stage, seconds);
```

## 書いたデータを読む

`Tools~/Cli`に.NET 10のコンソールがあります。

```sh
dotnet run --project Telemetry/Tools~/Cli -c Release -- dump <folder>
dotnet run --project Telemetry/Tools~/Cli -c Release -- send <folder> --endpoint http://127.0.0.1:4318
```

ファイルはOpenTelemetry Collectorの`fileexporter`（`format: proto`）と同じ形式です。Playerから直接collectorへ送ることもできます（`DexcTelemetry.StartUpload`）。

## 文書

- [利用マニュアル](https://github.com/yazawa-ichio/dexc-debugger/blob/master/docs/manual/telemetry.md): 記録の書き方、キャプチャ、関数の計測、受け渡し
- [仕様](https://github.com/yazawa-ichio/dexc-debugger/blob/master/docs/spec/telemetry.md): 細かな決まりと数値の根拠
- `Tools~/UPSTREAM.md`: OpenTelemetryの本家の版に追従する手順

## 関連するpackage

| package | 役割 |
| --- | --- |
| Dexc QA（`jp.yazawa-ichio.dexc-qa`） | 不具合の報告に、このpackageの注釈と場所を載せます |
| Dexc Bridge（`jp.yazawa-ichio.dexc-bridge`） | Dexc DebuggerのメニューにTelemetryのパネルを足します |

どちらも無くても動きます。

## 配布境界

asmdefは`DISABLE_DEXC_DEBUGGER`にも`DEXC_DEBUGGER`にも連動しません。Dexc Debuggerを外したbuildにも残ります。release buildで何を残すかは、詳細度と重大度のsymbolで決めます。symbolで消した呼び出しは、引数の評価ごと消えます。

端末やユーザーを一意に示すIDは集めません。送信は、ゲームが`StartUpload`を呼んだときだけ始まります。Unityのログには任意の文字列が入りうるので、logsの送信は既定で止めてあります。
