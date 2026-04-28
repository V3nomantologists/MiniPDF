using System.IO;
using System.Text.Json;

namespace MiniPDF;

public class AppSettings
{
    public double DefaultZoom { get; set; } = 1.0;
    public bool ContinuousScroll { get; set; } = true;
    public bool ShowSidebarByDefault { get; set; } = true;
    public bool DarkTheme { get; set; } = true;
    public int RenderDpi { get; set; } = 150;
    public List<string> Favorites { get; set; } = new();
    public List<string> Recents { get; set; } = new();
    public Dictionary<string, double> LastPositions { get; set; } = new();

    private static string Dir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MiniPDF");
    private static string FilePath => Path.Combine(Dir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { }
    }

    public void AddRecent(string path)
    {
        Recents.Remove(path);
        Recents.Insert(0, path);
        if (Recents.Count > 10) Recents.RemoveRange(10, Recents.Count - 10);
        Save();
    }
}
