<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="../docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b><a href="https://github.com/ZGGSONG/STranslate">STranslate</a> で好きな声を選んで、原文や訳文を読み上げます。</b></p>
  <p><a href="../README.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.en.md">English</a> · <b>日本語</b> · <a href="README.ko.md">한국어</a> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="../LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="../docs/assets/ja/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/ja/discover-narrow.png" />
      <img src="../docs/assets/ja/discover.png" width="100%" alt="ライトとダークの両テーマで見る選択中の音声、検索結果、言語タグ、試聴の進み具合" />
    </picture>
  </a>
  <a href="../docs/assets/ja/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/ja/discover-narrow-dark.png" />
      <img src="../docs/assets/ja/discover-dark.png" width="100%" alt="ライトとダークの両テーマで見る選択中の音声、検索結果、言語タグ、試聴の進み具合" />
    </picture>
  </a>
  <p><a href="#インストール">インストール</a> · <a href="#使い方">使い方</a> · <a href="../docs/user-guide/README.ja.md">ユーザーガイド</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">リリース</a></p>
</div>

## 機能概要

<a href="../docs/assets/ja/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="../docs/assets/ja/voices.svg" alt="コミュニティの声" /></a>
<a href="../docs/assets/ja/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="../docs/assets/ja/voices-dark.svg" alt="コミュニティの声" /></a>

- **声を探す**　Fish Audio のコミュニティで名前を検索し、言語やボイスタグで絞り込めます。ページをめくりながら、ナレーションやキャラクターの声を試聴できます。同名の声は ID で指定し、お気に入りは端末の「いいね」に保存できます。
- **言語で音声を自動選択**　テキストの冒頭から言語を判定し、対応するプリセットのボイスで全文を読み上げます。一致するプリセットがない場合は既定の音声を使います。
- **ストリーミング再生**　全文を一度に送信し、届いた音声から再生します。長文でも全文の合成を待つ必要はありません。コンテキスト連携を有効にすると、同じ読み上げの前の部分を参照します。
- **合成の調整**　モデルを選び、速度、音量、レイテンシを調整できます。モデルによってはラウドネス正規化、表現力、多様性にも対応します。
- **表示言語**　STranslate の設定に従い、简体中文、繁體中文、English、日本語、한국어、Русский、Türkçe に対応します。

<br clear="both" />

