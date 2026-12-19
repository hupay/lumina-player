# Lumina（流光）音乐播放器

> **AI 协作作品 / AI-generated project**：本项目由人与 AI 助手协作编写，代码、文档与测试用例均在 AI 辅助下生成并人工审核。遵循 [MIT License](LICENSE)。

轻奢风（light luxury）桌面/移动音乐播放器。基于 .NET 10 + Avalonia，Windows 用 NativeAOT 编译为原生单文件，Android 用 .NET Android（SAF content:// 直读直播）。

> 仓库名沿用工程内部名称 `MusicPlayer`，产品展示名为 **Lumina（流光）**。

支持：MP3 / WAV / FLAC / AAC(M4A)，播放队列与顺序/循环/随机、媒体库（专辑/歌手）、歌单、内嵌封面与歌词、在线补齐封面/歌词、5 段均衡器、频谱动效、播放统计与听歌日历、迷你模式、系统托盘/媒体键、局域网双端双向同步（含音频文件）。

## 界面预览

以下截图来自 Windows 桌面版本机运行（截图存于 [`docs/screenshots/`](docs/screenshots/)）。

**正在播放** — 轻奢深色主题、旋转唱片封面、内嵌歌词与底部播放控制：

![正在播放](docs/screenshots/01-正在播放.png)

**媒体库** — 歌曲 / 专辑 / 歌手 / 歌单归类，支持导入文件夹：

![媒体库](docs/screenshots/02-媒体库.png)

**播放统计与设置** — 听歌时长 / TOP 10 / 最近播放，以及配色、均衡器与在线信息补齐：

| 播放统计 | 设置 |
| --- | --- |
| ![播放统计](docs/screenshots/03-播放统计.png) | ![设置](docs/screenshots/04-设置.png) |

## 作者 / 联系

| 项 | 值 |
|---|---|
| 作者 | 流沙 |
| 团队 | 公众号：**编程之悟** |
| 联系邮箱 | 346945297@qq.com |
| 版权 | Copyright © 2026 流沙（公众号：编程之悟），见 [LICENSE](LICENSE) |

> 如果你发现 bug、有功能建议，或想洽谈合作/授权，欢迎通过上面邮箱联系。

## 技术栈

| 层 | 选型 |
|---|---|
| UI | Avalonia 12.1（编译绑定，AOT 安全） |
| 目标框架 | net10.0（Windows 头 net10.0-windows；Android net10.0-android） |
| MVVM | CommunityToolkit.Mvvm 8.4（源生成） |
| 音频 | NAudio 3（Windows：Media Foundation 系统解码 + WASAPI）；Android：系统 MediaPlayer |
| 元数据 | ATL（本端标签+封面）；Android：MediaMetadataRetriever |
| 存储 | SQLite（Microsoft.Data.Sqlite） |
| 构建 | Windows NativeAOT；Android AOT |

详细架构、数据模型、跨端一致性与已知问题见 [docs/设计规划.md](docs/设计规划.md)、[docs/产品一致性.md](docs/产品一致性.md)。

## 构建 / 运行

```bash
# 开发运行（Windows）
dotnet run --project src/MusicPlayer.Desktop

# 单元测试
dotnet test MusicPlayer.slnx -c Release

# Windows NativeAOT 原生单文件发布
export PATH="$PATH:/c/Program Files (x86)/Microsoft Visual Studio/Installer"   # 需 MSVC 工具链
dotnet publish src/MusicPlayer.Desktop -c Release -r win-x64 --self-contained true

# Android 构建（需 android workload + JDK17 + Android SDK）
dotnet build src/MusicPlayer.Android -c Debug
```

## 目录结构

```
src/MusicPlayer.Core/     纯业务逻辑（AOT-safe）：播放/元数据/在线/数据/统计/歌词/局域网同步
src/MusicPlayer.App/      Avalonia UI（桌面+移动共用视图，App.IsMobile 区分布局）
src/MusicPlayer.Desktop/  Windows 头：NAudio/托盘/媒体键/局域网服务端/组合根
src/MusicPlayer.Android/  Android 头：SAF/MediaPlayer/通知栏/局域网客户端
tests/MusicPlayer.Core.Tests/
docs/                     设计规划 / 产品一致性 / 功能说明 / 待评估受限项
```

## AI 作品声明

本仓库为 **AI 协作生成的作品**：全部源代码、单元测试、文档与设计说明均在 AI 助手辅助下创作，并由作者审阅、测试与维护。作者保留对最终内容的审核与选择性采纳权。

## 授权

本项目采用 [MIT License](LICENSE)。使用/分发请遵循 LICENSE（保留版权声明即可）。
