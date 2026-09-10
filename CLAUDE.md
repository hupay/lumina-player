# MusicPlayer 项目说明

.NET 桌面音乐播放器。Windows 优先（NativeAOT），保留跨平台抽象，后续将扩展 Android——**所有产品行为/交互必须在两端保持一致**，详见 `docs/产品一致性.md`。

## 技术栈

| 层 | 选型 | 版本 |
|---|---|---|
| UI | Avalonia（编译绑定，AOT 安全） | 12.1.x |
| 目标框架 | net10.0（Windows 头 net10.0-windows） | .NET 10 |
| MVVM | CommunityToolkit.Mvvm（源生成） | 8.4.2 |
| 音频(Windows) | NAudio（MediaFoundationReader 系统解码 + WasapiPlayer 输出；`MediaFoundationReader` 在 `NAudio.Wasapi` 包） | 3.0.x |
| 元数据 | ATL（z440.atl.core） | 7.16 |
| 存储 | Microsoft.Data.Sqlite | 10.0.x |
| 序列化 | System.Text.Json 源生成（`AppJsonContext`/`OnlineJsonContext`） | 内置 |
| 构建 | NativeAOT（`PublishAot=true`） | — |

## 工程结构

```
src/MusicPlayer.Core/    纯业务逻辑（AOT-safe）：Playback/Metadata/Online/Data/MediaLibrary/Lyrics/Dsp
src/MusicPlayer.App/     Avalonia UI：ViewModels/Views/Themes/Converters；AppServices 注入
src/MusicPlayer.Desktop/ Windows 头：NAudioPlayer/托盘/媒体键/组合根 Program.cs；AOT 发布入口
tests/MusicPlayer.Core.Tests/  xUnit（播放队列/控制器/EQ/扫描/在线/仓储/LRC 等）
docs/                    设计规划 / 产品一致性 / 待评估受限项
```

- 组合根：`Desktop/Program.cs` 手动构造服务 → `App.Services` 静态注入（AOT 安全，无反射容器）
- 平台抽象：`IAudioPlayer`/`ITagReader`（未来 Android 用 MediaPlayer/MediaMetadataRetriever 实现）
- 封面：**文件存储** `{dataDir}/covers/{songId}.jpg|png`（不用 BLOB，以歌曲 id 命名）

## 常用命令

```bash
dotnet test MusicPlayer.slnx -c Release          # 单测
dotnet build src/MusicPlayer.Desktop -c Debug    # 开发构建
dotnet run --project src/MusicPlayer.Desktop -c Debug -- --smoke   # 真实音频冒烟
# 安卓布局预览（开发用）：桌面直接托管安卓外壳 MainView（含底部导航），用于复现/验证安卓 UI 问题；
# 窗口默认 400×860，可继续拖窄。限制：SAF 目录/图片选择器与托盘/媒体键在预览下不可用。
MP_PREVIEW_ANDROID=1 dotnet run --project src/MusicPlayer.Desktop   # bash
$env:MP_PREVIEW_ANDROID='1'; dotnet run --project src/MusicPlayer.Desktop   # PowerShell
# AOT 发布（需 vswhere 目录在 PATH）：
export PATH="$PATH:/c/Program Files (x86)/Microsoft Visual Studio/Installer"
dotnet publish src/MusicPlayer.Desktop -c Release -r win-x64 --self-contained true
# Android APK（SDK/JDK 见 csproj 条件属性；手机装单 ABI 版即可）：
dotnet publish src/MusicPlayer.Android -c Release -f net10.0-android                        # 双 ABI 胖包 ~55MB（arm64+x86_64）
dotnet publish src/MusicPlayer.Android -c Release -f net10.0-android -r android-arm64       # 单 ABI ~30MB（仅 arm64，推荐装机）
# 产物：src/MusicPlayer.Android/bin/Release/net10.0-android/[android-arm64/]com.musicplayer.app-Signed.apk
# GitHub Actions 一键打包（手动触发或打 v* 标签）：.github/workflows/packaging.yml
```

## 代码自检清单（本项目特有）

1. **新业务逻辑必须配单测**（CLAUDE.md 全局规范同样适用）
2. **UI 改动后用 `dotnet build` 确认 0 警告**；改主题资源（Colors/ControlThemes）注意 DynamicResource
3. **Avalonia 12 已知坑**（详见 `docs/产品一致性.md` §5）：
   - 自定义 Slider 模板必须有 `Name="PART_Track"` + 显式 Thumb 模板，否则拖不动/不可见
   - **自定义 TextBox 主题必须带 Template**：含 `PART_ContentHost`(ScrollViewer) + `PART_TextPresenter`，否则内容空白
   - `ControlTheme` 放 ResourceDictionary，默认主题用 `x:Key="{x:Type ...}"`；不能放 `<Styles>`
   - App 类命名空间必须与程序集一致（`MusicPlayer.App.App`），否则 "No precompiled XAML"
   - 效果用 `BlurEffect`（非 GaussianBlurEffect）；`SystemDecorations`→`WindowDecorations`
   - `[LibraryImport]` 需 `partial` 类 + `AllowUnsafeBlocks`；Win 函数宏名显式 `EntryPoint="…W"`
   - **优先主窗口内遮罩面板**而非独立弹窗 Window（后者 TextBox 尺寸/主题易塌陷）
4. **产品行为变更前先查 `docs/产品一致性.md`**，确保与既定交互一致、且不破坏安卓兼容性
5. **音频循环/进度**：`NAudioPlayer.PlayAsync()` 必须重置 `_manualStop=false`（否则自然播完不切下一首）；进度 `SeekPercent` setter 无条件 `Seek`（勿依赖 `_dragging`）
6. **数据目录** `%LOCALAPPDATA%\MusicPlayer\`；**音量/位置/播放模式必须持久化**（防抖 2.5s 落盘 + 退出钩子）

## 产品一致性（强制）

播放行为（顺序/循环/随机/进度/音量/EQ）、歌单交互（勾选即加入）、歌词（点击 seek）、迷你模式、封面跳转、背景毛玻璃等规则，**跨 Windows/Android 统一**。完整清单与已知 bug 见 `docs/产品一致性.md`。

## 用户反馈记录（防反复）

**规则**：用户提出的 bug / 需求，处理后**择机写入**：
- `docs/功能说明.md` —— 功能说明 + 反馈处理记录（"什么功能、怎么用、之前提过什么问题、怎么解决的"）
- `docs/产品一致性.md` —— 跨端必须一致的交互规则（公共一致性 §1~§4）

> 说明：功能说明是**独立文件**（与产品一致性分开）。产品一致性专注跨端统一；功能说明是产品能力清单 + 反馈历史，两者不混。防止同类问题反复提出。

