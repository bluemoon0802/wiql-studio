# 設計メモ

## 目的

Azure Boards のクエリ画面と同等のことを、自作のデスクトップ画面で行う。
利用者は各自のアカウントでサインインし、WIQL を書いて実行し、結果を取得する。

## 前提・方針

| 項目 | 決定 |
| --- | --- |
| 配布形態 | ダウンロードして Windows / Mac で実行するデスクトップアプリ |
| UI | .NET MAUI + Blazor Hybrid（画面は Razor/HTML、ホストは MAUI） |
| 認証 | ユーザー本人の Microsoft Entra 認証（MSAL.NET、認可コード + PKCE） |
| 秘密情報 | リポジトリに置かない。組織固有の値は設定画面で入力し、端末にのみ保存 |
| 開発フロー | GitHub フロー（`main` 直接コミット禁止） |

### 選定理由

- **MAUI + Blazor Hybrid**: WIQL エディタや結果グリッドを Web の部品で作りやすい。
  認証は MSAL.NET が MAUI を公式サポート。デスクトップアプリなので CORS の制約を受けない。
- **Flutter を採らなかった理由**: デスクトップ向けの公式 MSAL がなく、サインイン・トークン更新を自前で実装する必要がある。
- **Blazor WebAssembly を採らなかった理由**: Web アプリになり「ダウンロードして使うツール」にならない。

## 構成

```
src/
  WiqlStudio.Core/     … UI に依存しないロジック（net10.0、どの OS でもテスト可能）
    WiqlClient           WIQL 実行 → workitemsbatch で値取得 → 表形式に整形
    IAccessTokenProvider 認証の抽象化（Core は MSAL を知らない）
  WiqlStudio.App/      … MAUI + Blazor Hybrid
    Services/MsalTokenProvider  MSAL によるサインインとトークン取得
    Services/SettingsStore      接続設定の保存（MAUI Preferences）
    Components/Pages/Query      WIQL 入力と結果表示
    Components/Pages/Settings   接続設定とサインイン確認
tests/
  WiqlStudio.Core.Tests/  … HTTP をモックした単体テスト
```

## 認証

- `PublicClientApplication`（クライアントシークレットなし）
- 権限: `499b84ac-1321-427f-aa17-267ca6975798/.default`（Azure DevOps リソース）
- リダイレクト: システムブラウザ + `http://localhost`（Windows / Mac 共通）
- まず `AcquireTokenSilent`、失敗したら `AcquireTokenInteractive`
- トークンの有効期限は約 1 時間。MSAL が更新を行う

### 現時点の制約

- トークンキャッシュはメモリのみ。アプリを再起動すると再サインインが必要
  → 次の段階で `Microsoft.Identity.Client.Extensions.Msal` を使い、
  Windows は DPAPI、Mac は Keychain に永続化する
- Windows の WAM（OS 標準のサインイン）は未使用。MAUI では MSAL のブローカーパッケージが使えないため、システムブラウザで統一

## データ取得の流れ

1. `POST {org}/{project}[/{team}]/_apis/wit/wiql?$top=20000&api-version=7.1`
   - 戻り値: クエリ種別（flat / tree / oneHop）、列定義、ID 一覧（ツリーは親子リンク）
   - `@project` はプロジェクト、`@CurrentIteration` はチームを URL に含めることで解決される
2. `POST {org}/_apis/wit/workitemsbatch?api-version=7.1`
   - 200 件ずつ、列定義のフィールドだけを取得（`errorPolicy: omit`）
3. クエリの並び順を維持して行を組み立てる。ユーザー項目は `displayName` を表示

### API の上限

| 項目 | 上限 |
| --- | --- |
| WIQL の結果件数 | 20,000 |
| workitemsbatch の 1 回あたり | 200 件 |

## 試作で確認すること

- [ ] Mac Catalyst で MSAL のシステムブラウザ + localhost が動作する（サンドボックスの network.server 権限を含む）
- [ ] Windows で同上
- [ ] 条件付きアクセス（デバイス準拠・MFA）がある環境でサインインできる
- [ ] 保存済みクエリと同じ WIQL で、Boards の画面と同じ結果になる（flat / tree）

## 今後の候補

- トークンキャッシュの永続化
- 保存済みクエリの一覧・読み込み（`_apis/wit/queries`）
- WIQL エディタの強化（Monaco、フィールド名の補完 `_apis/wit/fields`）
- CSV / Excel への書き出し
- 配布: Windows のコード署名、Mac の署名と公証、GitHub Releases での配布
