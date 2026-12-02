# ConvCenter (`conv`)

> **Windows 零依赖单文件全能本地格式转换套件（C# / .NET 10 Native Single-File）**
>
> 深度集成 **Lossy Guard 有损转换强制门控**、**Smart Remux 智能无损换壳**、**多跳转换管线**、**交互式 CLI 方向键选择**、**文件夹监控**与**按需本地 Web 转换队列**。

---

## 核心特性

- **单一原生可执行文件**：基于 C# (.NET 10) 编译为自包含单文件 `conv.exe`，无需安装 Python / Node.js 运行时，启动即用。
- **Lossy Guard（有损转换强制门控）**：
  - 自动探测源文件媒体流（编码、色深、HDR、透明通道、字幕轨、附加封面、CSV 类型推断等），将每次转换分级为 `Lossless`（无损）、`PotentiallyLossy`（可能有损）或 `Lossy`（明确有损）。
  - 凡涉及画质/音质重编码、色深/HDR 降级、透明通道丢失、字幕丢弃、文档版式丢失等风险，默认阻断并展示具体损失明细，提供**方向键交互式确认（默认选中取消）**。
  - 支持 `--lossless` 严格无损模式（拒绝一切有损规划）与 `--allow-lossy` 显式授权（用于批处理/自动化脚本）。
- **Smart Remux 智能无损换壳**：视频容器互转（如 `MKV <-> MP4 <-> MOV`）时优先探测全轨兼容性，兼容时直接 `-c copy` / `mkvmerge` 零重编码极速换壳；不兼容时精准指出需要重编码的轨道。
- **交互式 CLI 体验**：
  - 直接运行 `conv <文件>` 自动识别所属领域，弹出方向键菜单列出常用目标格式与场景预设。
  - 目标文件已存在时交互式选择：**取消（默认）/ 覆盖 / 自动重命名（`_1`）**。
- **按需轻量 Web UI & 文件夹监控**：
  - `conv ui` 按需启动本地 `127.0.0.1:18765` Web 转换队列（内置服务端一次性预检 Token，同样受 Lossy Guard 保护），用完即关，零常驻内存。
  - `conv watch` 监控指定目录并自动按目标格式/预设转换新文件。
- **便携目录隔离**：所有后端工具、缓存与临时文件统一收敛在 `D:\ProgramData\ConvTools`（可通过环境变量 `CONV_HOME` 自定义），不污染系统盘与全局环境。

---

## 支持的 8 大转换领域

| 领域 | 常见格式 | 调度后端 |
| :--- | :--- | :--- |
| **视频** | `mp4`, `mkv`, `mov`, `webm`, `avi`, `flv`, `ts`, `m4v`, `gif`, `wmv`, `m2ts` | `ffmpeg`, `ffprobe`, `mkvmerge` |
| **音频** | `mp3`, `flac`, `wav`, `aac`, `m4a`, `ogg`, `opus`, `alac`, `aiff`, `wma` | `ffmpeg`, `ffprobe` |
| **图像 / 矢量** | `png`, `jpg`, `webp`, `avif`, `jxl`, `heic`, `bmp`, `tiff`, `psd`, `svg`, `ico` | `magick`, `vips`, `resvg` |
| **文档 / PDF** | `md`, `docx`, `pdf`, `html`, `txt`, `rtf`, `odt`, `pptx`, `xlsx`, `tex` | `pandoc`, `typst`, `soffice`, `qpdf`, `vips` |
| **数据 / 表格** | `csv`, `tsv`, `json`, `jsonl`, `ndjson`, `parquet` | `duckdb` |
| **压缩包** | `zip`, `7z`, `rar`, `tar`, `gz`, `tgz`, `bz2`, `xz`, `zst`, `cab`, `iso` | `bz` (Bandizip CLI) / `7z` |
| **3D 模型** | `glb`, `gltf`, `obj`, `fbx`, `stl`, `ply`, `usd`, `usdz`, `dae` | `blender` (headless) |
| **电子书** | `epub`, `mobi`, `azw3`, `fb2`, `lit`, `cbz`, `pdf` | `ebook-convert` (Calibre) |

> **多跳管线示例**：`Markdown -> PDF -> PNG`（Pandoc + Typst + libvips 自动串联）；`PDF -> PNG/JPG/WebP`（libvips 原生高 DPI 多页渲染，无需 Ghostscript）。

---

## 内置场景预设（12 种）

| 预设名 | 输出格式 | 说明 |
| :--- | :--- | :--- |
| `wechat` | `mp4` | 微信传输优化（720p H.264 + AAC，支持 `--max-size` 控体积） |
| `discord` | `mp4` | Discord 体积控制（默认 25MB 两遍码率分配） |
| `bilibili` | `mp4` | B 站上传推荐（高码率 H.264 + AAC 320k） |
| `fast-qsv` | `mp4` | Intel QSV 硬件加速快速转码 |
| `edit-prores` | `mov` | 剪辑中间格式（ProRes 422 HQ + PCM） |
| `tiny-av1` | `mkv` | 极限高压缩率归档（SVT-AV1 + Opus） |
| `gif-hq` | `gif` | 高质量调色板动图（palettegen + paletteuse） |
| `podcast` | `mp3` | 播客/语音清晰压缩（单声道 96k） |
| `flac-arch` | `flac` | 无损音频归档（FLAC Level 8） |
| `web-img` | `webp` | Web 图像压缩（有损 WebP Q82） |
| `webp-lossless` | `webp` | WebP 严格无损压缩 |
| `ico` | `ico` | Windows 多分辨率图标打包（16~256px） |

---

## 快速使用

```powershell
# 交互式选择目标格式 / 预设（最推荐）
conv demo.mkv

# 指定目标格式（自动评估无损/有损）
conv demo.mkv --to mp4
conv report.md --to pdf
conv data.csv --to parquet

# 使用场景预设与体积上限（2-Pass 码率计算）
conv movie.mkv --preset wechat --max-size 25MB
conv movie.mkv --preset discord

# 仅预演转换计划与保真度评估（不落盘）
conv photo.png --to jpg --dry-run

# 严格无损模式（存在任何有损风险即拒绝）
conv master.wav --to flac --lossless

# 批量/脚本自动化显式授权有损转换
conv *.png --to webp --allow-lossy -o ./out

# 后端体检与便携后端安装
conv doctor
conv install --all

# 启动文件夹监控 / 按需本地 Web 队列
conv watch ./inbox --to mp4
conv ui --port 18765
```

---

## 本地构建

环境要求：[.NET 10 SDK](https://dotnet.microsoft.com/)（Windows x64）

```powershell
# 使用 Visual Studio 打开 ConvCenter.slnx，或直接命令行构建：
dotnet build ConvCenter.slnx

# 发布自包含单文件 conv.exe
dotnet publish ConvCenter.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o ./out
```

---

## 致谢与协议

- 灵感参考：[shdwfruit/convkit](https://github.com/shdwfruit/convkit)
- 开源协议：[MIT License](LICENSE)
