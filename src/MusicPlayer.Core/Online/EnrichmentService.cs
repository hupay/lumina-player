using MusicPlayer.Core.Data;
using MusicPlayer.Core.Models;

namespace MusicPlayer.Core.Online;

public sealed record EnrichmentResult(bool CoverFetched, bool LyricsFetched, string? CoverSource);

/// <summary>
/// 在线补齐编排：封面（iTunes 主 → MusicBrainz 兜底）→ 歌词（LRCLib）。
/// 全部按需触发、经 <see cref="AsyncRateLimiter"/> 限速、结果缓存入 SQLite。
/// </summary>
public sealed class EnrichmentService(
    HttpClient http,
    ItunesClient itunes,
    MusicBrainzClient musicBrainz,
    LrclibClient lrclib,
    AsyncRateLimiter rateLimiter,
    SongRepo songs,
    CoverRepo covers,
    LyricsRepo lyrics)
{
    public async Task<EnrichmentResult> EnrichAsync(Song song, bool fetchCover, bool fetchLyrics, CancellationToken ct = default)
    {
        var coverFetched = false;
        string? coverSource = null;

        if (fetchCover && !song.HasCover)
        {
            await rateLimiter.WaitAsync(ct);
            var track = await itunes.SearchAsync(song.Artist, song.Title, ct);
            if (track?.ArtworkUrl100 is { } artworkUrl)
            {
                var bytes = await itunes.DownloadArtworkAsync(artworkUrl, ct);
                if (bytes is { Length: > 0 })
                {
                    covers.Save(song.Id, bytes);
                    ApplyCover(song, SongCoverSource.Itunes);
                    coverFetched = true;
                    coverSource = "itunes";
                }
            }

            if (!coverFetched)
            {
                await rateLimiter.WaitAsync(ct);
                var coverUrl = await musicBrainz.FindCoverUrlAsync(song.Artist, song.Title, ct);
                if (coverUrl is not null)
                {
                    var bytes = await http.GetByteArrayAsync(coverUrl, ct);
                    if (bytes is { Length: > 0 })
                    {
                        covers.Save(song.Id, bytes);
                        ApplyCover(song, SongCoverSource.Musicbrainz);
                        coverFetched = true;
                        coverSource = "musicbrainz";
                    }
                }
            }
        }

        var lyricsFetched = false;
        if (fetchLyrics && !lyrics.Has(song.Id))
        {
            await rateLimiter.WaitAsync(ct);
            var text = await lrclib.GetSyncedLyricsAsync(song.Artist, song.Title, ct);
            if (text is not null)
            {
                lyrics.Upsert(song.Id, text, "lrclib");
                lyricsFetched = true;
            }
        }

        return new EnrichmentResult(coverFetched, lyricsFetched, coverSource);
    }

    private void ApplyCover(Song song, SongCoverSource source)
    {
        song.HasCover = true;
        song.CoverSource = source;
        songs.Upsert(song); // 按 path upsert，更新 has_cover / cover_source
    }
}
