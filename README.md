# YMH219 - Face Recognition (Yüz Algılama ve Tanıma)

**Öğrenci:** Mehmet Can Cankuş
**Öğrenci No:** 240541075
**Ders:** YMH219

## Amaç

Bu proje, C# ve Windows Forms ile **OpenCV** (OpenCvSharp) kullanarak kameradan ya da bir resimden **yüz algılayan** ve kullanıcının eklediği örneklerle **yüz tanıyan** eğitim amaçlı bir masaüstü uygulaması geliştirmeyi amaçlar. Projede Haar cascade ile nesne algılama, LBPH ile yüz tanıma, görüntü ön işleme (gri tonlama, yeniden boyutlandırma, histogram eşitleme), arka planda kamera okuma, thread-safe arayüz güncellemesi (`Invoke`), `IDisposable` ile kaynak yönetimi ve hata yönetimi konuları uygulanmıştır.

## Etik Not

- Bu uygulama **yalnızca eğitim amaçlıdır**.
- Yüz örnekleri **yalnızca açıkça izin veren gönüllülerden** alınmalıdır.
- Tüm veriler **yalnızca yerel bilgisayarda** saklanır: yüz örnekleri (`Faces/`) ve eğitilen model `.gitignore` ile depodan hariç tutulmuştur; uygulama hiçbir veriyi ağ üzerinden göndermez.
- Uygulama **kişileri izinsiz takip etmek, gözetlemek veya habersiz tanımlamak için kullanılmaz.**
- Örnekleri silmek için `Faces/` klasörünü silmek yeterlidir.

## Kullanılan Teknolojiler ve NuGet Paketleri

