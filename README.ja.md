# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>Autodesk Revit に、AI エージェントと自動化の力を。</strong> </p>

<p align="center"> ターミナルやスクリプト、AI コーディングエージェントから Revit を直接操作。BIM ワークフローの自動化や Revit API の実行を実現します。<br/>Revit 2019、2020、2021、2022、2023、2024 に対応</p>

<p align="center"> <a href="#機能">機能</a> • <a href="#アーキテクチャ">アーキテクチャ</a> • <a href="#クイックスタート">クイックスタート</a> • <a href="#例">例</a> • <a href="#ai-エージェントの統合">AI エージェント</a> • <a href="#アンインストール">アンインストール</a> • <a href="#ドキュメント">ドキュメント</a> </p>

---

## Revit CLI について

**Revit CLI は、コマンドラインインターフェイスと HTTP サービスを通じて Autodesk Revit API を利用できるようにする、自動化ブリッジです。**

外部アプリケーションや自動化スクリプト、AI エージェントを、起動中の Revit に直接接続できます。

Revit の画面を手作業で操作することなく、プログラムから次のような操作を実行できます。

- BIM 要素の作成・編集
- モデルデータの取得と要素プロパティの確認
- 建築要素や MEP システムの作成
- ドキュメント、ビュー、パラメータの管理
- Revit API を利用した C# コードの実行
- AI エージェントを活用した複雑なワークフローの自動化

**Go と C#** で構築された Revit CLI は、軽量なコマンドラインクライアントと Revit アドインで構成されています。

**Revit モデルをプログラムから操作可能にし、AI エージェントを BIM 作業の頼れるパートナーに。**

## 主な機能

### AI エージェントによる BIM 自動化

同梱の Open Skill 互換 `SKILL.md` を利用して、Revit と各種 AI コーディングエージェントを連携できます。

連携に対応しているエージェント:

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- CodeBuddy
- WorkBuddy
- Kimi

AI エージェントは利用可能なコマンドを確認し、Revit API の仕様を参照しながら、自然言語の指示に基づいてモデルを操作できます。

### 112 の組み込みコマンド

日常的な Revit 操作から高度な BIM 自動化まで、幅広い用途をカバーするコマンドライブラリです。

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

### Revit API を直接実行

組み込みコマンドだけでは対応できない操作も実行できます。

`execute_raw` を使えば、任意の C# コードを Revit API 上で直接実行できます。

- ファイル、標準入力、コマンドライン引数からスクリプトを実行できます。
- 組み込みコマンドでは提供されていない Revit API の機能も利用できます。
- raw 実行の有効・無効を実行時に切り替えられます。
- ブリッジ本体を変更することなく、自動化の範囲を拡張できます。

### 処理状況のリアルタイム通知

時間のかかる Revit の処理も、実行状況をリアルタイムで確認できます。

Revit CLI は Server-Sent Events（SSE）に対応しており、処理の進行状況をリアルタイムに通知します。

- リクエストの受付
- 処理の進行状況
- 処理の完了
- 実行時のエラー

処理状況をリアルタイムに把握できる、応答性の高い自動化ワークフローを構築できます。

### 複数の Revit インスタンスに対応

複数の Revit セッションを同時に利用できます。

- 異なるバージョンの Revit を同時に起動して利用できます。
- 各インスタンスにポートを自動で割り当てます。
- `revit-cli list` で起動中の Revit インスタンスを一覧表示できます。
- Revit のバージョンやプロセス ID を指定して接続できます。
- 各インスタンスを個別に登録・管理します。

### 単位の自動変換と一元管理

AI エージェントが Revit の内部単位を推測する必要はありません。

Revit CLI は、単位の扱いを統一するための仕組みを備えています。

- `--units` オプションで、コマンドごとに単位を指定できます。
- `--units project` を指定すると、プロジェクトの表示単位に合わせて処理します。
- 現在のプロジェクトで設定されている単位を取得できます。
- 単位を伴う入力値と出力値を自動変換します。
- 各レスポンスに、処理で使用した単位を含めます。

長さ、面積、体積、角度の単位に対応しています。

### より安全な自動化

次の機能により、自動化処理をより安全かつ確実に実行できます。

- **ドライランモード:** 対応する操作を実行前に確認できます。
- **ドキュメント検証:** `--expect-document` で、指定したドキュメントがアクティブであることを確認します。
- **リクエスト ID:** 再試行による処理の二重実行を防ぎます。
- **タイムアウト制御:** 処理のタイムアウトを設定できます。
- **構造化出力:** 機械で扱いやすい JSON 形式で結果を返します。
- **インスタンス指定:** 操作対象の Revit プロセスを明示的に選択できます。

### プラグインによる機能拡張

独自の Revit CLI コマンドを追加できます。

ブリッジには、サードパーティ製のコマンドハンドラを実装するための `IBridgeCommand` インターフェイスが用意されています。

