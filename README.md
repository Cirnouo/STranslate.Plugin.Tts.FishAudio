<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b>在 <a href="https://github.com/ZGGSONG/STranslate">STranslate</a> 里，用喜欢的声音朗读原文或译文</b></p>
  <p><b>简体中文</b> · <a href=".github/README.zh-TW.md">繁體中文</a> · <a href=".github/README.en.md">English</a> · <a href=".github/README.ja.md">日本語</a> · <a href=".github/README.ko.md">한국어</a> · <a href=".github/README.ru.md">Русский</a> · <a href=".github/README.tr.md">Türkçe</a></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="docs/assets/zh-CN/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="docs/assets/zh-CN/discover-narrow.png" />
      <img src="docs/assets/zh-CN/discover.png" width="100%" alt="深浅色界面中的已选声音、搜索结果、多语言标签和试听进度" />
    </picture>
  </a>
  <a href="docs/assets/zh-CN/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="docs/assets/zh-CN/discover-narrow-dark.png" />
      <img src="docs/assets/zh-CN/discover-dark.png" width="100%" alt="深浅色界面中的已选声音、搜索结果、多语言标签和试听进度" />
    </picture>
  </a>
  <p><a href="#安装">安装插件</a> · <a href="#使用说明">使用说明</a> · <a href="docs/user-guide/README.md">用户指南</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">下载更新</a></p>
</div>

## 功能概览

<a href="docs/assets/zh-CN/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="docs/assets/zh-CN/voices.svg" alt="社区声音精选" /></a>
<a href="docs/assets/zh-CN/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="docs/assets/zh-CN/voices-dark.svg" alt="社区声音精选" /></a>

- **声音发现**　在 Fish Audio 社区声音市场按名称搜索、按语言和声音标签筛选，翻页试听不同风格的旁白和虚拟角色声音<br>遇到同名声音时，可通过 ID 精确查找并应用，常用声音可以保存到本机的「喜欢」列表
- **智能选声**　根据文本开头识别语言，用对应的预设声音读完整篇，没有匹配的预设时使用默认声音
- **流式朗读**　插件一次提交全文，持续接收并播放音频，无需等整篇文章合成完就能听到开头<br>开启上下文关联后，后续片段会参考本次朗读的前文
- **合成控制**　选择模型，调整语速、音量和延迟模式，部分模型还支持响度归一化、表现力和多样性
- **界面语言**　跟随 STranslate，支持简体中文、繁體中文、English、日本語、한국어、Русский 和 Türkçe

<br clear="both" />

