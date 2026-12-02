using System.Text;

namespace ConvCenter;

internal static class Program {
	private static async Task<int> Main(string[] args) {
		Console.OutputEncoding = Encoding.UTF8;
		Console.InputEncoding = Encoding.UTF8;

		if (args.Length == 0 || args[0] is "help" or "--help" or "-h") {
			PrintHelp();
			return 0;
		}
		if (args[0] is "--version" or "-V") {
			Console.WriteLine($"ConvCenter (conv) v{Config.VERSION} [C# .NET 10 Native Single-File]");
			return 0;
		}

		var cmd = args[0].ToLowerInvariant();
		try {
			switch (cmd) {
			case "doctor":
				CmdDoctor();
				return 0;
			case "capabilities":
				CmdCapabilities();
				return 0;
			case "presets":
				CmdPresets();
				return 0;
			case "scan":
				CmdScan(args.Length > 1 ? args[1] : Environment.CurrentDirectory);
				return 0;
			case "inspect":
				if (args.Length < 2) { Console.WriteLine("用法: conv inspect <文件路径>"); return 2; }
				CmdInspect(args[1]);
				return 0;
			case "install":
				bool ok = await Installer.InstallTargetsAsync(args.Length > 1 ? args[1] : "all", args.Contains("--force"));
				return ok ? 0 : 1;
			case "watch":
				return CmdWatch(args[1..]);
			case "ui":
				int port = 18765;
				int idx = Array.IndexOf(args, "--port");
				if (idx >= 0 && idx + 1 < args.Length && int.TryParse(args[idx + 1], out var p))
					port = p;
				await WebUi.RunAsync(port);
				return 0;
			default:
				return RunConversion(args);
			}
		}
		catch (Exception ex) {
			Console.ForegroundColor = ConsoleColor.Red;
			Console.WriteLine($"✗ 错误: {ex.Message}");
			Console.ResetColor();
			return 1;
		}
	}

	private static void PrintHelp() {
		Console.ForegroundColor = ConsoleColor.Cyan;
		Console.WriteLine($"ConvCenter (`conv` v{Config.VERSION}) — C# 原生单文件全能格式转换大全（含 Lossy Guard 有损强制门控）");
		Console.ResetColor();
		Console.WriteLine("""

常用转换用法:
  conv <输入文件>                          智能列出可转换格式/预设，↑/↓ 交互选择（最省心）
  conv <输入文件> <输出文件>               按目标扩展名自动路由（能无损换壳绝不重编码）
  conv <输入文件> --to <格式>              自动在同目录生成目标文件（支持通配符 *.png）
  conv <输入文件> --preset <预设名>        按场景预设转换（wechat / bilibili / fast-qsv / gif-hq 等）
  conv <输入文件> --max-size 10mb          视频目标体积 2-pass 智能压制

安全与控制选项:
  --dry-run                                只做探测、有损分析并打印底层命令，不实际执行
  --allow-lossy                            显式允许有损操作并跳过交互确认（仅接受此完整参数）
  --lossless                               严格无损模式（若检测到任何可能有损直接拒绝）
  --overwrite                              允许覆盖已存在的目标文件（默认拒绝覆盖）
  -o, --output <路径>                      指定输出文件或输出目录

工具箱管理命令:
  conv doctor                              体检 D 盘便携后端、本机工具与 GPU 硬编能力
  conv capabilities                        查看支持格式矩阵
  conv presets                             查看所有场景预设（替代 Adobe Media Encoder 预设）
  conv scan [目录]                         扫描目录中的文件并给出推荐转换命令
  conv inspect <文件>                      深度探测媒体流编码、色深、HDR、字幕轨或图像属性
  conv install <all|tier1|tier2|名称>      拉取官方 Portable 包至 D 盘（零 winget / 零 C 盘写入）
  conv watch <目录> --to/--preset ...      监控文件夹自动转换（替代 AME Watch Folder）
  conv ui [--port 18765]                   启动轻量本地 Web 转换队列界面（手动按需启动）
""");
	}

