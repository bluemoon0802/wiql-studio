# リリース手順

GitHub Releases で Windows / Mac 向け成果物を配布するための方針と手順です（Issue #17）。
自動更新は当面対象外で、必要になったら別 Issue にします。

## バージョン付けの方針

- [セマンティック バージョニング](https://semver.org/lang/ja/) `X.Y.Z` を使う。
  試作段階（1.0 未満）は、機能追加で `Y`、不具合修正で `Z` を上げる。
- リリースは Git タグ `vX.Y.Z`（例: `v0.2.0`）で表す。タグは `main` に
  取り込まれたコミットにだけ打つ（ワークフローでも検査する）。
- アプリの表示バージョン（`ApplicationDisplayVersion`）はタグから自動で決まるため、
  リリースのたびに csproj を書き換える必要はない。ただし `main` の csproj の値は
  「次に出す予定のバージョン」に合わせておくと、手動実行（ビルド確認）時の
  成果物名と食い違わない。
- ビルド番号（`ApplicationVersion`）はワークフローの実行番号
  （`github.run_number`、単調増加）を使う。Mac の `CFBundleVersion` が
  前回より小さくならないようにするため。

## 成果物

| ファイル | 中身 |
| --- | --- |
| `wiql-studio-X.Y.Z-windows-x64.zip` | Windows x64、ランタイム同梱（self-contained）の unpackaged exe 一式。展開して `WiqlStudio.App.exe` を起動 |
| `wiql-studio-X.Y.Z-macos-arm64.zip` | Mac（Apple Silicon）用 `.app` |
| `wiql-studio-X.Y.Z-macos-x64.zip` | Mac（Intel）用 `.app` |
| `SHA256SUMS.txt` | 上記 zip の SHA-256 |

- Windows はランタイム同梱のためサイズは大きくなるが、利用者側に
  .NET / Windows App SDK ランタイムの事前インストールを要求しない。
  代替案（フレームワーク依存で小さくする）は、起動できない環境の切り分けが
  増えるため採らない。
- **コード署名・公証はまだ行っていない**（Windows: Issue #15、Mac: Issue #16。
  証明書・Apple Developer Program の費用判断が前提）。そのため
  Windows では SmartScreen、Mac では Gatekeeper の警告が出る。
  README の「ダウンロードと起動」に利用者向けの回避手順を書いてある。
  署名を始める場合は、証明書・鍵を GitHub Secrets に置き、ワークフローに
  署名ステップを追加する（リポジトリには絶対に置かない）。

## リリース前チェックリスト

タグを打つ前に確認する。

- [ ] `main` の CI（Core テスト、Windows / Mac Catalyst ビルド）が通っている
- [ ] `EntraApp.DefaultClientId` の状態を確認した
  - 設定済み: Entra サインインがそのまま使える（README「配布用のアプリ登録」）
  - 空のまま: 利用者が詳細設定でクライアント ID を入力する必要がある。
    ワークフローは警告（`::warning::`）を出すが失敗はしない。
    空のまま出す場合は Release ノートにその旨を書く
- [ ] 署名・公証の状態（#15 / #16）が README の記載と合っている
- [ ] README の使い方・対応 OS・既知の制約が現状と合っている
  （`docs/design.md`「現時点の制約」「試作で確認すること」の未確認項目を含む）
- [ ] `THIRD-PARTY-NOTICES.md` が同梱ライブラリ（Monaco 等）と合っている
- [ ] バージョン番号（`X.Y.Z`）を決め、csproj の `ApplicationDisplayVersion` と揃えた

## リリース手順

1. 上のチェックリストを確認する。
2. `main` の対象コミットにタグを打って push する。

   ```sh
   git switch main && git pull
   git tag v0.2.0
   git push origin v0.2.0
   ```

3. GitHub Actions の **Release** ワークフローが、Core テスト →
   Windows / Mac（arm64 / x64）の publish → 成果物と `SHA256SUMS.txt` を添付した
   **下書き（draft）Release** の作成まで行う。
4. 下書き Release から成果物をダウンロードし、Windows / Mac の実機で
   起動・サインイン・WIQL 実行を確認する。
5. 問題なければ Release ノートを整えて **Publish** する。
   問題があれば下書きとタグを削除し、修正後に新しいバージョンで出し直す
   （公開済みタグの付け替えはしない）。

下書きを経由するのは、署名なし成果物の起動確認（SmartScreen / Gatekeeper の
回避手順が README どおりかを含む）を公開前に済ませるため。
自動で公開したい場合は、ワークフローの `gh release create` から `--draft` を外す。

タグを打たずに成果物ビルドだけ確認したい場合は、Actions 画面から
**Release** ワークフローを手動実行（`workflow_dispatch`）する。
Release は作られず、成果物は Actions の artifact として残る。

## 既知の未確認事項

- Mac の Release publish が GitHub の macOS ランナーで通るかは未確認。
  CI では Xcode バージョンの都合で Debug ビルドに留めている
  （`.github/workflows/ci.yml` のコメント参照）。初回タグで失敗した場合は、
  ワークロードが要求する Xcode を入れた手元の Mac で publish し、
  成果物を下書き Release へ手動で添付する運用に切り替えるか、
  ランナー側の Xcode 対応を待つかを判断する。
- Windows の self-contained publish 成果物が、.NET 未導入の PC で
  起動できるかは実機未確認。
- 署名なし `.app` をダウンロードした際の Gatekeeper の挙動
  （右クリック→開くで起動できるか、隔離属性の除去が必要か）は実機未確認。

## ワークフローファイル（未配置）

`.github/workflows/release.yml` は、GitHub 連携（Muse の GitHub App）からは
push できないため、この PR には含まれていない。リポジトリ管理者が
GitHub の画面（**Add file → Create new file**）か手元の git で、
次の内容を `.github/workflows/release.yml` としてコミットすること。
配置後はこの節を削除し、ワークフローファイル自体を正とする。

```yaml
name: Release

# vX.Y.Z 形式のタグを push すると、Windows / Mac の成果物をビルドして
# GitHub Releases に添付する。手順とチェックリストは docs/releasing.md。
# workflow_dispatch は成果物ビルドの確認用（Release は作らない）。
on:
  push:
    tags:
      - "v*.*.*"
  workflow_dispatch:

permissions:
  contents: read

concurrency:
  group: release-${{ github.ref }}
  cancel-in-progress: false

jobs:
  test:
    name: Core (build & test)
    runs-on: ubuntu-latest
    outputs:
      version: ${{ steps.version.outputs.version }}
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
        with:
          fetch-depth: 0
      - name: Resolve and validate version
        id: version
        shell: bash
        run: |
          if [ "${{ github.ref_type }}" = "tag" ]; then
            version="${GITHUB_REF_NAME#v}"
            if ! [[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
              echo "::error::Tag must be vX.Y.Z (got: $GITHUB_REF_NAME)"
              exit 1
            fi
            # main に取り込まれていないコミットからのリリースを防ぐ
            git fetch origin main
            if ! git merge-base --is-ancestor "$GITHUB_SHA" origin/main; then
              echo "::error::Tagged commit is not on main"
              exit 1
            fi
          else
            # 手動実行はビルド確認用。csproj の ApplicationDisplayVersion を使う
            version="$(grep -o '<ApplicationDisplayVersion>[^<]*' src/WiqlStudio.App/WiqlStudio.App.csproj | sed 's/<ApplicationDisplayVersion>//')"
          fi
          echo "version=$version" >> "$GITHUB_OUTPUT"
          echo "Version: $version"
      - name: Warn if EntraApp.DefaultClientId is empty
        shell: bash
        run: |
          if grep -q 'DefaultClientId = ""' src/WiqlStudio.App/Services/EntraApp.cs; then
            echo "::warning::EntraApp.DefaultClientId is empty. Entra sign-in will require users to enter a client ID in settings. See docs/releasing.md checklist."
          fi
      - uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0
        with:
          global-json-file: global.json
      - run: dotnet test tests/WiqlStudio.Core.Tests -c Release

  windows:
    name: App (Windows)
    runs-on: windows-latest
    needs: test
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
      - uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0
        with:
          global-json-file: global.json
      - run: dotnet workload install maui
      # WindowsPackageType=None（csproj 設定）の unpackaged exe を、
      # ランタイム同梱（self-contained）で publish する。
      # コード署名は #15 で判断するまで行わない（SmartScreen の警告が出る）。
      - name: Publish
        shell: pwsh
        run: |
          dotnet publish src/WiqlStudio.App -f net10.0-windows10.0.19041.0 -c Release `
            -r win-x64 --self-contained true -p:WindowsAppSDKSelfContained=true `
            -p:ApplicationDisplayVersion=${{ needs.test.outputs.version }} `
            -p:ApplicationVersion=${{ github.run_number }} `
            -o publish/windows
      - name: Zip
        shell: pwsh
        run: |
          Compress-Archive -Path publish/windows/* `
            -DestinationPath "wiql-studio-${{ needs.test.outputs.version }}-windows-x64.zip"
      - uses: actions/upload-artifact@v4
        with:
          name: windows-x64
          path: wiql-studio-*-windows-x64.zip
          if-no-files-found: error

  mac:
    name: App (Mac Catalyst ${{ matrix.rid }})
    # MAUI ワークロードが要求する Xcode に合わせ、CI と同じく最新の macOS ランナーを使う
    runs-on: macos-26
    needs: test
    strategy:
      fail-fast: false
      matrix:
        rid: [maccatalyst-arm64, maccatalyst-x64]
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
      - uses: maxim-lobanov/setup-xcode@ed7a3b1fda3918c0306d1b724322adc0b8cc0a90 # v1.7.0
        with:
          xcode-version: latest-stable
      - uses: actions/setup-dotnet@0f4a354dd5547a28c70b7853dbd95d5b67886e73 # v6.1.0
        with:
          global-json-file: global.json
      - run: dotnet workload install maui
      # 署名・公証は #16 で判断するまで行わない（Gatekeeper の警告が出る）。
      # CI では Xcode バージョンの都合で Debug ビルドに留めているため、
      # Release publish がランナーで通るかは初回タグで要確認（docs/releasing.md）。
      - name: Publish
        shell: bash
        run: |
          dotnet publish src/WiqlStudio.App -f net10.0-maccatalyst -c Release \
            -r ${{ matrix.rid }} \
            -p:ApplicationDisplayVersion=${{ needs.test.outputs.version }} \
            -p:ApplicationVersion=${{ github.run_number }} \
            -p:ValidateXcodeVersion=false \
            -o publish/mac
      - name: Zip .app
        shell: bash
        run: |
          app="$(find publish/mac -maxdepth 2 -name '*.app' -print -quit)"
          if [ -z "$app" ]; then
            echo "::error::.app bundle not found under publish/mac"
            find publish/mac -maxdepth 3
            exit 1
          fi
          arch="${{ matrix.rid }}"; arch="${arch#maccatalyst-}"
          # ditto は .app のメタデータ・シンボリックリンクを保ったまま zip 化する
          ditto -c -k --keepParent "$app" \
            "wiql-studio-${{ needs.test.outputs.version }}-macos-$arch.zip"
      - uses: actions/upload-artifact@v4
        with:
          name: macos-${{ matrix.rid }}
          path: wiql-studio-*-macos-*.zip
          if-no-files-found: error

  release:
    name: GitHub Release
    runs-on: ubuntu-latest
    needs: [test, windows, mac]
    if: github.ref_type == 'tag'
    permissions:
      contents: write
    steps:
      - uses: actions/download-artifact@v4
        with:
          path: artifacts
          merge-multiple: true
      - name: Checksums
        shell: bash
        run: |
          cd artifacts
          sha256sum wiql-studio-*.zip > SHA256SUMS.txt
          cat SHA256SUMS.txt
      # 下書き（draft）で作る。成果物をダウンロードして起動確認してから
      # GitHub の画面で Publish する。自動公開に変える場合は --draft を外す。
      - name: Create draft release
        shell: bash
        env:
          GH_TOKEN: ${{ github.token }}
        run: |
          gh release create "$GITHUB_REF_NAME" \
            --repo "$GITHUB_REPOSITORY" \
            --title "WIQL Studio $GITHUB_REF_NAME" \
            --generate-notes \
            --draft \
            artifacts/wiql-studio-*.zip artifacts/SHA256SUMS.txt
```
