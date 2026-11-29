using OpenCvSharp;
using CvSize = OpenCvSharp.Size; // System.Drawing.Size ile karışmasın

namespace FaceRecognition;

/// <summary>
/// Haar cascade (CascadeClassifier) ile görüntüdeki yüzleri bulur ve işaretler.
/// Birden fazla yüzü aynı anda bulabilir.
/// </summary>
public sealed class FaceDetector : IDisposable
{
    // Varsayılan model yolu: çıktı klasöründeki Models/ altı
    public static readonly string DefaultModelPath =
        Path.Combine(AppContext.BaseDirectory, "Models", "haarcascade_frontalface_default.xml");

    // Bulunacak en küçük yüz boyutu (piksel); daha küçükler gürültü sayılır
    private static readonly CvSize MinFaceSize = new(60, 60);

    private readonly CascadeClassifier cascade;
    private readonly object detectLock = new(); // CascadeClassifier thread-safe değildir
    private bool disposed;

    /// <summary>
    /// Modeli yükler. Dosya yoksa FileNotFoundException, dosya bozuksa
    /// InvalidOperationException fırlatır (mesajlar kullanıcıya gösterilebilir).
    /// </summary>
    public FaceDetector(string? modelPath = null)
    {
        string path = modelPath ?? DefaultModelPath;
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                "Yüz algılama modeli bulunamadı. 'haarcascade_frontalface_default.xml' dosyasının " +
                $"programın yanındaki Models klasöründe olduğundan emin olun.\nAranan yol: {path}", path);
        }

        cascade = new CascadeClassifier(path);
        if (cascade.Empty())
        {
            cascade.Dispose();
            throw new InvalidOperationException(
                $"Yüz algılama modeli okunamadı; dosya bozuk ya da geçersiz olabilir.\nDosya: {path}");
        }
    }

    /// <summary>
    /// Görüntüdeki tüm yüzlerin dikdörtgenlerini döndürür (yüz yoksa boş dizi).
    /// </summary>
    public Rect[] DetectFaces(Mat image)
    {
        if (image.Empty())
        {
            return Array.Empty<Rect>();
        }

        using var gray = ToGray(image);
        Cv2.EqualizeHist(gray, gray); // Işık farklarını azaltmak için histogram eşitleme

        lock (detectLock)
        {
            return cascade.DetectMultiScale(
                gray,
                scaleFactor: 1.1,     // Her adımda görüntüyü %10 küçültüp tekrar ara
                minNeighbors: 5,      // Yanlış algılamaları azaltmak için gereken komşu sayısı
                flags: HaarDetectionTypes.ScaleImage,
                minSize: MinFaceSize);
        }
    }

    /// <summary>
    /// Bulunan yüzlerin etrafına dikdörtgen çizer (görüntünün üzerine).
    /// </summary>
    public static void DrawFaces(Mat image, IEnumerable<Rect> faces, Scalar? color = null)
    {
        var lineColor = color ?? Scalar.LimeGreen;
        foreach (var face in faces)
        {
            Cv2.Rectangle(image, face, lineColor, thickness: 2);
        }
    }

    /// <summary>
    /// Renkli (BGR/BGRA) ya da gri görüntüyü gri tonlamalı yeni bir Mat'e çevirir.
    /// </summary>
    public static Mat ToGray(Mat image)
    {
        var gray = new Mat();
        switch (image.Channels())
        {
            case 1:
                image.CopyTo(gray);
                break;
            case 4:
                Cv2.CvtColor(image, gray, ColorConversionCodes.BGRA2GRAY);
                break;
            default:
                Cv2.CvtColor(image, gray, ColorConversionCodes.BGR2GRAY);
                break;
        }
        return gray;
    }

    // Model kaynaklarını serbest bırak
    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;
        cascade.Dispose();
    }
}
