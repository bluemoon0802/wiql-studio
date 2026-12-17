# 設計メモ

## 目的

Azure Boards のクエリ画面と同等のことを、自作のデスクトップ画面で行う。
利用者は各自のアカウントでサインインし、WIQL を書いて実行し、結果を取得する。

## 前提・方針

| 項目 | 決定 |
| --- | --- |
| 配布形態 | ダウンロードして Windows / Mac で実行するデスクトップアプリ |
| UI | .NET MAUI + Blazor Hybrid（画面は Razor/HTML、ホストは MAUI） |
| 認証 | ユーザー本人の Microsoft Entra 認証（MSAL.NET、認可コード + PKCE）または組織スコープの PAT |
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
    IAdoAuthenticator    認証の抽象化（Authorization ヘッダーを返す。Core は MSAL を知らない）
    AdoOrganizationClient 組織のテナント判定（X-VSS-ResourceTenant）と接続テスト
    QueryResultExporter   結果の CSV / Excel (.xlsx) 書き出し
    SavedQueryClient      保存済みクエリの一覧・個別取得（_apis/wit/queries）
  WiqlStudio.App/      … MAUI + Blazor Hybrid
    Services/AuthService        認証方式（Entra / PAT）の切り替え
    Services/MsalTokenProvider  MSAL によるサインインとトークン取得
    Services/PatStore           PAT の保存（MAUI SecureStorage、組織ごと）
    Services/EntraApp           組み込みのクライアント ID（マルチテナント）
    Services/SettingsStore      接続設定の保存（MAUI Preferences）
    Components/Pages/Query      WIQL 入力と結果表示
    Components/Pages/Settings   接続設定とサインイン確認
tests/
  WiqlStudio.Core.Tests/  … HTTP をモックした単体テスト
```

## 認証

設定で次のどちらかを選ぶ。

| 方式 | Authorization ヘッダー | 使う場面 |
| --- | --- | --- |
| Microsoft Entra | `Bearer {アクセストークン}` | 組織が Entra に接続されている（推奨） |
| PAT | `Basic base64(":" + PAT)` | 組織が Entra に接続されていない、または Entra サインインが使えない |

### 組織の判定

`GET {org}/_apis/connectionData` を認証なしで呼ぶと、応答の `X-VSS-ResourceTenant` ヘッダーに組織のテナント ID が入る。

- GUID: Entra に接続済み。このテナントを Authority に使う（ゲストとして他テナントの組織を使う場合に、ホームテナントのトークンが発行されて拒否されるのを防ぐ）
- すべて 0: Entra に接続していない組織（Microsoft アカウントで運用）。Entra OAuth のアプリは Microsoft アカウントでの Azure DevOps REST API 利用をサポートしていないため、PAT を使う
- ヘッダーなし: 判定できない。Authority は `organizations` にする

### Microsoft Entra

- `PublicClientApplication`（クライアントシークレットなし）
- クライアント ID は開発者がマルチテナントで 1 回登録し、アプリに組み込む（`EntraApp.DefaultClientId`）。
  利用者の組織では初回サインイン時の同意だけで使える。設定で独自のクライアント ID・テナント ID に上書きできる
- 権限: `499b84ac-1321-427f-aa17-267ca6975798/.default`（Azure DevOps リソース）
- リダイレクト: システムブラウザ + `http://localhost`（Windows / Mac 共通）
- まず `AcquireTokenSilent`、失敗したら `AcquireTokenInteractive`
- トークンキャッシュは `Microsoft.Identity.Client.Extensions.Msal` で端末に永続化する
  （Windows: DPAPI で暗号化したファイル、Mac: キーチェーン）。アプリを再起動しても
  再サインイン不要にするため。永続化に失敗した場合はメモリのみのキャッシュで続行し、
  サインイン自体は壊さない（設定画面に保存できていない旨を表示する）
- トークンの有効期限は約 1 時間。MSAL が更新を行う
- 同意が得られない（AADSTS65001 / 90094 / 90095）ときは、管理者の同意 URL
  `https://login.microsoftonline.com/{tenant}/adminconsent?client_id={clientId}` を表示する

### PAT

- 組織スコープの PAT（Work Items: Read）を使う。グローバル PAT は Azure DevOps で廃止される
- MAUI `SecureStorage`（Windows: DPAPI、Mac: キーチェーン）に、組織 URL ごとに保存する。設定ファイル（Preferences）には書かない
- 401 / 203 が返ったら、期限切れ・失効・組織やスコープの誤りとして作り直しを案内する

### 現時点の制約

- Entra のトークンキャッシュ永続化は実装済みだが、Windows / Mac 実機で
  再起動後に再サインイン不要であることの確認は未実施（Mac はサンドボックス下で
  キーチェーンに書けるか、`keychain-access-groups` の権限が要るかも含めて確認する）
