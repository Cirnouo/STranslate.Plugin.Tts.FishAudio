<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="../docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b>在 <a href="https://github.com/ZGGSONG/STranslate">STranslate</a> 裡，用喜歡的聲音朗讀原文或譯文</b></p>
  <p><a href="../README.md">简体中文</a> · <b>繁體中文</b> · <a href="README.en.md">English</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="../LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="../docs/assets/zh-TW/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/zh-TW/discover-narrow.png" />
      <img src="../docs/assets/zh-TW/discover.png" width="100%" alt="深淺色介面中的已選聲音、搜尋結果、多語言標籤與試聽進度" />
    </picture>
  </a>
  <a href="../docs/assets/zh-TW/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/zh-TW/discover-narrow-dark.png" />
      <img src="../docs/assets/zh-TW/discover-dark.png" width="100%" alt="深淺色介面中的已選聲音、搜尋結果、多語言標籤與試聽進度" />
    </picture>
  </a>
  <p><a href="#安裝">安裝外掛</a> · <a href="#使用說明">使用說明</a> · <a href="../docs/user-guide/README.zh-TW.md">使用指南</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">下載更新</a></p>
</div>

## 功能概覽

<a href="../docs/assets/zh-TW/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="../docs/assets/zh-TW/voices.svg" alt="社群聲音精選" /></a>
<a href="../docs/assets/zh-TW/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="../docs/assets/zh-TW/voices-dark.svg" alt="社群聲音精選" /></a>

- **聲音探索**　在 Fish Audio 社群聲音市集依名稱搜尋、依語言和聲音標籤篩選，翻頁試聽不同風格的旁白和虛擬角色聲音<br>遇到同名聲音時，可透過 ID 精確查詢並套用，常用聲音可以儲存到本機的「喜歡」清單
- **智慧選聲**　根據文字開頭辨識語言，用對應的聲音讀完整篇，沒有相符的語言預設時使用預設聲音
- **串流朗讀**　外掛一次送出全文，持續接收並播放音訊，不必等整篇文章合成完就能聽到開頭<br>開啟上下文關聯後，後續片段會參考這次朗讀的前文
- **合成控制**　選擇模型，調整語速、音量和延遲模式，部分模型也支援響度歸一化、表現力和多樣性
- **介面語言**　跟隨 STranslate，支援简体中文、繁體中文、English、日本語、한국어、Русский 和 Türkçe

<br clear="both" />

