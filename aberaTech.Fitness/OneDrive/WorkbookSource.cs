using aberaTech.Fitness.Data;
using aberaTech.Fitness.Workbook;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Fitness.OneDrive;

/// <summary>What one read of the goals workbook gave.</summary>
/// <param name="Sheet">The essential rows, from this read or the last good one.</param>
/// <param name="Origin">Where the workbook was read from, for the page.</param>
/// <param name="ReadAt">When the rows in <paramref name="Sheet"/> were read.</param>
/// <param name="Modified">When the workbook was last saved, as OneDrive reports it.</param>
/// <param name="Error">Why this read failed; the sheet, if any, is the last good one.</param>
/// <param name="Configured">Whether a source is set up at all.</param>
/// <param name="Connected">Whether OneDrive has been granted.</param>
/// <param name="CanWrite">Whether a goal changed on the page can be saved into the workbook.</param>
/// <param name="Path">The workbook's path in OneDrive, or on disk for a local file.</param>
public sealed record WorkbookRead(
    GoalSheet? Sheet,
    string Origin,
    Instant? ReadAt,
    DateTimeOffset? Modified,
    string? Error,
    bool Configured,
    bool Connected,
    bool CanWrite = false,
    string? Path = null);

/// <summary>What saving one goal into the workbook gave.</summary>
/// <param name="Error">Why it was not saved, in words the page can show; null when it was.</param>
/// <param name="NeedsGrant">The grant only reads, so the owner has to connect OneDrive again.</param>
public sealed record WorkbookWrite(string? Error, bool NeedsGrant = false)
{
    public static readonly WorkbookWrite Saved = new(Error: null);
}

/// <summary>The workbook file as stored, or why it could not be fetched.</summary>
public sealed record WorkbookFile(byte[]? Bytes, string? Error);

public interface IWorkbookSource
{
    Task<WorkbookRead> ReadAsync(CancellationToken cancellationToken);

    /// <summary>The workbook's bytes as stored, for the local preview to read. Never writes the workbook.</summary>
    Task<WorkbookFile> DownloadAsync(CancellationToken cancellationToken);

    /// <summary>Sets one cell of the workbook to a number, as the sheet stores it.</summary>
    Task<WorkbookWrite> WriteAsync(int row, string column, double value, bool time, CancellationToken cancellationToken);
}

/// <summary>
/// The last good read and the access token, shared by every request. Not the
/// workbook's store: it lives in OneDrive and is read again whenever its ETag
/// changes. This is the copy shown, with its time, while OneDrive cannot answer.
/// </summary>
public sealed class WorkbookCache
{
    internal readonly SemaphoreSlim Gate = new(1, 1);
    internal string? AccessToken;
    internal Instant AccessTokenExpires;
    internal string? ETag;
    internal GoalSheet? Sheet;
    internal Instant? ReadAt;
    internal DateTimeOffset? Modified;

    /// <summary>Whether the access token was issued with the write scope.</summary>
    internal bool CanWrite;

    internal void Forget()
    {
        AccessToken = null;
        CanWrite = false;
        ETag = null;
        Sheet = null;
        ReadAt = null;
        Modified = null;
    }
}

