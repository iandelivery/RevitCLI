# Revit CLI Bridge

<p align="center"> <a href="README.md">English</a> | <a href="README.zh-CN.md">简体中文</a> | <a href="README.zh-TW.md">繁體中文</a> | <a href="README.ja.md">日本語</a> </p>

<p align="center"> <strong>Autodesk Revit を AI エージェントと自動化の世界へ。</strong> </p>

<p align="center">ターミナル、スクリプト、または AI コーディングエージェントから Revit を操作し、BIM ワークフローを自動化して Revit API を実行できます。Revit 2019、2020、2021、2022、2023、2024 に対応しています。</p>

<p align="center"> <a href="#features">機能</a> • <a href="#architecture">アーキテクチャ</a> • <a href="#quick-start">クイックスタート</a> • <a href="#examples">使用例</a> • <a href="#ai-agent-integration">AI エージェント連携</a> • <a href="#uninstall">アンインストール</a> • <a href="#documentation">ドキュメント</a> </p>

---

## Revit CLI とは

**Revit CLI は、コマンドラインインターフェースと HTTP サービスを通じて Autodesk Revit API を利用可能にする自動化ブリッジです。**

外部アプリケーション、自動化スクリプト、AI エージェントを、実行中の Revit セッションに直接接続します。

Revit の画面を手動で操作する代わりに、プログラムから次の操作を実行できます。

- BIM 要素の作成と変更
- モデルデータの検索と要素プロパティの確認
- 建築および設備（MEP）システムの構築
- ドキュメント、ビュー、パラメータの管理
- Revit API を直接呼び出すカスタム C# コードの実行
- AI エージェントによる複雑なワークフローの自動化

Revit CLI は **Go と C#** で構築されており、軽量なコマンドラインクライアントと Revit ネイティブアドインを組み合わせています。

**Revit モデルをプログラムから操作可能に。AI エージェントを BIM オペレーターに。**

<a id="features"></a>

## 機能

### AI ネイティブな BIM 自動化

同梱の Open Skill 互換 `SKILL.md` を使用して、Revit を最新の AI コーディングエージェントに接続できます。

対応する連携先：

- Claude Code
- Cursor
- OpenAI Codex
- Trae
- Trae CN
- CodeBuddy
- WorkBuddy
- Kimi

AI エージェントは利用可能なコマンドを検出し、Revit API を理解したうえで、自然言語による指示に従ってモデルを操作できます。

### 112 種類の組み込みコマンド

日常的な Revit 操作から高度な BIM 自動化までをカバーするコマンドライブラリを備えています。

|カテゴリ|機能|
|---|---|
|要素|要素の検索、確認、作成、変更|
|建築|壁、ドア、窓、部屋など|
|設備（MEP）|ダクト、配管、ケーブルトレイ、継手、接続|
|パラメータ|要素パラメータの読み取りと変更|
|ビュー|ビューの書き出し、表示設定の管理|
|ドキュメント|アクティブなドキュメントの確認と管理|
|ジオメトリ|バウンディングボックス、断面ボックス、空間演算|
|API|Revit API に対するカスタム C# コードの実行|

### Revit API への直接アクセス

定義済みコマンドだけに制限されません。

`execute_raw` を使用すると、Revit API に対するカスタム C# コードを直接実行できます。

- ファイル、標準入力、またはコマンドライン引数からスクリプトを実行
- 組み込みコマンドでカバーされていない Revit API 機能へのアクセス
- 実行時に raw コード実行を有効化または無効化
- ブリッジ本体を変更せずに自動化機能を拡張

### リアルタイムストリーミング

時間のかかる Revit 操作も、ブラックボックスにはなりません。

Revit CLI は Server-Sent Events（SSE）に対応し、実行状況をリアルタイムで通知します。

- リクエスト受付
- 処理の進捗
- 処理完了
- 実行エラー

処理の進行状況をリアルタイムで監視できる、応答性の高い自動化ワークフローを構築できます。

### マルチインスタンス対応

複数の Revit セッションを同時に操作できます。

