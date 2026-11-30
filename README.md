# YMH219 - Speech-to-Text ve Text-to-Speech Uygulaması

Ses ve metin arasında çift yönlü dönüşüm yapan Windows Forms uygulaması. Yazılan metin seçilen sesle okunur; mikrofondan alınan konuşma metne dönüştürülür. Metin okuma için iki motor birlikte kullanılır: klasik masaüstü sesleri için `System.Speech` (SAPI), **Türkçe ses** (ör. *Microsoft Tolga*) için Windows 10/11'in yeni konuşma altyapısı `Windows.Media.SpeechSynthesis`. Konuşma tanıma için varsayılan olarak çevrimdışı çalışan **Vosk** kullanılır (Türkçe model). API anahtarı gerekmez.

## Kullanılan Teknolojiler

- C# / .NET 8, Windows Forms
- NuGet: **System.Speech 8.0.0** (`SpeechSynthesizer`, `SpeechRecognitionEngine`, `DictationGrammar`)
- NuGet: **Vosk 0.3.38** (çevrimdışı konuşma tanıma, Türkçe model) ve **NAudio 2.2.1** (mikrofondan ses kaydı)
- Windows Runtime API: `Windows.Media.SpeechSynthesis`, `Windows.Media.Playback.MediaPlayer`, `Windows.Media.SpeechRecognition` (hedef çerçeve `net8.0-windows10.0.19041.0`)

## Kurulum ve Çalıştırma

1. Visual Studio 2022 (17.8 veya üstü) ve **.NET 8 SDK** kurulu olmalıdır ("Masaüstü .NET geliştirme" iş yükü).
2. Depoyu klonlayın:
   ```bash
   git clone https://github.com/MelihAhmetKocaman/YMH219-SpeechApp.git
   ```
3. `SpeechApp.sln` dosyasını Visual Studio ile açın.
   > İlk derlemede Visual Studio NuGet paketlerini (System.Speech, Vosk, NAudio) otomatik indirir. Proje **x64** olarak derlenir.
4. `F5` ile derleyip çalıştırın. (Komut satırından: `dotnet run --project SpeechApp`)
5. Konuşma tanımada ilk "Dinlemeyi Başlat"ta seçilen dilin modeli otomatik indirilir (~35 MB, bir kez).

## Temel Özellikler

**Text-to-Speech**
- Metin kutusundaki yazıyı okutma (**Oku**), **Duraklat / Devam Et**, **Durdur**, **Temizle**.
- **Türkçe okuma:** Windows'ta yüklü Türkçe ses otomatik bulunur ve varsayılan olarak seçilir. Ses listesinde SAPI ve Windows motorlarının tüm sesleri birlikte gösterilir.
- Okunan kelime metin içinde sarı ile vurgulanır.
- *İsteğe bağlı:* yüklü sesler arasından **ses seçimi**, **hız** ve **ses seviyesi** ayarı, metni `.txt` olarak kaydetme.

**Speech-to-Text**
- **Türkçe konuşma tanıma:** Varsayılan motor **Vosk**'tur; Windows'un konuşma bileşenlerine ihtiyaç duymadan, çevrimdışı çalışır. Türkçe (ve İngilizce) dil modeli ilk kullanımda otomatik indirilir (ilerleme yüzdesi gösterilir) ve `%LOCALAPPDATA%\YMH219-SpeechApp\models` klasöründe saklanır.
- Tanıma dili ve **mikrofon seçimi**, **Dinlemeyi Başlat / Durdur**, **Temizle**. Bilgisayarda varsa klasik SAPI tanıyıcısı ve Windows 10/11'in yeni tanıma altyapısı (`Windows.Media.SpeechRecognition`) da listede görünür.
- Mikrofondan alınan konuşma metin alanına eklenir; konuşulurken anlık tahmin ("Algılanıyor: ...") ve mikrofon seviyesi gösterilir.
- *İsteğe bağlı:* tanıma sonuçları **zaman damgası ve güven skoru** ile listelenir, metin `.txt` olarak kaydedilir.

**Genel**
- Alt durum çubuğunda **hangi işlemin aktif olduğu** (okuma / dinleme / beklemede) gösterilir.
- Mikrofon yoksa, erişim izni verilmemişse, model indirilemiyorsa, tanıma dili veya ses yüklü değilse anlaşılır hata mesajı verilir; uygulama kapanmaz.

## Proje Yapısı (Sınıflar)

```
SpeechApp/
├── Program.cs
├── MainForm.cs                    // İki bölümlü arayüz ve durum çubuğu
└── Services/
    ├── TextToSpeechService.cs     // ITextToSpeechService arayüzü + iki motor:
    │                              //   SapiTextToSpeechService (System.Speech)
    │                              //   WindowsTextToSpeechService (Windows.Media.SpeechSynthesis, Türkçe ses)
    └── SpeechToTextService.cs     // ISpeechToTextEngine arayüzü + üç motor:
                                   //   VoskSpeechToTextEngine (çevrimdışı, Türkçe), SapiSpeechToTextEngine,
                                   //   WindowsSpeechToTextEngine; ve bunları yöneten SpeechToTextService
```

## Ekran Görüntüleri

| | |
|---|---|
| ![Ekran görüntüsü 1](docs/screenshots/ekran1.png) | ![Ekran görüntüsü 2](docs/screenshots/ekran2.png) |

*Ekran 1: Türkçe sesle (Microsoft Tolga) metin okunurken kelime vurgusu — Ekran 2: mikrofondan Türkçe tanınan metin ve zaman damgalı sonuçlar.*

## Bilinen Sınırlamalar / Geliştirme Notları

- `System.Speech` ve Windows konuşma API'leri yalnızca **Windows**'ta çalışır.
- Vosk'un küçük Türkçe modeli hızlı ama sınırlıdır; özel isimleri (ör. kişi adları) zaman zaman yanlış tanıyabilir. Net ve tane tane konuşmak doğruluğu artırır.
- Dil modeli ilk kullanımda internetten indirilir; sonraki kullanımlarda internet gerekmez.
- Windows 11'in yeni sürümlerinde klasik masaüstü konuşma tanıma kaldırıldığından SAPI tanıyıcısı listede görünmeyebilir; bu durumda Vosk kullanılır.
- Türkçe okuma için Windows'ta Türkçe metin okuma sesi yüklü olmalıdır (Ayarlar → Saat ve dil → Konuşma → Ses ekle → Türkçe). Yüklü değilse arayüzde uyarı gösterilir ve başka bir ses kullanılır.
- Windows Ayarları → Gizlilik → Mikrofon bölümünde masaüstü uygulamalarının mikrofona erişimine izin verilmelidir. Birden fazla mikrofon varsa doğru olanı "Mikrofon" kutusundan seçin.

## Öğrenci

- **Ad Soyad:** Melih Ahmet Kocaman
- **Öğrenci No:** 250541088
- **Ders:** Nesne Tabanlı Programlama (YMH 219) — Fırat Üniversitesi