> [!IMPORTANT]
> 朗讀可能產生費用，預設模型為 S3 Pro，啟動時若模型設定遺失或無效，外掛會自動還原預設值　[官方價格與限制](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## 安裝

### 外掛市集（建議）

在 Windows 版 STranslate 開啟 **設定 → 外掛 → 市集**，搜尋 **Fish Audio TTS** 並安裝

### 手動安裝

從 [Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) 下載 `STranslate.Plugin.Tts.FishAudio.spkg`，在 **設定 → 外掛 → 安裝** 中匯入


<a name="開始使用"></a>

## 使用說明

<table>
  <thead>
    <tr><th width="33%">搜尋與篩選</th><th width="33%">試聽樣本</th><th width="33%">收藏與套用</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">輸入名稱，視需要選擇語言、男聲或女聲標籤及排序，再按 Enter 搜尋</td>
      <td valign="top">點選頭像試聽，按方形按鈕停止，換一個樣本試聽時會自動停止上一段</td>
      <td valign="top">點愛心加入「喜歡」，點勾號套用，頂端卡片會顯示新聲音</td>
    </tr>
    <tr>
      <td><a href="../docs/assets/zh-TW/voices.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/by-name.png" alt="搜尋與篩選" width="100%" /></a><a href="../docs/assets/zh-TW/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/by-name-dark.png" alt="搜尋與篩選" width="100%" /></a></td>
      <td><a href="../docs/assets/zh-TW/voices.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/sample.png" alt="試聽樣本 · 芙宁娜" width="100%" /></a><a href="../docs/assets/zh-TW/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/sample-dark.png" alt="試聽樣本 · 芙宁娜" width="100%" /></a></td>
      <td><a href="../docs/assets/zh-TW/voices.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/actions.png" alt="收藏與套用" width="100%" /></a><a href="../docs/assets/zh-TW/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/actions-dark.png" alt="收藏與套用" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">語言預設</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">在「聲音」右上角點選「預設聲音」，選擇「新增語言」，為每種語言選好聲音<br><br><a href="../docs/assets/zh-TW/language-presets.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/language-presets.png" alt="聲音選單中的預設聲音、中文固定聲音、法文隨機聲音和「新增語言」入口" width="100%" /></a><a href="../docs/assets/zh-TW/language-presets-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/language-presets-dark.png" alt="聲音選單中的預設聲音、中文固定聲音、法文隨機聲音和「新增語言」入口" width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">透過 ID 查詢</th><th width="56%">生成參數</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">貼上聲音 ID，按 Enter 查詢，確認後點勾號套用<br><br><a href="../docs/assets/zh-TW/by-id.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/by-id.png" alt="透過 ID 查詢 · 牧濑红莉栖" width="100%" /></a><a href="../docs/assets/zh-TW/by-id-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/by-id-dark.png" alt="透過 ID 查詢 · 牧濑红莉栖" width="100%" /></a></td>
      <td valign="top" rowspan="3">以 <code>s2.1-pro</code> 為例，調整表現力、多樣性和延遲模式，視需要開啟文字規範化與上下文關聯<br><br><a href="../docs/assets/zh-TW/generation.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/generation.png" alt="生成參數" width="100%" /></a><a href="../docs/assets/zh-TW/generation-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/generation-dark.png" alt="生成參數" width="100%" /></a></td>
    </tr>
    <tr><th>語速與音量</th></tr>
    <tr><td valign="top">拖曳滑桿或用方向鍵微調，0 dB 保留原音量<br><br><a href="../docs/assets/zh-TW/pace.png#gh-light-mode-only"><img src="../docs/assets/zh-TW/pace.png" alt="語速與音量" width="100%" /></a><a href="../docs/assets/zh-TW/pace-dark.png#gh-dark-mode-only"><img src="../docs/assets/zh-TW/pace-dark.png" alt="語速與音量" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>查看圖中角色的聲音 ID</summary>

圖中卡片選自 Fish Audio 社群，語言標籤來自各聲音項目，排列順序僅供示意<br>複製下表的 ID 以查詢聲音，使用前請確認可用性與使用範圍

| 公開聲音 | 聲音 ID |
| --- | --- |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |
| [白子](https://fish.audio/m/fbe3801050654edfa0ac10aae49fc2dc/) | `fbe3801050654edfa0ac10aae49fc2dc` |
| [芙宁娜](https://fish.audio/m/1929ea04f2c141e0bd5625610f95a150/) | `1929ea04f2c141e0bd5625610f95a150` |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [星野爱](https://fish.audio/m/688dcd7980914225a9e68e5779f6137c/) | `688dcd7980914225a9e68e5779f6137c` |
| [牧濑红莉栖](https://fish.audio/m/bca27d0c73514e7187f5e98f016c0233/) | `bca27d0c73514e7187f5e98f016c0233` |

</details>

### 用選取的聲音朗讀

首次開啟新服務的設定時會顯示完整引導，升級後只顯示尚未完成的新增指引<br>可直接編輯反白顯示的區域，氣泡中的說明可以收合

無須填入金鑰或選擇聲音即可前後切換並完成引導，中途關閉後可繼續，也可確認後略過<br>正式朗讀需要有效的 API Key

> [!TIP]
> 建議建立 **Scoped** 金鑰，同時啟用 **Text to Speech**、[**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes) 和 **Voice Models → Read**。團隊擁有者或管理員可在 **Customize → Billing & Compliance** 中勾選餘額權限。也可以建立權限更廣的 **Classic** 金鑰

1. 在 **帳戶** 中貼上 [Fish Audio API Key](https://fish.audio/app/developers/api-keys/)，等候自動驗證，或按 **驗證** 立即檢查<br>
   朗讀需要 **Text to Speech** 權限，查詢餘額和聲音取得皆為選用權限
2. 在 **聲音** 中點選勾號套用想用的聲音，試聽和加入喜歡均可選
3. 在 **語言預設** 中，可開啟 **智慧選聲**，從 **預設聲音** 選單選擇 **新增語言**，為不同語言分別選擇聲音
4. 選擇 **合成模型**，確認[模型權限與費用](../docs/user-guide/README.zh-TW.md#playback-and-cost)，付費模型需要足夠的 API 餘額
5. **音訊輸出** 預設使用 MP3 128 kbps，需要未壓縮音訊時可選 PCM。也可選 Opus，首次使用時由伺服器自動選擇位元率
6. 在 **韻律** 中視需要調整語速與音量
7. 在 **生成參數** 中確認延遲模式等選項，按 **完成引導**

回到 STranslate，選用 **Fish Audio TTS** 朗讀原文或譯文，設定會自動儲存，於下次朗讀時生效

**停止朗讀後仍可能產生費用**，開始新的朗讀會取消舊的播放，連線中斷時外掛不會自動重試或切換模型

## 使用指南

[完整使用指南](../docs/user-guide/README.zh-TW.md)

## Fish Audio 官方資源

[聲音社群](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [API 文件](https://docs.fish.audio) · [計費與限制](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="開發"></a>

<a name="自行建置"></a>

## 從原始碼建置

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

在 Windows 上複製儲存庫，依照[建置指南](CONTRIBUTING.md#prepare-and-build)安裝 mise，然後在儲存庫根目錄執行下列命令

```text
mise run setup
mise run test
```

`mise run test` 會建置 Release 版外掛並執行迴歸測試，驗證通過後，可在儲存庫根目錄找到 `STranslate.Plugin.Tts.FishAudio.spkg`

## 授權條款

[MIT License](../LICENSE)
