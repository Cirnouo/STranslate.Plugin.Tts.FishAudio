<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="../docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b>Слушайте оригинал или перевод в <a href="https://github.com/ZGGSONG/STranslate">STranslate</a> любимым голосом.</b></p>
  <p><a href="../README.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.en.md">English</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <b>Русский</b> · <a href="README.tr.md">Türkçe</a></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="../LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="../docs/assets/ru/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/ru/discover-narrow.png" />
      <img src="../docs/assets/ru/discover.png" width="100%" alt="Выбранный голос, результаты поиска, языковые метки и ход прослушивания в светлой и тёмной темах." />
    </picture>
  </a>
  <a href="../docs/assets/ru/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/ru/discover-narrow-dark.png" />
      <img src="../docs/assets/ru/discover-dark.png" width="100%" alt="Выбранный голос, результаты поиска, языковые метки и ход прослушивания в светлой и тёмной темах." />
    </picture>
  </a>
  <p><a href="#установка">Установка</a> · <a href="#как-пользоваться">Как пользоваться</a> · <a href="../docs/user-guide/README.en.md">Руководство (EN)</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">Релизы</a></p>
</div>

## Возможности

<a href="../docs/assets/ru/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="../docs/assets/ru/voices.svg" alt="Голоса сообщества" /></a>
<a href="../docs/assets/ru/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="../docs/assets/ru/voices-dark.svg" alt="Голоса сообщества" /></a>

- **Поиск голосов**  Ищите голоса в каталоге сообщества Fish Audio по имени, языку и тегу голоса. Листайте страницы и слушайте примеры озвучки дикторов и персонажей. Если имена совпадают, выберите голос по ID. Избранное хранится на устройстве.
- **Автоматический выбор голоса**  Плагин определяет язык по началу текста и читает весь текст голосом, выбранным для этого языка. Если совпадения нет, используется голос по умолчанию.
- **Потоковое чтение**  Плагин отправляет весь текст одним запросом и воспроизводит поступающий звук. Можно слушать начало, пока готовится продолжение. Функция «Учёт контекста» использует только предыдущие фрагменты текущего чтения.
- **Настройка синтеза**  Выбирайте модель, скорость, громкость и режим задержки. Некоторые модели также поддерживают нормализацию громкости, настройку выразительности и разнообразия.
- **Язык интерфейса**  Зависит от языка STranslate. Доступны 简体中文, 繁體中文, English, 日本語, 한국어, Русский и Türkçe.

<br clear="both" />

