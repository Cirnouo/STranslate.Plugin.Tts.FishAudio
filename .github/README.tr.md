<div align="center">
  <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img src="../docs/assets/icon.svg" alt="Fish Audio TTS" width="88" height="88" /></a>
  <h1>Fish Audio TTS</h1>
  <p><b><a href="https://github.com/ZGGSONG/STranslate">STranslate</a> ile kaynak metni veya çeviriyi sevdiğiniz sesle dinleyin.</b></p>
  <p><a href="../README.md">简体中文</a> · <a href="README.zh-TW.md">繁體中文</a> · <a href="README.en.md">English</a> · <a href="README.ja.md">日本語</a> · <a href="README.ko.md">한국어</a> · <a href="README.ru.md">Русский</a> · <b>Türkçe</b></p>
  <p>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Release" src="https://img.shields.io/github/v/release/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=Release&amp;color=67ac09" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases"><img alt="Downloads" src="https://img.shields.io/github/downloads/Cirnouo/STranslate.Plugin.Tts.FishAudio/total?label=Downloads&amp;color=007ec6" /></a>
    <a href="https://app.codecov.io/gh/Cirnouo/STranslate.Plugin.Tts.FishAudio"><img alt="Codecov" src="https://img.shields.io/codecov/c/github/Cirnouo/STranslate.Plugin.Tts.FishAudio/main?label=Codecov&amp;logo=codecov&amp;logoColor=FF0077" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/validation.yml"><img alt="CI" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/validation.yml?branch=main&amp;label=CI&amp;logo=github&amp;logoColor=white" /></a>
    <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/actions/workflows/codeql.yml"><img alt="CodeQL" src="https://img.shields.io/github/actions/workflow/status/Cirnouo/STranslate.Plugin.Tts.FishAudio/codeql.yml?branch=main&amp;label=CodeQL&amp;logo=github&amp;logoColor=white" /></a>
    <a href="../LICENSE"><img alt="License" src="https://img.shields.io/github/license/Cirnouo/STranslate.Plugin.Tts.FishAudio?label=License" /></a>
  </p>
  <a href="../docs/assets/tr/voices.png#gh-light-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/tr/discover-narrow.png" />
      <img src="../docs/assets/tr/discover.png" width="100%" alt="Açık ve koyu temada seçili ses, arama sonuçları, dil etiketleri ve ön dinleme ilerlemesi." />
    </picture>
  </a>
  <a href="../docs/assets/tr/voices-dark.png#gh-dark-mode-only">
    <picture>
      <source media="(max-width: 640px)" srcset="../docs/assets/tr/discover-narrow-dark.png" />
      <img src="../docs/assets/tr/discover-dark.png" width="100%" alt="Açık ve koyu temada seçili ses, arama sonuçları, dil etiketleri ve ön dinleme ilerlemesi." />
    </picture>
  </a>
  <p><a href="#kurulum">Kurulum</a> · <a href="#kullanım">Kullanım</a> · <a href="../docs/user-guide/README.en.md">Kılavuz (EN)</a> · <a href="https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases">Sürümler</a></p>
</div>

## Özellikler

<a href="../docs/assets/tr/voices.svg#gh-light-mode-only"><img align="right" width="41%" src="../docs/assets/tr/voices.svg" alt="Topluluk sesleri" /></a>
<a href="../docs/assets/tr/voices-dark.svg#gh-dark-mode-only"><img align="right" width="41%" src="../docs/assets/tr/voices-dark.svg" alt="Topluluk sesleri" /></a>

- **Ses keşfi**  Fish Audio topluluğunun ses kataloğunda ada göre arayın ve dile ve ses etiketine göre filtreleyin. Sayfalar arasında gezinerek farklı anlatıcı ve karakter seslerini dinleyin. Aynı adlı sesleri ID ile ayırt edebilir, beğendiklerinizi cihazınıza kaydedebilirsiniz.
- **Otomatik ses seçimi**  Eklenti metnin başından dili algılar ve tüm metni o dil için seçtiğiniz sesle okur. Eşleşen bir ön ayar yoksa varsayılan sesi kullanır.
- **Akışla seslendirme**  Eklenti tüm metni tek bir istekte gönderir ve gelen sesi oynatır. Tüm metnin hazır olmasını beklemeden dinlemeye başlayabilirsiniz. Bağlam kullanımı açıkken aynı okumanın önceki parçaları dikkate alınır.
- **Sentez ayarları**  Modeli seçin, hızı, ses düzeyini ve gecikme modunu ayarlayın. Bazı modellerde ses yüksekliğini normalleştirebilir, ifade gücünü ve çeşitliliği değiştirebilirsiniz.
- **Arayüz dili**  STranslate dilini izler. Desteklenen diller 简体中文, 繁體中文, English, 日本語, 한국어, Русский ve Türkçe.

