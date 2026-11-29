using OpenCvSharp;
using OpenCvSharp.Extensions;

namespace FaceRecognition;

/// <summary>
/// Ana pencere: solda görüntü (kamera ya da seçilen resim), sağda kontroller.
/// </summary>
public class MainForm : Form
{
    private readonly FaceDetector? detector; // Model yüklenemezse null kalır
    private readonly CameraService camera = new();
    private readonly FaceRecognizerService recognizer = new();

    // Bir yüz için çizilecek bilgi: dikdörtgen, üstüne yazılacak metin, renk
    private sealed record FaceAnnotation(Rect Box, string Text, Color Color);

    // Bir karenin işlenme sonucu
    private sealed record FrameResult(List<FaceAnnotation> Faces, string Summary);

    // Bir kare ekrana henüz aktarılmadıysa yenisi işlenmez (kuyruk birikmesin)
    private int frameInFlight;

    // Örnek kaydetmek için son ham (çizimsiz) görüntü: kamera karesi ya da seçilen resim
    private Mat? lastImage;
    private readonly object lastImageLock = new();

    // Arayüz elemanları
    private readonly PictureBox pictureBox;
    private readonly Button cameraStartButton;
    private readonly Button cameraStopButton;
    private readonly Button openImageButton;
    private readonly Label faceCountLabel;
    private readonly Label statusLabel;
    private readonly Label recognizedLabel;
    private readonly Label modelInfoLabel;
    private readonly NumericUpDown thresholdInput;
    private readonly TextBox labelTextBox;
    private readonly Button saveSampleButton;
    private readonly Button trainButton;
    private readonly Label samplesLabel;

    public MainForm()
    {
        // Pencere ayarları
        Text = "Face Recognition - YMH219";
        ClientSize = new System.Drawing.Size(1040, 720);
        MinimumSize = new System.Drawing.Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;

        // Solda görüntü alanı
        pictureBox = new PictureBox
        {
            Dock = DockStyle.Fill,
            SizeMode = PictureBoxSizeMode.Zoom, // Oranı koruyarak sığdır
            BackColor = Color.Black
        };

        // Sağda kontrol paneli (yukarıdan aşağı)
        var sidePanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Right,
            Width = 280,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            AutoScroll = true,
            Padding = new Padding(10)
        };

        var sourceGroup = MakeGroup("Görüntü Kaynağı", 150);
        cameraStartButton = MakeButton("Kamera Başlat");
        cameraStopButton = MakeButton("Kamera Durdur");
        openImageButton = MakeButton("Görüntü Seç");
        AddToGroup(sourceGroup, cameraStartButton, cameraStopButton, openImageButton);