	private static void CmdDoctor() {
		var list = Backends.DiscoverAll(with_version: true);
		var gpu = Backends.DetectGpu();

		Console.ForegroundColor = ConsoleColor.Cyan;
		Console.WriteLine($"=== ConvCenter 后端体检（后端目录：{Config.BackendsDir}） ===");
		Console.ResetColor();
		Console.WriteLine($"{"后端",-14} {"分级",-6} {"状态",-18} {"路径 / 版本"}");
		Console.WriteLine(new string('-', 92));
		foreach (var b in list) {
			if (b.Path is not null) {
				Console.ForegroundColor = ConsoleColor.Green;
				Console.Write($"{b.Spec.Name,-14} {b.Spec.Tier,-6} {$"✓ 就绪 ({b.Source})",-18} ");
				Console.ResetColor();
				Console.WriteLine($"{b.Path}  [{b.Version}]");
			}
			else {
				var hint = Installer.IsInstallable(b.Spec.Name) ? $"可 `conv install {b.Spec.Name}`" : "按需手动放 Portable 包";
				Console.ForegroundColor = ConsoleColor.Red;
				Console.Write($"{b.Spec.Name,-14} {b.Spec.Tier,-6} {"✗ 缺失",-18} ");
				Console.ResetColor();
				Console.WriteLine(hint);
			}
		}
		Console.WriteLine(new string('-', 92));
		Console.WriteLine($"GPU 检测 : {gpu.Gpus}");
		Console.WriteLine($"推荐硬编 : {gpu.RecH264} / {gpu.RecHevc}");
	}

	private static void CmdCapabilities() {
		Console.WriteLine("ConvCenter 8 大原生文件域支持矩阵:");
		Console.WriteLine($"  1. 视频      : {string.Join(", ", Config.VideoFormats.OrderBy(x => x))}  [FFmpeg + MKVToolNix]");
		Console.WriteLine($"  2. 音频      : {string.Join(", ", Config.AudioFormats.OrderBy(x => x))}  [FFmpeg]");
		Console.WriteLine($"  3. 图像/矢量 : {string.Join(", ", Config.ImageFormats.OrderBy(x => x))}  [ImageMagick + resvg + libvips]");
		Console.WriteLine($"  4. 文档/PDF  : {string.Join(", ", Config.DocFormats.OrderBy(x => x))}  [Pandoc + Typst + LibreOffice + ImageMagick + qpdf]");
		Console.WriteLine($"  5. 数据/表格 : {string.Join(", ", Config.DataFormats.OrderBy(x => x))}  [DuckDB 原生 CLI]");
		Console.WriteLine($"  6. 归档压缩  : {string.Join(", ", Config.ArchiveFormats.OrderBy(x => x))}  [Bandizip bz.exe]");
		Console.WriteLine($"  7. 3D 模型   : {string.Join(", ", Config.Model3DFormats.OrderBy(x => x))}  [Blender 无头]");
		Console.WriteLine($"  8. 电子书    : {string.Join(", ", Config.EbookFormats.OrderBy(x => x))}  [Calibre]");
	}

	private static void CmdPresets() {
		Console.WriteLine("场景预设列表（用法: `conv <文件> --preset <名称>`）:");
		Console.WriteLine($"{"预设名",-15} {"领域",-10} {"输出",-6} {"保真度",-12} {"说明"}");
		Console.WriteLine(new string('-', 96));
		foreach (var p in Presets.All.Values) {
			var fid = p.Fidelity == Fidelity.Lossless ? "无损" : "有损(会确认)";
			Console.WriteLine($"{p.Name,-15} {p.Domain,-10} {"." + p.TargetExt,-6} {fid,-12} {p.Description}");
		}
	}

