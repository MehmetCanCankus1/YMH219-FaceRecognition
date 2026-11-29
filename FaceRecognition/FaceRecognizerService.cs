using OpenCvSharp;
using OpenCvSharp.Face;
using CvSize = OpenCvSharp.Size; // System.Drawing.Size ile karışmasın

namespace FaceRecognition;

/// <summary>
/// Tahmin sonucu: etiket adı, LBPH uzaklığı (küçük = daha benzer) ve tanınıp tanınmadığı.
/// </summary>
public record FacePrediction(string Label, double Distance, bool IsKnown);

/// <summary>
/// LBPH (Local Binary Patterns Histograms) ile yüz tanıma.
/// Örnekler Faces/&lt;etiket&gt;/ klasörlerinden okunur; eğitilen model Faces/ altına kaydedilir.
/// </summary>
public sealed class FaceRecognizerService : IDisposable
{
    // Tüm yüz örnekleri bu boyuta getirilir (LBPH aynı boyutta görüntü ister)
    public static readonly CvSize FaceSize = new(100, 100);

    // Eğitim için en az kaç farklı kişi ve kişi başına en az kaç örnek gerekir
    public const int MinLabels = 2;
    public const int MinSamplesPerLabel = 5;

    // Yüz örneklerinin klasörü (programın yanında); .gitignore'da olduğu için depoya gönderilmez
    public static readonly string FacesRoot = Path.Combine(AppContext.BaseDirectory, "Faces");
    private static readonly string ModelPath = Path.Combine(FacesRoot, "face_model.yml");
    private static readonly string LabelsPath = Path.Combine(FacesRoot, "labels.txt");

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp" };

    private LBPHFaceRecognizer? recognizer;
    private Dictionary<int, string> labelNames = new(); // Sayısal etiket -> kişi adı
    private readonly object recognizerLock = new();     // Kamera thread'i ile UI aynı anda kullanmasın
    private bool disposed;

    // Uzaklık bu değerin ÜSTÜNDEYSE yüz "Bilinmiyor" sayılır (LBPH'de tipik iyi eşleşme: 30-80)
    public double Threshold { get; set; } = 80;

    public bool IsTrained
    {
        get { lock (recognizerLock) { return recognizer != null; } }
    }

    // Eğitilmiş kişi adları
    public IReadOnlyCollection<string> TrainedLabels
    {
        get { lock (recognizerLock) { return labelNames.Values.ToList(); } }
    }

    /// <summary>
    /// Yüz bölgesini tanıma için hazırlar: gri tonlama + 100x100 boyut + histogram eşitleme.
    /// Hem eğitimde hem tahminde aynı işlem yapılmalıdır.
    /// </summary>
    public static Mat Preprocess(Mat faceRegion)
    {
        using var gray = FaceDetector.ToGray(faceRegion);
        var resized = new Mat();
        Cv2.Resize(gray, resized, FaceSize, interpolation: InterpolationFlags.Area);
        Cv2.EqualizeHist(resized, resized);
        return resized;
    }

    /// <summary>
    /// Hazırlanmış yüz görüntüsünü Faces/&lt;etiket&gt;/ altına PNG olarak kaydeder.
    /// Etiket adı geçersizse ArgumentException fırlatır. Kaydedilen dosyanın yolunu döndürür.
    /// </summary>
    public static string SaveSample(string label, Mat preparedFace)
    {
        label = label.Trim();
        if (label.Length == 0)
        {
            throw new ArgumentException("Etiket adı boş olamaz.");
        }
        if (label.Length > 30 || label.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || label.StartsWith('.'))
        {
            throw new ArgumentException(
                "Etiket adı en fazla 30 karakter olmalı ve \\ / : * ? \" < > | gibi karakterler içermemelidir.");
        }

        string dir = Path.Combine(FacesRoot, label);
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, $"{DateTime.Now:yyyyMMdd_HHmmss_fff}.png");