        // Tanıma bölümü: sonuç, eşik değeri, model bilgisi
        var recognitionGroup = MakeGroup("Tanıma (LBPH)", 170);
        recognizedLabel = new Label { AutoSize = true, MaximumSize = new System.Drawing.Size(225, 0), Font = new Font(Font.FontFamily, 11, FontStyle.Bold) };
        var thresholdRow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 6, 0, 0) };
        thresholdInput = new NumericUpDown { Minimum = 10, Maximum = 300, Increment = 5, Value = (decimal)recognizer.Threshold, Width = 70 };
        thresholdRow.Controls.Add(new Label { Text = "Eşik (uzaklık):", AutoSize = true, Margin = new Padding(3, 6, 3, 3) });
        thresholdRow.Controls.Add(thresholdInput);
        modelInfoLabel = new Label { AutoSize = true, MaximumSize = new System.Drawing.Size(225, 0), ForeColor = Color.DimGray, Margin = new Padding(3, 6, 3, 3) };
        AddToGroup(recognitionGroup, recognizedLabel, thresholdRow, modelInfoLabel);
        thresholdInput.ValueChanged += (_, _) => recognizer.Threshold = (double)thresholdInput.Value;

        // Veri ekleme bölümü: etiket adı, örnek kaydet, modeli eğit
        var dataGroup = MakeGroup("Veri Ekleme", 270);
        labelTextBox = new TextBox { Width = 225, MaxLength = 30, PlaceholderText = "Etiket (kişi) adı, örn. Ali" };
        saveSampleButton = MakeButton("Yüz Örneği Kaydet");
        trainButton = MakeButton("Modeli Eğit");
        samplesLabel = new Label { AutoSize = true, MaximumSize = new System.Drawing.Size(225, 0), Margin = new Padding(3, 6, 3, 3) };
        var consentLabel = new Label
        {
            Text = "Yalnızca izin veren gönüllülerin yüzlerini kaydedin. Örnekler yalnızca bu bilgisayarda saklanır.",
            AutoSize = true,
            MaximumSize = new System.Drawing.Size(225, 0),
            ForeColor = Color.DimGray,
            Margin = new Padding(3, 6, 3, 3)
        };
        AddToGroup(dataGroup, labelTextBox, saveSampleButton, trainButton, samplesLabel, consentLabel);
        saveSampleButton.Click += (_, _) => SaveSample();
        trainButton.Click += async (_, _) => await TrainModelAsync();

        faceCountLabel = new Label { AutoSize = true, Font = new Font(Font.FontFamily, 11, FontStyle.Bold), Margin = new Padding(3, 10, 3, 3) };
        statusLabel = new Label { AutoSize = true, MaximumSize = new System.Drawing.Size(250, 0), Margin = new Padding(3, 6, 3, 3) };

        sidePanel.Controls.AddRange(new Control[] { sourceGroup, recognitionGroup, dataGroup, faceCountLabel, statusLabel });

        Controls.Add(pictureBox);
        Controls.Add(sidePanel);

        // Olaylar
        cameraStartButton.Click += (_, _) => StartCamera();
        cameraStopButton.Click += (_, _) => StopCamera();
        openImageButton.Click += (_, _) => OpenImage();
        camera.FrameCaptured += OnFrameCaptured;                       // arka plan thread'i
        camera.CameraError += message => RunOnUi(() => OnCameraError(message));

        // Yüz algılama modelini yükle; başarısız olursa görüntü yine gösterilir ama yüz aranmaz
        try
        {
            detector = new FaceDetector();
            SetStatus("Hazır. Kamerayı başlatın ya da bir görüntü seçin.");
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidOperationException
                                       or DllNotFoundException or TypeInitializationException)
        {
            detector = null;
            SetStatus("Yüz algılama kapalı: model yüklenemedi.");
            MessageBox.Show(this, ex.Message, "Yüz algılama modeli", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        // Daha önce eğitilmiş model varsa yükle
        recognizer.TryLoadSavedModel();
        UpdateModelInfo();
        UpdateSampleCounts();

        UpdateFaceCount(0);
        recognizedLabel.Text = "Tanınan: -";
        UpdateButtons();
    }

    // ---------- Yardımcılar ----------

    private static GroupBox MakeGroup(string text, int height) =>
        new() { Text = text, Width = 250, Height = height, Padding = new Padding(8) };

    private static Button MakeButton(string text) =>
        new() { Text = text, Width = 225, Height = 32, Margin = new Padding(3, 3, 3, 4) };

    // GroupBox içine kontrolleri alt alta diz
    private static void AddToGroup(GroupBox group, params Control[] controls)
    {
        var flow = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        flow.Controls.AddRange(controls);
        group.Controls.Add(flow);
    }

    /// <summary>
    /// Verilen işi arayüz (UI) thread'inde çalıştırır. Kamera kareleri arka plan
    /// thread'inden gelir; kontroller yalnızca UI thread'inden güncellenmelidir.
    /// İş çalıştırıldıysa ya da sıraya alındıysa true döndürür.
    /// </summary>
    private bool RunOnUi(Action action)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return false;
        }

        try
        {
            if (InvokeRequired)
            {
                BeginInvoke(action);
            }
            else
            {
                action();
            }
            return true;
        }
        catch (Exception ex) when (ex is ObjectDisposedException or InvalidOperationException)
        {
            return false; // Pencere tam bu sırada kapanıyorsa yok say
        }
    }

    private void SetStatus(string text) => statusLabel.Text = text;

    private void UpdateFaceCount(int count) => faceCountLabel.Text = $"Bulunan yüz: {count}";

    private void UpdateButtons()
    {
        bool running = camera.IsRunning;
        cameraStartButton.Enabled = !running;
        cameraStopButton.Enabled = running;
    }

    // Görüntüyü PictureBox'a koy ve eskisini serbest bırak (bellek sızıntısı olmasın)
    private void ShowBitmap(Bitmap bitmap)
    {
        var old = pictureBox.Image;
        pictureBox.Image = bitmap;
        old?.Dispose();
    }

    // ---------- Görüntü işleme ----------

    /// <summary>
    /// Görüntüdeki yüzleri bulur, model eğitildiyse her yüzü tanır ve dikdörtgenleri çizer.
    /// Arka plan thread'inden de çağrılabilir (arayüze dokunmaz).
    /// </summary>
    private FrameResult ProcessImage(Mat image)
    {
        var result = new List<FaceAnnotation>();
        if (detector == null)
        {
            return new FrameResult(result, "Yüz algılama kapalı");
        }

        var faces = detector.DetectFaces(image);
        bool trained = recognizer.IsTrained;

        foreach (var face in faces)
        {
            if (!trained)
            {
                result.Add(new FaceAnnotation(face, "Yüz", Color.Gold)); // Model yok: sadece algıla
                continue;
            }

            using var region = new Mat(image, face);              // Yüz bölgesi (kopyalamadan)
            using var prepared = FaceRecognizerService.Preprocess(region);
            var prediction = recognizer.Predict(prepared);
            if (prediction == null)
            {
                result.Add(new FaceAnnotation(face, "Yüz", Color.Gold));
                continue;
            }

            string text = $"{prediction.Label} ({prediction.Distance:0.0})";
            result.Add(new FaceAnnotation(face, text, prediction.IsKnown ? Color.LimeGreen : Color.Red));
        }

        // Dikdörtgenler OpenCV ile çizilir
        foreach (var annotation in result)
        {
            var c = annotation.Color;
            Cv2.Rectangle(image, annotation.Box, new Scalar(c.B, c.G, c.R), thickness: 2);
        }

        string summary = result.Count == 0
            ? "Tanınan: -"
            : !trained
                ? "Tanınan: model eğitilmedi"
                : "Tanınan: " + string.Join(", ", result.Select(a => a.Text));
        return new FrameResult(result, summary);
    }

    /// <summary>
    /// Mat'i Bitmap'e çevirir ve etiket metinlerini yüzlerin üstüne yazar.
    /// Metin System.Drawing ile yazılır çünkü OpenCV'nin PutText'i Türkçe karakterleri (ş, ğ, ı) çizemez.
    /// </summary>
    private static Bitmap Render(Mat image, FrameResult result)
    {
        var bitmap = BitmapConverter.ToBitmap(image);
        if (result.Faces.Count == 0)
        {
            return bitmap;
        }

        using var g = Graphics.FromImage(bitmap);
        float fontSize = Math.Max(16f, image.Width / 40f); // Büyük görüntüde büyük yazı
        using var font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Pixel);

        foreach (var annotation in result.Faces)
        {
            var textSize = g.MeasureString(annotation.Text, font);
            float x = annotation.Box.X;
            float y = Math.Max(0, annotation.Box.Y - textSize.Height - 2); // Dikdörtgenin hemen üstü

            using var background = new SolidBrush(annotation.Color);
            g.FillRectangle(background, x, y, textSize.Width, textSize.Height);
            g.DrawString(annotation.Text, font, Brushes.Black, x, y);
        }
        return bitmap;
    }

    // Model durumunu yan panelde göster
    private void UpdateModelInfo()
    {
        modelInfoLabel.Text = recognizer.IsTrained
            ? $"Model eğitili: {string.Join(", ", recognizer.TrainedLabels)}"
            : "Model henüz eğitilmedi. Yüzler yalnızca algılanır (sarı).";
    }

    // ---------- Kamera ----------

    private void StartCamera()
    {
        try
        {
            SetStatus("Kamera açılıyor...");
            statusLabel.Refresh(); // Kamera açılırken (1-2 sn) yazı hemen görünsün
            camera.Start();
            SetStatus("Kamera çalışıyor.");
        }
        catch (Exception ex) when (ex is InvalidOperationException or OpenCVException
                                       or DllNotFoundException or TypeInitializationException)
        {
            SetStatus("Kamera açılamadı.");
            MessageBox.Show(this, ex.Message, "Kamera", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        UpdateButtons();
    }

    private void StopCamera()
    {
        camera.Stop();
        SetStatus("Kamera durduruldu.");
        UpdateButtons();
    }

    // Kameradan yeni kare geldi (ARKA PLAN thread'i)
    private void OnFrameCaptured(Mat frame)
    {
        // Önceki kare hâlâ ekrana aktarılmayı bekliyorsa bu kareyi atla
        if (Interlocked.CompareExchange(ref frameInFlight, 1, 0) != 0)
        {
            return;
        }

        try
        {
            SetLastImage(frame);                    // Örnek kaydı için çizimsiz kopya
            using var work = frame.Clone();
            var result = ProcessImage(work);        // Ağır iş arka planda yapılır
            var bitmap = Render(work, result);

            bool queued = RunOnUi(() =>
            {
                ShowBitmap(bitmap);
                UpdateFaceCount(result.Faces.Count);
                recognizedLabel.Text = result.Summary;
                Interlocked.Exchange(ref frameInFlight, 0);
            });

            // Ekrana aktarılamadıysa (pencere kapanıyor) bitmap'i ve bayrağı burada bırak
            if (!queued)
            {
                bitmap.Dispose();
                Interlocked.Exchange(ref frameInFlight, 0);
            }
        }
        catch (Exception ex) when (ex is OpenCVException or ArgumentException)
        {
            Interlocked.Exchange(ref frameInFlight, 0); // Bozuk kare: atla
        }
    }

    // Kamera okuma hatası ile durdu
    private void OnCameraError(string message)
    {
        camera.Stop();
        UpdateButtons();
        SetStatus("Kamera durdu.");
        MessageBox.Show(this, message, "Kamera", MessageBoxButtons.OK, MessageBoxIcon.Warning);
    }

    // ---------- Görüntü seçme ----------

    private void OpenImage()
    {
        using var dialog = new OpenFileDialog
        {
            Title = "Görüntü Seç",
            Filter = "Resim dosyaları (*.jpg;*.jpeg;*.png;*.bmp)|*.jpg;*.jpeg;*.png;*.bmp|Tüm dosyalar (*.*)|*.*"
        };
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        // Seçilen resim gösterilecekse kamera durdurulur
        if (camera.IsRunning)
        {
            StopCamera();
        }

        try
        {
            // Cv2.ImRead Türkçe karakterli yollarda sorun çıkarabildiği için dosya baytlarından okunur
            byte[] bytes = File.ReadAllBytes(dialog.FileName);
            using var image = Cv2.ImDecode(bytes, ImreadModes.Color);
            if (image.Empty())
            {
                throw new InvalidDataException("Dosya bir resim olarak okunamadı.");
            }

            SetLastImage(image);                    // Örnek kaydı için çizimsiz kopya
            var result = ProcessImage(image);
            ShowBitmap(Render(image, result));
            UpdateFaceCount(result.Faces.Count);
            recognizedLabel.Text = result.Summary;
            SetStatus($"Görüntü: {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OpenCVException)
        {
            MessageBox.Show(this, $"Görüntü açılamadı:\n{ex.Message}", "Görüntü Seç",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // ---------- Veri ekleme ve eğitim ----------

    // Son ham görüntüyü sakla (eski kopyayı serbest bırak)
    private void SetLastImage(Mat image)
    {
        var copy = image.Clone();
        lock (lastImageLock)
        {
            lastImage?.Dispose();
            lastImage = copy;
        }
    }

    // "Yüz Örneği Kaydet": görüntüdeki yüzü seçili etiketin klasörüne kaydet
    private void SaveSample()
    {
        string label = labelTextBox.Text.Trim();
        if (label.Length == 0)
        {
            Warn("Etiket gerekli", "Önce örneğin kime ait olduğunu belirten bir etiket (kişi adı) yazın.");
            labelTextBox.Focus();
            return;
        }
        if (detector == null)
        {
            Warn("Yüz algılama kapalı", "Yüz algılama modeli yüklenemediği için örnek kaydedilemiyor.");
            return;
        }

        // Son görüntünün kopyasını al (kamera bu sırada yeni kare yazabilir)
        Mat? snapshot;
        lock (lastImageLock)
        {
            snapshot = lastImage?.Clone();
        }
        if (snapshot == null)
        {
            Warn("Görüntü yok", "Önce kamerayı başlatın ya da bir görüntü seçin.");
            return;
        }

        using (snapshot)
        {
            var faces = detector.DetectFaces(snapshot);
            if (faces.Length == 0)
            {
                Warn("Yüz bulunamadı", "Görüntüde yüz bulunamadı. Yüzünüzü kameraya düz ve iyi ışıkta tutup tekrar deneyin.");
                return;
            }

            // Birden fazla yüz varsa en büyüğü (kameraya en yakın olan) kaydedilir
            var face = faces.OrderByDescending(f => f.Width * f.Height).First();

            try
            {
                using var region = new Mat(snapshot, face);
                using var prepared = FaceRecognizerService.Preprocess(region);
                FaceRecognizerService.SaveSample(label, prepared);
            }
            catch (ArgumentException ex)
            {
                Warn("Geçersiz etiket", ex.Message);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OpenCVException)
            {
                Warn("Kaydedilemedi", $"Yüz örneği kaydedilemedi:\n{ex.Message}");
                return;
            }

            int count = UpdateSampleCounts().GetValueOrDefault(label);
            string note = faces.Length > 1 ? $" ({faces.Length} yüzden en büyüğü)" : "";
            string need = count < FaceRecognizerService.MinSamplesPerLabel
                ? $" En az {FaceRecognizerService.MinSamplesPerLabel} örnek önerilir."
                : "";
            SetStatus($"'{label}' için örnek kaydedildi{note}. Toplam: {count}.{need}");
        }
    }

    // "Modeli Eğit": örneklerle LBPH modelini arka planda eğit
    private async Task TrainModelAsync()
    {
        trainButton.Enabled = false;
        SetStatus("Model eğitiliyor...");
        try
        {
            var (labels, samples) = await Task.Run(() => recognizer.Train()); // Arayüz donmasın
            UpdateModelInfo();

            // Az örnekli kişiler eğitime alınmaz; kullanıcıya söyle
            var skipped = UpdateSampleCounts()
                .Where(c => c.Value < FaceRecognizerService.MinSamplesPerLabel)
                .Select(c => $"{c.Key} ({c.Value})")
                .ToList();
            string skippedNote = skipped.Count == 0
                ? ""
                : $"\n\nYetersiz örnek nedeniyle atlananlar: {string.Join(", ", skipped)}";

            SetStatus($"Model eğitildi: {labels} kişi, {samples} örnek.");
            MessageBox.Show(this, $"Model eğitildi.\n\nKişi sayısı: {labels}\nÖrnek sayısı: {samples}{skippedNote}",
                "Modeli Eğit", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
        catch (InvalidOperationException ex)
        {
            // Yeterli örnek yok: ne eksik olduğunu göster
            SetStatus("Eğitim yapılamadı: yeterli örnek yok.");
            Warn("Yeterli örnek yok", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OpenCVException
                                       or DllNotFoundException or TypeInitializationException)
        {
            SetStatus("Eğitim sırasında hata oluştu.");
            Warn("Eğitim hatası", $"Model eğitilemedi:\n{ex.Message}");
        }
        finally
        {
            trainButton.Enabled = true;
        }
    }

    // Kişi başına örnek sayılarını yan panelde göster ve döndür
    private Dictionary<string, int> UpdateSampleCounts()
    {
        var counts = FaceRecognizerService.CountSamples();
        samplesLabel.Text = counts.Count == 0
            ? $"Henüz örnek yok. En az {FaceRecognizerService.MinLabels} kişi için " +
              $"kişi başına {FaceRecognizerService.MinSamplesPerLabel}+ örnek kaydedin."
            : "Örnekler:\n" + string.Join("\n", counts.Select(c =>
                $"  • {c.Key}: {c.Value}{(c.Value < FaceRecognizerService.MinSamplesPerLabel ? " (az)" : "")}"));
        return counts;
    }

    private void Warn(string title, string text) =>
        MessageBox.Show(this, text, title, MessageBoxButtons.OK, MessageBoxIcon.Warning);

    // Pencere kapanırken kamerayı ve modelleri serbest bırak
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        camera.FrameCaptured -= OnFrameCaptured;
        camera.Dispose();
        detector?.Dispose();
        recognizer.Dispose();
        lock (lastImageLock)
        {
            lastImage?.Dispose();
            lastImage = null;
        }
        pictureBox.Image?.Dispose();
        base.OnFormClosing(e);
    }
}
