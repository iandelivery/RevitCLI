# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>Autodesk Revit を AI エージェントと自動化の世界へ。</strong> </p>

<p align="center"> ターミナル、スクリプト、AI コーディングエージェントから直接 Revit を操作し、BIM ワークフローを自動化し、Revit API 操作を実行。<br/>Revit 2019、2020、2021、2022、2023、2024 に対応</p>

<p align="center"> <a href="#機能">機能</a> • <a href="#アーキテクチャ">アーキテクチャ</a> • <a href="#クイックスタート">クイックスタート</a> • <a href="#例">例</a> • <a href="#ai-エージェントの統合">AI エージェント</a> • <a href="#アンインストール">アンインストール</a> • <a href="#ドキュメント">ドキュメント</a> </p>

---

## Revit CLI とは

**Revit CLI は、コマンドラインインターフェイスと HTTP サービス経由で Autodesk Revit API を公開する自動化ブリッジです。**

外部アプリケーション、自動化スクリプト、AI エージェントを、実行中の Revit セッションに直接接続します。

Revit の UI を手動で操作する代わりに、プログラムから次のことができます:

- BIM 要素の作成と変更。
- モデルデータの照会と要素プロパティの検査。
- 建築系および MEP システムの構築。
- ドキュメント、ビュー、パラメータの管理。
- Revit API へのカスタム C# コードの実行。
- AI エージェントによる複雑なワークフローの自動化。

**Go と C#** で構築された Revit CLI は、軽量なコマンドラインクライアントとネイティブの Revit アドインを組み合わせています。

**あなたの Revit モデルはプログラマブルになり、あなたの AI エージェントは BIM オペレーターになります。**

## 機能

### AI ネイティブな BIM 自動化

同梱の Open Skill 互換 `SKILL.md` を使って、Revit をモダンな AI コーディングエージェントに接続します。

対応する統合:

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- CodeBuddy
- WorkBuddy
- Kimi

AI エージェントが利用可能なコマンドを探索し、Revit API を理解し、自然言語の指示でモデル操作を実行できるようにします。

### 112 の組み込みコマンド

日常的な Revit 操作から高度な BIM 自動化までをカバーする包括的なコマンドライブラリ。

|カテゴリ|機能|
|---|---|
|要素|要素の照会、検査、作成、変更|
|建築|壁、ドア、窓、部屋など|
|MEP|ダクト、配管、電線ラック、継手、接続|
|パラメータ|要素パラメータの読み取りと変更|
|ビュー|ビューのエクスポートと表示設定の管理|
|ドキュメント|アクティブなドキュメントの検査と管理|
|ジオメトリ|バウンディングボックス、セクションボックス、空間操作|
|API|Revit API へのカスタム C# の実行|

### Revit API への直接アクセス

定義済みコマンドの先へ。

`execute_raw` を使って、カスタム C# コードを Revit API 上で直接実行します。

- ファイル、標準入力、コマンドライン引数からスクリプトを実行。
- 組み込みコマンドがカバーしない Revit API 機能にアクセス。
- 実行時に raw 実行を有効化/無効化。
- ブリッジ本体を変更せずに自動化を拡張。

### リアルタイムストリーミング

長時間の Revit 操作はブラックボックスである必要はありません。

Revit CLI は Server-Sent Events（SSE）に対応し、実行状況をライブで通知します:

- リクエスト受付
- 操作の進行状況
- 操作の完了
- 実行エラー

操作の発生に合わせて監視できる、レスポンシブな自動化ワークフローを構築できます。

### マルチインスタンス対応

複数の Revit セッションを同時に扱えます。

- 異なる Revit バージョンの並列実行に対応。
- インスタンスごとのポート自動割り当て。
- `revit-cli list` による実行中インスタンスの探索。
- 特定の Revit バージョンやプロセス ID の指定。
- 独立したインスタンス登録の維持。

### インテリジェントな単位コントラクト

AI エージェントに Revit の内部単位を推測させません。

Revit CLI は一貫した単位コントラクトを提供します:

- `--units` で呼び出しごとに単位を指定。
- `--units project` でプロジェクトの表示単位に追従。
- アクティブなプロジェクトの単位設定を照会。
- 単位のある入出力を自動変換。
- 有効な単位をすべてのレスポンスにエコー。

対応する単位の種類は、長さ、面積、体積、角度です。

### より安全な自動化

組み込みの機能により、自動化操作をより予測可能にします:

- **ドライランモード:** 対応している操作を実行前にプレビュー。
- **ドキュメント検証:** `--expect-document` で対象ドキュメントがアクティブであることを保証。
- **リクエスト ID:** リトライ時の二重実行を防止。
- **タイムアウト制御:** 実行予算を設定。
- **構造化出力:** 機械可読な JSON 結果。
- **インスタンス指定:** 対象の Revit プロセスを明示的に選択。

### 拡張可能なプラグインシステム

独自の Revit CLI コマンドを構築できます。

ブリッジは、サードパーティのコマンドハンドラを実装するための `IBridgeCommand` インターフェイスを提供します。

