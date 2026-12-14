using StankinMessengerApi.Models;

namespace StankinMessengerApi.Services;

public sealed record StoredFileInfo(
    string MsgType,
    string FileName,
    string RelativePath,
    long FileSize,
    string MimeType);

/// <summary>
/// Хранилище загружаемых файлов (изображения, видео, голосовые сообщения, документы) до 50 МБ.
/// Файлы сохраняются в папке uploads/ вне wwwroot, чтобы доступ к ним всегда
/// проверялся через JWT и членство в чате.
/// </summary>
public class FileStorageService
{
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
        { ".jpg", ".jpeg", ".png", ".gif", ".webp", ".bmp", ".svg", ".avif" };

    private static readonly HashSet<string> VideoExts = new(StringComparer.OrdinalIgnoreCase)
        { ".mp4", ".webm", ".ogg", ".ogv", ".mov", ".mkv", ".m4v", ".avi" };

    private static readonly HashSet<string> AudioExts = new(StringComparer.OrdinalIgnoreCase)
        { ".webm", ".ogg", ".oga", ".opus", ".mp3", ".wav", ".m4a", ".aac", ".flac" };

    private static readonly HashSet<string> BlockedExts = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".dll", ".bat", ".cmd", ".com", ".msi", ".scr", ".pif", ".vbs", ".ps1", ".hta" };

    private readonly string _rootDir;
    private readonly ILogger<FileStorageService> _logger;

    public FileStorageService(IWebHostEnvironment env, IConfiguration config, ILogger<FileStorageService> logger)
    {
        _logger = logger;
        var configured = config["Storage:UploadsPath"];
        _rootDir = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(env.ContentRootPath, "uploads")
            : Path.GetFullPath(configured, env.ContentRootPath);
        Directory.CreateDirectory(_rootDir);
    }

    public async Task<(StoredFileInfo? File, string? Error)> SaveAsync(
        int chatId, IFormFile formFile, string? requestedKind, CancellationToken ct = default)
    {
        if (formFile == null || formFile.Length == 0)
            return (null, "Файл пустой или не передан.");

        if (formFile.Length > Validation.MaxFileSize)
            return (null, "Максимальный размер файла — 50 МБ.");

        var originalName = Path.GetFileName(formFile.FileName ?? "file");
        if (string.IsNullOrWhiteSpace(originalName)) originalName = "file";
        if (originalName.Length > 200)
        {
            var extKeep = Path.GetExtension(originalName);
            originalName = originalName[..Math.Max(1, 190 - extKeep.Length)] + extKeep;
        }

        var ext = Path.GetExtension(originalName);
        if (BlockedExts.Contains(ext))
            return (null, $"Загрузка исполняемых файлов ({ext}) запрещена в целях безопасности.");

        var rawMime = string.IsNullOrWhiteSpace(formFile.ContentType)
            ? GuessMimeType(ext)
            : formFile.ContentType;
        var mime = NormalizeMimeType(rawMime, ext);

        var msgType = ResolveMessageType(requestedKind, ext, mime);

        // Проверка соответствия выбранной категории
        if (requestedKind == MessageTypes.Image && msgType != MessageTypes.Image)
            return (null, "Выберите файл изображения (JPG, PNG, GIF, WebP и т.д.).");
        if (requestedKind == MessageTypes.Video && msgType != MessageTypes.Video)
            return (null, "Выберите видеофайл (MP4, WebM, MOV и т.д.).");
        if (requestedKind == MessageTypes.Voice && msgType != MessageTypes.Voice)
            return (null, "Неверный формат аудиозаписи.");

        // Если у голосового сообщения нет расширения, подбираем по MIME
        if (string.IsNullOrEmpty(ext) && msgType == MessageTypes.Voice)
        {
            ext = mime.Contains("ogg") ? ".ogg" : mime.Contains("mp4") ? ".m4a" : ".webm";
            originalName = $"voice_{DateTime.UtcNow:yyyyMMdd_HHmmss}{ext}";
        }

        var chatDir = Path.Combine(_rootDir, chatId.ToString());
        Directory.CreateDirectory(chatDir);

        var safeExt = SanitizeExtension(ext);
        var storedFileName = $"{Guid.NewGuid():N}{safeExt}";
        var fullPath = Path.Combine(chatDir, storedFileName);

        await using (var fs = new FileStream(fullPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, useAsync: true))
        {
            await formFile.CopyToAsync(fs, ct);
        }

        var relativePath = Path.Combine(chatId.ToString(), storedFileName).Replace('\\', '/');
        return (new StoredFileInfo(msgType, originalName, relativePath, formFile.Length, mime), null);
    }

    public string? ResolveFullPath(string? relativePath)
    {
        if (string.IsNullOrWhiteSpace(relativePath)) return null;
        var candidate = Path.GetFullPath(Path.Combine(_rootDir, relativePath));
        // Защита от path traversal
        if (!candidate.StartsWith(_rootDir, StringComparison.OrdinalIgnoreCase)) return null;
        return File.Exists(candidate) ? candidate : null;
    }

    public void DeleteFile(string? relativePath)
    {
        try
        {
            var full = ResolveFullPath(relativePath);
            if (full != null) File.Delete(full);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Не удалось удалить файл {Path}", relativePath);
        }
    }

    private static string ResolveMessageType(string? requestedKind, string ext, string mime)
    {
        var kind = (requestedKind ?? string.Empty).Trim().ToLowerInvariant();
        if (kind == MessageTypes.Voice)
        {
            if (mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) ||
                mime.Equals("video/webm", StringComparison.OrdinalIgnoreCase) ||
                AudioExts.Contains(ext))
                return MessageTypes.Voice;
            return MessageTypes.File;
        }

        if (kind == MessageTypes.Image)
        {
            if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || ImageExts.Contains(ext))
                return MessageTypes.Image;
            return MessageTypes.File;
        }

        if (kind == MessageTypes.Video)
        {
            if (mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase) || VideoExts.Contains(ext))
                return MessageTypes.Video;
            return MessageTypes.File;
        }

        if (kind == MessageTypes.File)
            return MessageTypes.File;

        // Автоопределение
        if (mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || ImageExts.Contains(ext))
            return MessageTypes.Image;
        if (mime.StartsWith("video/", StringComparison.OrdinalIgnoreCase) || VideoExts.Contains(ext))
            return MessageTypes.Video;
        if (mime.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) || AudioExts.Contains(ext))
            return MessageTypes.Voice;

        return MessageTypes.File;
    }

    private static string SanitizeExtension(string ext)
    {
        if (string.IsNullOrWhiteSpace(ext) || ext.Length > 12) return "";
        var cleaned = new string(ext.Where(c => c == '.' || char.IsLetterOrDigit(c)).ToArray());
        return cleaned.StartsWith('.') ? cleaned.ToLowerInvariant() : "";
    }

    /// <summary>Убирает параметры типа `;codecs=opus`, чтобы `Results.File` и Range-запросы работали стабильно во всех браузерах.</summary>
    public static string NormalizeMimeType(string? mime, string? ext = null)
    {
        if (string.IsNullOrWhiteSpace(mime))
            return string.IsNullOrEmpty(ext) ? "application/octet-stream" : GuessMimeType(ext);

        var semi = mime.IndexOf(';');
        var baseMime = (semi >= 0 ? mime[..semi] : mime).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(baseMime) || !baseMime.Contains('/'))
            return string.IsNullOrEmpty(ext) ? "application/octet-stream" : GuessMimeType(ext);

        return baseMime;
    }

    private static string GuessMimeType(string ext) => ext.ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".mp4" or ".m4v" => "video/mp4",
        ".webm" => "video/webm",
        ".mov" => "video/quicktime",
        ".mp3" => "audio/mpeg",
        ".ogg" or ".oga" or ".opus" => "audio/ogg",
        ".wav" => "audio/wav",
        ".m4a" => "audio/mp4",
        ".pdf" => "application/pdf",
        ".txt" => "text/plain; charset=utf-8",
        _ => "application/octet-stream"
    };
}
