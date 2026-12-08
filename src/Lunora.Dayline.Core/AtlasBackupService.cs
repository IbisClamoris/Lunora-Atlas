using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Lunora.Dayline.Core;

public sealed record AtlasBackupFile(string Path, long Length, string Sha256);
public sealed record AtlasBackupManifest(string Product, string FormatVersion, DateTimeOffset CreatedAt, int FileCount, long TotalBytes, IReadOnlyList<AtlasBackupFile> Files);
public sealed record AtlasBackupResult(string ArchivePath, int FileCount, long TotalBytes, DateTimeOffset CreatedAt);

public sealed class AtlasBackupService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _dataRoot;
    private readonly string _backupRoot;

    public AtlasBackupService(string? dataRoot = null, string? backupRoot = null)
    {
        _dataRoot = dataRoot ?? (Environment.GetEnvironmentVariable("LUNORA_DAYLINE_DATA_DIR") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline"));
        _backupRoot = backupRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Backups", "Dayline");
    }

    public async Task<AtlasBackupResult> CreateAsync(CancellationToken cancellationToken = default)
    {
        if (!Directory.Exists(_dataRoot)) throw new DirectoryNotFoundException("Папка данных Lunora не найдена.");
        Directory.CreateDirectory(_backupRoot);
        var created = DateTimeOffset.Now;
        var name = $"Lunora-Dayline-{created:yyyyMMdd-HHmmss-fff}-{Guid.NewGuid():N}.zip";
        var finalPath = Path.Combine(_backupRoot, name);
        var tempPath = finalPath + ".tmp";
        var entries = new List<AtlasBackupFile>();
        long totalBytes = 0;
        try
        {
            await using (var output = new FileStream(tempPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true))
            using (var archive = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (var file in Directory.EnumerateFiles(_dataRoot, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var relative = Path.GetRelativePath(_dataRoot, file);
                    if (ShouldExclude(relative)) continue;
                    var info = new FileInfo(file);
                    if (!info.Exists) continue;
                    var entry = archive.CreateEntry(relative.Replace('\\', '/'), CompressionLevel.Optimal);
                    await using var entryStream = entry.Open();
                    await using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var buffer = new byte[81920];
                    long length = 0;
                    int read;
                    while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                    {
                        await entryStream.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                        hash.AppendData(buffer, 0, read);
                        length += read;
                    }
                    entries.Add(new AtlasBackupFile(relative.Replace('\\', '/'), length, Convert.ToHexString(hash.GetHashAndReset())));
                    totalBytes += length;
                }
                var manifest = new AtlasBackupManifest("Lunora Atlas", "1", created, entries.Count, totalBytes, entries);
                var manifestEntry = archive.CreateEntry("backup-manifest.json", CompressionLevel.Optimal);
                await using var manifestStream = manifestEntry.Open();
                await JsonSerializer.SerializeAsync(manifestStream, manifest, JsonOptions, cancellationToken);
            }
            await VerifyArchiveAsync(tempPath, cancellationToken);
            File.Move(tempPath, finalPath);
            ApplyRetention(10);
            return new AtlasBackupResult(finalPath, entries.Count, totalBytes, created);
        }
        catch
        {
            if (File.Exists(tempPath)) File.Delete(tempPath);
            throw;
        }
    }

    public async Task<AtlasBackupManifest> VerifyArchiveAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        await using var stream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read);
        var manifestEntry = archive.GetEntry("backup-manifest.json") ?? throw new InvalidDataException("В архиве отсутствует манифест.");
        AtlasBackupManifest? manifest;
        await using (var manifestStream = manifestEntry.Open())
            manifest = await JsonSerializer.DeserializeAsync<AtlasBackupManifest>(manifestStream, JsonOptions, cancellationToken);
        if (manifest is null || manifest.Product != "Lunora Atlas" || manifest.FormatVersion != "1") throw new InvalidDataException("Неверный манифест резервной копии.");
        foreach (var file in manifest.Files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var entry = archive.GetEntry(file.Path) ?? throw new InvalidDataException($"Файл отсутствует в архиве: {file.Path}");
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var input = entry.Open();
            var buffer = new byte[81920];
            long length = 0;
            int read;
            while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0) { hash.AppendData(buffer, 0, read); length += read; }
            var actual = Convert.ToHexString(hash.GetHashAndReset());
            if (length != file.Length || !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(actual), Convert.FromHexString(file.Sha256)))
                throw new InvalidDataException($"Проверка целостности не пройдена: {file.Path}");
        }
        return manifest;
    }

    private static bool ShouldExclude(string relative)
    {
        var parts = relative.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var name = parts[^1];
        if (parts.Length > 0 && (parts[0].Equals("Credentials", StringComparison.OrdinalIgnoreCase) || parts[0].Equals("backups", StringComparison.OrdinalIgnoreCase))) return true;
        if (name.Equals("assistant.key", StringComparison.OrdinalIgnoreCase) || name.Equals("api.log", StringComparison.OrdinalIgnoreCase) || name.Equals("api-error.log", StringComparison.OrdinalIgnoreCase) || name.Equals("desktop-startup.log", StringComparison.OrdinalIgnoreCase)) return true;
        if (name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".bak", StringComparison.OrdinalIgnoreCase) || name.Contains(".bak-", StringComparison.OrdinalIgnoreCase) || name.Contains(".before-", StringComparison.OrdinalIgnoreCase)) return true;
        return false;
    }

    private void ApplyRetention(int keep)
    {
        foreach (var file in new DirectoryInfo(_backupRoot).GetFiles("Lunora-Dayline-*.zip").OrderByDescending(x => x.CreationTimeUtc).Skip(keep))
        {
            try { file.Delete(); } catch { /* Retention must not invalidate a verified backup. */ }
        }
    }
    public async Task<AtlasBackupResult> RestoreAsync(string archivePath, CancellationToken cancellationToken = default)
    {
        var manifest = await VerifyArchiveAsync(archivePath, cancellationToken);
        if (!Directory.Exists(_dataRoot)) Directory.CreateDirectory(_dataRoot);
        // Always capture the current state before touching any live data.
        var safety = await CreateAsync(cancellationToken);
        var staging = Path.Combine(Path.GetTempPath(), "Lunora-Restore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            await using (var stream = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                foreach (var item in manifest.Files)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var normalized = item.Path.Replace('/', Path.DirectorySeparatorChar);
                    if (Path.IsPathRooted(normalized) || normalized.Split(Path.DirectorySeparatorChar).Any(x => x == ".."))
                        throw new InvalidDataException("Архив содержит недопустимый путь.");
                    var destination = Path.GetFullPath(Path.Combine(staging, normalized));
                    var prefix = Path.GetFullPath(staging) + Path.DirectorySeparatorChar;
                    if (!destination.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Путь файла выходит за пределы архива.");
                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    var entry = archive.GetEntry(item.Path) ?? throw new InvalidDataException("Файл отсутствует: " + item.Path);
                    await using var input = entry.Open();
                    await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, FileOptions.Asynchronous | FileOptions.SequentialScan);
                    await input.CopyToAsync(output, cancellationToken);
                }
            }
            foreach (var item in manifest.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var relative = item.Path.Replace('/', Path.DirectorySeparatorChar);
                var source = Path.Combine(staging, relative);
                var target = Path.Combine(_dataRoot, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                var temp = target + ".restore-tmp";
                File.Copy(source, temp, true);
                File.Move(temp, target, true);
            }
            return new AtlasBackupResult(safety.ArchivePath, manifest.FileCount, manifest.TotalBytes, manifest.CreatedAt);
        }
        finally
        {
            try { Directory.Delete(staging, true); } catch { }
        }
    }
}
