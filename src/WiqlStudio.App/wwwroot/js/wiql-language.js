// WIQL 用の Monaco 言語定義（シンタックスハイライト）とテーマ。
// Monaco 本体は BlazorMonaco パッケージの静的アセットとしてアプリに同梱され、
// CDN には依存しない（オフラインでも使える）。
// このスクリプトは editor.main.js の後、Blazor の起動前に読み込まれる前提。
// 登録に失敗した場合は __wiqlLanguageRegistered を立てず、
// QueryEditor 側が通常のテキスト入力へフォールバックする。
(function () {
    "use strict";

    window.wiqlEditor = {
        // Monaco 本体と言語定義の両方が使える状態かどうか。
        // どちらか欠けていればエディタを出さず、テキスト入力のままにする。
        isAvailable: function () {
            return window.__wiqlLanguageRegistered === true
                && typeof monaco !== "undefined"
                && !!monaco.editor
                && !!monaco.languages;
        }
    };

    try {
        if (typeof monaco === "undefined" || !monaco.languages) {
            return;
        }

        var alreadyRegistered = monaco.languages.getLanguages()
            .some(function (language) { return language.id === "wiql"; });
        if (!alreadyRegistered) {
            monaco.languages.register({ id: "wiql", aliases: ["WIQL"] });

            monaco.languages.setMonarchTokensProvider("wiql", {
                ignoreCase: true,
                keywords: [
                    "select", "from", "where", "order", "by", "asc", "desc",
                    "asof", "and", "or", "not", "in", "under", "ever",
                    "contains", "words", "group", "mode",
                    // ツリー / リンククエリの MODE の値
                    "recursive", "maycontain", "doesnotcontain",
                    "returnmatchingchildren", "mustcontain"
                ],
                // FROM の対象。キーワードとは色を分ける
                types: ["workitems", "workitemlinks"],
                tokenizer: {
                    root: [
                        // フィールド参照 [System.Title] / [Source].[System.Id]
                        [/\[[^\]\r\n]+\]/, "field"],
                        // マクロ @Me / @Today / @project / @CurrentIteration など
                        [/@[A-Za-z][A-Za-z0-9_]*/, "macro"],
                        // 文字列リテラル（'' はエスケープされたシングルクォート）
                        [/'(?:[^']|'')*'/, "string"],
                        [/'[^']*$/, "string.invalid"],
                        // 数値
                        [/\d+(?:\.\d+)?/, "number"],
                        // 演算子
                        [/<>|<=|>=|=|<|>/, "operator"],
                        // キーワード / 型名 / その他の識別子
                        [/[A-Za-z_][A-Za-z0-9_]*/, {
                            cases: {
                                "@keywords": "keyword",
                                "@types": "type",
                                "@default": "identifier"
                            }
                        }],
                        [/[(),]/, "delimiter"],
                        [/\s+/, "white"]
                    ]
                }
            });

            monaco.languages.setLanguageConfiguration("wiql", {
                brackets: [["[", "]"], ["(", ")"]],
                autoClosingPairs: [
                    { open: "[", close: "]" },
                    { open: "(", close: ")" },
                    { open: "'", close: "'", notIn: ["string"] }
                ],
                surroundingPairs: [
                    { open: "[", close: "]" },
                    { open: "(", close: ")" },
                    { open: "'", close: "'" }
                ]
            });

            monaco.editor.defineTheme("wiql-light", {
                base: "vs",
                inherit: true,
                rules: [
                    { token: "keyword", foreground: "1F4E79", fontStyle: "bold" },
                    { token: "type", foreground: "267F99", fontStyle: "bold" },
                    { token: "field", foreground: "0B7285" },
                    { token: "macro", foreground: "7B2D8B" },
                    { token: "string", foreground: "A31515" },
                    { token: "string.invalid", foreground: "A31515", fontStyle: "underline" },
                    { token: "number", foreground: "098658" },
                    { token: "operator", foreground: "333333" }
                ],
                colors: {
                    "editor.foreground": "#1F2328"
                }
            });
        }

        window.__wiqlLanguageRegistered = true;
    } catch (e) {
        // 登録失敗時はフラグを立てない。QueryEditor がテキスト入力へ切り替える。
        window.__wiqlLanguageRegistered = false;
        if (window.console && console.warn) {
            console.warn("WIQL 言語定義の登録に失敗しました。テキスト入力で続行します。", e);
        }
    }
})();
