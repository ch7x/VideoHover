# 掠影 · VideoHover

**给本地视频一个能动的封面。**

[简体中文](README.md) · [English](README.en.md) · [下载 Windows 版](../../releases/latest)

![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-1954A6?logo=windows) ![Portable](https://img.shields.io/badge/安装方式-免安装-36754A)

![掠影界面，左边是分类，右边是视频封面墙，底部是分页和批量操作](docs/screenshot.png)

掠影是一个 Windows 本地视频浏览器。选一个文件夹，就能用封面墙浏览视频。鼠标停在封面上会看到六段静音短预览，双击用系统默认播放器打开完整视频。

## 开始使用

1. 从 [Releases](../../releases/latest) 下载便携版 ZIP。解压后，从 [Gyan FFmpeg Essentials](https://www.gyan.dev/ffmpeg/builds/) 取出 `ffmpeg.exe` 和 `ffprobe.exe`，放到 `VideoHover.exe` 旁边。
2. 双击 `VideoHover.exe`，点击左侧「打开文件夹」。子文件夹也会一起扫描。
3. 把鼠标停在视频封面上。第一段准备好就开始播，其余片段在后台生成。移开鼠标即恢复封面。

| 操作 | 用法 |
| --- | --- |
| 预览视频 | 悬停在封面上，按顺序循环播放 6 段短预览。每段约 2 秒。 |
| 播放完整视频 | 双击卡片，使用 Windows 为该格式设置的默认播放器。 |
| 设置分类 | 右键视频卡片，输入分类名或选择已有分类。左侧分类栏可与文件名搜索一起使用。 |
| 批量归类 | 勾选卡片或「全选本页」，再点「批量归类」。支持跨页选择，也能批量移出分类。 |

## 短预览怎么截取

视频会按时长均分成六个区间，从每个区间起点截取约两秒。12 分钟的视频对应 `0:00`、`2:00`、`4:00`、`6:00`、`8:00`、`10:00`。视频不足 12 秒时，片段会按区间长度缩短。

视频在本机处理。封面、预览缓存、分类和最近打开的文件夹保存在 `%LOCALAPPDATA%\VideoHover`，原始视频保留在原位置。分类按文件路径记录，视频移动或重命名后需要重新归类。

## 从源码编译

在仓库目录打开 PowerShell。使用 Windows 自带的 .NET Framework C# 编译器：

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /codepage:65001 /optimize+ /out:VideoHover.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.Linq.dll VideoHover.cs
```

把 [Gyan FFmpeg Essentials](https://www.gyan.dev/ffmpeg/builds/) 的 `ffmpeg.exe` 和 `ffprobe.exe` 放在 `VideoHover.exe` 同一目录。`ffprobe` 用于读取视频时长，`ffmpeg` 用于生成封面和短预览。FFmpeg 授权以其构建包中的许可文件为准。
