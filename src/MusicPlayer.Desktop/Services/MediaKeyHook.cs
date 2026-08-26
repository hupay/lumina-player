using System.Runtime.InteropServices;

namespace MusicPlayer.Desktop.Services;

/// <summary>
/// 全局媒体键（播放/暂停、上一首、下一首）低级键盘钩子。
/// 使用 [LibraryImport] 源生成 P/Invoke，AOT 安全。
/// 钩子回调运行在安装线程（Avalonia UI 线程）的消息循环中，可直接调用 PlayerController。
/// </summary>
internal sealed partial class MediaKeyHook : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int VK_MEDIA_PREV_TRACK = 0xB1;
    private const int VK_MEDIA_PLAY_PAUSE = 0xB3;
    private const int VK_MEDIA_NEXT_TRACK = 0xB0;

    private readonly LowLevelKeyboardProc _proc;
    private nint _hookId;

    public event Action? PlayPausePressed;
    public event Action? NextPressed;
    public event Action? PreviousPressed;

    public MediaKeyHook()
    {
        _proc = HookCallback;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(null), 0);
        if (_hookId == 0)
        {
            throw new InvalidOperationException($"安装媒体键钩子失败，错误码 {Marshal.GetLastPInvokeError()}");
        }
    }

    public void Dispose()
    {
        if (_hookId != 0)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = 0;
        }
    }

    private nint HookCallback(int nCode, nint wParam, nint lParam)
    {
        if (nCode >= 0 && (wParam == WM_KEYDOWN || wParam == WM_SYSKEYDOWN))
        {
            var vkCode = Marshal.ReadInt32(lParam);
            switch (vkCode)
            {
                case VK_MEDIA_PLAY_PAUSE:
                    PlayPausePressed?.Invoke();
                    break;
                case VK_MEDIA_NEXT_TRACK:
                    NextPressed?.Invoke();
                    break;
                case VK_MEDIA_PREV_TRACK:
                    PreviousPressed?.Invoke();
                    break;
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private delegate nint LowLevelKeyboardProc(int nCode, nint wParam, nint lParam);

    [LibraryImport("user32.dll", EntryPoint = "SetWindowsHookExW", SetLastError = true)]
    private static partial nint SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, nint hMod, uint dwThreadId);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UnhookWindowsHookEx(nint hhk);

    [LibraryImport("user32.dll")]
    private static partial nint CallNextHookEx(nint hhk, int nCode, nint wParam, nint lParam);

    [LibraryImport("kernel32.dll", EntryPoint = "GetModuleHandleW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint GetModuleHandle(string? lpModuleName);
}
