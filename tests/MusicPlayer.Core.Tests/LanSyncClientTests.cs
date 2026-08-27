using System.Net;
using System.Text;
using MusicPlayer.Core.Online;

namespace MusicPlayer.Core.Tests;

public class LanSyncClientTests
{
    private static HttpResponseMessage Json(string json) => new(HttpStatusCode.OK) { Content = new StringContent(json) };

    private static string ManifestJson(int songs, params string[] keys)
    {
        var items = string.Join(",", keys.Select(k =>
            $"{{\"audioKey\":\"{k}\",\"title\":\"t\",\"artist\":\"a\",\"album\":\"al\",\"sizeBytes\":10}}"));
        return "{\"songs\":[" + items + "],\"playlists\":[],\"stats\":{\"songs\":[]}}";
    }

    [Fact]
    public async Task GetManifest_parses_songs()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Contains("/manifest", req.RequestUri!.ToString());
            return Json(ManifestJson(2, "K1", "K2"));
        });
        using var http = new HttpClient(handler);
        var client = new LanSyncClient(handler);

        var m = await client.GetManifestAsync("http://pc:1");

        Assert.NotNull(m);
        Assert.Equal(2, m!.Songs.Count);
        Assert.Equal("K1", m.Songs[0].AudioKey);
    }

    [Fact]
    public async Task Merge_roundtrips_result()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Contains("/merge", req.RequestUri!.ToString());
            return Json("""{"missingHere":["M1"],"haveHere":["H1","H2"]}""");
        });
        var client = new LanSyncClient(handler);

        var r = await client.MergeAsync("http://pc:1", new LanManifestDto());

        Assert.Equal(["M1"], r.MissingHere);
        Assert.Equal(["H1", "H2"], r.HaveHere);
    }

    [Fact]
    public async Task DownloadTo_saves_bytes()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Contains("action=download", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([9, 9, 9]) };
        });
        var client = new LanSyncClient(handler);
        using var dir = new TempDir();

        var ok = await client.DownloadToAsync("http://pc:1", "K1", dir.Path);

        Assert.True(ok);
        var file = Assert.Single(Directory.GetFiles(dir.Path));
        Assert.Equal(new byte[] { 9, 9, 9 }, File.ReadAllBytes(file));
    }

    [Fact]
    public async Task Upload_sends_file()
    {
        var handler = new StubHttpHandler(req =>
        {
            Assert.Contains("action=upload", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new LanSyncClient(handler);
        using var dir = new TempDir();
        var f = Path.Combine(dir.Path, "x.mp3");
        File.WriteAllText(f, "data");

        var ok = await client.UploadAsync("http://pc:1", "K1", f);

        Assert.True(ok);
    }

    [Fact]
    public async Task Sync_downloads_missing_and_uploads_have_but_absent()
    {
        // merge 返回 missingHere=[M1], haveHere=[H1]（本地有 H1 文件）+ [H2]（本地无文件→跳过）
        var handler = new StubHttpHandler(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.Contains("/merge"))
                return Json("""{"missingHere":["M1"],"haveHere":["H1","H2"]}""");
            if (u.Contains("action=download"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
            if (u.Contains("action=upload"))
                return new HttpResponseMessage(HttpStatusCode.OK);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client = new LanSyncClient(handler);
        using var dir = new TempDir();
        var local = Path.Combine(dir.Path, "H1.audio");
        File.WriteAllBytes(local, [5]);

        var summary = await client.SyncAsync("http://pc:1", new LanManifestDto(), dir.Path,
            new Dictionary<string, string> { ["H1"] = local, ["H2"] = Path.Combine(dir.Path, "missing.audio") });

        Assert.Equal(1, summary.Downloaded);
        Assert.Equal(1, summary.Uploaded);
        Assert.Equal(1, summary.Duplicate); // H2 无本地文件 → 计为 duplicate
    }
}