> [!IMPORTANT]
> Новые службы используют S3 Pro. Если модель не указана или значение недопустимо, при запуске плагин восстанавливает S3 Pro. За синтез может взиматься плата. [Тарифы и лимиты](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## Установка

### Магазин плагинов (рекомендуется)

В настройках STranslate для Windows откройте магазин плагинов. Найдите и установите **Fish Audio TTS**.

### Ручная установка

Скачайте `STranslate.Plugin.Tts.FishAudio.spkg` в разделе [Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) и импортируйте пакет через меню установки плагинов в настройках STranslate.


<a name="быстрый-старт"></a>

## Как пользоваться

<table>
  <thead>
    <tr><th width="33%">Поиск и фильтры</th><th width="33%">Прослушивание</th><th width="33%">Выбор голоса</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">Введите имя, при необходимости выберите язык, тег голоса и порядок сортировки, затем нажмите Enter.</td>
      <td valign="top">Нажмите на портрет для запуска или на квадрат для остановки. Новый пример остановит предыдущий.</td>
      <td valign="top">Сердечко сохраняет голос в списке «Нравится». Галочка применяет его и обновляет верхнюю карточку.</td>
    </tr>
    <tr>
      <td><a href="../docs/assets/ru/voices.png#gh-light-mode-only"><img src="../docs/assets/ru/by-name.png" alt="Поиск и фильтры" width="100%" /></a><a href="../docs/assets/ru/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/by-name-dark.png" alt="Поиск и фильтры" width="100%" /></a></td>
      <td><a href="../docs/assets/ru/voices.png#gh-light-mode-only"><img src="../docs/assets/ru/sample.png" alt="Прослушивание · Furina" width="100%" /></a><a href="../docs/assets/ru/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/sample-dark.png" alt="Прослушивание · Furina" width="100%" /></a></td>
      <td><a href="../docs/assets/ru/voices.png#gh-light-mode-only"><img src="../docs/assets/ru/actions.png" alt="Выбор голоса" width="100%" /></a><a href="../docs/assets/ru/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/actions-dark.png" alt="Выбор голоса" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">Голоса для языков</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">В правом верхнем углу раздела «Голос» откройте «Голос по умолчанию». Нажмите «Добавить язык» и выберите голос для каждого языка.<br><br><a href="../docs/assets/ru/language-presets.png#gh-light-mode-only"><img src="../docs/assets/ru/language-presets.png" alt="Меню с голосом по умолчанию, голосом Furina для английского, случайным голосом для французского и кнопкой «Добавить язык»." width="100%" /></a><a href="../docs/assets/ru/language-presets-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/language-presets-dark.png" alt="Меню с голосом по умолчанию, голосом Furina для английского, случайным голосом для французского и кнопкой «Добавить язык»." width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">Поиск по ID</th><th width="56%">Генерация</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">Вставьте ID и нажмите Enter. Проверьте имя и автора, затем нажмите на галочку.<br><br><a href="../docs/assets/ru/by-id.png#gh-light-mode-only"><img src="../docs/assets/ru/by-id.png" alt="Поиск по ID · 神尾观铃" width="100%" /></a><a href="../docs/assets/ru/by-id-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/by-id-dark.png" alt="Поиск по ID · 神尾观铃" width="100%" /></a></td>
      <td valign="top" rowspan="3">На примере <code>s2.1-pro</code> показаны выразительность, разнообразие и режим задержки. Также можно включить нормализацию текста и учёт контекста.<br><br><a href="../docs/assets/ru/generation.png#gh-light-mode-only"><img src="../docs/assets/ru/generation.png" alt="Генерация" width="100%" /></a><a href="../docs/assets/ru/generation-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/generation-dark.png" alt="Генерация" width="100%" /></a></td>
    </tr>
    <tr><th>Скорость и громкость</th></tr>
    <tr><td valign="top">Перетащите ползунок или выберите его и нажимайте стрелки. Значение 0 дБ сохраняет исходную громкость.<br><br><a href="../docs/assets/ru/pace.png#gh-light-mode-only"><img src="../docs/assets/ru/pace.png" alt="Скорость и громкость" width="100%" /></a><a href="../docs/assets/ru/pace-dark.png#gh-dark-mode-only"><img src="../docs/assets/ru/pace-dark.png" alt="Скорость и громкость" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>ID голосов персонажей на иллюстрациях</summary>

На иллюстрациях собраны карточки из каталога сообщества Fish Audio в произвольном порядке. Языковые метки взяты из самих карточек. Вставьте нужный ID на вкладке «По ID». Проверьте доступность голоса и условия использования.

| Голос | ID голоса |
| --- | --- |
| [Itoshi Rin](https://fish.audio/m/70f4bab034954cc186cab3a69fe3fd2a/) | `70f4bab034954cc186cab3a69fe3fd2a` |
| [Jinx (Arcane)](https://fish.audio/m/57e78bcdc2c74b1a92ae73ebb9ef4e34/) | `57e78bcdc2c74b1a92ae73ebb9ef4e34` |
| [Furina](https://fish.audio/m/25d0790c4c7a4064b67cff578d05c872/) | `25d0790c4c7a4064b67cff578d05c872` |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [GOJO](https://fish.audio/m/1f77c768ee8b4606b5bd35fd041c63a6/) | `1f77c768ee8b4606b5bd35fd041c63a6` |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |

</details>

### Чтение выбранным голосом

При первом открытии настроек новой службы вы увидите все подсказки. После обновления появятся только новые подсказки, которые вы ещё не просмотрели. Параметры выделенного раздела можно менять сразу, а текст подсказки можно свернуть.

Без ключа и выбранного голоса можно переходить между шагами и завершить просмотр подсказок. Просмотр можно продолжить позже или пропустить после подтверждения. Для чтения вслух нужен действующий ключ API.

> [!TIP]
> Рекомендуем создать ключ **Scoped** с правами **Text to Speech**, [**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes) и **Voice Models → Read**. Владелец или администратор команды может разрешить просмотр баланса в разделе **Customize → Billing & Compliance**. Также можно создать ключ **Classic** с более широкими правами.

1. Вставьте [Fish Audio API Key](https://fish.audio/app/developers/api-keys/) в разделе **Аккаунт**. Дождитесь автоматической проверки или нажмите **Проверить** для немедленной проверки.<br>
   Для озвучивания нужен доступ **Text to Speech**. Доступ к балансу и голосам необязателен.
2. В разделе **Голос** нажмите на галочку, чтобы применить выбранный голос. Прослушивать образец и нажимать «Нравится» необязательно.
3. В разделе **Голоса для языков** можно включить **Автовыбор голоса** и выбрать **Голос по умолчанию** → **Добавить язык**, чтобы назначить голос для конкретного языка.
4. Выберите модель в поле **Модель синтеза** и проверьте [условия доступа и стоимость (EN)](../docs/user-guide/README.en.md#playback-and-cost). Для платных моделей нужен достаточный баланс API.
5. По умолчанию **Вывод звука** использует MP3 128 kbps. Для несжатого звука выберите PCM. Для Opus по умолчанию включён автоматический выбор битрейта.
6. При необходимости измените скорость и громкость в разделе **Просодия**.
7. Проверьте режим задержки и другие параметры в разделе **Генерация**, затем нажмите **Готово**.

Выберите **Fish Audio TTS** в STranslate для чтения оригинала или перевода. Настройки сохраняются автоматически и применяются со следующего чтения.

**Остановка воспроизведения не исключает списания средств.** Новое чтение отменяет предыдущее. При обрыве связи плагин не повторяет запрос и не меняет модель автоматически.

## Руководство

[Полное руководство на английском](../docs/user-guide/README.en.md)

## Официальные ресурсы Fish Audio

[Каталог голосов](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [Документация API](https://docs.fish.audio) · [Тарифы и лимиты](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="разработка"></a>

## Сборка из исходного кода

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

В Windows клонируйте репозиторий и установите mise по [инструкции по сборке](CONTRIBUTING.md#prepare-and-build). Выполните команды в корне репозитория.

```text
mise run setup
mise run test
```

Команда `mise run test` собирает пакет в конфигурации Release и запускает регрессионные тесты. После успешной проверки файл `STranslate.Plugin.Tts.FishAudio.spkg` будет в корне репозитория.

## Лицензия

[MIT License](../LICENSE)
