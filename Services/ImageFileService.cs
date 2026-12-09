using System.IO;
using System.Text;
using System.Windows.Media.Imaging;
using Svg;

namespace XCapture.Services;

public static class ImageFileService
{
    private static readonly HashSet<string> SupportedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png",
        ".jpg",
        ".jpeg",
        ".bmp",
        ".gif",
        ".tif",
        ".tiff",
        ".svg"
    };

    public const string OpenDialogFilter =
        "이미지 파일 (*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.svg)|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.svg|모든 파일 (*.*)|*.*";

    public static bool IsSupportedImage(string? path)
    {
        return !string.IsNullOrWhiteSpace(path) &&
               SupportedExtensions.Contains(Path.GetExtension(path));
    }

    public static IReadOnlyList<string> NormalizeExistingImages(IEnumerable<string> paths)
    {
        return paths
            .Where(IsSupportedImage)
            .Select(NormalizePath)
            .Where(File.Exists)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static IReadOnlyList<string> LoadDirectoryImages(string path)
    {
        var normalized = NormalizePath(path);
        var directory = Path.GetDirectoryName(normalized);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            return File.Exists(normalized) ? [normalized] : [];
        }

        return Directory
            .EnumerateFiles(directory)
            .Where(IsSupportedImage)
            .OrderBy(file => Path.GetFileName(file), StringComparer.CurrentCultureIgnoreCase)
            .Select(NormalizePath)
            .ToList();
    }

    public static BitmapSource LoadImage(string path)
    {
        var normalized = NormalizePath(path);
        if (IsSvgDocument(normalized))
        {
            return LoadSvg(normalized);
        }

        using var stream = new FileStream(normalized, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var decoder = BitmapDecoder.Create(stream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0)
        {
            throw new InvalidDataException("이미지 프레임을 읽을 수 없습니다.");
        }

        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    private static bool IsSvgDocument(string path)
    {
        if (Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        var header = new char[4096];
        var length = reader.ReadBlock(header, 0, header.Length);
        return new string(header, 0, length).IndexOf("<svg", StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private static BitmapSource LoadSvg(string path)
    {
        SvgDocument.DisableDtdProcessing = true;
        SvgDocument.ResolveExternalXmlEntites = ExternalType.None;
        SvgDocument.ResolveExternalImages = ExternalType.None;
        SvgDocument.ResolveExternalElements = ExternalType.None;

        using var bitmap = SvgDocument.Open(path).Draw(1600, 0);
        using var pngStream = new MemoryStream();
        bitmap.Save(pngStream, System.Drawing.Imaging.ImageFormat.Png);
        pngStream.Position = 0;
        var decoder = BitmapDecoder.Create(pngStream, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        var frame = decoder.Frames[0];
        frame.Freeze();
        return frame;
    }

    public static string NormalizePath(string path)
    {
        return Path.GetFullPath(path.Trim().Trim('"'));
    }
}
