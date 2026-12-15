namespace StudyBuddy.Services;

public sealed record SavedMedia(string StoredName, string Kind, string Mime, string OriginalName);


public class ChatMediaStore
{
    public const long MaxImageBytes = 8L * 1024 * 1024;
    public const long MaxVideoBytes = 25L * 1024 * 1024;
    public const string AllowedText = "JPG, PNG, GIF or WebP photos and MP4, WebM or MOV videos";

    static readonly Dictionary<string, (string Kind, string Mime)> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = ("image", "image/jpeg"),
        [".jpeg"] = ("image", "image/jpeg"),
        [".png"] = ("image", "image/png"),
        [".gif"] = ("image", "image/gif"),
        [".webp"] = ("image", "image/webp"),
        [".mp4"] = ("video", "video/mp4"),
        [".webm"] = ("video", "video/webm"),
        [".mov"] = ("video", "video/quicktime")
    };

    readonly string _root;

    public ChatMediaStore(IWebHostEnvironment env)
    {
        _root = Path.Combine(env.ContentRootPath, "App_Data", "chat-uploads");
        Directory.CreateDirectory(_root);
    }

    
    public async Task<(SavedMedia? Media, string? Error)> SaveAsync(IFormFile file)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Types.TryGetValue(ext, out var t))
            return (null, $"Only {AllowedText} can be sent.");

        var limit = t.Kind == "image" ? MaxImageBytes : MaxVideoBytes;
        if (file.Length > limit)
            return (null, t.Kind == "image" ? "Photos can be up to 8 MB." : "Videos can be up to 25 MB.");

        
        var head = new byte[16];
        var n = 0;
        await using (var s = file.OpenReadStream())
        {
            while (n < head.Length)
            {
                var r = await s.ReadAsync(head.AsMemory(n));
                if (r == 0) break;
                n += r;
            }
        }
        if (!Matches(ext, head, n))
            return (null, $"That file isn't a valid {(t.Kind == "image" ? "photo" : "video")}.");

        var stored = Guid.NewGuid().ToString("N") + ext;   
        await using (var src = file.OpenReadStream())
        await using (var dst = new FileStream(Path.Combine(_root, stored), FileMode.CreateNew, FileAccess.Write))
        {
            await src.CopyToAsync(dst);
        }

        var name = Path.GetFileName(file.FileName);
        if (name.Length > 100) name = name[^100..];
        return (new SavedMedia(stored, t.Kind, t.Mime, name), null);
    }

    public string PathFor(string storedName) => Path.Combine(_root, Path.GetFileName(storedName));

    public void Delete(IEnumerable<string?> storedNames)
    {
        foreach (var name in storedNames)
        {
            if (string.IsNullOrEmpty(name)) continue;
            try { File.Delete(PathFor(name)); }
            catch { /* a leftover file is harmless; never block a delete because of it */ }
        }
    }

    static bool Matches(string ext, byte[] h, int n)
    {
        bool At(int i, string s)
        {
            if (n < i + s.Length) return false;
            for (var k = 0; k < s.Length; k++) if (h[i + k] != s[k]) return false;
            return true;
        }

        return ext switch
        {
            ".jpg" or ".jpeg" => n >= 3 && h[0] == 0xFF && h[1] == 0xD8 && h[2] == 0xFF,
            ".png" => n >= 8 && h[0] == 0x89 && At(1, "PNG") && h[4] == 0x0D && h[5] == 0x0A && h[6] == 0x1A && h[7] == 0x0A,
            ".gif" => At(0, "GIF87a") || At(0, "GIF89a"),
            ".webp" => At(0, "RIFF") && At(8, "WEBP"),
            ".mp4" => At(4, "ftyp"),
            ".mov" => At(4, "ftyp") || At(4, "moov") || At(4, "mdat") || At(4, "wide") || At(4, "free"),
            ".webm" => n >= 4 && h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3,
            _ => false
        };
    }
}