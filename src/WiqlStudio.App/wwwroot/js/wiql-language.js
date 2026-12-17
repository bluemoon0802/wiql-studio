// WIQL 用の Monaco 言語定義（シンタックスハイライト）とテーマ。
// Monaco 本体は BlazorMonaco パッケージの静的アセットとしてアプリに同梱され、
// CDN には依存しない（オフラインでも使える）。
// このスクリプトは editor.main.js の後、Blazor の起動前に読み込まれる前提。
// 登録に失敗した場合は __wiqlLanguageRegistered を立てず、
// QueryEditor 側が通常のテキスト入力へフォールバックする。
(function () {
    "use strict";

    // フィールド補完候補（Azure DevOps から取得したもの）。
    // 取得前・取得失敗時は空のままで、キーワード／マクロの補完だけが効く。
    var completionFields = [];

    window.wiqlEditor = {
        // Monaco 本体と言語定義の両方が使える状態かどうか。
        // どちらか欠けていればエディタを出さず、テキスト入力のままにする。
        isAvailable: function () {
            return window.__wiqlLanguageRegistered === true
                && typeof monaco !== "undefined"
                && !!monaco.editor
                && !!monaco.languages;
        },
        // Blazor 側が _apis/wit/fields の結果を渡す。
        // [{ referenceName, name, type, isQueryable, readOnly }, ...]
        setFields: function (fields) {
            completionFields = Array.isArray(fields) ? fields : [];
        }
    };

    var keywords = [
        "SELECT", "FROM", "WHERE", "ORDER BY", "ASC", "DESC", "ASOF",
        "AND", "OR", "NOT", "IN", "UNDER", "EVER", "CONTAINS", "WORDS",
        "GROUP", "MODE", "RECURSIVE", "MAYCONTAIN", "DOESNOTCONTAIN",
        "RETURNMATCHINGCHILDREN", "MUSTCONTAIN", "WorkItems", "WorkItemLinks"
    ];

    var macros = [
        { label: "@Me", detail: "自分に割り当てられた作業項目" },
        { label: "@Today", detail: "今日（@Today - 7 のように日数演算も可）" },
        { label: "@project", detail: "現在のプロジェクト" },
        { label: "@CurrentIteration", detail: "現在のイテレーション（チーム設定が必要）" }
    ];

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

            monaco.languages.registerCompletionItemProvider("wiql", {
                triggerCharacters: ["[", "@", "."],
                provideCompletionItems: function (model, position) {
                    var line = model.getLineContent(position.lineNumber);
                    var before = line.substring(0, position.column - 1);
                    var after = line.substring(position.column - 1);
                    var range = function (startColumn) {
                        return new monaco.Range(
                            position.lineNumber, startColumn,
                            position.lineNumber, position.column);
                    };

                    // 文字列リテラルの中では補完しない（クォート数が奇数）
                    var quotes = (before.match(/'/g) || []).length;
                    if (quotes % 2 === 1) {
                        return { suggestions: [] };
                    }

                    // [ の中: フィールド参照名を補完する。
                    // [Source].[System.Id] の 2 つ目の [ でも同じ。
                    var bracket = before.match(/\[([^\]]*)$/);
                    if (bracket) {
                        var start = position.column - bracket[1].length;
                        // 自動で閉じられた ] が直後にある場合は重ねない
                        var suffix = after.charAt(0) === "]" ? "" : "]";
                        return {
                            suggestions: completionFields.map(function (field) {
                                return {
                                    label: "[" + field.referenceName + "]",
                                    kind: monaco.languages.CompletionItemKind.Field,
                                    detail: field.name + (field.type ? " (" + field.type + ")" : ""),
                                    documentation: field.isQueryable === false
                                        ? "このフィールドはクエリ条件に使えません"
                                        : undefined,
                                    filterText: field.referenceName + " " + field.name,
                                    insertText: field.referenceName + suffix,
                                    range: range(start)
                                };
                            })
                        };
                    }

                    // @ の後: マクロを補完する
                    var macro = before.match(/@([A-Za-z]*)$/);
                    if (macro) {
                        var macroStart = position.column - macro[0].length;
                        return {
                            suggestions: macros.map(function (m) {
                                return {
                                    label: m.label,
                                    kind: monaco.languages.CompletionItemKind.Variable,
                                    detail: m.detail,
                                    insertText: m.label,
                                    range: range(macroStart)
                                };
                            })
                        };
                    }

                    // それ以外: キーワード・マクロ・フィールド参照を出す。
                    // 入力中の単語が無ければ（空白の直後など）候補を出さない。
                    var word = before.match(/[A-Za-z_][A-Za-z0-9_]*$/);
                    if (!word) {
                        return { suggestions: [] };
                    }
                    var wordStart = position.column - word[0].length;
                    var suggestions = keywords.map(function (keyword) {
                        return {
                            label: keyword,
                            kind: monaco.languages.CompletionItemKind.Keyword,
                            insertText: keyword,
                            range: range(wordStart)
                        };
                    });
                    macros.forEach(function (m) {
                        suggestions.push({
                            label: m.label,
                            kind: monaco.languages.CompletionItemKind.Variable,
                            detail: m.detail,
                            insertText: m.label,
                            range: range(wordStart)
                        });
                    });
                    completionFields.forEach(function (field) {
                        suggestions.push({
                            label: "[" + field.referenceName + "]",
                            kind: monaco.languages.CompletionItemKind.Field,
                            detail: field.name + (field.type ? " (" + field.type + ")" : ""),
                            filterText: field.referenceName + " " + field.name,
                            insertText: "[" + field.referenceName + "]",
                            range: range(wordStart)
                        });
                    });
                    return { suggestions: suggestions };
                }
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
