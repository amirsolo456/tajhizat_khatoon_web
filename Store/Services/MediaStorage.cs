using System.Buffers.Binary;
using System.Text.RegularExpressions;
using SkiaSharp;

namespace Store.Services;

public sealed record StoredMedia(string FileReference, string DerivativeReference);
public sealed class MediaValidationException(string message) : Exception(message);

public sealed partial class MediaStorage
{
    public const int MaximumBytes = 10 * 1024 * 1024;
    public const int MaximumRequestBytes = MaximumBytes + 128 * 1024;
    public const int MaximumSide = 8192;
    public const long MaximumPixels = 24_000_000;
    private readonly string root;
    internal string StorageRoot=>root;
    private readonly SemaphoreSlim slots = new(2, 2);

    [GeneratedRegex(@"\A[a-f0-9]{32}(?:-thumb)?\.webp\z", RegexOptions.CultureInvariant)]
    private static partial Regex ReferencePattern();

    public static bool IsReference(string? reference) => reference is not null && ReferencePattern().IsMatch(reference);
    public static string? PublicUrl(string? reference) => IsReference(reference) ? "/media/" + reference : null;
    public static string? AdminUrl(string? reference) => IsReference(reference) ? "/admin/media/file/" + reference : null;

    public MediaStorage(IConfiguration config, IWebHostEnvironment env)
    {
        var configured = config["Media:StoragePath"];
        if (string.IsNullOrWhiteSpace(configured))
            configured = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KhatoonEquipment", "CatalogMedia");
        if (!Path.IsPathFullyQualified(configured))
            throw new InvalidOperationException("Media:StoragePath must be an absolute persistent directory.");
        root = Path.GetFullPath(configured);
        // Keep uploaded files outside source, web root and compiled output, including a parent Git checkout.
        static bool Within(string candidate, string parent)
        {
            var relative = Path.GetRelativePath(Path.GetFullPath(parent), candidate);
            return relative == "." || (!Path.IsPathRooted(relative) && relative != ".." &&
                !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal));
        }
        var checkout = new DirectoryInfo(env.ContentRootPath);
        while (checkout.Parent is not null && !Directory.Exists(Path.Combine(checkout.FullName, ".git")) &&
            !File.Exists(Path.Combine(checkout.FullName, ".git"))) checkout = checkout.Parent;
        if (Within(root, env.ContentRootPath) || Within(root, AppContext.BaseDirectory) ||
            (!string.IsNullOrEmpty(env.WebRootPath) && Within(root, env.WebRootPath)) ||
            ((Directory.Exists(Path.Combine(checkout.FullName, ".git")) || File.Exists(Path.Combine(checkout.FullName, ".git"))) && Within(root, checkout.FullName)))
            throw new InvalidOperationException("Media storage must be outside source and build directories.");
    }

    private static SKEncodedImageFormat Signature(byte[] bytes, string extension)
    {
        if (bytes.Length >= 4 && bytes[0] == 0xff && bytes[1] == 0xd8 && bytes[2] == 0xff &&
            bytes[^2] == 0xff && bytes[^1] == 0xd9 && extension is ".jpg" or ".jpeg") return SKEncodedImageFormat.Jpeg;
        if (bytes.Length >= 20 && bytes.AsSpan(0,8).SequenceEqual(new byte[] {137,80,78,71,13,10,26,10}) &&
            bytes.AsSpan(bytes.Length-12,8).SequenceEqual(new byte[] {0,0,0,0,73,69,78,68}) && extension == ".png") return SKEncodedImageFormat.Png;
        if (bytes.Length >= 12 && bytes.AsSpan(0,4).SequenceEqual("RIFF"u8) &&
            bytes.AsSpan(8,4).SequenceEqual("WEBP"u8) && BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(4,4)) == bytes.Length-8 &&
            extension == ".webp") return SKEncodedImageFormat.Webp;
        throw new MediaValidationException("فقط فایل سالم JPEG، PNG یا WebP با پسوند صحیح پذیرفته می‌شود.");
    }

    public async Task<StoredMedia> SaveAsync(IFormFile file, CancellationToken ct)
    {
        if (file.Length is <= 0 or > MaximumBytes)
            throw new MediaValidationException("حداکثر حجم تصویر ۱۰ مگابایت است.");
        await slots.WaitAsync(ct);
        try
        {
            using var input = new MemoryStream((int)file.Length);
            await using (var stream = file.OpenReadStream())
            {
                var buffer = new byte[81920];
                int n;
                while ((n = await stream.ReadAsync(buffer, ct)) > 0)
                {
                    if (input.Length + n > MaximumBytes) throw new MediaValidationException("حجم تصویر بیش از حد مجاز است.");
                    await input.WriteAsync(buffer.AsMemory(0,n),ct);
                }
            }
            var bytes = input.ToArray();
            var format = Signature(bytes, Path.GetExtension(file.FileName).ToLowerInvariant());
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is null || codec.EncodedFormat != format)
                throw new MediaValidationException("محتوای تصویر معتبر نیست.");
            var info = codec.Info;
            if (info.Width < 1 || info.Height < 1 || info.Width > MaximumSide || info.Height > MaximumSide ||
                (long)info.Width * info.Height > MaximumPixels)
                throw new MediaValidationException("ابعاد تصویر حداکثر ۸۱۹۲ پیکسل در هر ضلع و ۲۴ مگاپیکسل است.");

            if (codec.FrameCount > 1) throw new MediaValidationException("تصویر متحرک پذیرفته نمی‌شود.");
            using var colorSpace = SKColorSpace.CreateSrgb();
            var decodedInfo = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul, colorSpace);
            using var bitmap = new SKBitmap(decodedInfo);
            if (bitmap.GetPixels() == IntPtr.Zero || codec.GetPixels(decodedInfo, bitmap.GetPixels()) != SKCodecResult.Success)
                throw new MediaValidationException("تصویر ناقص یا خراب است.");
            using var full = Render(bitmap, codec.EncodedOrigin, 1600);
            using var thumb = Render(full, SKEncodedOrigin.TopLeft, 400);
            using var largeData = full.Encode(SKEncodedImageFormat.Webp, 84);
            using var smallData = thumb.Encode(SKEncodedImageFormat.Webp, 80);
            if (largeData is null || smallData is null || largeData.Size == 0 || smallData.Size == 0)
                throw new MediaValidationException("تبدیل تصویر انجام نشد.");
            Directory.CreateDirectory(root);
            // Never use client filenames, raw input, or overwrite an existing asset.
            var id = Guid.NewGuid().ToString("N"); var large = id+".webp"; var small = id+"-thumb.webp";
            await WriteNewAsync(large,largeData.ToArray(),ct);
            try { await WriteNewAsync(small,smallData.ToArray(),ct); }
            catch { File.Delete(Path.Combine(root,large)); throw; }
            return new(large,small);
        }
        finally { slots.Release(); }
    }

    // Orient EXIF before resizing; new pixels are encoded without uploading any original metadata.
    private static SKBitmap Render(SKBitmap source, SKEncodedOrigin origin, int limit)
    {
        bool rotated = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        float width = rotated ? source.Height : source.Width, height = rotated ? source.Width : source.Height;
        float scale = Math.Min(1, limit / Math.Max(width,height));
        var result = new SKBitmap(Math.Max(1,(int)Math.Round(width*scale)),Math.Max(1,(int)Math.Round(height*scale)),SKColorType.Rgba8888,SKAlphaType.Premul);
        using var canvas = new SKCanvas(result);
        canvas.Clear(SKColors.Transparent);
        canvas.Scale(result.Width/width,result.Height/height);
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: canvas.Translate(width,0);canvas.Scale(-1,1);break;
            case SKEncodedOrigin.BottomRight: canvas.Translate(width,height);canvas.RotateDegrees(180);break;
            case SKEncodedOrigin.BottomLeft: canvas.Translate(0,height);canvas.Scale(1,-1);break;
            case SKEncodedOrigin.LeftTop: canvas.RotateDegrees(90);canvas.Scale(1,-1);break;
            case SKEncodedOrigin.RightTop: canvas.Translate(width,0);canvas.RotateDegrees(90);break;
            case SKEncodedOrigin.RightBottom: canvas.Translate(width,height);canvas.RotateDegrees(90);canvas.Scale(-1,1);break;
            case SKEncodedOrigin.LeftBottom: canvas.Translate(0,height);canvas.RotateDegrees(-90);break;
        }
        using var image = SKImage.FromBitmap(source);
        canvas.DrawImage(image,0,0,new SKSamplingOptions(SKFilterMode.Linear,SKMipmapMode.None));
        canvas.Flush();
        return result;
    }

    private async Task WriteNewAsync(string reference, byte[] bytes, CancellationToken ct)
    {
        var path = Path.Combine(root,reference);
        // CreateNew is atomic; only remove files created by this request on write failure.
        await using var target = new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
        try { await target.WriteAsync(bytes,ct); await target.FlushAsync(ct); }
        catch { await target.DisposeAsync(); File.Delete(path); throw; }
    }

    public FileStream? Open(string reference)
    {
        if (!IsReference(reference)) return null;
        try
        {
            var path = Path.Combine(root,reference);
            if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0) return null;
            return new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
