<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="../docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b><a href="https://github.com/ZGGSONG/STranslate">STranslate</a> 에서 좋아하는 목소리로 원문이나 번역문을 들어 보세요.</b></p>
  <p><a href="../README.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.en.md">English</a> · <a href="README.ja.md">日本語</a> · <b>한국어</b> · <a href="README.ru.md">Русский</a> · <a href="README.tr.md">Türkçe</a></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="../LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="../docs/assets/ko/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/ko/discover-narrow.png" />
      <img src="../docs/assets/ko/discover.png" width="100%" alt="밝은 테마와 어두운 테마에서 본 선택한 목소리, 검색 결과, 언어 태그와 미리 듣기 진행 상태" />
    </picture>
  </a>
  <a href="../docs/assets/ko/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/ko/discover-narrow-dark.png" />
      <img src="../docs/assets/ko/discover-dark.png" width="100%" alt="밝은 테마와 어두운 테마에서 본 선택한 목소리, 검색 결과, 언어 태그와 미리 듣기 진행 상태" />
    </picture>
  </a>
  <p><a href="#설치">설치</a> · <a href="#사용-방법">사용 방법</a> · <a href="../docs/user-guide/README.ko.md">사용자 가이드</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">릴리스</a></p>
</div>

## 기능 소개

<a href="../docs/assets/ko/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="../docs/assets/ko/voices.svg" alt="커뮤니티 보이스" /></a>
<a href="../docs/assets/ko/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="../docs/assets/ko/voices-dark.svg" alt="커뮤니티 보이스" /></a>

- **목소리 찾기**  Fish Audio 커뮤니티에서 이름으로 검색하고 언어와 음성 태그로 필터링하세요. 페이지를 넘기며 다양한 내레이션과 캐릭터 목소리를 미리 들어 볼 수 있습니다. 이름이 같을 때는 ID로 찾아 적용하고, 자주 쓰는 목소리는 이 기기의 좋아요 목록에 저장하세요.
- **언어별 음성 자동 선택**  글의 첫 부분에서 언어를 감지해 해당 언어에 지정한 목소리로 끝까지 읽습니다. 일치하는 프리셋이 없으면 기본 보이스를 사용합니다.
- **스트리밍 재생**  전체 텍스트를 한 번에 보내고 음성이 도착하는 대로 재생합니다. 긴 글도 합성이 끝나기 전에 들을 수 있습니다. 컨텍스트 연동을 켜면 이번 낭독의 앞부분을 참고합니다.
- **합성 제어**  모델을 선택하고 속도, 음량, 지연 모드를 조절합니다. 일부 모델은 라우드니스 정규화, 표현력, 다양성도 지원합니다.
- **표시 언어**  STranslate 설정을 따르며 简体中文, 繁體中文, English, 日本語, 한국어, Русский, Türkçe를 지원합니다.

<br clear="both" />