	private static void CmdScan(string dir) {
		if (!Directory.Exists(dir))
			throw new DirectoryNotFoundException($"目录不存在: {dir}");
		Console.WriteLine($"目录扫描: {dir}");
		int count = 0;
		foreach (var f in Directory.EnumerateFiles(dir).OrderBy(x => x)) {
			var name = Path.GetFileName(f);
			var ext = Config.NormalizePathExt(name);
			string? hint = ext switch {
				_ when Config.VideoFormats.Contains(ext) => $"[视频] conv \"{name}\" --to mp4 | --preset wechat | --preset gif-hq",
				_ when Config.AudioFormats.Contains(ext) => $"[音频] conv \"{name}\" --to flac | --preset podcast",
				_ when Config.ImageFormats.Contains(ext) => $"[图像] conv \"{name}\" --preset webp-lossless | --to png | --preset ico",
				_ when Config.DataFormats.Contains(ext) => $"[数据] conv \"{name}\" --to parquet / json / csv",
				_ when Config.DocFormats.Contains(ext) => $"[文档] conv \"{name}\" --to pdf | --to png",
				_ when Config.ArchiveFormats.Contains(ext) => $"[归档] conv \"{name}\" --to zip / 7z",
				_ when Config.Model3DFormats.Contains(ext) => $"[3D]   conv \"{name}\" --to glb / fbx / obj",
				_ => null
			};
			if (hint is not null) { Console.WriteLine($"  {name,-28} {hint}"); count++; }
		}
		if (count == 0)
			Console.WriteLine("  未发现可识别的可转换文件。");
	}

	private static void CmdInspect(string path) {
		if (!File.Exists(path))
			throw new FileNotFoundException($"文件不存在: {path}");
		var ext = Config.NormalizePathExt(path);
		if (Config.VideoFormats.Contains(ext) || Config.AudioFormats.Contains(ext)) {
			var info = Detector.ProbeMedia(path) ?? throw new InvalidOperationException("ffprobe 无法解析该媒体文件");
			Console.WriteLine($"文件: {Path.GetFileName(path)} ({info.SizeBytes / 1024.0 / 1024.0:F2} MB)");
			Console.WriteLine($"容器: {info.FormatName} | 时长: {info.Duration:F2}s | 总码率: {info.BitRate / 1000} kbps");
			foreach (var v in info.VideoStreams)
				Console.WriteLine($"  视频 #{v.Index}: {v.CodecName} {v.Width}x{v.Height} @{v.Fps:F2}fps, {v.BitDepth}-bit ({v.PixFmt}){(v.IsHdr ? $" HDR({v.ColorTransfer})" : "")}");
			foreach (var a in info.AudioStreams)
				Console.WriteLine($"  音频 #{a.Index}: {a.CodecName} {a.Channels}ch {a.SampleRate}Hz {a.BitDepth}-bit ({a.BitRate / 1000} kbps)");
			foreach (var s in info.SubtitleStreams)
				Console.WriteLine($"  字幕 #{s.Index}: {s.CodecName} ({(string.IsNullOrEmpty(s.Language) ? "und" : s.Language)})");
			return;
		}
		if (Config.ImageFormats.Contains(ext)) {
			var img = Detector.ProbeImage(path);
			if (img is not null) {
				Console.WriteLine($"文件: {Path.GetFileName(path)} | 格式: {img.Format} | 尺寸: {img.Width}x{img.Height} | 位深: {img.BitDepth}-bit | 透明通道: {(img.HasAlpha ? "有" : "无")} | 帧数: {img.Frames}");
				return;
			}
		}
		Console.WriteLine($"{Path.GetFileName(path)} | 扩展名: .{ext} | 大小: {new FileInfo(path).Length:N0} 字节");
	}