- Windows の WAM（OS 標準のサインイン）は未使用。MAUI では MSAL のブローカーパッケージが使えないため、システムブラウザで統一
- `EntraApp.DefaultClientId` は未設定。配布前に開発者がマルチテナントのアプリを登録して設定する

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
- [ ] Windows / Mac で、サインイン後にアプリを再起動しても再サインイン不要
  （トークンキャッシュ永続化。設定画面で「保存される」表示になっていること）
- [ ] Mac Catalyst で SecureStorage（キーチェーン）に PAT を保存できる（`keychain-access-groups` の権限が必要か）
- [ ] Windows（パッケージなしの exe）で SecureStorage に PAT を保存できる
- [ ] Entra に接続していない組織で `X-VSS-ResourceTenant` がすべて 0 になる
- [ ] マルチテナントのアプリで、別テナントの組織にサインインできる（同意画面・管理者の同意）
- [ ] 条件付きアクセス（デバイス準拠・MFA）がある環境でサインインできる
- [ ] 保存済みクエリと同じ WIQL で、Boards の画面と同じ結果になる（flat / tree）

## 結果の書き出し

- CSV: UTF-8 BOM 付き（Excel で文字化けしない）。カンマ・引用符・改行を含む値は引用符で囲み、
  数式として解釈される先頭文字（`=` など）はシングルクォートを付けて文字列化する
- Excel (.xlsx): 外部ライブラリに依存せず OpenXML を直接生成する。セルはすべて文字列で、
  画面表示と同じ内容にする（数値・日時への型変換は表示が変わるおそれがあるため行わない）
- ツリー/リンククエリでは先頭に「階層」列（深さ 0 始まり）を足す。
  値に字下げ空白を混ぜるより、集計・再利用しやすいため
- 保存先は OS の保存ダイアログ（CommunityToolkit.Maui の FileSaver）で選ぶ。
  Mac はサンドボックスのため `com.apple.security.files.user-selected.read-write` を付ける

## 保存済みクエリ

- `GET {org}/{project}/_apis/wit/queries?$depth=2&$expand=all&api-version=7.1` で
  個人（My Queries）／共有（Shared Queries）のルートとフォルダ階層を取得する。
  保存済みクエリはプロジェクト単位なので、URL にチームは含めない
- `$depth` は 1〜2 しか指定できないため、それより深いフォルダ
  （`hasChildren` なのに `children` が空）はフォルダ単位で取得し直して補う
- 選択時は `GET .../_apis/wit/queries/{id}?$expand=all` で取り直し、WIQL をエディタへ読み込む。
  列・並び順は WIQL の `SELECT` / `ORDER BY` に含まれるため、実行結果にそのまま反映される
- 認証は `IAdoAuthenticator` 経由で、Entra / PAT の両方で使える

## WIQL エディタ

- Monaco Editor を BlazorMonaco（NuGet）経由で組み込む。アセットはパッケージの
  静的ファイルとしてアプリに同梱され、CDN には依存しない（オフラインで使える）。
  代わりにアプリのサイズは Monaco のアセット分（約 16 MB）増える。
  リポジトリ自体にアセットは置かない
- WIQL の言語定義（Monarch）は `wwwroot/js/wiql-language.js` で登録する。
  キーワード、フィールド参照 `[System.Title]`、マクロ `@Me`、文字列、数値を色分けする
- 実行は Ctrl+Enter（Mac は ⌘+Enter。Monaco の `KeyMod.CtrlCmd` が OS ごとに切り替わる）
- フォールバック: まず通常のテキスト入力で表示し、Monaco と言語定義の両方が
  使えると確認できてから切り替える。読み込み失敗・初期化タイムアウト（8 秒）の
  場合はテキスト入力のまま（または戻して）クエリを書けるようにする
- ライセンス表記は [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md)
  （Monaco Editor / BlazorMonaco とも MIT）
- 補完: `GET {org}/{project}/_apis/wit/fields?api-version=7.1` でフィールド一覧
  （参照名・表示名・型）を取得し、Monaco の補完候補として提示する。
  `[` の中ではフィールド参照名、`@` の後ではマクロ
  （`@Me` / `@Today` / `@project` / `@CurrentIteration`）、
  それ以外ではキーワード・マクロ・フィールド参照を出す。
  文字列リテラルの中では補完しない
- フィールド一覧のキャッシュ: 組織＋プロジェクトをキーにメモリ内へ保持し
  30 分間再利用する（ディスクへは保存しない）。「フィールド補完を更新」ボタンで
  強制的に取り直せる。取得に失敗してもクエリ入力・実行は妨げず、
  キーワード／マクロの補完だけが効く
- 認証は `IAdoAuthenticator` 経由で、Entra / PAT の両方で使える

## 今後の候補
- 配布: GitHub Releases での配布手順は [releasing.md](releasing.md) に整備済み
  （タグ `vX.Y.Z` で Windows / Mac 成果物をビルドし下書き Release を作る
  ワークフロー。ファイル配置は管理者のブラウザ経由コミット待ち）。
  Windows のコード署名、Mac の署名と公証は未実施で、証明書・費用の判断待ち
