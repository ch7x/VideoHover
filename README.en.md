# VideoHover · 掠影

**A video wall that plays when you hover.**

[English](README.en.md) · [简体中文](README.md) · [Download for Windows](../../releases/latest)

![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-1954A6?logo=windows) ![Portable](https://img.shields.io/badge/Distribution-Portable-36754A)

![VideoHover with categories in the sidebar, video covers in the main pane, and batch controls along the bottom](docs/screenshot.png)

VideoHover turns local folders into a browsable video wall on Windows. Hover over a cover to watch six silent excerpts, or double-click a card to open the full video in your default player. The app interface is currently in Simplified Chinese.

## Quick start

1. Download and extract the portable ZIP from [Releases](../../releases/latest). Get `ffmpeg.exe` and `ffprobe.exe` from [Gyan FFmpeg Essentials](https://www.gyan.dev/ffmpeg/builds/) and put both beside `VideoHover.exe`.
2. Run `VideoHover.exe`, then click **打开文件夹** (Open folder) in the sidebar. Subfolders are scanned automatically.
3. Hover over a cover. The first excerpt plays as soon as it is ready, and the rest are prepared in the background. Move the pointer away to restore the cover.

| Action | How to use it |
| --- | --- |
| Preview | Hover over a card to loop through six excerpts. Each lasts about two seconds. |
| Play | Double-click a card to open the file in the Windows default player for that format. |
| Categorize | Right-click a card to create or assign a category. Use the sidebar and filename search to narrow the view. |
| Batch categorize | Check cards, or click **全选本页** (Select page), then **批量归类** (Batch categorize). Selections carry across pages. You can assign or remove a category in one operation. |

## How previews are sampled

VideoHover divides the runtime into six equal intervals and takes roughly two seconds from the start of each. For a 12-minute video, the starting points are `0:00`, `2:00`, `4:00`, `6:00`, `8:00`, and `10:00`. Clips shorter than 12 seconds use shorter excerpts.

Processing runs locally. Covers, previews, categories, and the last opened folder are stored under `%LOCALAPPDATA%\VideoHover`. Original files stay in place. Categories are saved by file path, so moved or renamed files need to be categorized again.

## Build from source

Open PowerShell in the repository and use the .NET Framework compiler included with Windows:

```powershell
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /codepage:65001 /optimize+ /out:VideoHover.exe /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Xml.Linq.dll VideoHover.cs
```

Put `ffmpeg.exe` and `ffprobe.exe` from [Gyan FFmpeg Essentials](https://www.gyan.dev/ffmpeg/builds/) beside `VideoHover.exe`. FFprobe reads the runtime, and FFmpeg generates the cover and excerpts. See the FFmpeg distribution for its license terms.
