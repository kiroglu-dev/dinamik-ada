# Dinamik Ada

Windows 11 için dinamik ada. Ekranın üst ortasında durur; müzik, ses düzeyi, şarj, bildirim ve zamanlayıcı gibi şeyleri gösterir, üzerine gelince büyür.

**[Windows 11 için indir (.exe)](../../releases/latest/download/DinamikAda-Kurulum-x64.exe)**  ·  [Diğer dosyalar](../../releases/latest)  ·  [English](README.en.md)

![Ada görünümü](docs/mode-island.png)

## Tasarım modları

| Ada | Çentik | Damla |
|---|---|---|
| ![Ada](docs/mode-island.png) | ![Çentik](docs/mode-notch.png) | ![Damla](docs/mode-drop.png) |

İki mod daha var: **Çizgi** boştayken incecik bir şerittir, gerektiğinde büyür. **Kart** Windows 11 tarzı az yuvarlak köşelidir.

Çentik modunda sağa ve sola ne kadar genişleyeceği ayrıca seçilir. Altı renk teması (siyah, grafit, açık, saydam, Windows rengi, albüm kapağı), boyut, genişlik, köşe, opaklık, konum ve animasyon ayarlanabilir.

![Ayarlar](docs/settings.png)

## Özellikler

- **Müzik:** kapak, ileri, geri, sarma, karıştırma, tekrar ve canlı ses dalgası. Spotify, tarayıcılar ve Windows medya oturumu kullanan diğer uygulamalarla çalışır.
- **Göstergeler:** ses, parlaklık, şarj, düşük pil, Bluetooth aygıtı ve pili, mikrofon.
- **Dosya rafı:** dosyayı veya metni adaya sürükle, sonra başka bir pencereye taşı. Kopyala ve paylaş düğmeleri vardır.
- **Kopyalananlar:** son kopyaladığın metin, bağlantı, renk, resim ve dosyalar. Tıklayınca yeniden kopyalanır, sık kullandığını sabitleyebilirsin.
- **Claude ve ChatGPT:** yaptıkları işin ilerlemesini ve mesajlarını adada gösterebilir, sana düğmeli soru sorabilirler (MCP).
- **Kendi MCP sunucun:** panelindeki bilgileri adada gör, değişince haber al. Takvimi varsa kendiliğinden eşlenir.
- **Zamanlayıcı:** geri sayım, kronometre ve pomodoro.
- **Takvim:** aylık görünüm, iCal (.ics) bağlantısından ve MCP sunucundan etkinlikler.
- **Ayna:** kameradan hızlı görünüm.
- **Sistem:** işlemci, bellek, pil ve ağ.
- **Gizlilik noktası:** kamera veya mikrofon kullanılırken uyarır, kullanan uygulamanın adını gösterir.
- **Bildirimler:** isteğe bağlı, varsayılan olarak kapalıdır.
- Müzik ve zamanlayıcı aynı anda sürerken ikincisi yanda ayrı bir baloncukta durur.
- Birden çok ekran, Türkçe ve İngilizce.

![Kopyalananlar](docs/clipboard.png)

## macOS görünümü

![macOS görünümü](docs/mac-desktop.png)

İlk açılışta kurulum ekranı gelir: **Tam macOS**, **Yalnızca ada** veya kendi seçtiğin parçalar. Sonradan **Ayarlar > macOS görünümü** ile her parça ayrı ayrı açılıp kapanır. Kapatınca Windows eski haline döner.

![Kurulum ekranı](docs/setup.png)

- **Menü çubuğu:** solda sistem menüsü, öndeki uygulamanın adı ve menüleri; sağda pil, ağ, arama ve saat. Ada, MacBook'taki gibi çentik olur. Yazı rengi duvar kâğıdına göre değişir. Ekranı kaplatılan pencereler çubuğun altında başlar.
- **Üst bar ve çentik ayarları:** bar saydam, buzlu cam, siyah veya çentikle aynı renkte olur. Katılan renk, yazı rengi, boy, simgeler, saat biçimi ve çentiğin boyu, kıvrımı, rengi ve opaklığı ayrı ayrı seçilir.

  ![Üst bar seçenekleri](docs/bar.png)
