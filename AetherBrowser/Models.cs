using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AetherBrowser;

public class ProfileInfo
{
    public string Id { get; set; } = "default";
    public string Name { get; set; } = "Účet Google";
    public string Color { get; set; } = "#00E5FF";
    public string? GoogleName { get; set; }
    public string? GoogleEmail { get; set; }
    public string? GoogleAvatarUrl { get; set; }
    public bool IsGoogleSignedIn => !string.IsNullOrWhiteSpace(GoogleEmail) || !string.IsNullOrWhiteSpace(GoogleName);
    public string DisplayName => !string.IsNullOrWhiteSpace(GoogleName) ? GoogleName! : (!string.IsNullOrWhiteSpace(GoogleEmail) ? GoogleEmail! : Name);
    public string Initial => string.IsNullOrWhiteSpace(DisplayName) ? "G" : DisplayName.Trim()[0].ToString().ToUpperInvariant();
    public long CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
}

public class BookmarkItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public string Color { get; set; } = "#00E5FF";
}

public class HistoryItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string Title { get; set; } = "";
    public string Url { get; set; } = "";
    public long VisitedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public string ProfileId { get; set; } = "default";
}

public class DownloadItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..8];
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string Url { get; set; } = "";
    public ulong ReceivedBytes { get; set; }
    public ulong TotalBytes { get; set; }
    public string State { get; set; } = "progressing"; // progressing, completed, interrupted
    public long StartedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    [JsonIgnore]
    public object? OperationRef { get; set; }
}

public class BrowserSettings
{
    public bool ShowBookmarksBar { get; set; } = true;
    public string Accent { get; set; } = "cyan"; // cyan, violet, emerald, amber
    public string HomeUrl { get; set; } = "aether://newtab";
}

public class AppDataStore
{
    public List<ProfileInfo> Profiles { get; set; } = new();
    public string ActiveProfileId { get; set; } = "default";
    public List<BookmarkItem> Bookmarks { get; set; } = new();
    public List<HistoryItem> History { get; set; } = new();
    public BrowserSettings Settings { get; set; } = new();
}

public record GoogleAppItem(string Id, string Name, string Url, string Color, string ShortIcon, string PathData);

public static class GoogleAppsCatalog
{
    public static readonly List<GoogleAppItem> All = new()
    {
        new("search", "Vyhledávání", "https://www.google.com", "#4285F4", "G",
            "M12 2a10 10 0 1 0 6.88 17.24L16.1 16.5A6.2 6.2 0 1 1 18.1 12H12v3.3h9.6c.2-1.1.4-2.2.4-3.3A10 10 0 0 0 12 2z"),
        new("gmail", "Gmail", "https://mail.google.com", "#EA4335", "M",
            "M4 6h16a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2zm0 2l8 5 8-5"),
        new("youtube", "YouTube", "https://www.youtube.com", "#FF0033", "▶",
            "M4 6h16a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2zm6 3v6l5-3z"),
        new("drive", "Disk", "https://drive.google.com", "#34A853", "△",
            "M12 3l8 14H4L12 3zm0 5l-4.5 8h9L12 8z"),
        new("maps", "Mapy", "https://maps.google.com", "#0F9D58", "◉",
            "M12 2a7 7 0 0 0-7 7c0 5.25 7 13 7 13s7-7.75 7-13a7 7 0 0 0-7-7zm0 9.5a2.5 2.5 0 1 1 0-5 2.5 2.5 0 0 1 0 5z"),
        new("gemini", "Gemini", "https://gemini.google.com", "#8E75FF", "✦",
            "M12 2c.9 5.5 4.5 9.1 10 10-5.5.9-9.1 4.5-10 10-.9-5.5-4.5-9.1-10-10 5.5-.9 9.1-4.5 10-10z"),
        new("calendar", "Kalendář", "https://calendar.google.com", "#4285F4", "31",
            "M5 4h14a2 2 0 0 1 2 2v13a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V6a2 2 0 0 1 2-2zm0 5h14M8 2v4M16 2v4"),
        new("photos", "Fotky", "https://photos.google.com", "#FBBC05", "✿",
            "M12 12H5.5a3.5 3.5 0 0 1 0-7C9.5 5 12 8 12 12zm0 0V5.5a3.5 3.5 0 0 1 7 0C19 9.5 16 12 12 12zm0 0h6.5a3.5 3.5 0 0 1 0 7C14.5 19 12 16 12 12zm0 0v6.5a3.5 3.5 0 0 1-7 0C5 14.5 8 12 12 12z"),
        new("translate", "Překladač", "https://translate.google.com", "#4285F4", "文",
            "M4 5h9M8.5 3v2M6 5c1 4 3.5 7 7 9M11 5c-1 3.5-3.5 6.5-7 9M13 19l3.5-8 3.5 8M14.2 16.5h4.6"),
        new("docs", "Dokumenty", "https://docs.google.com", "#4285F4", "≡",
            "M6 3h9l4 4v14a1 1 0 0 1-1 1H6a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zm2 8h8M8 15h8M8 18h5"),
        new("sheets", "Tabulky", "https://sheets.google.com", "#34A853", "⊞",
            "M5 3h14a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zm3 5h8v8H8V8zm0 4h8M12 8v8"),
        new("slides", "Prezentace", "https://slides.google.com", "#FBBC05", "▭",
            "M5 3h14a1 1 0 0 1 1 1v16a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1V4a1 1 0 0 1 1-1zm2.5 6h9v6h-9V9z"),
        new("meet", "Meet", "https://meet.google.com", "#00897B", "▣",
            "M3 7a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v10a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7zm13 3l5-3v10l-5-3v-4z"),
        new("keep", "Keep", "https://keep.google.com", "#FBBC05", "◈",
            "M12 3a6 6 0 0 0-3.7 10.7c.7.6 1.2 1.4 1.2 2.3V17h5v-1c0-.9.5-1.7 1.2-2.3A6 6 0 0 0 12 3zM9.5 20h5"),
        new("news", "Zprávy", "https://news.google.com", "#4285F4", "▤",
            "M4 5h16a1 1 0 0 1 1 1v12a1 1 0 0 1-1 1H4a1 1 0 0 1-1-1V6a1 1 0 0 1 1-1zm3 3h4v4H7V8zm6 0h5M13 11h5M7 15h11")
    };
}