NuGet ベースの抽象化 SDK を利用すれば、ブリッジのコア部分を変更せずにコマンドを拡張できます。

### インストールの自動化

アドインファイルを手作業でコピーする必要はありません。

```powershell
revit-cli.exe configure setup
```

インストーラーがインストール済みの Revit バージョンを検出し、対応するブリッジを自動的に配置します。

---

## アーキテクチャ

Revit CLI は、次の 2 つの主要コンポーネントで構成されています。

|コンポーネント|技術|責務|
|---|---|---|
|CLI クライアント|Go|コマンドの実行、HTTP 通信、SSE による進行状況の通知|
|Revit ブリッジ|C# / .NET|HTTP サーバーの提供、Revit API の実行|

### 動作の仕組み

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI         │   stream                 │     (Revit アドイン)         │
│ クライアント │ ───────────────────────► │                              │
│  (Go)        │   SSE イベントストリーム │  HTTP リクエストを受信し、   │
│              │◄───────────────────────  │  Revit メインスレッドで実行。│
│              │   event: accepted        │                              │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### マルチインスタンスアーキテクチャ

実行中の各 Revit インスタンスは、ブリッジ探索システムに自身を登録します。

```
┌──────────────┐     ┌──────────────┐     ┌──────────────┐
│ Revit 2020   │     │ Revit 2022   │     │ Revit 2022   │
│ :5021        │     │ :5041        │     │ :5042        │
│ PID 1234     │     │ PID 5678     │     │ PID 9012     │
└──────────────┘     └──────────────┘     └──────────────┘
       │                    │                     │
       └────────────────────┴─────────────────────┘
                            │
                   %LOCALAPPDATA%\revit-cli\instances\
                     ├── revit-2020-1234.json
                     ├── revit-2022-5678.json
                     └── revit-2022-9012.json
                            │
                   ┌────────┴────────┐
                   │  CLI Client     │
                   │  revit-cli list │
                   │  --revit 2022   │
                   │  --pid 5678     │
                   └─────────────────┘
```

各インスタンスは個別の HTTP エンドポイントを持ち、個別に検出して接続先として指定できます。

---

## クイックスタート

### 1. ダウンロード

最新リリースをダウンロードしてください。