- **Dock:** görev çubuğuna sabitlediğin uygulamalarla başlar. Büyütme, açık uygulama noktaları, sürükleyerek sıralama, sağ tık menüleri, İndirilenler ve Çöp Sepeti vardır. Ana ekranda durur.
- **Denetim Merkezi:** menü çubuğundan açılır. Wi‑Fi ve Bluetooth, koyu görünüm, ekran yansıtma, parlaklık, ses ve çalan müzik. Odak ve Paylaşım, Windows'un kendi ayar sayfasını açar.
- **Arama:** menü çubuğundaki büyüteçle veya ayarlardan seçeceğin kısayolla (Alt + Boşluk, Ctrl + Boşluk) açılır. Uygulamaları, dosyaları, Windows ayarlarını ve komutları bulur, hesap yapar, web'de arar. Dosyalar Windows'un arama dizininden gelir, `Ctrl + Enter` dosyanın klasörünü açar.
- **Uygulama ekranı:** Dock'taki uygulamalar simgesiyle açılır. Bütün uygulamaları alfabetik sırayla, tam ekranda sayfa sayfa gösterir. Yazmaya başlayınca arar; tekerlek, sürükleme veya ok tuşlarıyla gezilir. Sağ tık menüsünden Dock'a eklenir veya gizlenir.
- **Masaüstü widget'ları:** saat, takvim, yaklaşan etkinlikler, hava durumu, pil, müzik, sistem ve fotoğraf. Sistem menüsündeki **Widget'ları Düzenle** ile galeri açılır, tıklayınca eklenir. Sürükleyerek taşınır, sağ tıkla boyu değişir veya kaldırılır. Pencerelerin altında durur, masaüstünü gösterince görünür kalır.
  ![Masaüstü widget'ları](docs/widgets.png)
- **Masaüstünü göster:** sistem menüsündeki komut veya `Windows + D`. İstersen ayarlardan sıcak köşeyi açarsın: fareyi sağ alt köşeye götürünce pencereler iner, yeniden götürünce geri gelir.
- **Çakışma yok:** ada, menüler, arama ve uygulama ekranından aynı anda yalnızca biri açık durur. Ada büyüyünce altına girecek menü öğeleri çekilir, küçülünce geri gelir. Widget'lar menü çubuğu ile Dock arasındaki boş alana dizilir; alan değişince kendiliğinden yer değiştirir.
- **Görev çubuğu:** Dock açıkken gizlenir. Dock kapanınca, uygulamadan çıkınca veya uygulama çökünce kendiliğinden geri gelir. Bildirim alanı simgelerine menü çubuğundaki oktan ulaşılır. Yine de geri gelmezse `DinamikAda.exe --restore-taskbar` komutu onu geri getirir.

Windows uygulamalarının kendi menüleri dışarıdan okunamaz. Bu yüzden menülerde ortak komutlar (kopyala, kaydet, yazdır gibi) bulunur ve öndeki uygulamaya kısayol olarak gönderilir.

## Yapay zekâ bağlantısı

![Yapay zekâ](docs/ai.png)

**Ayarlar > Yapay zekâ** ekranında üç **Bağla** düğmesi vardır: Claude masaüstü, Claude Code, ChatGPT masaüstü (Codex ile ortak). Düğme, adayı o uygulamanın MCP listesine ekler ve ayar dosyasının yedeğini alır. Sonra uygulamayı kapatıp aç ve örneğin "testleri çalıştır, ilerlemeyi adada göster" de.

| Araç | İşlev |
|---|---|
| `set_task` | Süren işi yüzdesiyle gösterir |
| `ask_user` | Soruyu Evet ve Hayır veya en çok üç özel düğmeyle sorar, yanıtı bekler |
| `show_message` | Kısa mesaj gösterir |
| `send_text` | Kopyalananlar listesine metin ekler, panoyu değiştirmez |
| `start_timer`, `stop_timer` | Zamanlayıcı |
| `media_control` | Oynat, duraklat, ileri, geri |
| `get_status` | Saat, çalan şarkı, zamanlayıcı, pil |

![Adada soru](docs/question.png)

Soruya yalnızca düğmeye tıklayarak yanıt verilir. Süre dolarsa veya soruyu kapatırsan yapay zekâya "onay verilmedi" denir. Bu sorular Claude veya ChatGPT'nin kendi izin pencerelerinin yerine geçmez.

Başka bir MCP istemcisi kullanıyorsan komut `DinamikAda.exe --mcp` şeklindedir (stdio). Tarayıcıdaki ChatGPT bu bilgisayara ulaşamadığı için desteklenmez.

Aynı ekrandan kendi MCP sunucunu da ekleyebilirsin (Streamable HTTP). Anahtar adresin içinde olabilir veya ayrı yazılabilir. OAuth ile giriş isteyen sunucular henüz desteklenmez. Ada yalnızca okuyan araçları çalıştırır, takvim dışında girdi isteyenleri göstermez. **İzle** dediğin sonuca beş dakikada bir bakar.

Sunucuda `list_events` gibi bir takvim aracı veya türleri arasında `event` olan genel bir listeleme aracı varsa etkinlikler Takvim sekmesine kendiliğinden gelir ve 15 dakikada bir yenilenir. Ada takvimi değiştirmez. Eşleme ayarlardan kapatılabilir.

## Kurulum

[Kurulum dosyasını indir](../../releases/latest/download/DinamikAda-Kurulum-x64.exe) ve çalıştır. Yönetici izni ve .NET gerekmez. Kurmadan kullanmak için [zip'i indir](../../releases/latest/download/DinamikAda-x64.zip).

Uygulama imzalı olmadığı için Windows ilk açılışta SmartScreen uyarısı gösterebilir. **Ek bilgi > Yine de çalıştır** ile açılır.

## Kullanım

| İşlem | Sonuç |
|---|---|
| Üzerine gel veya tıkla | Ada açılır |
| Fare tekerleği | Ses düzeyi |
| Dosya sürükle | Dosya rafı açılır |
| Sağ tık | Ayarlar |

## Gizlilik

- Hesap, telemetri ve reklam yoktur. İnternete yalnızca eklediğin takvimi, MCP sunucularını ve yazdığın şehrin hava durumunu okumak için çıkar. Hava verisi [Open-Meteo.com](https://open-meteo.com/)'dan gelir (CC BY 4.0), konumun okunmaz.
- Kopyalananlar listesi bellekte durur ve uygulama kapanınca silinir. Yalnızca sabitlediğin metinler, şifreli olarak diske yazılır. Parola yöneticilerinin gizli işaretlediği içerik hiç okunmaz. Özellik kapatılabilir.
- Yapay zekâ erişimi sen bağlayana kadar kapalıdır. Ağ kapısı açılmaz, yalnızca aynı Windows kullanıcısı bağlanabilir. Bağlı uygulama kopyaladıklarını, dosyalarını, takvimini ve bildirimlerini göremez.
- Ses dalgası hoparlör çıkışını yalnızca müzik çalarken dinler. Ses kaydedilmez.
- Menülerin buzlu cam arka planı için ekranın küçültülmüş bir görüntüsü alınır. Yalnızca bellekte durur ve menü kapanınca silinir.
- Kamera yalnızca ayna sekmesi açıkken çalışır. Görüntü kaydedilmez.
- Takvim bağlantısı, MCP adresleri ve anahtarları diskte Windows hesabına bağlı olarak şifrelenir.
- Ayarlar ve günlük `%APPDATA%\DinamikAda` klasöründedir.

## Bilinen sınırlar

- iPhone'daki Canlı Etkinlikler (yemek siparişi, maç skoru) yoktur, çünkü Windows'ta uygulamaların bunu paylaştığı bir sistem bulunmaz.
- AirDrop ve telefon aramaları yoktur. Dosya göndermek için raftaki **Paylaş** düğmesi Windows paylaşım penceresini açar.
- Parlaklık yalnızca Windows'un denetleyebildiği ekranlarda, genellikle dizüstü ekranında çalışır.
- Bluetooth pil düzeyi yalnızca aygıt bunu Windows'a bildiriyorsa görünür.
- Windows kendi bildirim penceresini göstermeye devam eder. İstemezsen Rahatsız Etmeyin'i aç.
- Windows'un ses göstergesini gizleme, belgelenmemiş bir pencere adına dayanır. Bir Windows güncellemesi bunu bozarsa yalnızca iki gösterge birden görünür.

## Geliştirme

Windows 11 ve [.NET 10 SDK](https://dotnet.microsoft.com/download) gerekir.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Testleri çalıştırır ve `dist` klasörüne çalışmaya hazır sürümü koyar.

| Klasör | İçerik |
|---|---|
| `src/DinamikAda/Core` | Ayarlar, yay fiziği, bilgi kuyruğu, zamanlayıcı, takvim okuyucu, MCP, pano geçmişi, biçim hesabı |
| `src/DinamikAda/Services` | Windows ile konuşan parçalar |
| `src/DinamikAda/UI` | Ada penceresi, sekmeler, ayarlar |
| `tests` | Birim testleri |

Geliştirici komutları gerçek ayarlara dokunmaz:

| Komut | İşlev |
|---|---|
| `DinamikAda.exe --shots KLASÖR` | Bütün tasarım ve sekmeleri resim olarak çizer |
| `DinamikAda.exe --stress 40 rapor.txt` | Adayı rastgele zorlar, hata ve sızıntı arar |
| `DinamikAda.exe --load 5 rapor.txt` | Özelliklerin işlemci yükünü ayrı ayrı ölçer |

Yeni sürüm yayınlamak için `v1.0.0` gibi bir etiket gönder. GitHub Actions paketleri ve kurulum dosyasını hazırlar.

## Lisans

[MIT](LICENSE). Ses için [NAudio](https://github.com/naudio/NAudio) (MIT) kullanılır.

Bu proje Apple ile bağlantılı değildir.