- 異なる Revit バージョンの並行実行に対応
- インスタンスごとにポートを自動割り当て
- `revit-cli list` で実行中のインスタンスを検出
- 対象の Revit バージョンまたはプロセス ID を指定
- インスタンスごとに独立した登録情報を管理

### インテリジェントな単位仕様

AI エージェントに Revit の内部単位を推測させる必要はありません。

Revit CLI は一貫した単位仕様を提供します。

- 呼び出しごとに `--units` で単位を指定
- `--units project` でプロジェクトの表示単位を使用
- アクティブなプロジェクトの単位設定を取得
- 寸法入力と出力を自動変換
- すべてのレスポンスに適用された単位を明示

対応する単位の種類は、長さ、面積、体積、角度です。

### より安全な自動化

組み込み機能により、自動化操作の予測可能性を高めます。

- **ドライランモード（Dry-run）：**対応する操作を実行前にプレビュー
- **ドキュメント検証：**`--expect-document` で意図したドキュメントがアクティブか確認
- **リクエスト ID：**リクエスト再試行時の二重実行を防止
- **タイムアウト制御：**実行時間の上限を設定
- **構造化出力：**機械可読な JSON 結果
- **インスタンス指定：**対象の Revit プロセスを明示的に選択

### 無人運用エージェント

Revit の前に誰もいない状態でも、AI エージェントを安全に継続実行できます。Revit CLI はホストの状態を通知し、ダイアログを処理し、必要な場合は人の承認を求め、次に行うべき操作を明確に示します。

- **ホスト状態をリアルタイムに確認：**`GET /api/host`、キー付きの `GET /api/health` レスポンス、および各 SSE ハートビートには、`ui_state`（`idle`、`running`、`waiting_for_user`、`unresponsive`）、アクティブなタスク、キューの深さ、現在のダイアログ、UI スレッドが最後に応答してからの経過時間が含まれます。経過時間が `hang_threshold_seconds` を超えると、ホストは `unresponsive` と表示されます。これは状態を示すものであり、タスクを停止するものではありません。現在のダイアログのスクリーンショットは `/api/host/dialog.png` から取得できます。
- **ダイアログを自動処理：**ダイアログは、拒否リスト、ユーザールール（revit-cli データディレクトリ内の `dialog_rules.json`）、リクエストで指定された `dialog_answers`、そして `dialog_wait_seconds` 経過後の人による判断、の順に処理されます。ユーザーは `revit-cli decide` または `revit-cli task answer <id> --button <b>` で回答できます。時間内に回答がなければ、Revit 標準の処理に委ねられます。
- **重要な操作は人が承認：**一致するルールがないダイアログ、破壊的な操作、結果が不明なケース、レビューが必要な変更は、TTL と選択可能な項目を持つ保留中の判断として記録されます。許可を `once`（1 回のみ）または `task`（タスク全体）に付与することもできます。単回使用トークンは `REVIT_CLI_DECISION_TOKEN` で渡し、コマンドライン引数には含めません。`revit-cli wait --human` で最初の保留中の判断を待ち、`revit-cli decide <id> <choice>` で回答します。拒否も有効な選択肢です。
- **タスク結果を確実に記録：**各タスクは `outcome`（`applied`、`rolled_back`、`not_started`、`unknown`）を報告します。状態遷移は、報告される前に追記専用の操作台帳へ記録されます。ホスト再起動時に未完了のタスクは `lost` と表示されます。長時間タスクの後ろで待機しているキュー内のタスクは、`POST /api/task/{id}/skip` で終了できます。スキップが適切な解決策であれば、`revit-cli next` がその操作を提示します。書き込み操作のレシートには、作成・削除・変更された要素が記録されます。
- **次に行う操作を一つに集約：**`revit-cli next` はブリッジの状態を `next_action {do, run}` に変換し、そのアクションに対応する状態で終了します。終了コード 2、3、4 の動的コマンドも `next_action:` の行を出力します。終了コード：`0` 成功、`1` 使用方法の誤り、`2` 接続不能または認証拒否、`3` タイムアウトしたが処理は継続中、`4` 失敗・ロールバック済み・結果不明、または人の対応が必要なため書き込みを拒否、`5` 人の対応待ち（`next`、`wait`、`decide`、`task answer`、`run resume`）、`6` 未開始（新しいリクエスト ID で再送）、`7` ホストが応答しない。
- **Agent の実行を再開：**`--run <id>` を指定すると、各ステップの送信時とブリッジからの応答時に記録が追加されます。ジャーナルは revit-cli データディレクトリに保存されるため、ステップの途中でクライアントが終了してもリクエスト ID が残ります。`revit-cli run resume <id>` は読み取り専用で次のステップを示し、`revit-cli run continue <id>` は `expected_document` を指定してそのステップを実行します。`--fingerprint <key>` は key、コマンド、パラメータからリクエスト ID を生成するため、再試行時に既存のリクエストを再生し、二重実行を防ぎます。

