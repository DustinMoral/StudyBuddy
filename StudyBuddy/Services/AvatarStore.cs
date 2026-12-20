namespace StudyBuddy.Services;

public class AvatarStore
{
    public const long MaxBytes = 2L * 1024 * 1024;
    public const string AllowedText = "JPG, PNG or WebP";

    static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".png"] = "image/png",
        [".webp"] = "image/webp"
    };

    readonly string _root;

    public AvatarStore(IWebHostEnvironment env)
    {
        _root = Path.Combine(env.ContentRootPath, "App_Data", "avatars");
        Directory.CreateDirectory(_root);
    }

    public async Task<(string? StoredName, string? Error)> SaveAsync(IFormFile file)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (!Types.ContainsKey(ext))
            return (null, $"Profile pictures must be a {AllowedText} image.");
        if (file.Length > MaxBytes)
            return (null, "Profile pictures can be up to 2 MB.");

        var head = new byte[12];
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
            return (null, "That file isn't a valid image.");

        var stored = Guid.NewGuid().ToString("N") + ext;
        await using (var src = file.OpenReadStream())
        await using (var dst = new FileStream(Path.Combine(_root, stored), FileMode.CreateNew, FileAccess.Write))
        {
            await src.CopyToAsync(dst);
        }
        return (stored, null);
    }

    public string PathFor(string storedName) => Path.Combine(_root, Path.GetFileName(storedName));

    public string ContentTypeFor(string storedName) =>
        Types.TryGetValue(Path.GetExtension(storedName), out var t) ? t : "application/octet-stream";

    public void Delete(string? storedName)
    {
        if (string.IsNullOrEmpty(storedName)) return;
        try { File.Delete(PathFor(storedName)); }
        catch {  }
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
            ".webp" => At(0, "RIFF") && At(8, "WEBP"),
            _ => false
        };
    }
}
