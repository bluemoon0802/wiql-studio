# WIQL Studio

Azure Boards の「クエリ」画面と同じことを、デスクトップアプリで行うツールです。
WIQL を書いて実行すると、Boards のクエリ画面と同じ列・同じ並びで作業項目を一覧表示します。

- **Windows / Mac** で動作（.NET MAUI + Blazor Hybrid）
- 認証は次の 2 つから選べます
  - **Microsoft Entra でサインイン**（推奨）: ブラウザでふだんのアカウントにサインイン。PAT 不要
  - **個人用アクセス トークン（PAT）**: Microsoft Entra に接続していない組織や、Entra サインインが使えない場合に
- 見える範囲は Boards の画面と同じ（`@Me` / `@Today` / `@project` などのマクロもそのまま使えます）

> 現在は試作段階です。サインインして WIQL を実行し、結果を表で表示するところまで実装しています。

## ダウンロードと起動

[GitHub Releases](https://github.com/bluemoon0802/wiql-studio/releases) から
OS に合った zip をダウンロードします。

- **Windows**: `wiql-studio-X.Y.Z-windows-x64.zip` を展開し、中の `.exe` ファイルを起動
  （.NET の事前インストールは不要）
- **Mac**: Apple Silicon は `wiql-studio-X.Y.Z-macos-arm64.zip`、
  Intel は `wiql-studio-X.Y.Z-macos-x64.zip` を展開し、`.app` をアプリケーションフォルダへ移して起動

現在はコード署名・公証を行っていないため、初回起動時に警告が出ます。

- Windows（SmartScreen）: 「詳細情報」→「実行」
- Mac（Gatekeeper）: アプリを右クリック（Control + クリック）→「開く」→「開く」。
  それでも開けない場合は、ターミナルで
  `xattr -dr com.apple.quarantine /Applications/<アプリ名>.app` を実行してから起動

ダウンロードしたファイルの完全性は、Release に添付された `SHA256SUMS.txt` と
照合できます。自動更新はないため、新しいバージョンは Releases から
ダウンロードし直してください。

## 使い方

### 1. 接続先を入力する

設定画面で次の値を入力します。

| 項目 | 例 |
| --- | --- |
| 組織 URL | `https://dev.azure.com/your-org` |
| プロジェクト | `your-project` |
| チーム（任意） | `your-team`（`@CurrentIteration` を使う場合は必須） |

入力した値はその PC にのみ保存され、リポジトリやサーバーには送られません。

### 2. 認証方式を選ぶ

「組織に合った方式を調べる」を押すと、組織が Microsoft Entra に接続されているかを判定し、使える方式を選びます。

#### Microsoft Entra でサインイン

組織が Microsoft Entra に接続されている場合に使えます。
「接続テスト」でブラウザが開くので、ふだん Azure DevOps に使っているアカウントでサインインします。

- 利用する組織側でのアプリの登録は不要です。初回だけ同意画面が表示されます
- 組織の設定によっては **管理者の同意** が必要です。その場合はアプリに表示される URL を管理者に送り、同意してもらってください
- サインイン状態はこの端末に保存されるため、次回起動時は再サインイン不要です（保存できない環境では設定画面にその旨が表示されます）
- テナント ID は組織 URL から自動で判定します。組織で独自にアプリを登録した場合は、詳細設定でテナント ID とクライアント ID を入力します

#### 個人用アクセス トークン（PAT）

Microsoft Entra に接続していない組織（Microsoft アカウントで運用している組織）では、こちらを使います。

1. Azure DevOps の **User settings** → **Personal access tokens** → **New Token**
2. **Organization** は **この組織だけ** を選ぶ
   - All accessible organizations（グローバル PAT）は廃止されるため使えません
3. **Scopes** は **Custom defined** → **Work Items: Read** だけにチェック
4. **Expiration** はできるだけ短くする
5. 作成された PAT を設定画面に貼り付けて保存し、「接続テスト」で確認する

PAT は OS の安全な保存領域（Windows: DPAPI、Mac: キーチェーン）に、組織ごとに保存します。
期限が切れたら作り直して入力し直してください。

### 3. クエリを書いて実行する

クエリ画面で WIQL を入力し、**Ctrl+Enter（Mac は ⌘+Enter）** で実行します。
入力欄は Monaco Editor で、キーワード・フィールド参照 `[System.Title]`・
マクロ `@Me` などが色分け表示されます（エディタのアセットはアプリに同梱されており、
オフラインでも使えます）。`[` や `@` を入力すると、プロジェクトのフィールド名や
マクロ（`@Me` / `@Today` / `@project` / `@CurrentIteration`）が補完候補として
表示されます。フィールド一覧は 30 分間キャッシュされ、「フィールド補完を更新」
ボタンで取り直せます。

Boards に保存済みのクエリも使えます。「保存済みクエリを読み込む」を押すと
個人（My Queries）／共有（Shared Queries）のフォルダ階層が表示され、
クエリを選ぶとその WIQL が入力欄に読み込まれます。

結果は「CSV へ書き出す」「Excel へ書き出す」ボタンからファイルに保存できます。
画面と同じ列・並び順で、ツリー/リンククエリでは先頭に階層の深さの列が付きます。

## 配布用のアプリ登録（開発者向け・1 回だけ）

Entra サインインで使うクライアント ID は、開発者が 1 回だけ登録してアプリに組み込みます
（[EntraApp.cs](src/WiqlStudio.App/Services/EntraApp.cs) の `DefaultClientId`）。
空のままのビルドでは、利用者が詳細設定でクライアント ID を入力する必要があります。

1. 開発者の Entra テナントで **アプリの登録** → **新規登録**
   - サポートされているアカウントの種類: **任意の組織ディレクトリ内のアカウント（マルチテナント）**
2. **認証** → **プラットフォームを追加** → **モバイル アプリケーションとデスクトップ アプリケーション**
   - リダイレクト URI に `http://localhost` を追加
3. **API のアクセス許可** → **アクセス許可の追加** → **Azure DevOps** → 委任されたアクセス許可 `user_impersonation`
4. 概要ページの **アプリケーション (クライアント) ID** を `DefaultClientId` に設定する（シークレットは使わない）
5. （推奨）**発行元の確認**（Publisher verification）を行う
   - 多くの組織は「確認済み発行元のアプリのみユーザーが同意できる」設定のため、未確認だと管理者の同意が必要になります

組織で独自に登録する場合も手順は同じです。その場合、アカウントの種類は **この組織ディレクトリのみ** で構いません。

## 開発

必要なもの:

- .NET 10 SDK と MAUI ワークロード（`dotnet workload install maui`）
- Windows 版: Windows 10 以降
- Mac 版: macOS と Xcode

```sh
# Core のテスト（どの OS でも可）
dotnet test tests/WiqlStudio.Core.Tests

# Windows で起動
dotnet build src/WiqlStudio.App -t:Run -f net10.0-windows10.0.19041.0

# Mac で起動
dotnet build src/WiqlStudio.App -t:Run -f net10.0-maccatalyst
```

設計は [docs/design.md](docs/design.md)、開発の進め方は [CONTRIBUTING.md](CONTRIBUTING.md)、
リリース手順は [docs/releasing.md](docs/releasing.md) を参照してください。