- **C#**
- **.NET 8** (`net8.0-windows`)
- **Windows Forms** (PictureBox, GroupBox, FlowLayoutPanel, OpenFileDialog, MessageBox)
- **NuGet paketleri** (sürüm `4.13.0.20261107`):
  - [`OpenCvSharp4`](https://www.nuget.org/packages/OpenCvSharp4): OpenCV'nin .NET sarmalayıcısı (`CascadeClassifier`, `VideoCapture`, `OpenCvSharp.Face.LBPHFaceRecognizer`)
  - [`OpenCvSharp4.runtime.win`](https://www.nuget.org/packages/OpenCvSharp4.runtime.win): Windows x64 için yerel OpenCV kütüphaneleri
  - [`OpenCvSharp4.Extensions`](https://www.nuget.org/packages/OpenCvSharp4.Extensions): `Mat` → `Bitmap` dönüşümü (`BitmapConverter`)
- **Model:** [`haarcascade_frontalface_default.xml`](https://github.com/opencv/opencv/blob/4.x/data/haarcascades/haarcascade_frontalface_default.xml), OpenCV'nin resmi deposundan (Intel License Agreement, dosyanın başındaki lisans metniyle birlikte)
- **Git & GitHub** (sürüm kontrolü)

## Proje Yapısı

| Dosya / Klasör | Açıklama |
|---|---|
| `FaceRecognition/Program.cs` | Uygulamanın giriş noktası |
| `FaceRecognition/MainForm.cs` | Ana pencere: görüntü alanı, kamera/görüntü, tanıma ve veri ekleme bölümleri |
| `FaceRecognition/FaceDetector.cs` | `CascadeClassifier` ile çoklu yüz algılama ve dikdörtgenle işaretleme |
| `FaceRecognition/CameraService.cs` | `VideoCapture` ile kameradan arka planda kare okuma (`IDisposable`) |
| `FaceRecognition/FaceRecognizerService.cs` | LBPH ile eğitim/tahmin, örnek kaydetme, modeli kaydetme/yükleme |
| `FaceRecognition/Models/` | Haar cascade modeli (derlemede çıktı klasörüne kopyalanır, **depoda bulunur**) |
| `Faces/<etiket>/` | Yüz örnekleri (programın yanında oluşturulur, **depoya gönderilmez**) |

## Çalıştırma Adımları

> Bu uygulama yalnızca **Windows (x64)** üzerinde çalışır. [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) veya Visual Studio 2022 ve bir **kamera** (ya da test için resim dosyaları) gereklidir.

1. Repoyu klonlayın ve çalıştırın (NuGet paketleri otomatik indirilir):
   ```bash
   git clone https://github.com/MehmetCanCankus1/YMH219-FaceRecognition.git
   cd YMH219-FaceRecognition
   dotnet run --project FaceRecognition
   ```
   Visual Studio ile: `FaceRecognition.sln` dosyasını açıp **F5**'e basın.

2. **Görüntü kaynağı seçin:** **Kamera Başlat** (yüzler sarı dikdörtgenle algılanır) ya da **Görüntü Seç** ile bir resim açın.

3. **Önce örnek ekleyin:**
   - *Veri Ekleme* bölümüne bir **etiket** (kişi adı, örn. `Ali`) yazın.
   - Yüz görünürken **Yüz Örneği Kaydet**'e basın; farklı açı ve ifadelerle **en az 5** örnek kaydedin.
   - Aynı işlemi **en az bir kişi daha** için (örn. `Ayşe`) tekrarlayın. *Toplam en az 2 kişi gereklidir.*

4. **Sonra modeli eğitin:** **Modeli Eğit**'e basın. Yeterli örnek yoksa uygulama hangi kişide kaç örnek olduğunu göstererek uyarır. Eğitilen model kaydedilir; program yeniden açıldığında otomatik yüklenir.

5. **Sonra tanıyın:** Kamerayı başlatın ya da bir resim seçin. Her yüzün üstünde **`Ad (uzaklık)`** yazar:
   - 🟩 **Yeşil:** tanındı (uzaklık ≤ eşik)
   - 🟥 **Kırmızı:** `Bilinmiyor` (uzaklık > eşik)
   - 🟨 **Sarı:** model henüz eğitilmedi (yalnızca algılama)

   *Eşik (uzaklık)* değeri sağ panelden ayarlanabilir (varsayılan **80**). LBPH'de uzaklık ne kadar **küçükse** eşleşme o kadar iyidir.

> **Not:** Kamera açılmazsa *Ayarlar → Gizlilik ve güvenlik → Kamera* bölümünden masaüstü uygulamalarına izin verildiğinden ve kameranın başka bir program tarafından kullanılmadığından emin olun.

## Özellikler

- **Yüz algılama:** Haar cascade (`CascadeClassifier`) ile **birden fazla yüzü** aynı anda bulma ve dikdörtgenle işaretleme
- **Kamera:** `VideoCapture` ile **Başlat/Durdur**; kareler arka planda okunur ve PictureBox'a **thread-safe** (`BeginInvoke`) aktarılır, yavaş bilgisayarda kare biriktirmez
- **Görüntü Seç:** `OpenFileDialog` ile resim (jpg, png, bmp) açıp üzerinde algılama/tanıma
- **Yüz tanıma:** `LBPHFaceRecognizer` ile eğitim ve tahmin; gri tonlama + 100×100 yeniden boyutlandırma + histogram eşitleme
- Tahmin edilen **etiket ve uzaklık** değeri yüzün üstüne ve sağ paneldeki etikete yazılır; eşik üstü **"Bilinmiyor"**
- Türkçe karakterli etiketler (ş, ğ, ı…) görüntü üzerinde doğru gösterilir (metin System.Drawing ile çizilir)
- **Veri ekleme:** etiket adı + **Yüz Örneği Kaydet** (`Faces/<etiket>/`) + **Modeli Eğit**; kişi başına örnek sayısı gösterilir
- Eğitilen model diske kaydedilir ve açılışta yüklenir
- **Hata yönetimi:** model dosyası yok/bozuk, kamera açılamıyor/koptu, resim okunamıyor, yüz bulunamadı, geçersiz etiket, yetersiz örnek gibi durumlarda uygulama **çökmez**, anlaşılır mesaj gösterir

## Ekran Görüntüsü

Mac kullandığım için çalıştırıp ekran görüntüsü alamadım.

## Bilinen Sınırlamalar

- Mac kullandığım için çalıştırıp ekran görüntüsü alamadım. Proje Mac üzerinde `EnableWindowsTargeting` ayarı ile yalnızca **derlenmiştir** (`dotnet build`); kamera, yüz algılama ve tanıma Windows üzerinde çalıştırılarak **test edilmemiştir**.
- Uygulama yalnızca **Windows x64** üzerinde çalışır (`OpenCvSharp4.runtime.win` yalnızca Windows x64 için yerel kütüphane içerir; Windows Forms da Windows'a özeldir).
- **LBPH ışık ve açıya duyarlıdır:** örnekler ile tanıma anındaki ışık, yüz açısı, mesafe, gözlük/saç değişikliği farklıysa uzaklık artar ve kişi "Bilinmiyor" ya da yanlış kişi olarak tanınabilir. Daha iyi sonuç için her kişiden farklı koşullarda çok sayıda örnek alınmalı ve eşik değeri ortama göre ayarlanmalıdır.
- Haar cascade yalnızca **önden (frontal)** yüzleri iyi bulur; yandan, eğik veya kısmen kapalı yüzleri kaçırabilir, bazen yüz olmayan bölgeleri yüz sanabilir.
- LBPH, modern derin öğrenme tabanlı yöntemlere göre çok daha düşük doğruluğa sahiptir; güvenlik/kimlik doğrulama amacıyla kullanılmamalıdır.
- Model, yeni örnek eklendiğinde otomatik güncellenmez; **Modeli Eğit**'e yeniden basmak gerekir.
- Yüz örnekleri programın çalıştığı klasörde (`bin/.../Faces/`) tutulur; `dotnet clean` bu klasörü silmez ancak farklı derleme yapılandırmaları (Debug/Release) ayrı `Faces/` klasörleri kullanır.