public static class StorageService
{
    public static readonly string RootDir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "AetherBrowser"
    );

    public static readonly string DataFile = Path.Combine(RootDir, "aether-data.json");
    public static readonly string ProfilesRoot = Path.Combine(RootDir, "Profiles");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static AppDataStore Load()
    {
        Directory.CreateDirectory(RootDir);
        Directory.CreateDirectory(ProfilesRoot);

        try
        {
            if (File.Exists(DataFile))
            {
                var raw = File.ReadAllText(DataFile);
                var data = JsonSerializer.Deserialize<AppDataStore>(raw, JsonOpts);
                if (data != null)
                {
                    if (data.Profiles.Count == 0)
                        data.Profiles.Add(new ProfileInfo());
                    if (!data.Profiles.Exists(p => p.Id == data.ActiveProfileId))
                        data.ActiveProfileId = data.Profiles[0].Id;
                    data.Settings ??= new BrowserSettings();
                    if (data.History.Count > 500)
                        data.History.RemoveRange(500, data.History.Count - 500);
                    return data;
                }
            }
        }
        catch
        {
            // Fallback to defaults if file is unreadable
        }

        var fresh = CreateDefault();
        Save(fresh);
        return fresh;
    }

    public static void Save(AppDataStore store)
    {
        try
        {
            Directory.CreateDirectory(RootDir);
            var json = JsonSerializer.Serialize(store, JsonOpts);
            File.WriteAllText(DataFile, json);
        }
        catch
        {
            // Ignore transient IO failures
        }
    }

    public static string GetProfileFolder(string profileId)
    {
        var safe = string.Concat(profileId.Split(Path.GetInvalidFileNameChars()));
        if (string.IsNullOrWhiteSpace(safe)) safe = "default";
        var dir = Path.Combine(ProfilesRoot, safe);
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static AppDataStore CreateDefault() => new()
    {
        Profiles = new List<ProfileInfo>
        {
            new() { Id = "default", Name = "Hlavní profil", Color = "#00E5FF" }
        },
        ActiveProfileId = "default",
        Bookmarks = new List<BookmarkItem>
        {
            new() { Title = "Google", Url = "https://www.google.com", Color = "#4285F4" },
            new() { Title = "YouTube", Url = "https://www.youtube.com", Color = "#FF0033" },
            new() { Title = "Gmail", Url = "https://mail.google.com", Color = "#EA4335" },
            new() { Title = "Disk", Url = "https://drive.google.com", Color = "#34A853" },
            new() { Title = "Mapy", Url = "https://maps.google.com", Color = "#0F9D58" },
            new() { Title = "Gemini", Url = "https://gemini.google.com", Color = "#8E75FF" },
            new() { Title = "Wikipedie", Url = "https://cs.wikipedia.org", Color = "#94A3B8" },
            new() { Title = "GitHub", Url = "https://github.com", Color = "#CBD5E1" }
        },
        History = new List<HistoryItem>(),
        Settings = new BrowserSettings()
    };
}
