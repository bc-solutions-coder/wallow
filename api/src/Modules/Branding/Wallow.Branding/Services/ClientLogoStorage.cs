using Microsoft.Extensions.Logging;
using Wallow.Shared.Contracts.Storage;

namespace Wallow.Branding.Application;

/// <summary>Storage is optional. The Branding module can still serve and save text without it.</summary>
public sealed partial class ClientLogoStorage(ILogger<ClientLogoStorage> logger, IStorageProvider? provider = null)
{
    public bool Available => provider is not null;

    public async Task<string> StageAsync(string clientId, Stream stream, string contentType, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(provider);
        string extension = contentType switch
        {
            "image/png" => ".png",
            "image/jpeg" => ".jpg",
            "image/webp" => ".webp",
            _ => throw new InvalidOperationException("Unsupported logo format.")
        };
        string key = $"client-logos/{Uri.EscapeDataString(clientId)}/{Guid.NewGuid():N}{extension}";
        try
        {
            await provider.UploadAsync(stream, key, contentType, ct);
            return key;
        }
        catch
        {
            // Even a failed provider call may have left partial bytes at this unique key.
            await DeleteAsync(key);
            throw;
        }
    }

    public async Task<string?> SignAsync(string key, CancellationToken ct) =>
        provider is null ? null : await provider.GetPresignedUrlAsync(key, TimeSpan.FromHours(1), forUpload: false, ct: ct);

    public async Task DeleteAsync(string? key)
    {
        if (string.IsNullOrEmpty(key))
        {
            return;
        }

        if (provider is null)
        {
            // An Identity lifecycle event can remove a row while Storage is disabled.
            LogDeferredCleanup(key);
            return;
        }

        // Both providers implement idempotent deletion, including a lost acknowledgement.
        for (int attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using CancellationTokenSource timeout = new(TimeSpan.FromSeconds(5));
                await provider.DeleteAsync(key, timeout.Token);
                return;
            }
            catch (Exception ex)
            {
                LogDeleteFailed(ex, key, attempt);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Storage disabled, reconcile unused branding logo {Key} when available")]
    private partial void LogDeferredCleanup(string key);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove unused branding logo {Key} on attempt {Attempt}")]
    private partial void LogDeleteFailed(Exception exception, string key, int attempt);
}