> [!IMPORTANT]
> 새 서비스의 기본 모델은 S3 Pro입니다. 저장된 모델 설정이 없거나 유효하지 않으면 시작할 때 S3 Pro로 재설정됩니다. 합성 요금이 부과될 수 있습니다. [요금 및 한도](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## 설치

### 플러그인 마켓 (권장)

Windows용 STranslate에서 **설정 → 플러그인 → 마켓** 을 열고 **Fish Audio TTS** 를 검색해 설치합니다.

### 수동 설치

[Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) 에서 `STranslate.Plugin.Tts.FishAudio.spkg` 를 다운로드하고 **설정 → 플러그인 → 설치** 에서 가져옵니다.


<a name="시작하기"></a>

## 사용 방법

<table>
  <thead>
    <tr><th width="33%">검색 및 필터</th><th width="33%">샘플 미리 듣기</th><th width="33%">좋아요 및 적용</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">이름을 입력하고 필요한 언어, 남성 또는 여성 태그와 정렬 순서를 선택한 뒤 Enter를 누릅니다.</td>
      <td valign="top">프로필 사진을 누르면 재생되고 네모 버튼을 누르면 멈춥니다. 다른 샘플을 재생하면 이전 샘플은 멈춥니다.</td>
      <td valign="top">하트를 누르면 좋아요에 저장됩니다. 체크 표시를 누르면 적용되고 상단 카드가 바뀝니다.</td>
    </tr>
    <tr>
      <td><a href="../docs/assets/ko/voices.png#gh-light-mode-only"><img src="../docs/assets/ko/by-name.png" alt="검색 및 필터" width="100%" /></a><a href="../docs/assets/ko/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/by-name-dark.png" alt="검색 및 필터" width="100%" /></a></td>
      <td><a href="../docs/assets/ko/voices.png#gh-light-mode-only"><img src="../docs/assets/ko/sample.png" alt="샘플 미리 듣기 · Furina" width="100%" /></a><a href="../docs/assets/ko/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/sample-dark.png" alt="샘플 미리 듣기 · Furina" width="100%" /></a></td>
      <td><a href="../docs/assets/ko/voices.png#gh-light-mode-only"><img src="../docs/assets/ko/actions.png" alt="좋아요 및 적용" width="100%" /></a><a href="../docs/assets/ko/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/actions-dark.png" alt="좋아요 및 적용" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">언어별 프리셋</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">‘보이스’ 오른쪽 위에서 ‘기본 보이스’를 누르고 ‘언어 추가’를 선택해 언어별로 보이스를 지정하세요.<br><br><a href="../docs/assets/ko/language-presets.png#gh-light-mode-only"><img src="../docs/assets/ko/language-presets.png" alt="기본 보이스, 영어용 Furina, 프랑스어용 무작위 보이스와 언어 추가 버튼이 보이는 보이스 메뉴." width="100%" /></a><a href="../docs/assets/ko/language-presets-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/language-presets-dark.png" alt="기본 보이스, 영어용 Furina, 프랑스어용 무작위 보이스와 언어 추가 버튼이 보이는 보이스 메뉴." width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">ID로 지정</th><th width="56%">생성 매개변수</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">보이스 ID를 붙여 넣고 Enter를 누릅니다. 이름과 제작자를 확인한 뒤 체크 표시를 누릅니다.<br><br><a href="../docs/assets/ko/by-id.png#gh-light-mode-only"><img src="../docs/assets/ko/by-id.png" alt="ID로 지정 · 神尾观铃" width="100%" /></a><a href="../docs/assets/ko/by-id-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/by-id-dark.png" alt="ID로 지정 · 神尾观铃" width="100%" /></a></td>
      <td valign="top" rowspan="3">예시는 <code>s2.1-pro</code>입니다. 표현력, 다양성, 지연 모드를 조절하고 텍스트 정규화와 컨텍스트 연동을 켜거나 끌 수 있습니다.<br><br><a href="../docs/assets/ko/generation.png#gh-light-mode-only"><img src="../docs/assets/ko/generation.png" alt="생성 매개변수" width="100%" /></a><a href="../docs/assets/ko/generation-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/generation-dark.png" alt="생성 매개변수" width="100%" /></a></td>
    </tr>
    <tr><th>속도와 음량</th></tr>
    <tr><td valign="top">슬라이더를 끌거나 선택한 후 방향키로 미세 조정합니다. 0 dB는 원래 음량을 유지합니다.<br><br><a href="../docs/assets/ko/pace.png#gh-light-mode-only"><img src="../docs/assets/ko/pace.png" alt="속도와 음량" width="100%" /></a><a href="../docs/assets/ko/pace-dark.png#gh-dark-mode-only"><img src="../docs/assets/ko/pace-dark.png" alt="속도와 음량" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>화면에 나온 캐릭터의 보이스 ID 보기</summary>

Fish Audio 커뮤니티의 실제 보이스 카드를 골라 배치한 예시입니다. 언어 태그는 각 보이스에 등록된 정보입니다. 아래 ID를 ‘ID로 지정’에 붙여 넣어 검색하세요. 사용 전에 공개 상태와 이용 조건을 확인하세요.

| 공개 보이스 | 보이스 ID |
| --- | --- |
| [Itoshi Rin](https://fish.audio/m/70f4bab034954cc186cab3a69fe3fd2a/) | `70f4bab034954cc186cab3a69fe3fd2a` |
| [Jinx (Arcane)](https://fish.audio/m/57e78bcdc2c74b1a92ae73ebb9ef4e34/) | `57e78bcdc2c74b1a92ae73ebb9ef4e34` |
| [Furina](https://fish.audio/m/25d0790c4c7a4064b67cff578d05c872/) | `25d0790c4c7a4064b67cff578d05c872` |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [GOJO](https://fish.audio/m/1f77c768ee8b4606b5bd35fd041c63a6/) | `1f77c768ee8b4606b5bd35fd041c63a6` |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |

</details>

### 선택한 목소리로 읽기

새 서비스의 설정을 처음 열면 전체 안내가 표시됩니다. 업데이트 후에는 새로 추가된 항목 중 아직 완료하지 않은 항목만 표시됩니다. 강조된 항목을 바로 편집할 수 있고 말풍선의 설명은 접을 수 있습니다.

키를 입력하거나 보이스를 선택하지 않아도 앞뒤로 이동하고 안내를 마칠 수 있습니다. 중간에 닫았다가 이어서 진행하거나 확인 후 건너뛸 수 있습니다. 실제 읽기에는 유효한 API Key가 필요합니다.

> [!TIP]
> **Scoped** 키를 만들 때 **Text to Speech**, [**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes), **Voice Models → Read** 권한을 모두 켜는 것을 권장합니다. 팀 소유자나 관리자는 **Customize → Billing & Compliance**에서 잔액 조회를 허용할 수 있습니다. 권한 범위가 더 넓은 **Classic** 키를 만들어도 됩니다.

1. **계정**에 [Fish Audio API Key](https://fish.audio/app/developers/api-keys/)를 붙여 넣으면 자동으로 확인됩니다. 바로 확인하려면 **확인**을 누르세요.<br>
   읽으려면 **Text to Speech** 권한이 필요합니다. 잔액 조회와 음성 조회 권한은 선택 사항입니다.
2. **보이스**에서 원하는 목소리의 체크 표시를 눌러 적용하세요. 미리 듣기와 좋아요는 선택 사항입니다.
3. **언어별 프리셋**에서 **언어별 음성 자동 선택**을 켜면 **기본 보이스** → **언어 추가**에서 언어마다 보이스를 지정할 수 있습니다.
4. **합성 모델**을 선택하고 [모델 권한 및 비용](../docs/user-guide/README.ko.md#playback-and-cost)을 확인하세요. 유료 모델에는 충분한 API 잔액이 필요합니다.
5. **오디오 출력**의 기본값은 MP3 128 kbps입니다. 비압축 오디오는 PCM을 선택하세요. Opus의 초기 비트레이트 설정은 자동입니다.
6. **운율**에서 필요에 따라 속도와 음량을 조절하세요.
7. **생성 매개변수**에서 지연 모드 등을 확인하고 **안내 완료**를 누르세요.

STranslate에서 **Fish Audio TTS**를 선택해 원문이나 번역문을 읽습니다. 설정은 자동 저장되며 다음 낭독부터 적용됩니다.

**재생을 멈춰도 비용이 발생할 수 있습니다.** 새로 읽기를 시작하면 이전 재생은 취소됩니다. 연결이 끊겨도 자동으로 다시 시도하거나 모델을 바꾸지 않습니다.

## 사용자 가이드

[전체 사용자 가이드](../docs/user-guide/README.ko.md)

## Fish Audio 공식 자료

[보이스 커뮤니티](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [API 문서](https://docs.fish.audio) · [요금 및 한도](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="개발"></a>

## 소스에서 빌드

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

Windows에서 저장소를 복제하고 [빌드 가이드](CONTRIBUTING.md#prepare-and-build)에 따라 mise를 설치합니다. 저장소 루트에서 다음 명령을 실행합니다.

```text
mise run setup
mise run test
```

`mise run test` 명령은 Release 패키지를 빌드하고 회귀 테스트를 실행합니다. 검증이 끝나면 저장소 루트에서 `STranslate.Plugin.Tts.FishAudio.spkg` 파일을 찾을 수 있습니다.

## 라이선스

[MIT License](../LICENSE)