NuGet ベースの抽象化 SDK により、ブリッジのコアを変更せずにコマンドライブラリを拡張できます。

### 自動インストール

アドインファイルを手動でコピーせずに始められます。

```powershell
revit-cli.exe configure setup
```

インストーラーが利用可能な Revit バージョンを検出し、対応するブリッジコンポーネントを自動デプロイします。

---

Revit CLI は 2 つの主要コンポーネントで構成されます:

|コンポーネント|技術|責務|
|---|---|---|
|CLI クライアント|Go|コマンド実行、HTTP 通信、SSE ストリーミング|
|Revit ブリッジ|C# / .NET|HTTP サーバーと Revit API 実行|

### 動作の仕組み

```mermaid
flowchart LR
    A["AI エージェント / スクリプト / ターミナル"] --> B["Revit CLI クライアント<br/>Go"]
    B -->|"HTTP リクエスト"| C["Revit ブリッジ<br/>C# アドイン"]
    C --> D["Revit API"]
    D --> E["Autodesk Revit"]
    C -->|"SSE 進行状況イベント"| B
    B -->|"JSON 結果"| A
```

### マルチインスタンスアーキテクチャ

実行中の各 Revit インスタンスは、ブリッジ探索システムに自身を登録します。

```mermaid
flowchart TB
    CLI["Revit CLI"]

    REG["インスタンスレジストリ"]

    CLI <--> REG

    subgraph INSTANCES["実行中の Revit インスタンス"]
        direction LR

        subgraph R20["Revit 2020"]
            A["Revit ブリッジ"]
            A1["ポート: 5021"]
            A2["PID: 1234"]
            A --- A1
            A --- A2
        end

        subgraph R22A["Revit 2022 - インスタンス 1"]
            B["Revit ブリッジ"]
            B1["ポート: 5041"]
            B2["PID: 5678"]
            B --- B1
            B --- B2
        end

        subgraph R22B["Revit 2022 - インスタンス 2"]
            C["Revit ブリッジ"]
            C1["ポート: 5042"]
            C2["PID: 9012"]
            C --- C1
            C --- C2
        end
    end

    REG <--> A
    REG <--> B
    REG <--> C

    CLI -.->|"バージョンまたは PID で指定"| REG
```

各インスタンスは独自の HTTP エンドポイントを持ち、独立して探索・指定できます。

---

## クイックスタート

### 1. ダウンロード

最新リリースをダウンロード:

