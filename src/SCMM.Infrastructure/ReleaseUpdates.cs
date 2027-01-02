using System.Net;
using System.Text.Json;
using Sandcastle.Mods.Core;

namespace Sandcastle.Mods.Infrastructure;

public sealed record ReleaseCheck(string InstalledTag, string LatestTag, bool UpdateAvailable,
    string ReleaseUrl, string ArchiveName, string Sha256);

// Distribution revisions are independent of the in-game adapter's product/API versions.
public static class ReleaseUpdates
{
    public const string InstalledTag = "v0.12.0-preview";
#if !SCMM_NEXUS
    private const string Repository = "AnasaAyatan/Sandcastle-Modding-Ecosystem";
    internal const string Endpoint = "https://api.github.com/repos/" + Repository + "/releases?per_page=30";
    private const string Releases = "https://github.com/" + Repository + "/releases/";
    internal const int MaxBytes = 2 * 1024 * 1024;

    public static async Task<ReleaseCheck> CheckAsync(CancellationToken cancellationToken = default)
    {
        using var client = new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
            AutomaticDecompression = DecompressionMethods.None
        });
        return await CheckAsync(client, cancellationToken).ConfigureAwait(false);
    }

    internal static async Task<ReleaseCheck> CheckAsync(HttpClient client, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, Endpoint);
        request.Headers.UserAgent.ParseAdd("Sandcastle-Mod-Manager");
        request.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
            timeout.Token).ConfigureAwait(false);
        if (response.StatusCode != HttpStatusCode.OK)
            throw new InvalidDataException($"GitHub returned HTTP {(int)response.StatusCode}. Try again later.");
        if (response.Content.Headers.ContentLength > MaxBytes || response.Content.Headers.ContentEncoding.Any())
            throw new InvalidDataException("Unexpected size or encoding in GitHub response.");
        await using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
        using var bytes = new MemoryStream();
        byte[] buffer = new byte[16384];
        int count;
        while ((count = await input.ReadAsync(buffer.AsMemory(), timeout.Token).ConfigureAwait(false)) > 0)
        {
            if (bytes.Length + count > MaxBytes) throw new InvalidDataException("Release list is too large.");
            bytes.Write(buffer, 0, count);
        }
        return Parse(bytes.ToArray(), InstalledTag);
    }

    private static (Version Number, bool Stable)? ParseTag(string? tag)
    {
        if (tag is not { Length: > 1 and <= 42 } || tag[0] != 'v') return null;
        bool preview = tag.EndsWith("-preview", StringComparison.Ordinal);
        string number = preview ? tag[1..^8] : tag[1..];
        return StableVersions.TryVersion(number, out var version) ? (version, !preview) : null;
    }

    private static string? Text(JsonElement obj, string field) =>
        obj.TryGetProperty(field, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;

    internal static ReleaseCheck Parse(byte[] bytes, string installed)
    {
        var current = ParseTag(installed) ?? throw new InvalidDataException("Invalid local distribution tag.");
        using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 24 });
        if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() > 30)
            throw new InvalidDataException("Unexpected GitHub release list.");
        (Version Number, bool Stable)? best = null;
        ReleaseCheck? result = null;
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object ||
                !release.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !release.TryGetProperty("prerelease", out var pre) ||
                !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                continue;
            string? tag = Text(release, "tag_name");
            if (tag is null || ParseTag(tag) is not { } version ||
                pre.ValueKind != (version.Stable ? JsonValueKind.False : JsonValueKind.True) ||
                (current.Stable && !version.Stable) ||
                (best.HasValue && version.CompareTo(best.Value) <= 0)) continue;
            string name = $"Sandcastle-Modding-Ecosystem-{tag}.zip";
            var matches = assets.EnumerateArray().Where(a =>
                a.ValueKind == JsonValueKind.Object && Text(a, "name") == name).Take(2).ToList();
            if (matches.Count != 1) continue;
            var asset = matches[0];
            var hash = Text(asset, "digest");
            if (Text(asset, "state") != "uploaded" ||
                Text(asset, "browser_download_url") != Releases + "download/" + tag + "/" + name ||
                hash is not { Length: 71 } || !hash.StartsWith("sha256:", StringComparison.Ordinal) ||
                !hash[7..].All(Uri.IsHexDigit)) continue;
            best = version;
            result = new ReleaseCheck(installed, tag, version.CompareTo(current) > 0,
                Releases + "tag/" + tag, name, hash[7..].ToUpperInvariant());
        }
        return result ?? throw new InvalidDataException("No matching SCSE + SCMM release with a SHA-256 was found.");
    }
#endif
}
