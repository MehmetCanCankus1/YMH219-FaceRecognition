using OpenCvSharp;

namespace FaceRecognition;

/// <summary>
/// Kameradan (VideoCapture) arka planda sürekli kare okur.
/// DİKKAT: Olaylar arka plan thread'inden gelir; form Invoke kullanmalıdır.
/// </summary>
public sealed class CameraService : IDisposable
{
    // Art arda bu kadar boş kare gelirse kamera bağlantısı koptu sayılır
    private const int MaxEmptyFrames = 50;

    private VideoCapture? capture;
    private CancellationTokenSource? cancellation;
    private Task? readLoop;
    private bool disposed;

    public bool IsRunning => readLoop != null && !readLoop.IsCompleted;

    // Yeni kare geldi. Mat yalnızca olay süresince geçerlidir; saklanacaksa Clone() yapılmalı.
    public event Action<Mat>? FrameCaptured;

    // Kamera okuma hatası ile durdu (örn. kamera çıkarıldı)
    public event Action<string>? CameraError;

    /// <summary>
    /// Kamerayı açar ve kare okumaya başlar.
    /// Kamera açılamazsa InvalidOperationException fırlatır.
    /// </summary>
    public void Start(int cameraIndex = 0)
    {
        if (IsRunning)
        {
            return;
        }

        var newCapture = new VideoCapture(cameraIndex);
        if (!newCapture.IsOpened())
        {
            newCapture.Dispose();
            throw new InvalidOperationException(
                "Kamera açılamadı. Bir kameranın bağlı olduğunu, başka bir programın kullanmadığını " +
                "ve Windows Ayarlar > Gizlilik > Kamera bölümünde masaüstü uygulamalarına izin verildiğini kontrol edin.");
        }

        capture = newCapture;
        cancellation = new CancellationTokenSource();
        var token = cancellation.Token;
        readLoop = Task.Run(() => ReadLoop(newCapture, token), token);
    }

    // Arka planda kare okuma döngüsü
    private void ReadLoop(VideoCapture activeCapture, CancellationToken token)
    {
        using var frame = new Mat();
        int emptyCount = 0;

        while (!token.IsCancellationRequested)
        {
            bool ok;
            try
            {
                ok = activeCapture.Read(frame);
            }
            catch (Exception ex) when (ex is OpenCVException or ObjectDisposedException)
            {
                CameraError?.Invoke($"Kameradan görüntü okunamadı: {ex.Message}");
                return;
            }

            if (!ok || frame.Empty())
            {
                // Kamera açılışta birkaç boş kare verebilir; çok uzun sürerse bağlantı kopmuştur
                if (++emptyCount >= MaxEmptyFrames)
                {
                    CameraError?.Invoke("Kameradan görüntü gelmiyor. Kamera çıkarılmış ya da başka bir programca kullanılıyor olabilir.");
                    return;
                }
                Thread.Sleep(20);
                continue;
            }

            emptyCount = 0;
            FrameCaptured?.Invoke(frame);
        }
    }

    // Kare okumayı durdur ve kamerayı serbest bırak
    public void Stop()
    {
        cancellation?.Cancel();
        try
        {
            readLoop?.Wait(TimeSpan.FromSeconds(2)); // Döngünün bitmesini kısa süre bekle
        }
        catch (AggregateException)
        {
            // Döngüdeki hata zaten CameraError ile bildirildi
        }

        capture?.Release();
        capture?.Dispose();
        capture = null;
        cancellation?.Dispose();
        cancellation = null;
        readLoop = null;
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        Stop();
    }
}
