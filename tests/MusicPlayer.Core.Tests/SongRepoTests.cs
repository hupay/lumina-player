using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Tests;

public class SongRepoTests
{
    private static Song MakeSong(string path, string title = "Song", string artist = "Artist", string album = "Album")
        => new()
        {
            FilePath = path,
            Title = title,
            Artist = artist,
            Album = album,
            AlbumArtist = artist,
            DurationMs = 200_000,
            Format = "mp3",
            SizeBytes = 1024,
            HasCover = true,
            CoverSource = SongCoverSource.Embedded
        };

    [Fact]
    public void Upsert_returns_id_and_inserts()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);

        var id = repo.Upsert(MakeSong(@"C:\music\a.mp3"));

        Assert.True(id > 0);
        Assert.NotNull(repo.GetById(id));
        Assert.NotNull(repo.GetByPath(@"C:\music\a.mp3"));
    }

    [Fact]
    public void Upsert_same_path_updates_row_not_duplicate()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);

        repo.Upsert(MakeSong(@"C:\music\a.mp3", title: "First"));
        repo.Upsert(MakeSong(@"C:\music\a.mp3", title: "Second"));

        var all = repo.All();
        Assert.Single(all);
        Assert.Equal("Second", all[0].Title);
    }

    [Fact]
    public void Search_matches_title_artist_album()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);
        repo.Upsert(MakeSong(@"1.mp3", title: "青花瓷"));
        repo.Upsert(MakeSong(@"2.mp3", artist: "周杰伦"));
        repo.Upsert(MakeSong(@"3.mp3", album: "依然范特西"));

        Assert.Contains(repo.Search("青花"), s => s.FilePath == @"1.mp3");
        Assert.Contains(repo.Search("周杰伦"), s => s.FilePath == @"2.mp3");
        Assert.Contains(repo.Search("范特西"), s => s.FilePath == @"3.mp3");
    }

    [Fact]
    public void GetAlbums_aggregates_song_count_and_cover()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);
        repo.Upsert(MakeSong(@"1.mp3", album: "A", artist: "X"));
        repo.Upsert(MakeSong(@"2.mp3", album: "A", artist: "X"));
        repo.Upsert(MakeSong(@"3.mp3", album: "B", artist: "Y"));

        var albums = repo.GetAlbums();

        Assert.Equal(2, albums.Count);
        var albumA = Assert.Single(albums, a => a.Name == "A");
        Assert.Equal(2, albumA.SongCount);
        Assert.NotNull(albumA.CoverSongId);
    }

    [Fact]
    public void GetArtists_aggregates()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);
        repo.Upsert(MakeSong(@"1.mp3", album: "A", artist: "X"));
        repo.Upsert(MakeSong(@"2.mp3", album: "B", artist: "X"));

        var artists = repo.GetArtists();

        var artist = Assert.Single(artists, a => a.Name == "X");
        Assert.Equal(2, artist.SongCount);
        Assert.Equal(2, artist.AlbumCount);
    }

    /// <summary>多人合作的歌手要拆成多条，各自都指向这些歌（"胡夏&amp;郁可唯" → 胡夏、郁可唯）。</summary>
    [Fact]
    public void GetArtists_splits_collaborators()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);
        repo.Upsert(MakeSong(@"1.mp3", album: "AL", artist: "胡夏&郁可唯"));
        repo.Upsert(MakeSong(@"2.mp3", album: "AL2", artist: "胡夏"));

        var artists = repo.GetArtists();

        var hu = Assert.Single(artists, a => a.Name == "胡夏");
        Assert.Equal(2, hu.SongCount);
        Assert.Equal(2, hu.AlbumCount);
        var yu = Assert.Single(artists, a => a.Name == "郁可唯");
        Assert.Equal(1, yu.SongCount);
        Assert.Equal(1, yu.AlbumCount);
        Assert.DoesNotContain(artists, a => a.Name == "胡夏&郁可唯");
    }

    [Fact]
    public void GetByArtist_matches_collaborator_component()
    {
        using var temp = new TempDb();
        var repo = new SongRepo(temp.Db);
        repo.Upsert(MakeSong(@"1.mp3", artist: "胡夏&郁可唯"));

        Assert.Single(repo.GetByArtist("胡夏"));
        Assert.Single(repo.GetByArtist("郁可唯"));
        Assert.Empty(repo.GetByArtist("胡夏&郁可唯"));   // 整串不再是一个歌手条目
    }

    [Fact]
    public void GetByPlaylist_orders_by_position()
    {
        using var temp = new TempDb();
        var songs = new SongRepo(temp.Db);
        var playlists = new PlaylistRepo(temp.Db);
        var id1 = songs.Upsert(MakeSong(@"1.mp3"));
        var id2 = songs.Upsert(MakeSong(@"2.mp3"));
        var id3 = songs.Upsert(MakeSong(@"3.mp3"));
        var playlistId = playlists.Create("默认");

        playlists.AddSong(playlistId, id3);
        playlists.AddSong(playlistId, id1);
        playlists.AddSong(playlistId, id2);

        var result = songs.GetByPlaylist(playlistId);
        Assert.Equal(new[] { @"3.mp3", @"1.mp3", @"2.mp3" }, result.Select(s => s.FilePath));
    }
}
