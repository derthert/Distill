using System.Security.Cryptography;

namespace Distill.Readers;

/// <summary>Collects images once each, so a logo repeated on every slide is stored a single time.</summary>
internal sealed class ImageStore
{
    private readonly List<DocumentImage> _images = new();
    private readonly Dictionary<string, string> _names = new();

    public ImageStore(bool enabled) => Enabled = enabled;

    public bool Enabled { get; }

    public IReadOnlyList<DocumentImage> Images => _images;

    /// <returns>The image's name in the document, or null when extraction is off.</returns>
    public string? Add(byte[] data, string mediaType, int? page)
    {
        if (!Enabled || data.Length == 0) return null;
        var hash = Convert.ToHexString(SHA256.HashData(data));
        if (_names.TryGetValue(hash, out var existing)) return existing;

        var name = $"image-{_images.Count + 1}{Extension(mediaType)}";
        _images.Add(new DocumentImage(name, mediaType, data, page));
        _names[hash] = name;
        return name;
    }

    public static string? MediaTypeOf(byte[] data) => data switch
    {
        [0x89, 0x50, 0x4E, 0x47, ..] => "image/png",
        [0xFF, 0xD8, 0xFF, ..] => "image/jpeg",
        [0x47, 0x49, 0x46, 0x38, ..] => "image/gif",
        [0x42, 0x4D, ..] => "image/bmp",
        [0x49, 0x49, 0x2A, 0x00, ..] or [0x4D, 0x4D, 0x00, 0x2A, ..] => "image/tiff",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => "image/webp",
        _ => null,
    };

    private static string Extension(string mediaType) => mediaType switch
    {
        "image/png" => ".png",
        "image/jpeg" => ".jpg",
        "image/gif" => ".gif",
        "image/bmp" => ".bmp",
        "image/tiff" => ".tif",
        "image/webp" => ".webp",
        "image/svg+xml" => ".svg",
        "image/x-emf" or "image/emf" => ".emf",
        "image/x-wmf" or "image/wmf" => ".wmf",
        _ => ".bin",
    };
}
