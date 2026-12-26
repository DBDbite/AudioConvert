# 音频格式转换（AudioConvert）v1.1.0

12 种主流音频格式互转的桌面工具，Windows / Linux 双版，音质默认按源文件自动匹配，不虚胖。

![界面预览](docs/screenshot.png)

## 下载

成品包在 [Releases](https://github.com/DBDbite/AudioConvert/releases) 页面：

- **Windows**：`AudioConvert-v1.1.0-win64.zip`（约 0.7 MB，.NET Framework 4.8，Win10 1903+ / Win11 自带运行时），解压双击即可运行；转换需要 ffmpeg，放到 exe 旁 `tools/ffmpeg/` 或加入系统 PATH
- **Linux**：`AudioConvert-v1.0.0-linux64.zip`，解压后运行 `audio-convert`

## 功能

- **12 格式互转**：MP3 / WAV / FLAC / M4A / AAC / OGG / OPUS / WMA / AIFF / ALAC / AMR / AC3
- **音质自动匹配源文件**（默认，逐文件匹配）：源是 128 kbps 就输出 128 kbps；无损源转有损给 320 kbps；WAV / AIFF 位深跟源文件走。也可以在下拉里手动选码率 / 位深 / 压缩等级
- **批量转换**：拖入文件或文件夹，Windows 版支持 Ctrl+V 粘贴文件；拖入 MP4 / MKV 等视频自动提取音轨
- **保留封面与标签**（MP3 / FLAC / M4A / ALAC 支持封面）
- 采样率、声道默认保持原样，也可手动指定；超出格式上限时自动钳制并在日志里说明（如单声道 AAC 最高 160 kbps、AMR 强制 8 kHz 单声道）
- 输出到软件目录的「输出」文件夹或原文件目录；同名自动加序号，不覆盖原文件；先写临时文件成功再挪到目标，失败不留半成品
- 逐文件进度，可随时取消；失败原因在底部「转换日志」里
- 深色界面：格式卡片、拖放高亮、状态动画

## 使用

转换引擎是 ffmpeg，程序按顺序在这些位置找：环境变量 `AUDIO_FFMPEG_DIR` → exe 同目录 `tools/ffmpeg/` → exe 同目录 `ffmpeg/` → exe 目录 → 系统 PATH。把 ffmpeg / ffprobe 放进 `tools/ffmpeg/` 即可整文件夹拷走使用；Linux 也可以直接装系统 ffmpeg（注意 AMR 需要 libopencore_amrnb 的构建）。

### Windows 版

双击 `音频格式转换.exe` 即可，不用安装。Windows 版基于 .NET Framework 4.8（Win10 1903+ / Win11 系统自带），exe 约 331 KB，旁边的依赖 dll 和 `音频格式转换.exe.config` 不要删，整文件夹一起拷。

### Linux 版

```bash
audio-convert                 # 打开图形界面
audio-convert convert 歌.m4a -f mp3            # 命令行转换，音质自动匹配
audio-convert convert *.flac -f mp3 -o ~/Music # 批量指定输出目录
audio-convert --help          # 全部参数
audio-convert --selftest      # 自检：12 格式逐个转换+封面+自动匹配
```

Linux 默认输出到 `~/Music/音频转换输出`，设置存在 `~/.config/audio-convert/settings.json`；Windows 默认输出到软件目录下「输出」文件夹，设置存在 exe 旁的 `settings.json`。

## 从源码构建

Windows 版需要 .NET SDK（目标框架 .NET Framework 4.8，WPF）；Linux 版需要 .NET 8 SDK（Avalonia 11.2.5）。两版共用转换核心 `src/AudioConvert/Converter.cs`（UI 无关）。

```bash
# Windows 版（在 Windows 上构建，产物在 src/AudioConvert/bin/Release/net48/publish/，整目录一起部署）
dotnet publish src/AudioConvert -c Release

# Linux 版
dotnet publish src/AudioConvert.Linux -c Release -r linux-x64 --self-contained true
```

Linux 构建产物是单文件；Windows 产物是 exe + 依赖 dll + exe.config 整目录。发布时记得把 ffmpeg / ffprobe 放到产物旁的 `tools/ffmpeg/`。

## 说明

- 有损转无损（如 M4A → FLAC）只会让文件变大，音质不会变好——录制时扔掉的细节回不来。日常听歌保留原文件即可；转 MP3 是为了兼容性，转 WAV / FLAC 是为了剪辑或归档中间文件。
- `build.bat` 是作者本机的一键构建脚本（路径写死了本机目录），一般用户用上面的 dotnet 命令即可。

## 许可证

[MIT](LICENSE)