### 拡張可能なプラグインシステム

独自の Revit CLI コマンドを作成できます。

ブリッジには、サードパーティ製コマンドハンドラーを実装するための `IBridgeCommand` インターフェースが用意されています。

NuGet ベースの抽象化 SDK により、コアブリッジを変更せずにコマンドライブラリを拡張できます。

### 自動インストール

アドインファイルを手動でコピーすることなく、すぐに利用を開始できます。

```powershell
revit-cli.exe configure setup
```

インストーラーが利用可能な Revit バージョンを検出し、対応するブリッジコンポーネントを自動的に配置します。

---

<a id="architecture"></a>

## アーキテクチャ

Revit CLI は、次の 2 つの主要コンポーネントで構成されています。

|コンポーネント|技術|役割|
|---|---|---|
|CLI クライアント|Go|コマンド実行、HTTP 通信、SSE ストリーミング|
|Revit Bridge|C# / .NET|HTTP サーバーおよび Revit API の実行|

### 動作の仕組み

```
┌──────────────┐                          ┌──────────────────────────────┐
│              │   POST /api/execute      │                              │
│              │   Accept: text/event-    │     RevitCliBridge           │
│  CLI Client  │   stream                 │     (Revit アドイン)         │
│  (Go)        │ ───────────────────────► │                              │
│              │   SSE イベントストリーム │  HTTP リクエストを受信し、   │
│              │◄───────────────────────  │  Revit メインスレッドで実行、│
│              │   event: accepted        │  進捗をストリーミング配信。  │
│              │   event: progress        │                              │
│              │   event: completed       │                              │
└──────────────┘                          └──────────────────────────────┘
```

### マルチインスタンスアーキテクチャ

実行中の各 Revit インスタンスは、ブリッジの検出システムに登録されます。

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

各インスタンスは独自の HTTP エンドポイントを持ち、それぞれ個別に検出して接続先として指定できます。

---

<a id="quick-start"></a>

## クイックスタート

### 1. ダウンロード

最新リリースをダウンロードします。

