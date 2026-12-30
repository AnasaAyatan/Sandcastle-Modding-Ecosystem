#if !SCMM_NEXUS
using System.Net;
using System.Text;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("SCSE.Tests")]

namespace Sandcastle.Mods.Infrastructure;

public static class CatalogDownloader
{
    public static async Task<string> DownloadAsync(string url, CancellationToken cancellationToken = default)
    {
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            AutomaticDecompression = DecompressionMethods.None
        };
        using var client = new HttpClient(handler);
        return await DownloadAsync(client, url, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<string> DownloadAsync(HttpClient client, string url, CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Port != 443 ||
            uri.Host.Length == 0 || uri.Query.Length != 0)
            throw new InvalidDataException("Use an explicit HTTPS catalog URL on port 443 without credentials, query or fragment.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException($"Catalog download rejected: HTTP {(int)response.StatusCode}.");
        if (response.Content.Headers.ContentLength > SignedCatalog.MaxEnvelopeBytes ||
            response.Content.Headers.ContentEncoding.Any())
            throw new InvalidDataException("Oversized or encoded catalog response.");
        await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        var buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) != 0)
        {
            if (bytes.Length + count > SignedCatalog.MaxEnvelopeBytes)
                throw new InvalidDataException("Catalog response exceeds size limit.");
            bytes.Write(buffer, 0, count);
        }
        return new UTF8Encoding(false, true).GetString(bytes.ToArray());
    }
}

#endif
