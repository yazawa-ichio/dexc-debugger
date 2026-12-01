# Dexc Bridge

Dexc Debuggerと、Dexc Telemetry、Dexc QAをつなぐpackageです。3つのpackageはお互いを参照しません。つなぐ所は、すべてここにあります。

## 導入

1. 先にDexc Debugger（`jp.yazawa-ichio.dexc-debugger`）を入れます。このpackageはDexc Debuggerに依存します。git URLで入れたpackageの依存は自動では解決されないので、projectに直接追加しておく必要があります。
2. Unity Package Managerの「Add package from git URL」へ`https://github.com/yazawa-ichio/dexc-debugger.git?path=Bridge`を入力します。versionを固定するときは、末尾に`#<tag>`を付けます。repositoryをcloneした場合は「Add package from disk」で、このディレクトリの`package.json`を選びます。
3. Dexc TelemetryとDexc QAは、使うものだけを入れます。どちらも無くても、片方だけでもcompileできます。

初期化は要りません。入っているpackageに応じて、次のものが自動で足されます。

| あるpackage | 足されるもの |
| --- | --- |
| Dexc Telemetry | DexcのメニューのPanelsに`Telemetry`。動作中かどうか、書き出し先、キャプチャ、Seal、送信の開始と停止 |
| Dexc QA | 不具合の報告に、Dexc InspectorでWatchに入れたfieldの値（`inspector`）と、DexcのDiagnosticsの要約（`diagnostics`） |

テレメトリーの開始はゲームが行います。パネルは、動いているテレメトリーを操作するだけです。

## 文書

- [仕様](https://github.com/yazawa-ichio/dexc-debugger/blob/master/docs/spec/bridge.md)
- [QAと性能計測のマニュアル](https://github.com/yazawa-ichio/dexc-debugger/blob/master/docs/manual/qa.md)

## 配布境界

開発用です。asmdefは`DEXC_DEBUGGER`と`!DISABLE_DEXC_DEBUGGER`の制約を持ちます。`DEXC_DEBUGGER`を定義していないbuildと、`DISABLE_DEXC_DEBUGGER`を定義したbuildからは、assemblyごと外れます。`DISABLE_DEXC_DEBUGGER`を定義したbuildに残るのはDexc Telemetryだけです。
