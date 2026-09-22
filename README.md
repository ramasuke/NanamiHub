# NanamiHub

[NanamiEngine](https://github.com/ramasuke/NanamiEngine) のプロジェクトとエンジンのバージョンを管理するランチャー (C# WPF / .NET 9)。
Unity Hub のように、プロジェクトの作成・一覧・エディタの起動と、エンジンのインストールを行う。

## ビルド

```
dotnet build NanamiHub.sln -c Release
NanamiHub/bin/Release/net9.0-windows/NanamiHub.exe
```

NanamiEngine のビルドには Visual Studio 2022 (C++ によるデスクトップ開発) が必要。MSBuild は vswhere で自動検出する。

## できること

| 画面 | 内容 |
|---|---|
| プロジェクト | 一覧 / 既存を追加 / 新規作成 / 開く / ビルドして開く / エンジンを変更 |
| インストール | エンジンのフォルダ・zip をインストール / エンジンのリポジトリを「ソース」として登録 |
| 設定 | MSBuild.exe のパス (空欄なら vswhere で検出) / エディタの構成 (Debug・Release) |

- **開く**: プロジェクトの `x64\<構成>\*.exe` を `-project <フォルダ>` 付きで起動する。exe が無ければ先に `.sln` をビルドする。
- **新規作成**: エンジンの `Template/` をコピーし、`__PROJECT__` などを置き換える。`EnginePath.props` にエンジンの場所、
  `ProjectConfig/ProjectInfo.json` にバージョンを書く。
- ソースとして登録したエンジンを使うプロジェクトは、エンジンの lib が無ければ先に `NanamiEngineLib.vcxproj` をビルドする。
- NanamiEngine のリポジトリ自体も「既存を追加」でプロジェクトとして開ける。

## エンジンのパッケージ

NanamiEngine のリポジトリで作る:

```
python -m tools.engine_dist build --version 0.1.0 --zip
```

`dist/NanamiEngine-0.1.0/` と `.zip` ができるので、「インストール」から入れる。

## 保存場所

| 内容 | 場所 |
|---|---|
| 設定・プロジェクト一覧 | `%APPDATA%\NanamiHub\settings.json` |
| インストールしたエンジン | `%LOCALAPPDATA%\NanamiHub\Engines\<version>\` |