> [!WARNING]
> 大陆网络无法访问 `fish.audio` 服务，请参阅用户指南中的[网络与代理说明](docs/user-guide/README.md#network-and-proxy)

> [!IMPORTANT]
> 朗读可能产生费用，默认模型为 S3 Pro，启动时若模型设置缺失或无效，插件会自动恢复默认值　[官方价格与限额](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## 安装

### 插件市场（推荐）

在 Windows 版 STranslate 中打开 **设置 → 插件 → 市场**，搜索 **Fish Audio TTS** 并安装

### 手动安装

从 [Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) 下载 `STranslate.Plugin.Tts.FishAudio.spkg`，在 **设置 → 插件 → 安装** 中导入


<a name="开始使用"></a>

## 使用说明

<table>
  <thead>
    <tr><th width="33%">搜索与筛选</th><th width="33%">试听样本</th><th width="33%">收藏与应用</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">输入名称，按需选择语言、男声或女声标签及排序，再按 Enter 搜索</td>
      <td valign="top">点头像播放样本，点方形按钮停止，换一个样本试听时上一段会自动停止</td>
      <td valign="top">点爱心加入「喜欢」，点勾号应用，顶部卡片会换成新声音</td>
    </tr>
    <tr>
      <td><a href="docs/assets/zh-CN/voices.png#gh-light-mode-only"><img src="docs/assets/zh-CN/by-name.png" alt="搜索与筛选" width="100%" /></a><a href="docs/assets/zh-CN/voices-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/by-name-dark.png" alt="搜索与筛选" width="100%" /></a></td>
      <td><a href="docs/assets/zh-CN/voices.png#gh-light-mode-only"><img src="docs/assets/zh-CN/sample.png" alt="试听样本 · 芙宁娜" width="100%" /></a><a href="docs/assets/zh-CN/voices-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/sample-dark.png" alt="试听样本 · 芙宁娜" width="100%" /></a></td>
      <td><a href="docs/assets/zh-CN/voices.png#gh-light-mode-only"><img src="docs/assets/zh-CN/actions.png" alt="收藏与应用" width="100%" /></a><a href="docs/assets/zh-CN/voices-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/actions-dark.png" alt="收藏与应用" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">语言预设</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">在「声音」右上角点「默认声音」，选择「添加语言」，为每种语言选好声音<br><br><a href="docs/assets/zh-CN/language-presets.png#gh-light-mode-only"><img src="docs/assets/zh-CN/language-presets.png" alt="声音菜单中的默认声音、中文固定声音、法语随机声音和「添加语言」入口" width="100%" /></a><a href="docs/assets/zh-CN/language-presets-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/language-presets-dark.png" alt="声音菜单中的默认声音、中文固定声音、法语随机声音和「添加语言」入口" width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">通过 ID 查找</th><th width="56%">生成参数</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">粘贴声音 ID，按 Enter 查找，确认后点勾号应用<br><br><a href="docs/assets/zh-CN/by-id.png#gh-light-mode-only"><img src="docs/assets/zh-CN/by-id.png" alt="通过 ID 查找 · 牧濑红莉栖" width="100%" /></a><a href="docs/assets/zh-CN/by-id-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/by-id-dark.png" alt="通过 ID 查找 · 牧濑红莉栖" width="100%" /></a></td>
      <td valign="top" rowspan="3">以 <code>s2.1-pro</code> 为例，调整表现力、多样性和延迟模式，按需开启文本规范化与上下文关联<br><br><a href="docs/assets/zh-CN/generation.png#gh-light-mode-only"><img src="docs/assets/zh-CN/generation.png" alt="生成参数" width="100%" /></a><a href="docs/assets/zh-CN/generation-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/generation-dark.png" alt="生成参数" width="100%" /></a></td>
    </tr>
    <tr><th>语速与音量</th></tr>
    <tr><td valign="top">拖动滑块或用方向键微调，0 dB 保持原音量<br><br><a href="docs/assets/zh-CN/pace.png#gh-light-mode-only"><img src="docs/assets/zh-CN/pace.png" alt="语速与音量" width="100%" /></a><a href="docs/assets/zh-CN/pace-dark.png#gh-dark-mode-only"><img src="docs/assets/zh-CN/pace-dark.png" alt="语速与音量" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>查看图中角色的声音 ID</summary>

图中卡片选自 Fish Audio 社区，语言标签来自各声音条目，排列顺序仅供演示<br>复制下表中的 ID，粘贴到「通过 ID」即可查询，使用前请确认条目的可用性与使用范围

| 公开声音 | 声音 ID |
| --- | --- |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |
| [白子](https://fish.audio/m/fbe3801050654edfa0ac10aae49fc2dc/) | `fbe3801050654edfa0ac10aae49fc2dc` |
| [芙宁娜](https://fish.audio/m/1929ea04f2c141e0bd5625610f95a150/) | `1929ea04f2c141e0bd5625610f95a150` |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [星野爱](https://fish.audio/m/688dcd7980914225a9e68e5779f6137c/) | `688dcd7980914225a9e68e5779f6137c` |
| [牧濑红莉栖](https://fish.audio/m/bca27d0c73514e7187f5e98f016c0233/) | `bca27d0c73514e7187f5e98f016c0233` |

</details>

### 用选中的声音朗读

首次打开新服务的设置时会显示完整引导，升级后只显示尚未完成的新增指引<br>可以直接编辑高亮区域，气泡中的说明可以收起

无需填写密钥或选择声音即可前后切换并完成引导，中途关闭后可继续，也可确认后跳过<br>正式朗读需要有效的 API Key

> [!TIP]
> 建议创建 **Scoped** 密钥，同时开启 **Text to Speech**、[**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes) 和 **Voice Models → Read**。团队所有者或管理员可在 **Customize → Billing & Compliance** 中勾选余额权限。也可以创建权限更广的 **Classic** 密钥

1. 在 **账户** 中粘贴 [Fish Audio API Key](https://fish.audio/app/developers/api-keys/)，等待自动校验，或点击 **校验** 立即检查<br>
   朗读需要 **Text to Speech** 权限，查询余额和声音获取均为可选权限
2. 在 **声音** 中点勾号应用想用的声音，试听和加入喜欢均可选
3. 在 **语言预设** 中，可开启 **智能选声**，从 **默认声音** 菜单选择 **添加语言**，为不同语言分别选声
4. 选择 **合成模型**，核对[模型权限和费用](docs/user-guide/README.md#playback-and-cost)，付费模型需要足够的 API 余额
5. **音频输出** 默认使用 MP3 128 kbps，需要无压缩音频时可选 PCM。也可选 Opus，首次使用时由服务端自动选择码率
6. 在 **韵律** 中按需调整语速和音量
7. 在 **生成参数** 中确认延迟模式等选项，点击 **完成引导**

回到 STranslate，选用 **Fish Audio TTS** 朗读原文或译文，设置会自动保存，在下一次朗读时生效

**停止朗读后仍可能产生费用**，发起新朗读会取消旧播放，连接中断时插件不会自动重试或切换模型

## 用户指南

[完整用户指南](docs/user-guide/README.md)

## Fish Audio 官方资源

[声音社区](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [API 文档](https://docs.fish.audio) · [计费与限额](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="开发"></a>

<a name="自行构建"></a>

## 从源码构建

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

在 Windows 上克隆仓库，按[构建指南](.github/CONTRIBUTING.md#prepare-and-build)安装 mise，然后在仓库根目录运行以下命令

```text
mise run setup
mise run test
```

`mise run test` 会构建 Release 版插件并运行回归测试，验证通过后，可在仓库根目录找到 `STranslate.Plugin.Tts.FishAudio.spkg`

## 许可证

[MIT License](LICENSE)