<br clear="both" />

> [!IMPORTANT]
> Yeni hizmetlerde varsayılan model S3 Pro’dur. Kayıtlı model ayarı eksik veya geçersizse eklenti başlangıçta S3 Pro’ya döner. Seslendirme ücretli olabilir. [Fiyatlar ve sınırlar](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

## Kurulum

### Eklenti mağazası (önerilen)

Windows için STranslate ayarlarından eklenti mağazasını açın. **Fish Audio TTS** eklentisini arayıp yükleyin.

### Elle kurulum

[Releases](https://github.com/Cirnouo/STranslate.Plugin.Tts.FishAudio/releases) sayfasından `STranslate.Plugin.Tts.FishAudio.spkg` dosyasını indirin ve STranslate ayarlarındaki eklenti yükleme seçeneğiyle içe aktarın.


<a name="hızlı-başlangıç"></a>

## Kullanım

<table>
  <thead>
    <tr><th width="33%">Arama ve filtreleme</th><th width="33%">Örneği dinleme</th><th width="33%">Beğenme ve seçme</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">Bir ad yazın, gerekirse dil, ses etiketi ve sıralama seçin, ardından Enter tuşuna basın.</td>
      <td valign="top">Dinlemek için portreye, durdurmak için kareye tıklayın. Yeni bir örnek önceki oynatmayı durdurur.</td>
      <td valign="top">Kalp simgesi sesi Beğeniler listesine ekler. Onay işareti sesi seçer ve üstteki kartı günceller.</td>
    </tr>
    <tr>
      <td><a href="../docs/assets/tr/voices.png#gh-light-mode-only"><img src="../docs/assets/tr/by-name.png" alt="Arama ve filtreleme" width="100%" /></a><a href="../docs/assets/tr/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/by-name-dark.png" alt="Arama ve filtreleme" width="100%" /></a></td>
      <td><a href="../docs/assets/tr/voices.png#gh-light-mode-only"><img src="../docs/assets/tr/sample.png" alt="Örneği dinleme · Furina" width="100%" /></a><a href="../docs/assets/tr/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/sample-dark.png" alt="Örneği dinleme · Furina" width="100%" /></a></td>
      <td><a href="../docs/assets/tr/voices.png#gh-light-mode-only"><img src="../docs/assets/tr/actions.png" alt="Beğenme ve seçme" width="100%" /></a><a href="../docs/assets/tr/voices-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/actions-dark.png" alt="Beğenme ve seçme" width="100%" /></a></td>
    </tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="100%">Dil ön ayarları</th></tr>
  </thead>
  <tbody>
    <tr><td align="center">“Ses” bölümünün sağ üst köşesindeki “Varsayılan ses” menüsünü açın. “Dil ekle” ile her dil için bir ses seçin.<br><br><a href="../docs/assets/tr/language-presets.png#gh-light-mode-only"><img src="../docs/assets/tr/language-presets.png" alt="Varsayılan sesi, İngilizce için Furina’yı, Fransızca için rastgele sesi ve “Dil ekle” düğmesini gösteren ses menüsü." width="100%" /></a><a href="../docs/assets/tr/language-presets-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/language-presets-dark.png" alt="Varsayılan sesi, İngilizce için Furina’yı, Fransızca için rastgele sesi ve “Dil ekle” düğmesini gösteren ses menüsü." width="100%" /></a></td></tr>
  </tbody>
</table>

<table>
  <thead>
    <tr><th width="44%">ID ile arama</th><th width="56%">Üretim</th></tr>
  </thead>
  <tbody>
    <tr>
      <td valign="top">Ses ID’sini yapıştırıp Enter tuşuna basın. Adı ve yükleyeni kontrol edip onay işaretine tıklayın.<br><br><a href="../docs/assets/tr/by-id.png#gh-light-mode-only"><img src="../docs/assets/tr/by-id.png" alt="ID ile arama · 神尾观铃" width="100%" /></a><a href="../docs/assets/tr/by-id-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/by-id-dark.png" alt="ID ile arama · 神尾观铃" width="100%" /></a></td>
      <td valign="top" rowspan="3">Örnekte <code>s2.1-pro</code> seçilidir. İfade gücünü, çeşitliliği ve gecikme modunu ayarlayın. Metin normalleştirme ile bağlam kullanımını açıp kapatabilirsiniz.<br><br><a href="../docs/assets/tr/generation.png#gh-light-mode-only"><img src="../docs/assets/tr/generation.png" alt="Üretim" width="100%" /></a><a href="../docs/assets/tr/generation-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/generation-dark.png" alt="Üretim" width="100%" /></a></td>
    </tr>
    <tr><th>Hız ve ses düzeyi</th></tr>
    <tr><td valign="top">Kaydırıcıyı sürükleyin veya seçip ok tuşlarıyla ince ayar yapın. 0 dB özgün ses düzeyini korur.<br><br><a href="../docs/assets/tr/pace.png#gh-light-mode-only"><img src="../docs/assets/tr/pace.png" alt="Hız ve ses düzeyi" width="100%" /></a><a href="../docs/assets/tr/pace-dark.png#gh-dark-mode-only"><img src="../docs/assets/tr/pace-dark.png" alt="Hız ve ses düzeyi" width="100%" /></a></td></tr>
  </tbody>
</table>

<details>
<summary>Görseldeki karakterlerin ses ID’leri</summary>

Görseller için Fish Audio topluluğundan seçilen ses kartları örnek bir sırayla gösterilmiştir. Dil etiketleri her sesin kendi sayfasından alınmıştır. Aşağıdaki ID’yi “ID ile” sekmesine yapıştırın. Sesin erişilebilirliğini ve kullanım koşullarını kontrol edin.

| Ses | Ses ID’si |
| --- | --- |
| [Itoshi Rin](https://fish.audio/m/70f4bab034954cc186cab3a69fe3fd2a/) | `70f4bab034954cc186cab3a69fe3fd2a` |
| [Jinx (Arcane)](https://fish.audio/m/57e78bcdc2c74b1a92ae73ebb9ef4e34/) | `57e78bcdc2c74b1a92ae73ebb9ef4e34` |
| [Furina](https://fish.audio/m/25d0790c4c7a4064b67cff578d05c872/) | `25d0790c4c7a4064b67cff578d05c872` |
| [初音ミク](https://fish.audio/m/c382e8ca42b147c0937332d6072e1510/) | `c382e8ca42b147c0937332d6072e1510` |
| [GOJO](https://fish.audio/m/1f77c768ee8b4606b5bd35fd041c63a6/) | `1f77c768ee8b4606b5bd35fd041c63a6` |
| [神尾观铃](https://fish.audio/m/20967b3d497045b78e992924f2f05488/) | `20967b3d497045b78e992924f2f05488` |

</details>

### Seçtiğiniz sesle okuma

Yeni bir hizmetin ayarlarını ilk açtığınızda rehberin tamamı gösterilir. Güncellemeden sonra yalnızca yeni eklenen ve henüz tamamlamadığınız adımları görürsünüz. Vurgulanan ayarları doğrudan düzenleyebilir ve ipucu balonundaki açıklamayı daraltabilirsiniz.

Anahtar girmeden veya ses seçmeden adımlar arasında gezinebilir ve rehberi bitirebilirsiniz. Daha sonra kaldığınız yerden devam edebilir veya onay vererek rehberi atlayabilirsiniz. Sesli okuma için geçerli bir API anahtarı gerekir.

> [!TIP]
> **Scoped** anahtar oluştururken **Text to Speech**, [**Billing / Wallet Read**](https://docs.fish.audio/developer-guide/getting-started/api-keys-and-scopes) ve **Voice Models → Read** izinlerini açmanızı öneririz. Ekip sahibi veya yöneticisi **Customize → Billing & Compliance** altında bakiye erişimini etkinleştirebilir. Daha geniş yetkilere sahip bir **Classic** anahtar da oluşturabilirsiniz.

1. [Fish Audio API Key](https://fish.audio/app/developers/api-keys/) değerini **Hesap** bölümüne yapıştırın. Otomatik doğrulamayı bekleyin veya hemen kontrol etmek için **Doğrula** düğmesine basın.<br>
   Seslendirme için **Text to Speech** gerekir. Bakiye sorgulama ve seslere erişim isteğe bağlıdır.
2. **Ses** bölümünde istediğiniz sesi uygulamak için onay işaretine tıklayın. Ön dinleme ve beğenme isteğe bağlıdır.
3. **Dil ön ayarları** adımında **Otomatik ses seçimi** özelliğini açıp **Varsayılan ses** → **Dil ekle** yoluyla her dile ayrı bir ses atayabilirsiniz.
4. **Sentez modeli** alanında bir model seçin ve [erişim koşullarıyla maliyeti (EN)](../docs/user-guide/README.en.md#playback-and-cost) kontrol edin. Ücretli modeller için yeterli API bakiyesi gerekir.
5. **Ses çıkışı** varsayılan olarak MP3 128 kbps kullanır. Sıkıştırılmamış ses için PCM seçin. Opus için başlangıçta bit hızı otomatik seçilir.
6. Gerekirse **Prozodi** bölümünde hızı ve ses düzeyini ayarlayın.
7. **Üretim** bölümünde gecikme modunu ve diğer seçenekleri gözden geçirip **Tamamla** düğmesine basın.

STranslate’te **Fish Audio TTS** seçeneğiyle kaynak metni veya çeviriyi dinleyin. Ayarlar otomatik kaydedilir ve bir sonraki okumada uygulanır.

**Oynatmayı durdursanız bile ücret alınabilir.** Yeni okuma öncekini iptal eder. Bağlantı kesildiğinde eklenti otomatik olarak yeniden denemez veya model değiştirmez.

## Kılavuz

[Kullanım kılavuzu (İngilizce)](../docs/user-guide/README.en.md)

## Resmî Fish Audio kaynakları

[Ses topluluğu](https://fish.audio/app/discovery) · [API Key](https://fish.audio/app/developers/api-keys/) · [API belgeleri](https://docs.fish.audio) · [Fiyatlar ve sınırlar](https://docs.fish.audio/developer-guide/models-pricing/pricing-and-rate-limits)

<a name="geliştirme"></a>

## Kaynak koddan derleme

<p>
  <a href="https://dotnet.microsoft.com/"><img alt=".NET 10.0" src="https://img.shields.io/badge/.NET-10.0-512bd4?logo=dotnet&amp;logoColor=white" /></a>
  <a href="https://github.com/dotnet/wpf"><img alt="WPF Plugin" src="https://img.shields.io/badge/WPF-Plugin-005fb8?logo=data:image/svg%2Bxml;base64,PHN2ZyBmaWxsPSIjZmZmIiB4bWxucz0iaHR0cDovL3d3dy53My5vcmcvMjAwMC9zdmciIHdpZHRoPSIxNiIgaGVpZ2h0PSIxNiIgdmlld0JveD0iMCAwIDE2IDE2Ij48cGF0aCBkPSJNMCAyLjc1QzAgMS43ODQuNzg0IDEgMS43NSAxaDEyLjVjLjk2NiAwIDEuNzUuNzg0IDEuNzUgMS43NXYxMC41QTEuNzUgMS43NSAwIDAgMSAxNC4yNSAxNUgxLjc1QTEuNzUgMS43NSAwIDAgMSAwIDEzLjI1Wk0xNC41IDZoLTEzdjcuMjVjMCAuMTM4LjExMi4yNS4yNS4yNWgxMi41YS4yNS4yNSAwIDAgMCAuMjUtLjI1Wm0tNi0zLjV2Mmg2VjIuNzVhLjI1LjI1IDAgMCAwLS4yNS0uMjVaTTUgMi41djJoMnYtMlptLTMuMjUgMGEuMjUuMjUgMCAwIDAtLjI1LjI1VjQuNWgydi0yWiIvPjwvc3ZnPg%3D%3D" /></a>
  <a href="https://mise.jdx.dev/"><img alt="mise" src="https://mise-versions.jdx.dev/badge.svg" /></a>
</p>

Windows’ta depoyu klonlayın ve [derleme kılavuzundaki](CONTRIBUTING.md#prepare-and-build) adımları izleyerek mise aracını yükleyin. Depo kökünde şu komutları çalıştırın.

```text
mise run setup
mise run test
```

`mise run test` komutu Release paketini derler ve regresyon testlerini çalıştırır. Denetimler başarıyla tamamlandığında `STranslate.Plugin.Tts.FishAudio.spkg` dosyasını depo kökünde bulabilirsiniz.

## Lisans

[MIT License](../LICENSE)