[**Revit CLI をダウンロード**](https://github.com/iandelivery/RevitCLI/releases/latest)

ダウンロードしたアーカイブを任意のフォルダに展開します。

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

展開先のフォルダで PowerShell を開き、次のコマンドを実行します。

```powershell
.\revit-cli.exe configure setup
```

インストーラーがインストール済みの Revit バージョンを自動検出し、それぞれに対応するブリッジを配置します。

### 3. Revit を起動

Autodesk Revit を起動してください。

設定で有効になっていれば、ブリッジは AI モードで自動的に起動します。無効にする場合は、**Revit CLI Bridge** リボンタブにある **Setting** ボタンから設定画面を開いてください。

### 4. 接続を確認

```powershell
.\revit-cli.exe ping
```

接続可能な Revit インスタンスを一覧表示します。

```powershell
.\revit-cli.exe list
```

### 5. 最初のコマンドを実行

```powershell
.\revit-cli.exe commands
```

これで、コマンドラインから Revit を操作する準備は完了です。

## 使用例

Revit CLI を使って実現できる操作をいくつか紹介します。

### 起動中の Revit インスタンスを確認

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### モデル内の要素を検索

```
# すべての壁を取得
revit-cli.exe elements -c OST_Walls

# プロジェクトの単位設定を確認
revit-cli.exe get_units
```

### 建築要素の作成

```
# 壁を作成する
revit-cli.exe create_wall `
  --start-x 0 `
  --start-y 0 `
  --end-x 5000 `
  --end-y 0 `
  -l 3001
```

### MEP システムの自動化

```
# ケーブルトレイのセグメントを作成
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
# 配管セグメントを作成する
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

### ジオメトリとビューの操作

```
# セクションボックスを設定する
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# セクションボックスを無効にする
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 単位の指定

```
# 長さの単位にフィートを指定
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# アクティブなプロジェクトの単位設定を使用
revit-cli.exe --units project get_rooms
```

## AI エージェントとの連携

Revit CLI は、AI コーディングエージェントとの連携を想定して設計されています。

すべてのリリースに `SKILL.md` が同梱されています。このファイルを対応するエージェントに読み込ませることで、CLI を通じた Revit の操作方法を伝えられます。

### 対応しているエージェント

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

### エージェントへの Skill のインストール

Claude Code と CodeBuddy にインストールする場合:

```powershell
.\revit-cli.exe skill install --agent claude,codebuddy
```

Cursor にインストールする場合:

```powershell
.\revit-cli.exe skill install --agent cursor
```

検出されたすべてのエージェントにインストールする場合:

```powershell
.\revit-cli.exe skill install --all
```

このコマンドは `SKILL.md` とクライアントの実行ファイルを、エージェントの Skill ディレクトリにコピーします。対応エージェントでの手順は共通です。Revit CLI をアップグレードした場合は、同じコマンドを再実行するとインストール済みのファイルを更新できます。

### エージェント Skill の管理

```powershell
# 検出された各エージェントの Skill インストール状況を表示
.\revit-cli.exe skill show

# アップグレード後にインストール済みの Skill を更新
.\revit-cli.exe skill update

# 指定したエージェントから Skill を削除
.\revit-cli.exe skill uninstall --agent cursor

# すべてのインストール先から削除
.\revit-cli.exe skill uninstall --all
```

### AI エージェントでできること

連携すると、AI エージェントに次のような作業を依頼できます。

- 壁、ドア、窓などの建築要素の作成
- 既存の BIM モデルの確認と要素情報の取得
- MEP システムの作成・編集
- パラメータやモデル属性の分析
- Revit API を使ったカスタムスクリプトの生成
- 繰り返し発生するモデリング作業の自動化
- 組み込みコマンドで対応できない Revit API 機能の調査・活用

エージェントは、利用可能なコマンドの仕様や API リファレンスを参照し、目的に応じた Revit の操作方法を判断します。

**自然言語の指示を、実際の BIM 操作に。**

### 指示するだけで、Revit を操作

実現したいことを自然な言葉で伝えるだけ。AI エージェントが必要なコマンドや操作方法を判断し、Revit を操作します。

**建築設計**

`吹き抜けのリビングと大開口のガラス窓、浮遊階段、オープンキッチンを備えた、モダンな2階建て住宅を設計してください。建築要素を Revit 上に作成してください。`

**モデル検査**

`このモデルを分析し、壁・部屋・ドアの数量と主要なパラメータをまとめてください。`

**MEP 自動化**

`メイン廊下に沿って、高さ3メートルの位置にケーブルトレイのルートを作成してください。`

**ビュー管理**

`3Dの調整用ビューを作成し、MEP要素だけを表示して、適切なセクションボックスを設定してください。`

**モデル監査**

`部屋名が未設定の部屋、部屋番号が重複している部屋、面積がゼロの部屋を見つけてください。`

**カスタム API**

`基準オフセットが200 mmを超える壁をすべて抽出するC#スクリプトを作成し、実行してください。`

**マルチインスタンス**

`起動中のRevit 2022とRevit 2024で開いているプロジェクトについて、部屋の面積と壁の数を比較してください。`

---

## アンインストール方法

### 1. エージェントの Skill を削除

AI コーディングエージェントに `SKILL.md` をインストールしている場合は、先に削除してください。

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. Revit ブリッジを削除

すべての Revit インスタンスを終了してから、次のコマンドを実行してください。

```powershell
.\revit-cli.exe configure teardown
```

アンインストーラーはインストール済みの Revit バージョンを確認し、それぞれの `Addins` フォルダからブリッジのアドインファイルを削除します。以降、Revit を起動してもブリッジは読み込まれません。

### 3. クライアントデータの削除（任意）

上記の手順ではクライアント側のデータは削除されません。完全に削除する場合は、次のフォルダも削除してください。

|フォルダ|内容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|インスタンスレジストリ、スキーマキャッシュ、API キーファイル|
|`%LOCALAPPDATA%\RevitCliBridge\`|ブリッジのログと設定ウィンドウの状態|

### アンインストール状態の確認

```powershell
.\revit-cli.exe configure check
```

起動中のインスタンス、Revit バージョンごとのアドインのインストール状況、クライアントデータの保存先を確認できます。

---

## ソースコードからのビルド

Revit CLI は Go と C# で開発されています。

### 前提条件

|依存関係|バージョン|
|---|---|
|.NET SDK|6.0.x と 7.0.x|
|Go|1.26.11+（`client/go.mod` と CI で固定）|

### 一括ビルド

リポジトリをクローンします。

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

ビルドスクリプトを実行します。

```powershell
.\build.ps1
```

ビルドスクリプトでは、次の処理を実行します。

1. 対応する各 Revit バージョン向けにブリッジをビルド
2. Go 製 CLI クライアントをコンパイル
3. API ドキュメントを生成
4. リリース用パッケージと NuGet SDK の成果物を作成

ビルド成果物は `dist/` ディレクトリに出力されます。

### コンポーネントごとのビルド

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

詳しい情報については、以下のドキュメントを参照してください。

|リソース|説明|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|最新バイナリのダウンロード|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit アドインのソースとドキュメント|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI クライアントのソースとドキュメント|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|バージョン履歴と変更点|

---

## ライセンス

MIT ライセンス — 詳細は [LICENSE](LICENSE) を参照してください。
