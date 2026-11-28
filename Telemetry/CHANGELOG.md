# Changelog

このpackageの変更を記録します。書式は[Keep a Changelog](https://keepachangelog.com/ja/1.1.0/)に、versionは[Semantic Versioning](https://semver.org/lang/ja/)に従います。versionはDexc Debuggerと揃えます。

## [Unreleased]

最初のreleaseに入る内容です。

### Added

- Metrics: Counter、Gauge、Histogramと、属性を1つか2つ持つ系列。OTLPのprotobufを確保せずに書く
- Logs: カテゴリごとのロガー、テンプレート、イベント、カテゴリごとの実行時のレベル。Unityのログと、ほかのロガーを取り込むアダプター
- Traces: 構造体のspan、明示の親子関係、`AsyncLocal`での引き継ぎ（任意）
- 詳細度（`DEXC_TELEMETRY_DETAIL_*`）と重大度（`DEXC_TELEMETRY_LOG_*`）のsymbolで、記録の呼び出しをcompileで消す
- Unityの計測元: フレーム時間、main threadの時間、メモリ、GC
- 注釈（`Annotate`）: 毎フレームの指標を、ゲームの状態ごとの系列に分ける
- ロードの計測（`BeginLoad`）、ヒッチの記録、場所の受け口（`ITelemetryLocation`）
- キャプチャ（`Capture`）: 指定のフレームの間だけ詳細度を上げ、フレームごとのspanとUnity Profilerの`.raw`を書く
- 関数の計測: `[TelemetryMethod]`、`Watch`、プリセット、選ぶ関数。IL処理（`ILPostProcessor`）で入れる
- IL処理によるログのテンプレートの検査と、symbolより細かいspanの除去
- ファイルへの書き出し（専用のスレッド、フォルダーの上限）と、OTLP/HTTPへの送信（`StartUpload`、gzip、再送）
- `Tools~/Cli`: `dump`、`send`、`pull`、`captures`、`cut`、`upstream`
