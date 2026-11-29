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

    // Bir kare ekrana henüz aktarılmadıysa yenisi işlenmez (kuyruk birikmesin)
    private int frameInFlight;

    // Arayüz elemanları
    private readonly PictureBox pictureBox;
    private readonly Button cameraStartButton;
    private readonly Button cameraStopButton;
    private readonly Button openImageButton;
    private readonly Label faceCountLabel;
    private readonly Label statusLabel;

    public MainForm()
    {
        // Pencere ayarları
        Text = "Face Recognition - YMH219";
        ClientSize = new System.Drawing.Size(1000, 620);
        MinimumSize = new System.Drawing.Size(900, 560);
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

        faceCountLabel = new Label { AutoSize = true, Font = new Font(Font.FontFamily, 11, FontStyle.Bold), Margin = new Padding(3, 10, 3, 3) };
        statusLabel = new Label { AutoSize = true, MaximumSize = new System.Drawing.Size(250, 0), Margin = new Padding(3, 6, 3, 3) };

        sidePanel.Controls.AddRange(new Control[] { sourceGroup, faceCountLabel, statusLabel });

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

        UpdateFaceCount(0);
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

    // Görüntüdeki yüzleri bul ve işaretle; bulunan yüz sayısını döndür
    private int ProcessImage(Mat image)
    {
        if (detector == null)
        {
            return 0;
        }

        var faces = detector.DetectFaces(image);
        FaceDetector.DrawFaces(image, faces);
        return faces.Length;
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
            using var work = frame.Clone();
            int count = ProcessImage(work);         // Ağır iş arka planda yapılır
            var bitmap = BitmapConverter.ToBitmap(work);

            bool queued = RunOnUi(() =>
            {
                ShowBitmap(bitmap);
                UpdateFaceCount(count);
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

            int count = ProcessImage(image);
            ShowBitmap(BitmapConverter.ToBitmap(image));
            UpdateFaceCount(count);
            SetStatus($"Görüntü: {Path.GetFileName(dialog.FileName)}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or OpenCVException)
        {
            MessageBox.Show(this, $"Görüntü açılamadı:\n{ex.Message}", "Görüntü Seç",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    // Pencere kapanırken kamerayı ve modeli serbest bırak
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        camera.FrameCaptured -= OnFrameCaptured;
        camera.Dispose();
        detector?.Dispose();
        pictureBox.Image?.Dispose();
        base.OnFormClosing(e);
    }
}