	private static int CmdWatch(string[] args) {
		if (args.Length == 0) {
			Console.WriteLine("用法: conv watch <目录> (--to <格式> | --preset <预设> | --max-size <体积>) [--out <目录>] [--allow-lossy] [--overwrite] [--once]");
			return 2;
		}
		var dir = args[0];
		string? to_ext = null, preset = null, max_size = null, out_dir = null;
		bool allow_lossy = false, overwrite = false, once = false;
		for (int i = 1; i < args.Length; i++) {
			if (args[i] is "--to" or "-t" && i + 1 < args.Length)
				to_ext = Config.NormalizeFormatToken(args[++i]);
			else if (args[i] is "--preset" or "-p" && i + 1 < args.Length)
				preset = args[++i].Trim().ToLowerInvariant();
			else if (args[i] == "--max-size" && i + 1 < args.Length)
				max_size = args[++i];
			else if (args[i] is "--out" or "-o" && i + 1 < args.Length)
				out_dir = args[++i];
			else if (args[i] == "--allow-lossy")
				allow_lossy = true;
			else if (args[i] == "--overwrite")
				overwrite = true;
			else if (args[i] == "--once")
				once = true;
			else { Console.WriteLine($"watch 未知或无效选项: {args[i]}"); return 2; }
		}
		Watch.Run(dir, to_ext, preset, max_size, out_dir, allow_lossy, overwrite, once);
		return 0;
	}

