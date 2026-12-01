# Changelog

このpackageの変更を記録します。書式は[Keep a Changelog](https://keepachangelog.com/ja/1.1.0/)に、versionは[Semantic Versioning](https://semver.org/lang/ja/)に従います。versionはDexc Debuggerと揃えます。

## [Unreleased]

最初のreleaseに入る内容です。

### Added

- 報告（`DexcQA.Report`）と検査（`DexcQA.Check`）。同じ不具合をまとめる鍵（signature）を持つ
- Unityの例外とエラーのログを、自動で報告にする。同じ鍵は最初の数件だけを詳しく書き、あとは数える
- 報告のフォルダー: `report.json`（build、時刻、直近のログ、ゲームの項目）、スクリーンショット、添付
- 起動引数`-dexc-qa-directory`での開始と書き出し先の指定
- 拡張点: `IDexcQAContributor`（報告に項目、節、添付を足す）、`IDexcQASink`（外部へ送る）
- Dexc Telemetryがあれば、報告に注釈、場所、テレメトリーのフォルダーを載せる
