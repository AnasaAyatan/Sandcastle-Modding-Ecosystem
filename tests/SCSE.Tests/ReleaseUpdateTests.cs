using System.Net;
using System.Text.Json;
using Sandcastle.Mods.Infrastructure;

internal static class ReleaseUpdateTests
{
    private static object Item(string tag, bool draft = false, string? link = null, bool twice = false,
        string? digest = null, string? name = null)
    {
        name ??= "Sandcastle-Modding-Ecosystem-" + tag + ".zip";
        var asset = new
        {
            name, state = "uploaded", digest = digest ?? "sha256:" + new string('e', 64),
            browser_download_url = link ?? "https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/download/" + tag + "/" + name
        };
        return new { tag_name = tag, draft, prerelease = tag.EndsWith("-preview", StringComparison.Ordinal),
            assets = twice ? new[] { asset, asset } : new[] { asset } };
    }

    private static ReleaseCheck Parse(string installed, params object[] releases) =>
        ReleaseUpdates.Parse(JsonSerializer.SerializeToUtf8Bytes(releases), installed);

    private static void Require(bool ok)
    {
        if (!ok) throw new Exception("Unexpected update result.");
    }

    private static void Reject(Action action)
    {
        try { action(); }
        catch (InvalidDataException) { return; }
        throw new Exception("Invalid release accepted.");
    }

    private sealed class Fake(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
        {
            Require(request.Method == HttpMethod.Get && request.RequestUri?.AbsoluteUri == ReleaseUpdates.Endpoint &&
                request.Content is null && request.Headers.Authorization is null && !request.Headers.Contains("Cookie"));
            return Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body) });
        }
    }

    public static void Run(Action<string, Action> test)
    {
        const string local = "v0.10.1-preview";
        test("updates compare numeric versions across stable and preview GitHub releases", () =>
        {
            var r = Parse(local, Item("v0.9.9"), Item("v0.10.10-preview"), Item("v0.10.2"), Item("v9.0.0", true));
            Require(r.UpdateAvailable && r.LatestTag == "v0.10.10-preview" && r.Sha256 == new string('E', 64));
        });
        test("updates prefer same-version stable and avoid downgrades", () =>
        {
            Require(Parse(local, Item("v0.10.1"), Item(local)).UpdateAvailable);
            Require(!Parse(local, Item(local)).UpdateAvailable);
            Require(!Parse(local, Item("v0.10.0-preview")).UpdateAvailable);
            Require(!Parse("v0.10.1", Item("v0.11.0-preview"), Item("v0.10.1")).UpdateAvailable);
        });
        test("regular 0.12 release supersedes preview and never advertises a preview", () =>
        {
            Require(Parse("v0.12.0-preview", Item("v0.12.0-preview"), Item("v0.12.0")).UpdateAvailable);
            Require(!Parse("v0.12.0", Item("v0.12.0"), Item("v0.13.0-preview")).UpdateAvailable);
            Reject(() => Parse("v0.12.0", Item("v0.12.0-preview")));
        });
        test("updates reject wrong host, wrong package, invalid tag, duplicate or unverified assets", () =>
        {
            foreach (var invalid in new[] { Item(local, link:"https://example.org/mod.zip"),
                Item(local, name:"Vortex.zip"), Item("v1.0.0/../../a"), Item(local, twice:true),
                Item(local, digest:"sha256:abc"), Item(local, draft:true) })
                Reject(() => Parse(local, invalid));
            Reject(() => Parse(local));
        });
        test("update check requests only public metadata from a fixed endpoint", () =>
        {
            using var client = new HttpClient(new Fake(HttpStatusCode.OK, JsonSerializer.Serialize(new[] { Item(ReleaseUpdates.InstalledTag) })));
            var result = ReleaseUpdates.CheckAsync(client, default).GetAwaiter().GetResult();
            Require(result.ReleaseUrl == "https://github.com/AnasaAyatan/Sandcastle-Modding-Ecosystem/releases/tag/" + ReleaseUpdates.InstalledTag);
        });
        test("update check rejects redirects, rate limiting and oversized responses", () =>
        {
            foreach (var status in new[] { HttpStatusCode.Redirect, HttpStatusCode.TooManyRequests, HttpStatusCode.OK })
            {
                using var client = new HttpClient(new Fake(status, status == HttpStatusCode.OK
                    ? new string('x', ReleaseUpdates.MaxBytes + 1) : "[]"));
                Reject(() => ReleaseUpdates.CheckAsync(client, default).GetAwaiter().GetResult());
            }
        });
    }
}