        // Cv2.ImWrite Türkçe karakterli yollarda sorun çıkarabildiği için önce belleğe kodlanır
        Cv2.ImEncode(".png", preparedFace, out byte[] png);
        File.WriteAllBytes(path, png);
        return path;
    }

    /// <summary>
    /// Faces/ altındaki etiket klasörlerini ve her birindeki örnek sayısını döndürür.
    /// </summary>
    public static Dictionary<string, int> CountSamples()
    {
        var counts = new Dictionary<string, int>();
        if (!Directory.Exists(FacesRoot))
        {
            return counts;
        }

        foreach (var dir in Directory.GetDirectories(FacesRoot).OrderBy(d => d))
        {
            counts[Path.GetFileName(dir)] = GetImageFiles(dir).Count();
        }
        return counts;
    }

    private static IEnumerable<string> GetImageFiles(string dir) =>
        Directory.EnumerateFiles(dir)
            .Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()));

    /// <summary>
    /// Faces/&lt;etiket&gt;/ klasörlerindeki örneklerle modeli eğitir ve diske kaydeder.
    /// Yeterli veri yoksa nedenini açıklayan InvalidOperationException fırlatır.
    /// Dönen değer: (kişi sayısı, toplam örnek sayısı).
    /// </summary>
    public (int Labels, int Samples) Train()
    {
        var images = new List<Mat>();
        var labels = new List<int>();
        var names = new Dictionary<int, string>();

        try
        {
            // 1) Örnekleri oku: her klasör bir kişi (etiket)
            int labelId = 0;
            if (Directory.Exists(FacesRoot))
            {
                foreach (var dir in Directory.GetDirectories(FacesRoot).OrderBy(d => d))
                {
                    var files = GetImageFiles(dir).ToList();
                    if (files.Count < MinSamplesPerLabel)
                    {
                        continue; // Az örnekli kişi eğitime alınmaz (aşağıda uyarılır)
                    }

                    foreach (var file in files)
                    {
                        using var image = Cv2.ImDecode(File.ReadAllBytes(file), ImreadModes.Grayscale);
                        if (image.Empty())
                        {
                            continue; // Bozuk dosya: atla
                        }
                        images.Add(Preprocess(image));
                        labels.Add(labelId);
                    }
                    names[labelId] = Path.GetFileName(dir);
                    labelId++;
                }
            }

            // 2) Yeterli veri var mı?
            if (names.Count < MinLabels)
            {
                var counts = CountSamples();
                string detail = counts.Count == 0
                    ? "Henüz hiç yüz örneği yok."
                    : string.Join("\n", counts.Select(c => $"  • {c.Key}: {c.Value} örnek"));
                throw new InvalidOperationException(
                    $"Eğitim için en az {MinLabels} kişi ve kişi başına en az {MinSamplesPerLabel} yüz örneği gerekir.\n\n" +
                    $"Şu anki örnekler:\n{detail}");
            }

            // 3) LBPH modelini eğit
            var newRecognizer = LBPHFaceRecognizer.Create(radius: 1, neighbors: 8, gridX: 8, gridY: 8);
            newRecognizer.Train(images, labels);

            // 4) Modeli ve etiket adlarını kaydet (program yeniden açılınca yüklenir)
            Directory.CreateDirectory(FacesRoot);
            newRecognizer.Write(ModelPath);
            File.WriteAllLines(LabelsPath, names.OrderBy(n => n.Key).Select(n => $"{n.Key}|{n.Value}"));

            lock (recognizerLock)
            {
                recognizer?.Dispose();
                recognizer = newRecognizer;
                labelNames = names;
            }
            return (names.Count, images.Count);
        }
        finally
        {
            foreach (var image in images)
            {
                image.Dispose();
            }
        }
    }

    /// <summary>
    /// Daha önce eğitilip kaydedilmiş modeli yükler. Model yoksa false döndürür.
    /// </summary>
    public bool TryLoadSavedModel()
    {
        if (!File.Exists(ModelPath) || !File.Exists(LabelsPath))
        {
            return false;
        }

        try
        {
            var names = new Dictionary<int, string>();
            foreach (var line in File.ReadAllLines(LabelsPath))
            {
                var parts = line.Split('|', 2);
                if (parts.Length == 2 && int.TryParse(parts[0], out int id))
                {
                    names[id] = parts[1];
                }
            }

            var loaded = LBPHFaceRecognizer.Create();
            loaded.Read(ModelPath);

            lock (recognizerLock)
            {
                recognizer?.Dispose();
                recognizer = loaded;
                labelNames = names;
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or OpenCVException
                                       or DllNotFoundException or TypeInitializationException)
        {
            return false; // Bozuk model ya da OpenCV yüklenemedi: yeniden eğitilmesi gerekir
        }
    }

    /// <summary>
    /// Hazırlanmış (Preprocess) yüzün kime ait olduğunu tahmin eder.
    /// Model eğitilmemişse null döndürür.
    /// </summary>
    public FacePrediction? Predict(Mat preparedFace)
    {
        lock (recognizerLock)
        {
            if (recognizer == null)
            {
                return null;
            }

            recognizer.Predict(preparedFace, out int label, out double distance);

            bool known = distance <= Threshold && labelNames.ContainsKey(label);
            string name = known ? labelNames[label] : "Bilinmiyor";
            return new FacePrediction(name, distance, known);
        }
    }

    public void Dispose()
    {
        if (disposed)
        {
            return;
        }
        disposed = true;

        lock (recognizerLock)
        {
            recognizer?.Dispose();
            recognizer = null;
        }
    }
}
