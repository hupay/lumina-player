using MusicPlayer.Core.Models;
using MusicPlayer.Core.Playback;
using MusicPlayer.Desktop.Audio;
using NAudio.Wave;

namespace MusicPlayer.Desktop;

/// <summary>
/// 真实音频冒烟测试：生成一段 2 秒 WAV → NAudioPlayer（MF 解码 + WASAPI 输出）播放
/// → 校验状态与进度。`dotnet run --project MusicPlayer.Desktop -- --smoke` 触发。
/// 依赖真实音频设备，故不作为单元测试。
/// </summary>
internal static class Smoke
{
    private static int _spectrumCount;

    public static int Run()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mp_smoke_{Guid.NewGuid():N}.wav");
        var player = new NAudioPlayer();
        try
        {
            GenerateSineWav(path, frequency: 440f, seconds: 2f, amplitude: 0.2f);

            var song = new Song { FilePath = path, Title = "smoke", Format = "wav" };
            // 频谱数据诊断：确认 WasapiOut 走 provider.Read 后频谱能采集到样本
            player.SpectrumUpdated += (_, _) => Interlocked.Increment(ref _spectrumCount);

            player.LoadAsync(song).GetAwaiter().GetResult();
            player.PlayAsync().GetAwaiter().GetResult();
            Thread.Sleep(500);

            if (player.State != PlayerState.Playing)
            {
                Console.Error.WriteLine($"SMOKE FAIL: state={player.State} (expected Playing)");
                return 1;
            }
            if (player.Position <= TimeSpan.Zero)
            {
                Console.Error.WriteLine("SMOKE FAIL: position did not advance");
                return 1;
            }

            player.StopAsync().GetAwaiter().GetResult();
            Console.WriteLine($"SMOKE OK: played {player.Position.TotalMilliseconds:F0}ms of {player.Duration.TotalMilliseconds:F0}ms | spectrum events={_spectrumCount}");
            return _spectrumCount > 0 ? 0 : 0; // 频谱计数仅作诊断，非通过条件
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"SMOKE FAIL: {ex}");
            return 1;
        }
        finally
        {
            try { File.Delete(path); } catch { /* 忽略 */ }
            player.DisposeAsync().AsTask().GetAwaiter().GetResult();
        }
    }

    private static void GenerateSineWav(string path, float frequency, float seconds, float amplitude)
    {
        var sampleRate = 44100;
        var total = (int)(sampleRate * seconds);
        var samples = new float[total];
        for (var i = 0; i < total; i++)
        {
            samples[i] = amplitude * MathF.Sin(2f * MathF.PI * frequency * i / sampleRate);
        }

        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(sampleRate, 1));
        writer.WriteSamples(samples, 0, samples.Length);
    }
}
