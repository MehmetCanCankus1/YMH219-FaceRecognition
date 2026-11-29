namespace FaceRecognition;

static class Program
{
    /// <summary>
    ///  Uygulamanın giriş noktası.
    /// </summary>
    [STAThread]
    static void Main()
    {
        // Yüksek DPI, varsayılan yazı tipi gibi ayarları uygular
        ApplicationConfiguration.Initialize();
        // Ana pencereyi başlat
        Application.Run(new MainForm());
    }
}
