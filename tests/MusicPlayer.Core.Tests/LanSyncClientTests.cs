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
    public async Task Download_bytes_verifies_content_hash()
    {
        var body = new byte[] { 1, 2, 3, 4, 5 };
        var hash = LanSyncProtocol.Sha256Hex(body);
        var handler = new StubHttpHandler(req =>
        {
            Assert.Contains("action=download", req.RequestUri!.ToString());
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body) };
            resp.Headers.TryAddWithoutValidation(LanSyncProtocol.ContentShaHeader, hash);
            return resp;
        });
        var client = new LanSyncClient(handler);

        var got = await client.DownloadBytesAsync("http://pc:1", "K1");

        Assert.Equal(body, got);
    }

    [Fact]
    public async Task Download_bytes_throws_on_hash_mismatch()
    {
        var handler = new StubHttpHandler(req =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(new byte[] { 1, 2, 3 }) };
            resp.Headers.TryAddWithoutValidation(LanSyncProtocol.ContentShaHeader, "deadbeef");
            return resp;
        });
        var client = new LanSyncClient(handler);

        await Assert.ThrowsAsync<InvalidDataException>(() => client.DownloadBytesAsync("http://pc:1", "K1"));
    }

    [Fact]
    public async Task Upload_sends_sha256_header()
    {
        var body = new byte[] { 9, 8, 7 };
        var handler = new StubHttpHandler(req =>
        {
            Assert.Equal(LanSyncProtocol.Sha256Hex(body), req.Content!.Headers.GetValues(LanSyncProtocol.ContentShaHeader).First());
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        var client = new LanSyncClient(handler);

        Assert.True(await client.UploadBytesAsync("http://pc:1", "K1", body));
    }

    [Fact]
    public void ParseAccessAddresses_splits_multiple_and_extracts_key()
    {
        var text = "http://192.168.1.5:52301?key=abc&exp=1000\nhttp://172.16.0.1:52301?key=def&exp=2000；plain_junk;http://bad";
        var list = LanSyncProtocol.ParseAccessAddresses(text);

        Assert.Equal(2, list.Count);
        Assert.Equal("http://192.168.1.5:52301", list[0].BaseUrl);
        Assert.Equal("abc", list[0].Key);
        Assert.Equal(1000L, list[0].ExpiresAt);
        Assert.Equal("http://172.16.0.1:52301", list[1].BaseUrl);
        Assert.Equal("def", list[1].Key);
    }

    [Fact]
    public void ParseAccessAddresses_ignores_missing_key_and_invalid()
    {
        var list = LanSyncProtocol.ParseAccessAddresses(
            "http://192.168.1.5:52301 (无 key)\nhttp://192.168.1.6:52301?other=1\nnot-a-url\nhttp://192.168.1.7:52301?key=ok&exp=123");

        Assert.Single(list);
        Assert.Equal("http://192.168.1.7:52301", list[0].BaseUrl);
        Assert.Equal("ok", list[0].Key);
        Assert.Equal(123L, list[0].ExpiresAt);
    }

    [Fact]
    public async Task Sync_downloads_have_and_uploads_missing()
    {
        // merge 返回 haveHere=[H1,H2]（PC 有）：H1 本地无→下载，H2 已在本地→去重跳过
        //            missingHere=[M1,M2]（PC 缺）：M1 本地有文件→上传，M2 无本地文件→跳过
        var handler = new StubHttpHandler(req =>
        {
            var u = req.RequestUri!.ToString();
            if (u.Contains("/merge"))
                return Json("""{"missingHere":["M1","M2"],"haveHere":["H1","H2"]}""");
            if (u.Contains("action=download"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) };
            if (u.Contains("action=upload"))
                return new HttpResponseMessage(HttpStatusCode.OK);
            return new HttpResponseMessage(HttpStatusCode.NotFound);
        });
        var client = new LanSyncClient(handler);
        using var dir = new TempDir();
        var m1File = Path.Combine(dir.Path, "M1.audio");
        File.WriteAllBytes(m1File, [5]);

        var mine = new LanManifestDto();
        mine.Songs.Add(new LanSongDto { AudioKey = "H2" }); // 已在本地的 PC 歌曲
        mine.Songs.Add(new LanSongDto { AudioKey = "M1" });
        mine.Songs.Add(new LanSongDto { AudioKey = "M2" });

        var summary = await client.SyncAsync("http://pc:1", mine, dir.Path,
            new Dictionary<string, string> { ["M1"] = m1File });

        Assert.Equal(1, summary.Downloaded); // 仅 H1（H2 已在本地跳过）
        Assert.Equal(1, summary.Uploaded);   // 仅 M1（M2 无本地文件跳过）
        Assert.Equal(2, summary.Duplicate);  // H2（已本地）+ M2（无文件）
    }

    [Fact]
    public async Task Probe_returns_peer_on_ok()
    {
        var handler = new StubHttpHandler(req => Json("{}"));
        var client = new LanSyncClient(handler);

        var (peer, err) = await client.ProbePeerAsync("http://pc:1");

        Assert.Null(err);
        Assert.NotNull(peer);
    }

    [Fact]
    public async Task Probe_reports_key_error_on_401()
    {
        var handler = new StubHttpHandler(req => new HttpResponseMessage(HttpStatusCode.Unauthorized));
        var client = new LanSyncClient(handler);

        var (peer, err) = await client.ProbePeerAsync("http://pc:1");

        Assert.Null(peer);
        Assert.Contains("key", err, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Probe_reports_unreachable_on_refused()
    {
        var handler = new StubHttpHandler(_ => throw new HttpRequestException());
        var client = new LanSyncClient(handler);

        var (peer, err) = await client.ProbePeerAsync("http://pc:1");

        Assert.Null(peer);
        Assert.Contains("不可达", err);
    }
}
