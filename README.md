# WIQL Studio

Azure Boards の「クエリ」画面と同じことを、デスクトップアプリで行うツールです。
WIQL を書いて実行すると、Boards のクエリ画面と同じ列・同じ並びで作業項目を一覧表示します。

- **Windows / Mac** で動作（.NET MAUI + Blazor Hybrid）
- **ユーザー本人の Microsoft Entra アカウント** でサインイン（PAT 不要）
- 見える範囲は Boards の画面と同じ（`@Me` / `@Today` / `@project` などのマクロもそのまま使えます）

> 現在は試作段階です。サインインして WIQL を実行し、結果を表で表示するところまで実装しています。

## 使い方

### 1. Entra にアプリを登録する（組織ごとに 1 回）

組織の Entra 管理者（またはアプリ登録の権限がある人）が行います。

1. Entra 管理センター → **アプリの登録** → **新規登録**
   - サポートされているアカウントの種類: **この組織ディレクトリのみ**
2. **認証** → **プラットフォームを追加** → **モバイル アプリケーションとデスクトップ アプリケーション**
   - リダイレクト URI に `http://localhost` を追加
   - 「パブリック クライアント フローを許可する」は **いいえ** のままで構いません
3. **API のアクセス許可** → **アクセス許可の追加** → **Azure DevOps** → 委任されたアクセス許可 `user_impersonation`
   - テナントの設定によっては **管理者の同意** が必要です
4. 概要ページの **アプリケーション (クライアント) ID** と **ディレクトリ (テナント) ID** を控える

### 2. アプリの設定画面で入力する

| 項目 | 例 |
| --- | --- |
| 組織 URL | `https://dev.azure.com/your-org` |
| プロジェクト | `your-project` |
| チーム（任意） | `your-team`（`@CurrentIteration` を使う場合は必須） |
| テナント ID | 手順 1 で控えた値 |
| クライアント ID | 手順 1 で控えた値 |

入力した値はその PC にのみ保存され、リポジトリやサーバーには送られません。

### 3. クエリを書いて実行する

「サインインを試す」でブラウザが開き、Entra にサインインします。
クエリ画面で WIQL を入力し、**Ctrl+Enter（Mac は ⌘+Enter）** で実行します。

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

設計は [docs/design.md](docs/design.md)、開発の進め方は [CONTRIBUTING.md](CONTRIBUTING.md) を参照してください。