	private static int RunConversion(string[] args) {
		var positionals = new List<string>();
		string? to_ext = null, preset_name = null, max_size_str = null, out_opt = null;
		bool dry_run = false, allow_lossy = false, lossless_only = false, overwrite = false;

		for (int i = 0; i < args.Length; i++) {
			var a = args[i];
			if (a is "--to" or "-t" && i + 1 < args.Length)
				to_ext = Config.NormalizeFormatToken(args[++i]);
			else if (a is "--preset" or "-p" && i + 1 < args.Length)
				preset_name = args[++i].Trim().ToLowerInvariant();
			else if (a == "--max-size" && i + 1 < args.Length)
				max_size_str = args[++i];
			else if (a is "-o" or "--output" && i + 1 < args.Length)
				out_opt = args[++i];
			else if (a == "--dry-run")
				dry_run = true;
			else if (a == "--allow-lossy")
				allow_lossy = true;
			else if (a == "--lossless")
				lossless_only = true;
			else if (a == "--overwrite")
				overwrite = true;
			else if (a.StartsWith('-')) { Console.WriteLine($"未知选项: {a}（如需允许有损请使用完整参数 --allow-lossy）"); return 2; }
			else
				positionals.Add(a);
		}

		if (positionals.Count == 0) { PrintHelp(); return 0; }
		if (lossless_only && allow_lossy) {
			Console.WriteLine("--lossless 与 --allow-lossy 互斥，不能同时指定。");
			return 2;
		}
		if (preset_name is not null && !Presets.All.ContainsKey(preset_name)) {
			Console.WriteLine($"未知预设 '{preset_name}'（运行 `conv presets` 查看可用预设）");
			return 2;
		}

		double? max_size_mb = max_size_str is not null ? Presets.ParseSizeMb(max_size_str) : null;

		string? explicit_dst = null;
		var src_paths = new List<string>();
		if (positionals.Count == 2 && to_ext is null && preset_name is null && max_size_mb is null && out_opt is null &&
			!positionals.Any(p => p.Contains('*') || p.Contains('?'))) {
			src_paths.Add(positionals[0]);
			explicit_dst = positionals[1];
		}
		else {
			foreach (var pat in positionals) {
				if (pat.Contains('*') || pat.Contains('?')) {
					var dir = Path.GetDirectoryName(pat);
					var search_dir = string.IsNullOrEmpty(dir) ? Environment.CurrentDirectory : dir;
					var pattern = Path.GetFileName(pat);
					var matched = Directory.EnumerateFiles(search_dir, pattern).OrderBy(x => x).ToList();
					if (matched.Count == 0) {
						Console.WriteLine($"通配符未匹配到任何文件: {pat}");
						return 1;
					}
					src_paths.AddRange(matched);
				}
				else
					src_paths.Add(pat);
			}
		}

		if (src_paths.Count == 0) { Console.WriteLine("未匹配到任何输入文件。"); return 1; }

		var reserved_outputs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

		foreach (var src in src_paths) {
			if (!File.Exists(src)) { Console.WriteLine($"输入文件不存在: {src}"); return 1; }

			string? eff_to_ext = to_ext;
			string? eff_preset = preset_name;
			string dst;
			if (explicit_dst is not null) {
				dst = explicit_dst;
			}
			else if (out_opt is not null && src_paths.Count == 1 && !Directory.Exists(out_opt) && !string.IsNullOrEmpty(Config.NormalizePathExt(out_opt))) {
				dst = out_opt;
			}
			else {
				var target_ext = eff_to_ext
					?? (eff_preset is not null ? Presets.All[eff_preset].TargetExt : null)
					?? (max_size_mb is not null ? "mp4" : null);

				if (target_ext is null) {
					var picked = PickInteractiveTarget(src);
					if (picked is null) {
						Console.ForegroundColor = ConsoleColor.Red;
						Console.WriteLine("已取消转换。");
						Console.ResetColor();
						return 1;
					}
					eff_to_ext = picked.Value.ToExt;
					eff_preset = picked.Value.Preset;
					target_ext = eff_to_ext ?? (eff_preset is not null ? Presets.All[eff_preset].TargetExt : null);
					if (target_ext is null)
						return 1;
				}

				var suffix = eff_preset is not null ? $"_{eff_preset}" : (max_size_mb is not null ? "_compressed" : "");
				if (out_opt is not null) {
					Directory.CreateDirectory(out_opt);
					dst = Path.Combine(out_opt, $"{Path.GetFileNameWithoutExtension(src)}{suffix}.{target_ext}");
				}
				else {
					var base_dir = Path.GetDirectoryName(src);
					if (string.IsNullOrEmpty(base_dir))
						base_dir = ".";
					dst = Path.Combine(base_dir, $"{Path.GetFileNameWithoutExtension(src)}{suffix}.{target_ext}");
					if (Path.GetFullPath(dst).Equals(Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
						dst = Path.Combine(base_dir, $"{Path.GetFileNameWithoutExtension(src)}_converted.{target_ext}");
				}
			}

			var full_src = Path.GetFullPath(src);
			var full_dst = Path.GetFullPath(dst);
			if (full_src.Equals(full_dst, StringComparison.OrdinalIgnoreCase)) {
				Console.WriteLine($"✗ 拒绝覆盖源文件本身: {src}");
				return 1;
			}
			if (!reserved_outputs.Add(full_dst)) {
				Console.WriteLine($"✗ 批量任务目标路径冲突: {dst}");
				return 1;
			}
			if (File.Exists(full_dst) && !overwrite && !dry_run) {
				var renamed = ConsolePrompt.NextAvailablePath(dst);
				Console.ForegroundColor = ConsoleColor.Yellow;
				Console.WriteLine($"⚠ 目标文件已存在: {dst}");
				Console.ResetColor();
				int ow_choice = ConsolePrompt.Select(
					"目标文件已存在，请选择处理方式（↑/↓ 切换，Enter 确认，Esc 取消）:",
					[
						"取消转换（默认，不覆盖原文件）",
						"覆盖已存在的目标文件",
						$"自动重命名保存为 {Path.GetFileName(renamed)}"
					],
					default_index: 0);

				if (ow_choice == 0) {
					Console.ForegroundColor = ConsoleColor.Red;
					Console.WriteLine("已取消转换（保留已有文件）。");
					Console.ResetColor();
					return 1;
				}
				if (ow_choice == 2) {
					dst = renamed;
					full_dst = Path.GetFullPath(dst);
					reserved_outputs.Add(full_dst);
				}
			}

			var plan = Planner.BuildPlan(src, dst, eff_preset, max_size_mb, lossless_only);
			try {
				if (lossless_only && plan.Assessment.RequiresConfirmation) {
					LossyGuard.RenderPanel(plan.Assessment, Path.GetFileName(src), Path.GetFileName(dst));
					Console.ForegroundColor = ConsoleColor.Red;
					Console.WriteLine("✗ 已启用 --lossless 严格无损模式，拒绝执行此可能有损的转换。");
					Console.ResetColor();
					return 1;
				}

				if (!plan.Assessment.RequiresConfirmation) {
					Console.ForegroundColor = ConsoleColor.Green;
					Console.WriteLine($"✓ [无损] {Path.GetFileName(src)} -> {Path.GetFileName(dst)}");
					Console.ResetColor();
				}
				else {
					if (!LossyGuard.ConfirmOrAbort(plan.Assessment, Path.GetFileName(src), Path.GetFileName(dst), allow_lossy, dry_run))
						return 1;
				}

				for (int i = 0; i < plan.Steps.Count; i++) {
					var step = plan.Steps[i];
					var prefix = plan.Steps.Count > 1 ? $"[{i + 1}/{plan.Steps.Count}] " : "";
					Console.ForegroundColor = ConsoleColor.Cyan;
					Console.WriteLine($"{prefix}{step.Description} ({step.Backend})");
					Console.ResetColor();
					if (dry_run) {
						Console.ForegroundColor = ConsoleColor.DarkGray;
						Console.WriteLine($"  $ {step.CommandPreview}");
						Console.ResetColor();
					}
					else {
						step.Execute();
					}
				}

				if (!dry_run) {
					if (File.Exists(dst)) {
						var size_str = $" ({new FileInfo(dst).Length / 1024.0:F1} KB)";
						Console.ForegroundColor = ConsoleColor.Green;
						Console.WriteLine($"✓ 完成: {dst}{size_str}");
						Console.ResetColor();
					}
					else {
						Console.ForegroundColor = ConsoleColor.Yellow;
						Console.WriteLine($"✓ 转换命令已执行（若为多页 PDF 转图，输出文件带有页码后缀，请检查同目录）。");
						Console.ResetColor();
					}
				}
			}
			finally { plan.Cleanup(); }
		}
		return 0;
	}

	private static (string? ToExt, string? Preset)? PickInteractiveTarget(string src) {
		var ext = Config.NormalizePathExt(src);
		var items = new List<(string Label, string? ToExt, string? Preset)>
		{
			("取消转换（默认）", null, null)
		};

		if (Config.VideoFormats.Contains(ext)) {
			if (ext != "mp4")
				items.Add(("无损换壳 → .mp4 (Smart Remux)", "mp4", null));
			if (ext != "mkv")
				items.Add(("无损封装 → .mkv (保留全轨道)", "mkv", null));
			items.Add(("微信发送压缩 (≤24MB · preset wechat)", null, "wechat"));
			items.Add(("B站高画质投稿 (H.264 · preset bilibili)", null, "bilibili"));
			items.Add(("Intel QSV 极速转码 (preset fast-qsv)", null, "fast-qsv"));
			items.Add(("SVT-AV1 极致归档 (preset tiny-av1)", null, "tiny-av1"));
			items.Add(("Premiere ProRes 剪辑代理 (preset edit-prores)", null, "edit-prores"));
			items.Add(("高画质 GIF 动图 (preset gif-hq)", null, "gif-hq"));
			items.Add(("提取无损音频 → .flac (preset flac-arch)", null, "flac-arch"));
		}
		else if (Config.AudioFormats.Contains(ext)) {
			if (ext != "flac")
				items.Add(("无损归档 → .flac", "flac", null));
			if (ext != "wav")
				items.Add(("无损波形 → .wav", "wav", null));
			items.Add(("播客响度标准化 → .mp3 (preset podcast)", null, "podcast"));
			if (ext != "opus")
				items.Add(("高压缩 → .opus", "opus", null));
			if (ext != "m4a")
				items.Add(("通用有损 → .m4a (AAC)", "m4a", null));
			if (ext != "mp3")
				items.Add(("通用有损 → .mp3", "mp3", null));
		}
		else if (Config.ImageFormats.Contains(ext)) {
			items.Add(("严格无损 → .webp (体积更小 · preset webp-lossless)", null, "webp-lossless"));
			if (ext != "png")
				items.Add(("无损位图 → .png", "png", null));
			items.Add(("网页轻量 → .webp (有损 · preset web-img)", null, "web-img"));
			if (ext is not ("jpg" or "jpeg"))
				items.Add(("通用压缩 → .jpg (有损)", "jpg", null));
			items.Add(("多尺寸 Windows 图标 → .ico (preset ico)", null, "ico"));
			items.Add(("封装为 PDF → .pdf", "pdf", null));
		}
		else if (Config.DataFormats.Contains(ext)) {
			foreach (var target in new[] { "parquet", "csv", "json", "jsonl", "tsv" })
				if (!target.Equals(ext, StringComparison.OrdinalIgnoreCase))
					items.Add(($"数据转换 → .{target} (DuckDB)", target, null));
		}
		else if (Config.DocFormats.Contains(ext)) {
			if (ext != "pdf")
				items.Add(("文档排版 → .pdf", "pdf", null));
			items.Add(("渲染为高清图片 → .png (200 DPI)", "png", null));
			items.Add(("渲染为图片 → .jpg (200 DPI)", "jpg", null));
			if (ext != "md")
				items.Add(("转为 Markdown → .md", "md", null));
			if (ext != "docx")
				items.Add(("转为 Word → .docx", "docx", null));
			if (ext != "html")
				items.Add(("转为网页 → .html", "html", null));
		}
		else if (Config.ArchiveFormats.Contains(ext)) {
			foreach (var target in new[] { "zip", "7z", "tar.zst", "tar.gz" })
				if (!target.Equals(ext, StringComparison.OrdinalIgnoreCase))
					items.Add(($"归档重打包 → .{target} (Bandizip)", target, null));
		}
		else if (Config.Model3DFormats.Contains(ext)) {
			foreach (var target in new[] { "glb", "fbx", "obj", "stl", "usdz" })
				if (!target.Equals(ext, StringComparison.OrdinalIgnoreCase))
					items.Add(($"3D 模型转换 → .{target} (Blender)", target, null));
		}
		else if (Config.EbookFormats.Contains(ext)) {
			foreach (var target in new[] { "epub", "pdf", "azw3", "mobi" })
				if (!target.Equals(ext, StringComparison.OrdinalIgnoreCase))
					items.Add(($"电子书转换 → .{target} (Calibre)", target, null));
		}
		else {
			Console.WriteLine($"未识别的可转换文件类型: .{ext}（可运行 `conv capabilities` 查看支持矩阵）");
			return null;
		}

		items.Add(("自定义目标格式（手动输入扩展名）...", "__custom__", null));

		Console.ForegroundColor = ConsoleColor.Cyan;
		Console.WriteLine($"已识别文件: {Path.GetFileName(src)} (.{ext})");
		Console.ResetColor();

		int choice = ConsolePrompt.Select(
			"请选择要转换的目标格式或预设（↑/↓ 切换，Enter 确认，Esc 取消）:",
			items.Select(x => x.Label).ToList(),
			default_index: 0);

		if (choice <= 0 || choice >= items.Count)
			return null;

		var picked = items[choice];
		if (picked.ToExt == "__custom__") {
			Console.Write("请输入目标扩展名（如 mp4 / png / pdf）: ");
			var raw = (Console.ReadLine() ?? "").Trim('\uFEFF', ' ', '\t', '\r', '\n');
			var custom_ext = Config.NormalizeFormatToken(raw);
			if (string.IsNullOrEmpty(custom_ext))
				return null;
			return (custom_ext, null);
		}

		return (picked.ToExt, picked.Preset);
	}
}