[**Revit CLI をダウンロード**](https://github.com/iandelivery/RevitCLI/releases/latest)

リリースアーカイブを任意の場所に展開します。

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

### 2. Revit Bridge をインストール

展開したディレクトリで PowerShell を開きます。

```powershell
.\revit-cli.exe configure setup
```

インストーラーがインストール済みの Revit バージョンを自動検出し、適切なブリッジを配置します。

### 3. Revit を起動

Autodesk Revit を起動します。

設定で AI Mode が有効になっている場合、Revit CLI Bridge アドインは自動的に AI Mode で起動します。

### 4. 接続を確認

```powershell
.\revit-cli.exe ping
```

利用可能な Revit インスタンスを一覧表示します。

```powershell
.\revit-cli.exe list
```

### 5. 最初のコマンドを実行

```powershell
.\revit-cli.exe commands
```

これで、コマンドラインから Revit 環境にアクセスできるようになりました。

<a id="examples"></a>

## 使用例

Revit CLI で実行できる操作の例を紹介します。

### 実行中の Revit インスタンスを検出

```
revit-cli.exe list
revit-cli.exe ping
revit-cli.exe --revit 2022 ping
```

### モデル要素を検索

```
# すべての壁を検索
revit-cli.exe get_elements --category OST_Walls

# プロジェクトの単位を確認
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
  --level_id 3001
```

### 設備（MEP）システムを自動化

```
# ケーブルトレイの区間を作成
revit-cli.exe create_cable_tray `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  --level_id 3001
```

```
# 配管の区間を作成
revit-cli.exe create_pipe `
  --start-x 0 `
  --start-y 0 `
  --start-z 3000 `
  --end-x 5000 `
  --end-y 0 `
  --end-z 3000 `
  --level_id 3001 `
  --system-type-id 12345
```

### ジオメトリとビューを操作

```
# 断面ボックスを設定
revit-cli.exe set_section_box `
  --min-x 0 --min-y 0 --min-z 0 `
  --max-x 10000 --max-y 8000 --max-z 4000

# 断面ボックスを無効化
revit-cli.exe toggle_section_box `
  --view-id 12345 `
  --enable false
```

### 単位を指定

```
# 長さの単位にフィートを使用
revit-cli.exe --units length=ft get_element_boxes --element-ids 12345

# アクティブなプロジェクトの単位設定に従う
revit-cli.exe --units project get_rooms
```

<a id="ai-agent-integration"></a>

## AI エージェント連携

Revit CLI は AI コーディングエージェントとの連携を前提に設計されています。

各リリースには `SKILL.md` が含まれており、対応エージェントに CLI 経由で Revit を操作する方法を提供します。

### 対応エージェント

|エージェント|連携状況|
|---|---|
|Claude Code|対応|
|Cursor|対応|
|OpenAI Codex|対応|
|Trae|対応|
|Trae CN|対応|
|CodeBuddy|対応|
|WorkBuddy|対応|
|Kimi|対応|

### エージェント Skill をインストール

1 つ以上のエージェントにインストールします（ID はカンマ区切り）。

```powershell
.\revit-cli.exe skill install --agent claude,cursor,codebuddy
```

検出されたすべてのエージェントにインストールします。

```powershell
.\revit-cli.exe skill install --all
```

ユーザープロファイルではなく、現在のリポジトリにインストールします。

```powershell
.\revit-cli.exe skill install --agent claude --project
```

このコマンドは、まずクライアントバイナリを `%LOCALAPPDATA%\revit-cli\bin\` に配置し、各エージェントの Skill ディレクトリに `SKILL.md` をインストールします。ファイル内のパスは、そのバイナリを参照するように設定されます。Skill がインストール済みのエージェントに対して再実行しても変更はありません。Revit CLI のアップグレード後は `skill update` を実行し、インストール済みのすべてのコピーを更新してください。

### エージェント Skill を管理

```powershell
# 検出されたすべてのエージェントと Skill のインストール状態を表示
.\revit-cli.exe skill show

# アップグレード後にインストール済みのコピーを更新
.\revit-cli.exe skill update

# 指定したエージェントから Skill を削除
.\revit-cli.exe skill uninstall --agent cursor

# すべてのインストール先から Skill を削除
.\revit-cli.exe skill uninstall --all
```

### AI エージェントでできること

接続後、AI エージェントに次のような作業を依頼できます。

- 壁、ドア、窓、その他の建築要素を作成
- 既存の BIM モデルを検査し、要素情報を取得
- 設備（MEP）システムを構築・変更
- パラメータとモデルプロパティを分析
- カスタム Revit API スクリプトを生成
- 繰り返し行うモデリング作業を自動化
- 組み込みコマンドで不足する場合に、利用可能な Revit API 機能を調査

エージェントは、利用可能なコマンドスキーマと API リファレンスを使用して、Revit との連携方法を判断します。

**自然言語から、実際の BIM 操作へ。**

### できることを試す

実現したいことを説明するだけで、AI エージェントが Revit の操作方法を判断します。

**建築設計**

`2 階建てのモダンなヴィラを設計してください。吹き抜けのリビング、床から天井までのガラス、浮遊階段、オープンプランのキッチンを備え、建築要素を Revit に直接作成してください。`

**モデル検査**

`このモデルを分析し、すべての壁、部屋、ドアと、それぞれの主要パラメータを要約してください。`

**設備自動化**

`メイン廊下に沿って、高さ 3 メートルのケーブルトレイ経路を作成してください。`

**ビュー管理**

`3D 調整ビューを作成し、設備要素を分離表示して、適切な断面ボックスを設定してください。`

**モデル監査**

`名前が未設定の部屋、番号が重複している部屋、面積がゼロの部屋を探してください。`

**カスタム API**

`ベースオフセットが 200 mm を超えるすべての壁を検索する C# スクリプトを作成して実行してください。`

**マルチインスタンス**

`現在実行中の Revit 2022 と 2024 のプロジェクトについて、部屋の面積と壁の数を比較してください。`

<a id="uninstall"></a>

## アンインストール

### 1. エージェント Skill を削除

`SKILL.md` を AI コーディングエージェントにインストールしている場合は、削除します。

```powershell
.\revit-cli.exe skill uninstall --all
```

### 2. ブリッジアドインを削除

実行中の Revit をすべて終了してから、次を実行します。

```powershell
.\revit-cli.exe configure teardown
```

アンインストーラーは検出されたすべての Revit バージョンをスキャンし、それぞれの `Addins` フォルダーからブリッジアドインのファイルを削除します。次回起動時から、ブリッジのコードは Revit に読み込まれません。

### 3. クライアントデータを削除（任意）

上記の teardown ではクライアント側の状態は削除されません。削除する場合は、次のフォルダーを削除してください。

|フォルダー|内容|
|---|---|
|`%LOCALAPPDATA%\revit-cli\`|インスタンス登録情報、スキーマキャッシュ、API キーファイル|
|`%LOCALAPPDATA%\RevitCliBridge\`|ブリッジログおよび設定ウィンドウの状態|

### 残存データを確認

```powershell
.\revit-cli.exe configure check
```

実行中のインスタンス、各 Revit バージョンにインストールされたアドイン、クライアントデータのパスを報告します。

---

## ソースからビルド

Revit CLI は Go と C# を使用してビルドします。

### 前提条件

|依存関係|バージョン|
|---|---|
|.NET SDK|6.0.x および 7.0.x|
|Go|1.26.11+|

### すべてのコンポーネントをビルド

リポジトリをクローンします。

```powershell
git clone https://github.com/iandelivery/RevitCLI.git
cd RevitCLI
```

統合ビルドスクリプトを実行します。

```powershell
.\build.ps1
```

ビルドスクリプトは次の処理を行います。

1. Revit 2019～2024 向けの Revit Bridge をビルドします（`-RevitVersions` で対象バージョンを絞り込めます）。
2. Go CLI クライアントをコンパイルします。
3. リリース用配布パッケージと NuGet SDK 成果物をパッケージ化します。

ビルド成果物は `dist/` ディレクトリに出力されます。

### コンポーネントごとにビルド

```powershell
# ブリッジをビルド
cd bridge
.\build.ps1

# CLI クライアントをビルド
cd ..\client
.\build.ps1
```

---

<a id="documentation"></a>

## ドキュメント

詳しい情報については、プロジェクトドキュメントを参照してください。

|リソース|説明|
|---|---|
|[Releases](https://github.com/iandelivery/RevitCLI/releases)|最新バイナリのダウンロード|
|[Bridge](https://github.com/iandelivery/RevitCLI/tree/main/bridge)|Revit アドインのソースコードとドキュメント|
|[Client](https://github.com/iandelivery/RevitCLI/tree/main/client)|Go CLI クライアントのソースコードとドキュメント|
|[Changelog](https://github.com/iandelivery/RevitCLI/blob/main/CHANGELOG.md)|バージョン履歴と変更内容|

---

## ライセンス

MIT — 詳細は [LICENSE](LICENSE) を参照してください。
