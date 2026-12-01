# Dexc QA

開発用のPlayerで不具合を見つけ、直すための記録を残すpackageです。例外、エラーのログ、Botの検査の失敗を、再現の手がかり（build、時刻、直近のログ、スクリーンショット、ゲームが足した項目）と一緒にフォルダーへ書きます。主な使い手は、Autopilotのワークスペースを操作するエージェントとBotです。

Dexc Debuggerには依存しません。

## 導入

1. Unity Package Managerの「Add package from git URL」へ`https://github.com/yazawa-ichio/dexc-debugger.git?path=QA`を入力します。versionを固定するときは、末尾に`#<tag>`を付けます。repositoryをcloneした場合は「Add package from disk」で、このディレクトリの`package.json`を選びます。
2. Unity 6000.3で使用します。依存はUnityのmodule（`imageconversion`、`screencapture`）だけです。
3. 起動引数`-dexc-qa-directory <dir>`を付けて起動すると、自分で始まります。コードから始めるときは`DexcQA.Start()`を呼びます。

```csharp
using Dexc.QA;

DexcQA.Start();

// Botやゲームの検査。偽のときだけ報告します
DexcQA.Check(score >= 0, "score.negative", "The score went below zero");
```

例外とエラーのログは、何もしなくても報告になります。同じ不具合は最初の3件だけを詳しく書き、あとは数えます。報告は`Application.persistentDataPath`の`QA`フォルダーに、1件ごとのフォルダー（`report.json`、`screenshot.png`、添付）として書かれます。

## 拡張

| 拡張点 | 用途 |
| --- | --- |
| `IDexcQAContributor` | 報告に項目、節、添付を足します |
| `IDexcQASink` | 書いた報告を、課題管理などの外部へ送ります |

## 文書

- [利用マニュアル](https://github.com/yazawa-ichio/dexc-debugger/blob/master/docs/manual/qa.md): ゲームの側、ワークスペースの側、エージェントの手順
- [仕様](https://github.com/yazawa-ichio/dexc-debugger/blob/master/docs/spec/qa.md)

## 関連するpackage

| package | あるときに増えるもの |
| --- | --- |
| Dexc Telemetry（`jp.yazawa-ichio.dexc-telemetry`） | 報告に、注釈、場所、テレメトリーのフォルダーを載せます |
| Dexc Bridge（`jp.yazawa-ichio.dexc-bridge`） | 報告に、Dexc InspectorのWatchの値とDiagnosticsを載せます |

どちらも無くても動きます。

## 配布境界

開発用です。asmdefは`!DISABLE_DEXC_DEBUGGER`の制約を持ち、`DISABLE_DEXC_DEBUGGER`を定義したbuildからはassemblyごと外れます。このpackageを呼ぶasmdefにも同じ制約を付けるか、呼び出しを`#if !DISABLE_DEXC_DEBUGGER`で囲んでください。