/// <summary>Reads the goals workbook from the owner's OneDrive, or from a file in development and tests.</summary>
public sealed class WorkbookSource(
    OneDriveOptions options,
    WorkbookCache cache,
    IServiceProvider services,
    IClock clock) : IWorkbookSource
{
    public const string ProtectorPurpose = "aberaTech.Fitness.OneDriveRefreshToken";

    /// <summary>An access token this close to expiry is refreshed first.</summary>
    private static readonly Duration TokenMargin = Duration.FromMinutes(5);

    public async Task<WorkbookRead> ReadAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(options.LocalWorkbookPath)) return ReadLocal(LocalReadPath);
        if (!options.IsConfigured) return new WorkbookRead(null, "OneDrive", null, null, null, Configured: false, Connected: false, Path: options.WorkbookPath);

        await cache.Gate.WaitAsync(cancellationToken);
        try
        {
            return await ReadOneDriveAsync(cancellationToken);
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    public async Task<WorkbookFile> DownloadAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(options.LocalWorkbookPath))
        {
            try
            {
                return new WorkbookFile(await File.ReadAllBytesAsync(LocalReadPath, cancellationToken), null);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                return new WorkbookFile(null, "The goals file on this server cannot be read.");
            }
        }

        if (!options.IsConfigured) return new WorkbookFile(null, "This deployment has no OneDrive connection set up.");

        await cache.Gate.WaitAsync(cancellationToken);
        try
        {
            var database = services.GetRequiredService<FitnessDbContext>();
            var connection = await database.OneDriveConnections.SingleOrDefaultAsync(c => c.Id == 1, cancellationToken);
            if (connection is null) return new WorkbookFile(null, "OneDrive is not connected.");

            var client = services.GetRequiredService<OneDriveClient>();
            await EnsureTokenAsync(database, connection, client, cancellationToken);
            return new WorkbookFile(await client.DownloadAsync(cache.AccessToken!, options.WorkbookPath, cancellationToken), null);
        }
        catch (Exception e) when (e is OneDriveException or HttpRequestException or TaskCanceledException
                                      or System.Security.Cryptography.CryptographicException)
        {
            if (cancellationToken.IsCancellationRequested) throw;
            if (e is OneDriveException { Status: System.Net.HttpStatusCode.Unauthorized }) cache.AccessToken = null;
            return new WorkbookFile(null, Reason(e, cancellationToken));
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    public async Task<WorkbookWrite> WriteAsync(int row, string column, double value, bool time, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(options.LocalWorkbookPath)) return await WriteLocalAsync(row, column, value, time, cancellationToken);
        if (!options.IsConfigured) return new WorkbookWrite("This deployment has no OneDrive connection set up.");

        await cache.Gate.WaitAsync(cancellationToken);
        try
        {
            var database = services.GetRequiredService<FitnessDbContext>();
            var connection = await database.OneDriveConnections.SingleOrDefaultAsync(c => c.Id == 1, cancellationToken);
            if (connection is null) return new WorkbookWrite("OneDrive is not connected.", NeedsGrant: true);

            var client = services.GetRequiredService<OneDriveClient>();
            await EnsureTokenAsync(database, connection, client, cancellationToken);
            if (!cache.CanWrite)
            {
                return new WorkbookWrite("OneDrive was connected to read only. Connect it again so this page can save goals.", NeedsGrant: true);
            }

            // The newest bytes and their ETag, so the upload is refused if
            // Excel saves in between.
            var file = await client.MetadataAsync(cache.AccessToken!, options.WorkbookPath, cancellationToken);
            var bytes = await client.DownloadAsync(cache.AccessToken!, options.WorkbookPath, cancellationToken);
            var edited = GoalWorkbook.SetNumber(bytes, row, column, value, time);
            var saved = await client.UploadAsync(cache.AccessToken!, options.WorkbookPath, edited, file.ETag, cancellationToken);

            using var stream = new MemoryStream(edited, writable: false);
            cache.Sheet = GoalWorkbook.Parse(stream);
            cache.ETag = saved.ETag;
            cache.Modified = saved.LastModified;
            cache.ReadAt = clock.GetCurrentInstant();
            return WorkbookWrite.Saved;
        }
        catch (Exception e) when (e is OneDriveException or GoalWorkbookException or HttpRequestException or TaskCanceledException
                                      or System.Security.Cryptography.CryptographicException)
        {
            if (cancellationToken.IsCancellationRequested) throw;
            if (e is OneDriveException { Status: System.Net.HttpStatusCode.Unauthorized }) cache.AccessToken = null;
            var needsGrant = e is OneDriveException { Status: System.Net.HttpStatusCode.Forbidden or System.Net.HttpStatusCode.Unauthorized };
            return new WorkbookWrite(Reason(e, cancellationToken), needsGrant);
        }
        finally
        {
            cache.Gate.Release();
        }
    }

    /// <summary>The file a local save writes: the copy when one is set, else the workbook itself.</summary>
    private string LocalWritePath =>
        string.IsNullOrWhiteSpace(options.LocalWorkbookCopyPath) ? options.LocalWorkbookPath : options.LocalWorkbookCopyPath;

    /// <summary>The file a local read takes: the copy once a save has made it, else the workbook.</summary>
    private string LocalReadPath =>
        !string.IsNullOrWhiteSpace(options.LocalWorkbookCopyPath) && File.Exists(options.LocalWorkbookCopyPath)
            ? options.LocalWorkbookCopyPath
            : options.LocalWorkbookPath;

    /// <summary>Whether a local save can land: the file it writes, or for a copy not made yet, its folder.</summary>
    private bool LocalWritable()
    {
        var path = LocalWritePath;
        return File.Exists(path) ? Writable(path) : Directory.Exists(System.IO.Path.GetDirectoryName(path));
    }

    private async Task<WorkbookWrite> WriteLocalAsync(int row, string column, double value, bool time, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await File.ReadAllBytesAsync(LocalReadPath, cancellationToken);
            await File.WriteAllBytesAsync(LocalWritePath, GoalWorkbook.SetNumber(bytes, row, column, value, time), cancellationToken);
            return WorkbookWrite.Saved;
        }
        catch (GoalWorkbookException e)
        {
            return new WorkbookWrite(e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new WorkbookWrite("The goals file on this server cannot be written, so the goal was not saved.");
        }
    }

    /// <summary>
    /// Whether a local workbook can be written. A read-only mount, such as the
    /// synthetic fixture under make up, is read here and never offered for edit.
    /// </summary>
    private static bool Writable(string path)
    {
        try
        {
            using var _ = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// An access token, refreshed when it is near expiry. A grant made before
    /// goals could be saved here holds only the read scope. Its refresh for
    /// the write scope is refused, so it is asked again for reading alone, and
    /// the page offers to connect again.
    /// </summary>
    private async Task EnsureTokenAsync(FitnessDbContext database, OneDriveConnection connection, OneDriveClient client, CancellationToken cancellationToken)
    {
        var now = clock.GetCurrentInstant();
        if (cache.AccessToken is not null && now + TokenMargin < cache.AccessTokenExpires) return;

        var protector = services.GetRequiredService<IDataProtectionProvider>().CreateProtector(ProtectorPurpose);
        var refresh = protector.Unprotect(connection.ProtectedRefreshToken);
        OneDriveTokens tokens;
        try
        {
            tokens = await client.RefreshAsync(refresh, cancellationToken);
            cache.CanWrite = true;
        }
        catch (OneDriveException)
        {
            tokens = await client.RefreshAsync(refresh, cancellationToken, OneDriveClient.ReadScope);
            cache.CanWrite = false;
        }

        cache.AccessToken = tokens.AccessToken;
        cache.AccessTokenExpires = now + Duration.FromSeconds(tokens.ExpiresInSeconds);

        // Personal accounts rotate the refresh token; the newest one is
        // the one that will work next time.
        connection.ProtectedRefreshToken = protector.Protect(tokens.RefreshToken);
        await database.SaveChangesAsync(cancellationToken);
    }

    private static string Reason(Exception e, CancellationToken cancellationToken) => e switch
    {
        TaskCanceledException when !cancellationToken.IsCancellationRequested => "OneDrive did not answer in time.",
        HttpRequestException => "OneDrive could not be reached.",
        System.Security.Cryptography.CryptographicException => "The stored sign-in could not be unsealed. Connect OneDrive again.",
        _ => e.Message
    };

    private WorkbookRead ReadLocal(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var sheet = GoalWorkbook.Parse(stream);
            return new WorkbookRead(sheet, "file", clock.GetCurrentInstant(), File.GetLastWriteTimeUtc(path), null, true, true, CanWrite: LocalWritable(), Path: path);
        }
        catch (Exception e) when (e is GoalWorkbookException or IOException or UnauthorizedAccessException)
        {
            return new WorkbookRead(null, "file", null, null, e.Message, true, true, Path: path);
        }
    }

    private async Task<WorkbookRead> ReadOneDriveAsync(CancellationToken cancellationToken)
    {
        var database = services.GetRequiredService<FitnessDbContext>();
        var connection = await database.OneDriveConnections.SingleOrDefaultAsync(c => c.Id == 1, cancellationToken);
        if (connection is null)
        {
            cache.Forget();
            return new WorkbookRead(null, "OneDrive", null, null, null, Configured: true, Connected: false, Path: options.WorkbookPath);
        }

        var client = services.GetRequiredService<OneDriveClient>();

        try
        {
            await EnsureTokenAsync(database, connection, client, cancellationToken);

            var file = await client.MetadataAsync(cache.AccessToken!, options.WorkbookPath, cancellationToken);
            if (cache.Sheet is null || !string.Equals(file.ETag, cache.ETag, StringComparison.Ordinal))
            {
                var bytes = await client.DownloadAsync(cache.AccessToken!, options.WorkbookPath, cancellationToken);
                using var stream = new MemoryStream(bytes, writable: false);
                cache.Sheet = GoalWorkbook.Parse(stream);
                cache.ETag = file.ETag;
                cache.Modified = file.LastModified;
            }

            cache.ReadAt = clock.GetCurrentInstant();
            return new WorkbookRead(cache.Sheet, "OneDrive", cache.ReadAt, cache.Modified, null, true, true, cache.CanWrite, options.WorkbookPath);
        }
        catch (Exception e) when (e is OneDriveException or GoalWorkbookException or HttpRequestException or TaskCanceledException
                                      or System.Security.Cryptography.CryptographicException)
        {
            if (e is OneDriveException { Status: System.Net.HttpStatusCode.Unauthorized }) cache.AccessToken = null;

            if (cancellationToken.IsCancellationRequested) throw;
            return new WorkbookRead(cache.Sheet, "OneDrive", cache.ReadAt, cache.Modified, Reason(e, cancellationToken), true, true, cache.CanWrite, options.WorkbookPath);
        }
    }
}