> [!IMPORTANT]
> 新規サービスの既定は S3 Pro です。モデルの設定がない場合や無効な場合も、起動時に S3 Pro に戻ります。読み上げに料金が発生する場合があります。 [料金と制限](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## インストール

### プラグインマーケット（推奨）

Windows 版 STranslate の **設定 → プラグイン → マーケット** で **Fish Audio TTS** を検索し、インストールします。

### 手動インストール

[Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) から `STranslate.Plugin.Tts.FishAudio.spkg` をダウンロードし、**設定 → プラグイン → インストール** から読み込みます。


<a name="使い始める"></a>

## 使い方

<table>
  <thead>
    <tr><th width="33%">検索と絞り込み</th><th width="33%">サンプルの試聴</th><th width="33%">いいねと適用</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">名前を入力し、必要に応じて言語、男声・女声のタグ、並び順を選んで Enter キーを押します。</td>
      <td valign="top">アイコンで再生、四角いボタンで停止します。別のサンプルを再生すると前の音声は止まります。</td>
      <td valign="top">ハートで「いいね」に保存します。チェックを押すと適用され、上部のカードが更新されます。</td>
    </tr>
    <tr>
      <td><a href="../docs/assets/ja/voices.png#gh-light-mode-only"><img src="../docs/assets/ja/by-name.png" alt="検索と絞り込み" width="100%" /></a><a href="../docs/assets/ja/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/by-name-dark.png" alt="検索と絞り込み" width="100%" /></a></td>
      <td><a href="../docs/assets/ja/voices.png#gh-light-mode-only"><img src="../docs/assets/ja/sample.png" alt="サンプルの試聴 · Furina" width="100%" /></a><a href="../docs/assets/ja/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/sample-dark.png" alt="サンプルの試聴 · Furina" width="100%" /></a></td>
      <td><a href="../docs/assets/ja/voices.png#gh-light-mode-only"><img src="../docs/assets/ja/actions.png" alt="いいねと適用" width="100%" /></a><a href="../docs/assets/ja/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/actions-dark.png" alt="いいねと適用" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">言語別プリセット</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">「ボイス」欄の右上にある「既定の音声」を開き、「言語を追加」で言語ごとにボイスを設定します。<br><br><a href="../docs/assets/ja/language-presets.png#gh-light-mode-only"><img src="../docs/assets/ja/language-presets.png" alt="既定の音声、日本語の Furina、フランス語のランダムボイス、「言語を追加」が並ぶボイスメニュー。" width="100%" /></a><a href="../docs/assets/ja/language-presets-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/language-presets-dark.png" alt="既定の音声、日本語の Furina、フランス語のランダムボイス、「言語を追加」が並ぶボイスメニュー。" width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">ID で指定</th><th width="56%">生成パラメータ</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">音声 ID を貼り付けて Enter キーを押し、名前と作者を確認してチェックを押します。<br><br><a href="../docs/assets/ja/by-id.png#gh-light-mode-only"><img src="../docs/assets/ja/by-id.png" alt="ID で指定 · 神尾观铃" width="100%" /></a><a href="../docs/assets/ja/by-id-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/by-id-dark.png" alt="ID で指定 · 神尾观铃" width="100%" /></a></td>
      <td valign="top" rowspan="3">図は <code>s2.1-pro</code> の例です。表現力、多様性、レイテンシモードを調整し、必要に応じてテキスト正規化とコンテキスト連携を切り替えます。<br><br><a href="../docs/assets/ja/generation.png#gh-light-mode-only"><img src="../docs/assets/ja/generation.png" alt="生成パラメータ" width="100%" /></a><a href="../docs/assets/ja/generation-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/generation-dark.png" alt="生成パラメータ" width="100%" /></a></td>
    </tr>
    <tr><th>速度と音量</th></tr>
    <tr><td valign="top">スライダーをドラッグするか、選択して矢印キーで微調整します。0 dB で元の音量を維持します。<br><br><a href="../docs/assets/ja/pace.png#gh-light-mode-only"><img src="../docs/assets/ja/pace.png" alt="速度と音量" width="100%" /></a><a href="../docs/assets/ja/pace-dark.png#gh-dark-mode-only"><img src="../docs/assets/ja/pace-dark.png" alt="速度と音量" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>画像に登場するキャラクターの音声 ID</summary>

画面例には Fish Audio コミュニティの公開音声を選んで並べています。言語タグは各音声の登録情報に基づいています。下の ID を「ID で指定」に貼り付けて検索できます。利用前に公開状況と利用条件をご確認ください。

| 公開音声 | 音声 ID |
| --- | --- |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [Itoshi Rin](https://fish.audio/m/70f4bab034954cc186cab3a69fe3fd2a/) | `70f4bab034954cc186cab3a69fe3fd2a` |
| [Furina](https://fish.audio/m/3fd70bbcdb6342df8c0c4143b958944b/) | `3fd70bbcdb6342df8c0c4143b958944b` |
| [Jinx (Arcane)](https://fish.audio/m/57e78bcdc2c74b1a92ae73ebb9ef4e34/) | `57e78bcdc2c74b1a92ae73ebb9ef4e34` |
| [GOJO](https://fish.audio/m/1f77c768ee8b4606b5bd35fd041c63a6/) | `1f77c768ee8b4606b5bd35fd041c63a6` |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |

</details>

### 選んだ声で読み上げる

新しいサービスの設定を初めて開くと、ガイドが最初から表示されます。更新後は、追加された項目のうち未完了のものだけが表示されます。強調表示された項目をその場で編集でき、吹き出しの説明は折りたためます。

キーやボイスが未設定でも、各ステップを行き来したりガイドを完了したりできます。途中で閉じて後から再開するか、確認してスキップできます。読み上げには有効な API Key が必要です。

> [!TIP]
> **Scoped** キーでは **Text to Speech**、[**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes)、**Voice Models → Read** を有効にすることをおすすめします。チームの所有者または管理者は **Customize → Billing & Compliance** で残高の確認を許可できます。より広い権限を持つ **Classic** キーも作成できます。

1. **アカウント** に [Fish Audio API Key](https://fish.audio/app/developers/api-keys/) を貼り付けると自動的に確認されます。すぐに確認するには **確認** を押します。<br>
   読み上げには **Text to Speech** が必要です。残高照会と音声の取得は任意です。
2. **ボイス** で使いたい声のチェックマークを押して適用します。試聴といいねは任意です。
3. **言語別プリセット** で **言語で音声を自動選択** をオンにすると、**既定の音声** → **言語を追加** から言語ごとに音声を指定できます。
4. **合成モデル** を選び、[利用条件と料金](../docs/user-guide/README.ja.md#playback-and-cost)を確認します。有料モデルには十分な API 残高が必要です。
5. **音声出力** の既定は MP3 128 kbps です。非圧縮音声には PCM を選びます。Opus では初期設定のビットレートは自動です。
6. **韻律** で必要に応じて速度と音量を調整します。
7. **生成パラメータ** でレイテンシモードなどを確認し、**完了** を押します。

STranslate で **Fish Audio TTS** を選び、原文や訳文を読み上げます。設定は自動保存され、次の読み上げから反映されます。

**再生を停止しても料金が発生する場合があります。** 新しい読み上げを開始すると前の再生は止まります。切断時に自動再試行やモデルの切り替えは行いません。

## ユーザーガイド

[ユーザーガイドを開く](../docs/user-guide/README.ja.md)

## Fish Audio 公式リソース

[音声コミュニティ](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [API ドキュメント](https://docs.fish.audio) · [料金と制限](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="開発"></a>

## ソースからビルド

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

Windows でリポジトリをクローンし、[ビルドガイド](CONTRIBUTING.md#prepare-and-build) に従って mise をインストールします。リポジトリのルートで次のコマンドを実行します。

```text
mise run setup
mise run test
```

`mise run test` で Release 版のプラグインをビルドし、回帰テストを実行します。検証に成功すると、リポジトリのルートに `STranslate.Plugin.Tts.FishAudio.spkg` が生成されます。

## ライセンス

[MIT License](../LICENSE)
