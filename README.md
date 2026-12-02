# DeckUtil

Slay the Spire 2 用の Mod です。ラン中のデッキ画面では、ドロップダウンでソート項目を選び、隣の矢印ボタンで昇順と降順を切り替えられます。カードタイプ順やコスト順では、件数付きの見出しと横線の下に、グループごとのカードが新しい行から並びます。

ソート欄の隣にある検索窓は、表示中のカード名を部分一致で検索します。日本語では読み仮名にも対応し、「冒涜」は `ぼうとく` や `ボウトク` でも検索できます。

## ビルド

.NET 9 SDK と、Steam 版 Slay the Spire 2 のインストールが必要です。ゲームに同梱される `sts2.dll`、`GodotSharp.dll`、`0Harmony.dll` を参照して、Windows・macOS・Linux 共通の DLL をビルドします。

```sh
dotnet build -c Release
```

Steam の標準ライブラリを自動で探します。別のライブラリを使う場合は、Steam の「インストール済みファイル」→「参照」で開くゲームフォルダーを指定します。

```sh
dotnet build -c Release "-p:Sts2GameDir=/path/to/Slay the Spire 2"
```

`sts2.dll` のあるフォルダーを直接指定する場合は `Sts2DataDir` を使います。ビルド出力の `bin/Release/net9.0/` にある `DeckUtil.dll` と `DeckUtil.json` がインストールに必要なファイルです。

## インストールと確認

ゲームを終了してから次のコマンドを実行すると、ビルドした DLL とマニフェストがゲームの `mods/DeckUtil/` にコピーされます。通常のビルドではゲームフォルダーへのコピーは発生しません。

```sh
dotnet build -c Release -t:InstallMod
```

| OS | ゲームフォルダーから見た `mods` の場所 |
| --- | --- |
| Windows / Linux（Steam Deck 含む） | `mods` |
| macOS | `SlayTheSpire2.app/Contents/MacOS/mods` |

コピー先を直接指定する場合は `Sts2ModsDir` を使います。値には `DeckUtil` サブフォルダーを付けず、親の `mods` フォルダーを指定します。Steam の標準ライブラリ以外を使う場合は、ビルド時と同じ `Sts2GameDir` または `Sts2DataDir` も渡してください。

ゲームを起動して Mod の読み込みを有効にし、Mod 一覧に `DeckUtil` が表示されることと、ゲームログに `[DeckUtil] Initialized.` が記録されることを確認します。

[Mega Crit の Mod 対応案内](https://megacrit.com/news/2026-6-19-neowsletter-issue-23/)

## 配布用 ZIP

```sh
dotnet build -c Release -t:PackMod
```

`bin/Release/net9.0/DeckUtil.zip` に `DeckUtil.dll`、`DeckUtil.json`、`LICENSE` が入ります。Release ビルドはデバッグ情報の生成を無効にし、DLL にビルド環境の PDB パスが記録されるのを防ぎます。

## 日本語の読み仮名を更新

読み仮名は DLL に内蔵されています。ゲームのカード名に変更があった場合は、SudachiPy と SudachiDict-core を使って手元のゲームから辞書を再生成できます。誤読の補正は生成スクリプトの `READING_OVERRIDES` に追加します。

```sh
python3 -m pip install SudachiPy==0.7.0 SudachiDict-core==20261015
python3 build/generate_japanese_readings.py "/path/to/Slay the Spire 2.pck"
```

## ライセンス

DeckUtil は Boost Software License 1.0（`BSL-1.0`）で公開します。[LICENSE](LICENSE)
