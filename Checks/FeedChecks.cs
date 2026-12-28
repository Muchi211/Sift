using System.Net;
using Sift;

internal static class FeedChecks
{
    sealed class Mock(string destination) : HttpMessageHandler
    {
        public int Calls;
        public bool Anonymous = true;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            ++Calls;
            Anonymous &= request.Headers.Authorization == null && request.Headers.Referrer == null &&
                !request.Headers.Contains("Cookie") && request.Headers.ProxyAuthorization == null;
            var response = new HttpResponseMessage(HttpStatusCode.Redirect);
            response.Headers.Location = new Uri(destination);
            return Task.FromResult(response);
        }
    }
    public static async Task Run(string dir, Action<string, bool> check, bool network)
    {
        var mock = new Mock(SiftUpdate.Repo + "/releases/tag/v0.3.0");
        using (var feed = new ReleaseFeed(mock))
        {
            var tag = await feed.Latest(default);
            check("Public update check is anonymous and sends no website state", tag == new Version(0, 3, 0) && mock.Calls == 1 && mock.Anonymous);
        }
        foreach (string unexpected in new[] { "https://github.com/login", "https://other.example/a", "https://release-assets.githubusercontent.com/github-production-release-asset/100/wrong" })
        {
            var redirect = new Mock(unexpected);
            using var feed = new ReleaseFeed(redirect);
            var rejected = false;
            try { await feed.Latest(default); } catch (InvalidDataException) { rejected = true; }
            check("Non-release tag cannot trigger update", rejected && redirect.Calls == 1);
            var local = Path.Combine(dir, "unexpected.zip");
            rejected = false;
            try { await feed.Download(new Version(0, 3, 0), local, new Progress<(long, long)>(), default); }
            catch (InvalidDataException) { rejected = true; }
            check("An update cannot redirect to sign-in, another repository or another host", rejected && redirect.Calls == 2 && redirect.Anonymous && !File.Exists(local));
        }
        if (!network) return;
        using var live = new ReleaseFeed();
        using var limit = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        var version = await live.Latest(limit.Token);
        check("Anonymous release discovery returns " + version, version >= new Version(0, 2, 1));
        string file = Path.Combine(dir, "live-release.zip");
        await live.Download(version, file, new Progress<(long, long)>(), limit.Token);
        var baseline = new Version(0, 1, 0);
        check("Live anonymous download has a valid version and signature", SiftUpdate.Verify(file, baseline) == version);
        var staged = SiftUpdate.StageForRestart(file, baseline, version, Path.Combine(dir, "stage-live"));
        using var installed = File.OpenRead(staged.Path);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(installed));
        check("Signed Windows installer staged without execution " + hash, hash == staged.Sha256);
    }
}
