namespace LeaseCore.Infrastructure.Files;

/// <summary>File limits of section 5: per file, per owning entity, and for docx print templates.</summary>
public static class FileLimits
{
    public const long MaxFileBytes = 20L * 1024 * 1024;

    public const int MaxFilesPerOwner = 20;

    public const long MaxBytesPerOwner = 100L * 1024 * 1024;

    public const long MaxTemplateBytes = 5L * 1024 * 1024;

    /// <summary>A size in megabytes as a user reads it: «20 МБ».</summary>
    public static string Megabytes(long bytes) => $"{bytes / (1024 * 1024)} МБ";
}
