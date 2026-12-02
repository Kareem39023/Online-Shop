using System.Drawing;
using MyForm.Data;

namespace MyForm.Services;

public static class ImageStorage
{
    public static string? Resolve(string? storedPath)
    {
        if (string.IsNullOrWhiteSpace(storedPath)) return null;
        string path = storedPath.Replace('/', Path.DirectorySeparatorChar).Replace('\\', Path.DirectorySeparatorChar);
        var candidates = Path.IsPathRooted(path)
            ? new[] { path }
            : new[] { Path.Combine(SqliteDatabase.DataDirectory, path), Path.Combine(AppContext.BaseDirectory, path) };
        return candidates.FirstOrDefault(File.Exists);
    }

    public static Image? Load(string? storedPath)
    {
        var path = Resolve(storedPath);
        if (path is null) return null;
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var source = Image.FromStream(stream, useEmbeddedColorManagement: false, validateImageData: true);
            return new Bitmap(source);
        }
        catch { return null; }
    }

    public static Image? LoadProduct(string? productName, string? storedPath)
    {
        string name = productName?.Trim().ToLowerInvariant() ?? "";
        string? specific = name.Contains("earbud", StringComparison.Ordinal) || name.Contains("airpod", StringComparison.Ordinal)
            ? "Resources/Images/Products/earbuds.png"
            : name.Contains("laptop sleeve", StringComparison.Ordinal) || name.Contains("notebook sleeve", StringComparison.Ordinal)
                ? "Resources/Images/Products/laptop-sleeve.png"
                : name.Contains("phone case", StringComparison.Ordinal) || name.Contains("mobile case", StringComparison.Ordinal)
                    ? "Resources/Images/Products/phone-case.png"
                    : null;
        return Load(specific ?? storedPath);
    }

    public static void ValidateUpload(string path)
    {
        var info = new FileInfo(path);
        if (info.Length is <= 0 or > 15_000_000) throw new InvalidOperationException("Choose an image smaller than 15 MB.");
        using var image = Image.FromFile(path);
        if (image.Width > 6000 || image.Height > 6000) throw new InvalidOperationException("Image dimensions must be 6000 pixels or less.");
    }
}
