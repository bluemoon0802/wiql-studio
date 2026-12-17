# 開発の進め方（GitHub フロー）

このリポジトリは **GitHub フロー** で開発します。`main` への直接コミット・直接 push は禁止です。

## 流れ

1. `main` から作業ブランチを切る
   ```sh
   git switch main && git pull
   git switch -c feature/short-description
   ```
2. 小さな単位でコミットし、ブランチを push する
3. `main` 宛ての Pull Request を作る（テンプレートのチェック項目を埋める）
4. CI（Core のテスト、Windows / Mac Catalyst のビルド）が通ることを確認する
5. レビュー後、**Squash and merge** で `main` に取り込み、ブランチを削除する

`main` は常にビルドが通り、配布できる状態に保ちます。

## ブランチ名

| 種類 | 例 |
| --- | --- |
| 機能追加 | `feature/csv-export` |
| 不具合修正 | `fix/tree-indent` |
| ドキュメント | `docs/app-registration` |
| 雑務（依存更新など） | `chore/bump-msal` |

## コミットしてはいけないもの

このリポジトリは公開されています。次のものは **絶対にコミットしない** でください。

- 組織 URL・プロジェクト名・テナント ID・組織固有のクライアント ID など組織固有の値
  （アプリの設定画面で入力し、各 PC にのみ保存する設計です）
  - 例外: 配布用に開発者が登録したマルチテナント アプリのクライアント ID
    （`EntraApp.DefaultClientId`）は、シークレットを伴わない公開情報のため
    コミットしてよい（README「配布用のアプリ登録」参照）
- アクセストークン、PAT、証明書、署名用の鍵

## main の保護（リポジトリ管理者向け）

Settings → Rules → Rulesets で `main` に次のルールを設定します。

- Require a pull request before merging
- Require status checks to pass（`Core (build & test)`、`App (Windows)`、`App (Mac Catalyst)`）
- Block force pushes
- Restrict deletions

## リリース

バージョン付けの方針、リリース前チェックリスト、手順は
[docs/releasing.md](docs/releasing.md) を参照してください。