[**⬇️ Revit CLI をダウンロード**](https://github.com/iandelivery/RevitCLI/releases/latest)

リリースアーカイブを任意の場所に展開します:

```powershell
revit-cli-release\
    ├── revit-cli.exe
    ├── SKILL.md
    └── bridge\
        ├── Revit2019\
        ├── Revit2020\
        ├── Revit2021\
        ├── Revit2022\
        ├── Revit2023\
        └── Revit2024\
```

### 2. Revit ブリッジをインストール

展開したディレクトリで PowerShell を開きます:

```powershell
.\revit-cli.exe configure setup
```

インストーラーがインストール済みの Revit バージョンを自動検出し、対応するブリッジをデプロイします。

### 3. Revit を起動

Autodesk Revit を起動します。

ブリッジは設定で有効になっている場合、AI モードで自動的に起動します。ブリッジを無効化したいときは、**Revit CLI Bridge** リボンタブの **Setting** ボタンで設定ダイアログを開いてください。

### 4. 接続を確認

```powershell
.\revit-cli.exe ping
```

利用可能な Revit インスタンスを一覧表示:

```powershell
.\revit-cli.exe list
```

### 5. 最初のコマンドを実行

```powershell
.\revit-cli.exe commands
```

これで、あなたの Revit 環境にコマンドラインからアクセスできます。

## 例

Revit CLI でできることの例をいくつか紹介します。

### 実行中の Revit インスタンスを探索

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### モデル要素を照会

```
# すべての壁を検索
revit-cli.exe elements -c OST_Walls

# プロジェクトの単位を検査
revit-cli.exe get_units
```

### 建築要素を作成

```
# 壁を作成
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  -l 3001
```

### MEP システムを自動化

```
# 電線ラックのセグメントを作成
revit-cli.exe create_cable_tray `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  -l 3001
```

```
# 配管セグメントを作成
revit-cli.exe create_pipe `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  -l 3001 `
  --system-type-id 12345
```

### ジオメトリとビューを制御

```
# セクションボックスを設定
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# セクションボックスを無効化
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 単位を制御

```
# 長さにフィートを使用
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# アクティブなプロジェクトの単位に追従
revit-cli.exe --units project get_rooms
```

## AI エージェントの統合

Revit CLI は AI コーディングエージェントとの連携を前提に設計されています。

すべてのリリースには、互換エージェントに CLI 経由での Revit 操作方法を教える `SKILL.md` ファイルが同梱されています。

### 対応エージェント

|エージェント|統合|
|---|---|
|Claude Code|対応|
|Cursor|対応|
|OpenAI Codex|対応|
|Trae|対応|
|Trae CN|対応|
|CodeBuddy|対応|
|WorkBuddy|対応|
|Kimi|対応|

### エージェント skill のインストール

Claude Code と CodeBuddy 用にインストール:

```powershell
.\revit-cli.exe skill install --agent claude,codebuddy
```

Cursor 用にインストール:

```powershell
.\revit-cli.exe skill install --agent cursor
```

検出されたすべてのエージェントにインストール:

```powershell
.\revit-cli.exe skill install --all
```

このコマンドは `SKILL.md` とクライアントバイナリをエージェントの skill ディレクトリにコピーします。対応するすべてのエージェントで手順は同じです。Revit CLI をアップグレードした後は、もう一度実行すればインストール済みのコピーが更新されます。

### エージェント skill の管理

```powershell
# 検出された各エージェントと skill のインストール状態を表示
.\revit-cli.exe skill show

# アップグレード後にインストール済みコピーを更新
.\revit-cli.exe skill update

# 特定のエージェントから skill を削除
.\revit-cli.exe skill uninstall --agent cursor

# すべてのインストール場所から削除
.\revit-cli.exe skill uninstall --all
```

### AI エージェントにできることは？

接続後、AI エージェントに次のようなタスクを依頼できます:

- 壁、ドア、窓、その他の建築要素の作成。
- 既存の BIM モデルの検査と要素情報の取得。
- MEP システムの構築と変更。
- パラメータとモデル属性の分析。
- カスタム Revit API スクリプトの生成。
- 反復的なモデリング操作の自動化。
- 組み込みコマンドで不足している場合の Revit API 機能の探索。

エージェントは利用可能なコマンドスキーマと API リファレンスを使って、Revit とのやり取り方法を判断します。

**自然言語から、実際の BIM 操作へ。**

### できることの探索

やりたいことを記述するだけ。AI エージェントが Revit とのやり取り方法を見つけ出します。

**建築設計**

`吹き抜けのリビング、全面ガラス、浮遊階段、オープンキッチンを備えた現代的な 2 階建て別荘を設計してください。建築要素を Revit に直接作成してください。`

**モデル検査**

`このモデルを分析して、すべての壁、部屋、ドアとその主要パラメータを要約してください。`

**MEP 自動化**

`メイン廊下に沿って、高さ 3 メートルの位置に電線ラックのルートを作成してください。`

**ビュー管理**

`3D 調整ビューを作成し、MEP 要素を分離して、適切なセクションボックスを設定してください。`

**モデル監査**

`名前のない部屋、番号の重複する部屋、面積がゼロの部屋を見つけてください。`

**カスタム API**

`基準オフセットが 200 mm を超えるすべての壁を検索する C# スクリプトを書いて実行してください。`

**マルチインスタンス**

`実行中の Revit 2022 と 2024 のプロジェクトの部屋面積と壁の数を比較してください。`

---

## アンインストール

### 1. エージェント skill を削除

`SKILL.md` を AI コーディングエージェントにインストールした場合は、先に削除します:

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. Revit ブリッジを削除

実行中の Revit インスタンスをすべて閉じてから:

```powershell
.\revit-cli.exe configure teardown
```

アンインストーラーは検出された各 Revit バージョンを走査し、各 `Addins` フォルダからブリッジのアドインファイルを削除します。次回の Revit 起動後はブリッジのコードはロードされません。

### 3. クライアントデータを削除（任意）

上記のアンインストールはクライアント側の状態には触れません。削除するには次のフォルダを削除します:

|フォルダ|内容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|インスタンスレジストリ、スキーマキャッシュ、API キーファイル|
|`%LOCALAPPDATA%\RevitCliBridge\`|ブリッジのログと設定ウィンドウの状態|

### 残っているものを確認

```powershell
.\revit-cli.exe configure check
```

実行中のインスタンス、Revit バージョンごとのアドイン導入状況、クライアントデータのパスを報告します。

---

## ソースからビルド

Revit CLI は Go と C# で構築されています。

### 前提条件

|依存関係|バージョン|
|---|---|
|.NET SDK|6.0.x と 7.0.x|
|Go|1.26.11+（`client/go.mod` と CI で固定）|

### すべてをビルド

リポジトリをクローン:

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

統一ビルドスクリプトを実行:

```powershell
.\build.ps1
```

ビルドスクリプトは次を行います:

1. 対応する Revit バージョン向けに Revit ブリッジをビルド。
2. Go CLI クライアントをコンパイル。
3. API ドキュメントを生成。
4. リリース可能なディストリビューションと NuGet SDK 成果物をパッケージ。

ビルド出力は `dist/` ディレクトリに生成されます。

### 個別コンポーネントのビルド

```powershell
# ブリッジをビルド
cd bridge
.\build.ps1

# CLI クライアントをビルド
cd ..\client
.\build.ps1
```

---

## ドキュメント

より詳細な情報はプロジェクトのドキュメントを参照してください:

|リソース|説明|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|最新バイナリのダウンロード|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit アドインのソースとドキュメント|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI クライアントのソースとドキュメント|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|バージョン履歴と変更点|

---

## ライセンス

MIT — [LICENSE](LICENSE) を参照
