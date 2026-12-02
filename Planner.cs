using System.Diagnostics;

namespace ConvCenter;

public record ConversionStep(
	string Description,
	string Backend,
	string CommandPreview,
	Action Execute);

public class ConversionPlan {
	public required string Src { get; init; }
	public required string Dst { get; init; }
	public required string SrcExt { get; init; }
	public required string DstExt { get; init; }
	public List<ConversionStep> Steps { get; } = new();
	public LossAssessment Assessment { get; set; } = new();
	public List<string> TempPaths { get; } = new();

	public void Cleanup() {
		foreach (var p in TempPaths) {
			try {
				if (Directory.Exists(p))
					Directory.Delete(p, true);
				else if (File.Exists(p))
					File.Delete(p);
			}
			catch { }
		}
	}
}

public static class Planner {
	private static string RequireBackend(string name) {
		var info = Backends.Discover(name);
		if (info?.Path is null)
			throw new InvalidOperationException($"缺少所需后端 '{name}'。请先运行 `conv install {name}`（绿色安装到 D 盘）。");
		return info.Path;
	}

	private static string MakeTmpDir(string prefix) {
		Directory.CreateDirectory(Config.TmpDir);
		var dir = Path.Combine(Config.TmpDir, $"{prefix}{Guid.NewGuid():N}");
		Directory.CreateDirectory(dir);
		return dir;
	}

	private static string FormatCmd(string exe, IEnumerable<string> args) {
		static string Q(string s) => s.Contains(' ') ? $"\"{s}\"" : s;
		return $"{Q(exe)} {string.Join(' ', args.Select(Q))}";
	}

	public static void RunProcess(string exe, IEnumerable<string> args, string? working_dir = null) {
		var arg_list = args.ToList();
		var psi = new ProcessStartInfo(exe) {
			UseShellExecute = false,
			WorkingDirectory = working_dir ?? Environment.CurrentDirectory
		};
		Config.ApplyDDriveTempEnv(psi);
		foreach (var a in arg_list)
			psi.ArgumentList.Add(a);
		using var p = Process.Start(psi) ?? throw new InvalidOperationException($"无法启动进程: {exe}");
		p.WaitForExit();
		if (p.ExitCode != 0)
			throw new InvalidOperationException($"后端命令执行失败 (退出码 {p.ExitCode}): {FormatCmd(exe, arg_list)}");
	}

	private static string[] FfmpegBase() {
		return ["-hide_banner", "-loglevel", "warning", "-stats", "-y"];
	}

	public static ConversionPlan BuildPlan(
		string src,
		string dst,
		string? preset_name = null,
		double? max_size_mb = null,
		bool lossless_only = false) {
		var src_ext = Config.NormalizePathExt(src);
		var dst_ext = Config.NormalizePathExt(dst);
		Preset? preset = preset_name is not null && Presets.All.TryGetValue(preset_name, out var pr) ? pr : null;
		if (preset_name is not null && preset is null)
			throw new ArgumentException($"未知预设 '{preset_name}'");
		if (preset is not null && !preset.TargetExt.Equals(dst_ext, StringComparison.OrdinalIgnoreCase))
			throw new ArgumentException($"预设 '{preset.Name}' 仅适用于输出 .{preset.TargetExt}，与当前目标 .{dst_ext} 冲突");

		if ((Config.VideoFormats.Contains(src_ext) || Config.AudioFormats.Contains(src_ext)) &&
			(Config.VideoFormats.Contains(dst_ext) || Config.AudioFormats.Contains(dst_ext))) {
			if (src_ext == "gif" && Config.ImageFormats.Contains(dst_ext) && !Config.VideoFormats.Contains(dst_ext))
				return PlanImage(src, dst, src_ext, dst_ext, preset);
			return PlanVideoOrAudio(src, dst, src_ext, dst_ext, preset, max_size_mb, lossless_only);
		}

		if (Config.ImageFormats.Contains(src_ext) && Config.ImageFormats.Contains(dst_ext))
			return PlanImage(src, dst, src_ext, dst_ext, preset);

		if (Config.DataFormats.Contains(src_ext) && Config.DataFormats.Contains(dst_ext))
			return PlanData(src, dst, src_ext, dst_ext);

		if (Config.EbookFormats.Contains(src_ext) || Config.EbookFormats.Contains(dst_ext))
			return PlanEbook(src, dst, src_ext, dst_ext);

		if ((Config.DocFormats.Contains(src_ext) || Config.ImageFormats.Contains(src_ext)) &&
			(Config.DocFormats.Contains(dst_ext) || Config.ImageFormats.Contains(dst_ext)))
			return PlanDocument(src, dst, src_ext, dst_ext);

		if (Config.ArchiveFormats.Contains(src_ext) && Config.ArchiveFormats.Contains(dst_ext))
			return PlanArchive(src, dst, src_ext, dst_ext);

		if (Config.Model3DFormats.Contains(src_ext) && Config.Model3DFormats.Contains(dst_ext))
			return Plan3D(src, dst, src_ext, dst_ext);

		throw new NotSupportedException($"暂不支持转换路径: .{src_ext} -> .{dst_ext}（可运行 `conv capabilities` 查看支持矩阵）");
	}

	// -----------------------------------------------------------------------
	// 1. VIDEO / AUDIO / GIF
	// -----------------------------------------------------------------------
	private static ConversionPlan PlanVideoOrAudio(
		string src, string dst, string src_ext, string dst_ext,
		Preset? preset, double? max_size_mb, bool lossless_only) {
		var ffmpeg = RequireBackend("ffmpeg");
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };
		var media = Detector.ProbeMedia(src);

		// Case A: Video -> GIF
		if (dst_ext == "gif" && Config.VideoFormats.Contains(src_ext)) {
			var vf = @"fps=15,scale=min(720\,iw):-1:flags=lanczos,split[s0][s1];[s0]palettegen=max_colors=256[p];[s1][p]paletteuse=dither=bayer";
			var args = FfmpegBase().Concat(["-i", src, "-vf", vf, "-loop", "0", dst]).ToArray();
			plan.Assessment.TriggerReason = "视频转 GIF 需要降帧、缩放并量化为 256 色";
			plan.Assessment.AddLoss("色彩与画质", "真彩色视频将量化为 256 色调色板，存在明显色彩与清晰度损失");
			plan.Assessment.AddLoss("帧率与分辨率", "默认降至 15fps、最大宽 720px 以控制体积");
			if (media is null || media.AudioStreams.Count > 0)
				plan.Assessment.AddLoss("音轨丢失", "GIF 不支持音频，源视频音轨（如有）将被全部丢弃");
			plan.Assessment.AddAlternative("若希望高画质小体积动图，可考虑输出 .webp 或 .mp4");
			plan.Steps.Add(new("FFmpeg 高画质调色板 GIF 渲染", "ffmpeg", FormatCmd(ffmpeg, args), () => RunProcess(ffmpeg, args)));
			return plan;
		}

		// Case B: --max-size / wechat / discord 2-pass
		var eff_max_mb = max_size_mb ?? preset?.MaxSizeMb;
		if (eff_max_mb is not null && Config.VideoFormats.Contains(src_ext) && Config.VideoFormats.Contains(dst_ext)) {
			if (eff_max_mb <= 0)
				throw new ArgumentException("目标体积 --max-size 必须大于 0");
			if (dst_ext == "webm")
				throw new ArgumentException("--max-size 2-pass 当前仅支持 MP4/MKV/MOV (H.264+AAC)，不支持直接输出 WebM");
			if (media is null || media.Duration <= 0)
				throw new InvalidOperationException("无法探测源视频时长，拒绝估算 --max-size 码率（请检查 ffprobe 或源文件）");

			var v0 = media.VideoStreams.FirstOrDefault();
			var src_h = v0?.Height > 0 ? v0.Height : 1080;
			var src_fps = v0?.Fps > 0 ? v0.Fps : 30.0;
			var has_audio = media.AudioStreams.Count > 0;
			var st = Presets.CalculateSizeTarget(media.Duration, eff_max_mb.Value, src_h, src_fps, has_audio);
			if (preset?.Name == "wechat" && src_h > 1080 && st.ScaleHeight is null)
				st = st with { ScaleHeight = 1080 };

			var tmp_dir = MakeTmpDir("2pass_");
			plan.TempPaths.Add(tmp_dir);
			var passlog = Path.Combine(tmp_dir, "ffmpeg2pass");

			var vf_parts = new List<string>();
			if (st.ScaleHeight is not null)
				vf_parts.Add($"scale=-2:{st.ScaleHeight}");
			if (st.TargetFps is not null)
				vf_parts.Add($"fps={st.TargetFps}");
			string[] vf_args = vf_parts.Count > 0 ? ["-vf", string.Join(",", vf_parts)] : [];

			var pass1 = FfmpegBase().Concat(["-i", src]).Concat(vf_args).Concat([
				"-c:v", "libx264", "-b:v", $"{st.VideoBitrateKbps}k", "-pix_fmt", "yuv420p",
				"-pass", "1", "-passlogfile", passlog, "-an", "-f", "null", "NUL"
			]).ToArray();

			string[] audio_args = has_audio ? ["-c:a", "aac", "-b:a", $"{st.AudioBitrateKbps}k"] : ["-an"];
			var pass2 = FfmpegBase().Concat(["-i", src]).Concat(vf_args).Concat([
				"-c:v", "libx264", "-b:v", $"{st.VideoBitrateKbps}k", "-pix_fmt", "yuv420p",
				"-pass", "2", "-passlogfile", passlog
			]).Concat(audio_args).Concat(["-movflags", "+faststart", dst]).ToArray();

			plan.Assessment.TriggerReason = $"指定目标体积上限 <= {eff_max_mb:G} MB，需要 2-pass 有损重编码";
			plan.Assessment.AddLoss("视频重编码", $"视频将重编码为 H.264，目标码率 {st.VideoBitrateKbps} kbps（2-pass）");
			if (st.ScaleHeight is not null)
				plan.Assessment.AddLoss("分辨率缩放", $"源高度 {src_h}p 将缩放至 {st.ScaleHeight}p 以保证码率密度");
			if (st.TargetFps is not null)
				plan.Assessment.AddLoss("帧率降低", $"源帧率 {src_fps:F1}fps 将降至 {st.TargetFps}fps");
			if (has_audio)
				plan.Assessment.AddLoss("音频重编码", $"音频将重编码为有损 AAC {st.AudioBitrateKbps} kbps");
			if (v0 is not null && (v0.BitDepth > 8 || v0.IsHdr))
				plan.Assessment.AddLoss("色深/HDR 降级", $"源视频为 {v0.BitDepth}-bit ({v0.PixFmt})，输出为 8-bit yuv420p");
			if (media.SubtitleStreams.Count > 0)
				plan.Assessment.AddLoss("字幕轨丢弃", $"源视频含 {media.SubtitleStreams.Count} 条字幕轨，压制输出不会保留字幕");
			if (st.SevereDegradation)
				plan.Assessment.AddLoss("画质严重劣化警告", $"目标体积 {eff_max_mb:G} MB 对 {media.Duration:F1}s 视频过于极限（仅 {st.VideoBitrateKbps} kbps）");
			plan.Assessment.AddAlternative("若不需要限制体积，可去掉 --max-size 以尝试无损换壳 (Remux)");

			plan.Steps.Add(new("FFmpeg 2-pass 第一遍分析", "ffmpeg", FormatCmd(ffmpeg, pass1), () => RunProcess(ffmpeg, pass1)));
			plan.Steps.Add(new("FFmpeg 2-pass 第二遍压制输出", "ffmpeg", FormatCmd(ffmpeg, pass2), () => RunProcess(ffmpeg, pass2)));
			return plan;
		}

		// Case C: Explicit Preset
		if (preset?.FfmpegArgs is not null) {
			var args = FfmpegBase().Concat(["-i", src]).Concat(preset.FfmpegArgs).Concat([dst]).ToArray();
			if (preset.Fidelity != Fidelity.Lossless) {
				plan.Assessment.TriggerReason = $"使用场景预设 '{preset.Name}'";
				plan.Assessment.AddLoss("预设重编码", preset.LossSummary, preset.Fidelity);
			}
			// Audit actual source streams even for lossless presets like flac-arch!
			if (media is null) {
				plan.Assessment.AddLoss("媒体流未知", "ffprobe 未能探测源文件流结构，无法保证预设转换完全无损", Fidelity.PotentiallyLossy);
			}
			else {
				if (preset.FfmpegArgs.Contains("-vn") && media.VideoStreams.Count > 0)
					plan.Assessment.AddLoss("剥离视频轨", $"预设 '{preset.Name}' 仅保留音频，原 {media.VideoStreams.Count} 条视频轨将被丢弃", Fidelity.PotentiallyLossy);
				if (media.AudioStreams.Count > 1 && preset.FfmpegArgs.Contains("-vn"))
					plan.Assessment.AddLoss("多音轨精简", $"源文件含 {media.AudioStreams.Count} 条音轨，默认仅保留主音轨", Fidelity.PotentiallyLossy);
				if (media.SubtitleStreams.Count > 0)
					plan.Assessment.AddLoss("字幕轨变更", $"检测到 {media.SubtitleStreams.Count} 条字幕轨，预设转码不会保留全部字幕", Fidelity.PotentiallyLossy);
				if (media.VideoStreams.Any(v => v.BitDepth > 8 || v.IsHdr) && preset.FfmpegArgs.Contains("yuv420p"))
					plan.Assessment.AddLoss("色深/HDR 降级", "预设输出为 8-bit yuv420p，高色深/HDR 信息将降级");
			}
			plan.Steps.Add(new($"FFmpeg 场景预设 ({preset.Name})", "ffmpeg", FormatCmd(ffmpeg, args), () => RunProcess(ffmpeg, args)));
			return plan;
		}

		// Case D: Audio extraction / Audio -> Audio
		if (Config.AudioFormats.Contains(dst_ext)) {
			if (media is null) {
				plan.Assessment.TriggerReason = "无法探测源文件音视频流，无法保证音频转换无损";
				plan.Assessment.AddLoss("媒体流未知", "ffprobe 探测失败，无法确认源编码、位深或是否会丢弃视频/多音轨", Fidelity.PotentiallyLossy);
			}

			var a0 = media?.AudioStreams.FirstOrDefault();
			var a_codec = a0?.CodecName ?? "";
			var direct_copy = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase) {
				["m4a"] = ["aac", "alac"],
				["aac"] = ["aac"],
				["mp3"] = ["mp3"],
				["flac"] = ["flac"],
				["opus"] = ["opus"],
				["ogg"] = ["vorbis", "opus"],
				["mka"] = ["aac", "mp3", "opus", "vorbis", "flac", "pcm_s16le", "pcm_s24le", "ac3", "dts", "alac"]
			};

			if (!string.IsNullOrEmpty(a_codec) && direct_copy.TryGetValue(dst_ext, out var allowed) && allowed.Contains(a_codec)) {
				var args = FfmpegBase().Concat(["-i", src, "-vn", "-map", "0:a:0", "-c:a", "copy", dst]).ToArray();
				if (media is not null && media.VideoStreams.Count > 0)
					plan.Assessment.AddLoss("剥离视频轨", "输出为纯音频格式，原视频画面轨不会保留（音频流本身为 -c:a copy 零损耗）", Fidelity.PotentiallyLossy);
				if (media is not null && media.AudioStreams.Count > 1)
					plan.Assessment.AddLoss("多音轨精简", $"源文件含 {media.AudioStreams.Count} 条音轨，仅无损提取第 1 条音轨", Fidelity.PotentiallyLossy);
				if (media is not null && media.SubtitleStreams.Count > 0)
					plan.Assessment.AddLoss("字幕轨丢弃", $"纯音频输出将丢弃 {media.SubtitleStreams.Count} 条字幕轨", Fidelity.PotentiallyLossy);
				plan.Steps.Add(new($"FFmpeg 无损提取/换壳音频 ({a_codec})", "ffmpeg", FormatCmd(ffmpeg, args), () => RunProcess(ffmpeg, args)));
				return plan;
			}

			if (dst_ext is "wav" or "flac" or "aiff") {
				int src_bits = a0?.BitDepth ?? 16;
				string[] enc = dst_ext switch {
					"wav" => src_bits >= 32 ? ["-c:a", "pcm_s32le"] : src_bits > 16 ? ["-c:a", "pcm_s24le"] : ["-c:a", "pcm_s16le"],
					"flac" => ["-c:a", "flac", "-compression_level", "8"],
					_ => src_bits > 16 ? ["-c:a", "pcm_s24be"] : ["-c:a", "pcm_s16be"]
				};
				var args = FfmpegBase().Concat(["-i", src, "-vn", "-map", "0:a:0"]).Concat(enc).Concat([dst]).ToArray();
				if (media is not null && media.VideoStreams.Count > 0)
					plan.Assessment.AddLoss("剥离视频轨", "输出为纯音频格式，视频画面不会保留（音频解码为无损格式，不引入新音频损失）", Fidelity.PotentiallyLossy);
				if (media is not null && media.AudioStreams.Count > 1)
					plan.Assessment.AddLoss("多音轨精简", $"源文件含 {media.AudioStreams.Count} 条音轨，仅转换第 1 条音轨", Fidelity.PotentiallyLossy);
				if (media is not null && media.SubtitleStreams.Count > 0)
					plan.Assessment.AddLoss("字幕轨丢弃", $"纯音频输出将丢弃 {media.SubtitleStreams.Count} 条字幕轨", Fidelity.PotentiallyLossy);
				if (media is not null && media.OtherStreamsCount > 0)
					plan.Assessment.AddLoss("封面/附件轨丢弃", $"源文件含 {media.OtherStreamsCount} 条内嵌封面或附件流，转换后可能不保留", Fidelity.PotentiallyLossy);
				if (a_codec.Contains("f32") || a_codec.Contains("f64"))
					plan.Assessment.AddLoss("浮点样本量化", $"源音频为浮点格式 ({a_codec})，转为整型 PCM/FLAC 存在量化精度变更", Fidelity.PotentiallyLossy);
				if (dst_ext == "aiff" && src_bits > 24)
					plan.Assessment.AddLoss("音频位深降级", $"源音频为 {src_bits}-bit，AIFF 输出将降至 24-bit");
				plan.Steps.Add(new($"FFmpeg 无损音频编码 -> {dst_ext.ToUpperInvariant()}", "ffmpeg", FormatCmd(ffmpeg, args), () => RunProcess(ffmpeg, args)));
				return plan;
			}

			string[] lossy_enc = dst_ext switch {
				"mp3" => ["-c:a", "libmp3lame", "-q:a", "0"],
				"opus" => ["-c:a", "libopus", "-b:a", "192k"],
				"ogg" => ["-c:a", "libvorbis", "-q:a", "6"],
				"ac3" => ["-c:a", "ac3", "-b:a", "384k"],
				_ => ["-c:a", "aac", "-b:a", "256k"]
			};
			var l_args = FfmpegBase().Concat(["-i", src, "-vn", "-map", "0:a:0"]).Concat(lossy_enc).Concat([dst]).ToArray();
			plan.Assessment.TriggerReason = $"目标音频格式 .{dst_ext} 需要有损编码";
			var src_desc = Config.LosslessAudioCodecs.Contains(a_codec) ? $"{a_codec}（无损）" : (string.IsNullOrEmpty(a_codec) ? src_ext : a_codec);
			plan.Assessment.AddLoss("音频有损重编码", $"源音频 {src_desc} 将重编码为有损格式 .{dst_ext} ({string.Join(' ', lossy_enc)})");
			if (media is not null && media.VideoStreams.Count > 0)
				plan.Assessment.AddLoss("剥离视频轨", "输出为纯音频，原视频画面轨将被丢弃");
			plan.Assessment.AddAlternative("改输出为 .flac 或 .wav 可实现音频零损耗；若只需提取原音轨可输出 .mka");
			plan.Steps.Add(new($"FFmpeg 音频编码 -> {dst_ext.ToUpperInvariant()}", "ffmpeg", FormatCmd(ffmpeg, l_args), () => RunProcess(ffmpeg, l_args)));
			return plan;
		}

		// Case E: Video -> Video (Smart Remux vs Minimal Re-encode + Lossy Guard)
		if (media is null || (media.VideoStreams.Count == 0 && media.AudioStreams.Count == 0)) {
			// NEVER silently remux or let FFmpeg pick implicit encoders as "lossless" when probe fails!
			var fallback_args = FfmpegBase().Concat(["-i", src, "-c:v", "libx264", "-crf", "18", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "256k", dst]).ToArray();
			plan.Assessment.TriggerReason = "ffprobe 未能探测到有效媒体流，无法确认是否可无损换壳";
			plan.Assessment.AddLoss("未知流强制重编码", "由于无法探测源编码，回退为 H.264 + AAC 有损重编码（可能损失画质与附加轨道）");
			plan.Assessment.AddAlternative("请先运行 `conv inspect <文件>` 排查源文件完整性，或改输出为 .mkv");
			plan.Steps.Add(new("FFmpeg 安全回退转码 (源流未知)", "ffmpeg", FormatCmd(ffmpeg, fallback_args), () => RunProcess(ffmpeg, fallback_args)));
			return plan;
		}

		bool has_compat_rule = Config.ContainerCompat.TryGetValue(dst_ext, out var compat);
		var v_streams = media.VideoStreams;
		var a_streams = media.AudioStreams;
		var sub_streams = media.SubtitleStreams;

		bool v_compat = has_compat_rule && v_streams.All(v => compat!.Video.Contains(v.CodecName));
		bool a_compat = has_compat_rule && a_streams.All(a => compat!.Audio.Contains(a.CodecName));
		bool sub_compat = has_compat_rule && sub_streams.All(s => compat!.Subtitle.Contains(s.CodecName));

		var mkvmerge = Backends.Discover("mkvmerge");
		if (dst_ext == "mkv" && v_compat && a_compat && sub_compat && mkvmerge?.Path is not null && !lossless_only) {
			string[] mkv_args = ["-o", dst, src];
			plan.Steps.Add(new("MKVToolNix 无损封装 (全轨道零重编码)", "mkvmerge", FormatCmd(mkvmerge.Path, mkv_args), () => RunProcess(mkvmerge.Path, mkv_args)));
			return plan;
		}

		if (v_compat && a_compat && sub_compat) {
			var r_args = FfmpegBase().Concat(["-i", src, "-map", "0", "-c", "copy"]).ToList();
			if (dst_ext is "mp4" or "mov" or "m4v")
				r_args.AddRange(["-movflags", "+faststart"]);
			r_args.Add(dst);
			if (media.OtherStreamsCount > 0 && dst_ext != "mkv")
				plan.Assessment.AddLoss("附加流兼容风险", $"源文件含 {media.OtherStreamsCount} 条附件/数据流，封装到 .{dst_ext} 可能不被保留", Fidelity.PotentiallyLossy);
			plan.Steps.Add(new($"FFmpeg Smart Remux 无损换壳 ({src_ext} -> {dst_ext}，零重编码)", "ffmpeg", FormatCmd(ffmpeg, r_args), () => RunProcess(ffmpeg, r_args)));
			return plan;
		}

		var cmd_args = FfmpegBase().Concat(["-i", src]).ToList();
		var reasons = new List<string>();

		if (v_streams.Count > 0) {
			cmd_args.AddRange(["-map", "0:v"]);
			if (v_compat) {
				cmd_args.AddRange(["-c:v", "copy"]);
			}
			else {
				var vc = string.Join(", ", v_streams.Select(v => v.CodecName).Distinct());
				reasons.Add($"视频编码 ({vc}) 与目标 .{dst_ext} 容器不兼容");
				string target_v;
				if (dst_ext == "webm") {
					cmd_args.AddRange(["-c:v", "libvpx-vp9", "-crf", "28", "-b:v", "0"]);
					target_v = "VP9 (CRF 28)";
				}
				else {
					cmd_args.AddRange(["-c:v", "libx264", "-preset", "medium", "-crf", "18", "-pix_fmt", "yuv420p"]);
					target_v = "H.264 (libx264 CRF 18, 8-bit yuv420p)";
				}
				plan.Assessment.AddLoss("视频重编码", $"源视频流 ({vc}) 必须重编码为 {target_v}，存在代际画质损失");
				foreach (var v in v_streams) {
					if ((v.BitDepth > 8 || v.IsHdr) && dst_ext != "webm")
						plan.Assessment.AddLoss("色深/HDR 降级", $"源视频为 {v.BitDepth}-bit ({v.PixFmt}{(v.IsHdr ? $", HDR {v.ColorTransfer}" : "")})，转为 8-bit yuv420p 会损失动态范围与色彩精度");
				}
			}
		}

		if (a_streams.Count > 0) {
			cmd_args.AddRange(["-map", "0:a"]);
			if (a_compat) {
				cmd_args.AddRange(["-c:a", "copy"]);
			}
			else {
				var ac = string.Join(", ", a_streams.Select(a => a.CodecName).Distinct());
				reasons.Add($"音频编码 ({ac}) 与目标 .{dst_ext} 容器不兼容");
				string target_a;
				if (dst_ext == "webm") {
					cmd_args.AddRange(["-c:a", "libopus", "-b:a", "192k"]);
					target_a = "Opus 192k";
				}
				else {
					cmd_args.AddRange(["-c:a", "aac", "-b:a", "256k"]);
					target_a = "AAC 256k";
				}
				plan.Assessment.AddLoss("音频重编码", $"源音频流 ({ac}) 将重编码为有损 {target_a}");
			}
		}

		if (sub_streams.Count > 0) {
			if (sub_compat) {
				cmd_args.AddRange(["-map", "0:s", "-c:s", "copy"]);
			}
			else {
				var sc = string.Join(", ", sub_streams.Select(s => s.CodecName).Distinct());
				if (dst_ext is "mp4" or "mov" or "m4v" && sub_streams.All(s => s.CodecName is "subrip" or "ass" or "ssa" or "webvtt")) {
					cmd_args.AddRange(["-map", "0:s", "-c:s", "mov_text"]);
					reasons.Add($"字幕轨 ({sc}) 需转换为 MP4 mov_text");
					plan.Assessment.AddLoss("字幕样式降级", $"源字幕 ({sc}) 将转为纯文本 mov_text，ASS/SSA 特效排版样式会丢失", Fidelity.PotentiallyLossy);
				}
				else {
					cmd_args.Add("-sn");
					reasons.Add($"字幕轨 ({sc}) 不兼容目标容器 .{dst_ext}");
					plan.Assessment.AddLoss("字幕轨丢弃", $"目标容器 .{dst_ext} 不支持 {sc} 字幕，共 {sub_streams.Count} 条字幕轨将被丢弃", Fidelity.PotentiallyLossy);
				}
			}
		}

		if (dst_ext is "mp4" or "mov" or "m4v")
			cmd_args.AddRange(["-movflags", "+faststart"]);
		cmd_args.Add(dst);

		plan.Assessment.TriggerReason = reasons.Count > 0 ? string.Join("；", reasons) : "容器不兼容，触发部分/全部重编码";
		if (dst_ext != "mkv")
			plan.Assessment.AddAlternative("改输出为 .mkv 可 100% 无损封装绝大多数音视频与 ASS/PGS 字幕轨道（零重编码）");

		plan.Steps.Add(new(
			$"FFmpeg 智能转换 ({(v_compat ? "视频无损复制" : "视频重编码")} / {(a_compat ? "音频无损复制" : "音频重编码")})",
			"ffmpeg",
			FormatCmd(ffmpeg, cmd_args),
			() => RunProcess(ffmpeg, cmd_args)));
		return plan;
	}

	// -----------------------------------------------------------------------
	// 2. IMAGE / VECTOR
	// -----------------------------------------------------------------------
	private static ConversionPlan PlanImage(string src, string dst, string src_ext, string dst_ext, Preset? preset) {
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };
		var img_info = src_ext != "svg" ? Detector.ProbeImage(src) : null;

		if (src_ext == "svg") {
			plan.Assessment.TriggerReason = dst_ext == "svg" ? "SVG 经图像后端重写可能改变原始矢量结构" : "矢量图形 SVG 转换为位图格式";
			plan.Assessment.AddLoss("矢量光栅化/重写", $"SVG 转换到 .{dst_ext} 会丢失或改变原始可编辑矢量节点", Fidelity.PotentiallyLossy);
			var resvg = Backends.Discover("resvg");
			if (resvg?.Path is not null && dst_ext == "png") {
				string[] args = [src, dst];
				plan.Steps.Add(new("resvg 精准光栅化 SVG -> PNG", "resvg", FormatCmd(resvg.Path, args), () => RunProcess(resvg.Path, args)));
				return plan;
			}
			if (resvg?.Path is not null && dst_ext != "svg") {
				var tmp_dir = MakeTmpDir("svg_");
				plan.TempPaths.Add(tmp_dir);
				var tmp_png = Path.Combine(tmp_dir, "rendered.png");
				string[] args1 = [src, tmp_png];
				plan.Steps.Add(new("Step 1/2: resvg 光栅化 SVG -> PNG", "resvg", FormatCmd(resvg.Path, args1), () => RunProcess(resvg.Path, args1)));
				try {
					var sub = PlanImage(tmp_png, dst, "png", dst_ext, preset);
					plan.TempPaths.AddRange(sub.TempPaths);
					plan.Steps.AddRange(sub.Steps);
					plan.Assessment = LossAssessment.Merge([plan.Assessment, sub.Assessment]);
					return plan;
				}
				catch {
					plan.Cleanup();
					throw;
				}
			}
		}

		bool is_lossless_webp = dst_ext == "webp" && preset?.ImageLossless == true;
		int quality = preset?.ImageQuality ?? 85;

		if (Config.LossyImageFormats.Contains(dst_ext)) {
			plan.Assessment.TriggerReason = $"目标图像格式 .{dst_ext} 为有损格式";
			if (dst_ext is "jpg" or "jpeg")
				plan.Assessment.AddLoss("有损图像压缩", $"将使用有损 JPEG 压缩 (quality={quality})，存在高频细节与代际画质损失");
			else if (dst_ext == "gif")
				plan.Assessment.AddLoss("色彩量化", "GIF 仅支持 256 色，真彩色图像将发生明显色彩损失");
			plan.Assessment.AddAlternative("改输出为 .png 或使用 --preset webp-lossless 可实现图像严格无损");
		}
		else if (Config.HybridImageFormats.Contains(dst_ext) && !is_lossless_webp) {
			plan.Assessment.TriggerReason = $"目标格式 .{dst_ext} 默认采用有损高压缩编码";
			plan.Assessment.AddLoss("有损图像压缩", $"将按有损 .{dst_ext} (quality={quality}) 编码");
			plan.Assessment.AddAlternative(dst_ext == "webp" ? "使用 `--preset webp-lossless` 可生成严格无损 WebP" : "改输出为 .png 可保持严格无损");
		}

		if (src_ext != "svg" && img_info is null) {
			plan.Assessment.AddLoss("图像属性未知", "未能完整探测源图通道/位深/帧数，无法保证 100% 无损", Fidelity.PotentiallyLossy);
		}
		else if (img_info is not null) {
			if (img_info.HasAlpha && dst_ext is "jpg" or "jpeg" or "bmp")
				plan.Assessment.AddLoss("透明通道丢失", $"源图包含透明通道，.{dst_ext} 不支持透明，透明背景将被铺平为白色");
			if (img_info.Frames > 1 && dst_ext is not ("gif" or "webp" or "avif"))
				plan.Assessment.AddLoss("动图帧丢失", $"源图为 {img_info.Frames} 帧动图，输出静态 .{dst_ext} 仅保留首帧");
			if (img_info.BitDepth > 8 && dst_ext is "webp" or "jpg" or "jpeg" or "gif" or "ico")
				plan.Assessment.AddLoss("图像位深降级", $"源图为 {img_info.BitDepth}-bit 高位深图像，输出 .{dst_ext} 将降至 8-bit");
		}
		if (dst_ext == "ico")
			plan.Assessment.AddLoss("尺寸缩放", "将缩放并打包为多分辨率 Windows ICO 图标 (16/32/48/64/128/256)", Fidelity.PotentiallyLossy);

		var magick = RequireBackend("magick");
		var magick_args = new List<string> { src };
		if (is_lossless_webp)
			magick_args.AddRange(["-define", "webp:lossless=true"]);
		else if (dst_ext is "jpg" or "jpeg" or "webp" or "avif" or "jxl")
			magick_args.AddRange(["-quality", quality.ToString()]);
		if (dst_ext is "jpg" or "jpeg")
			magick_args.AddRange(["-background", "white", "-alpha", "remove", "-alpha", "off"]);
		if (dst_ext == "ico")
			magick_args.AddRange(["-define", "icon:auto-resize=256,128,64,48,32,16"]);
		magick_args.Add(dst);

		plan.Steps.Add(new($"ImageMagick 图像转换 ({src_ext} -> {dst_ext})", "magick", FormatCmd(magick, magick_args), () => RunProcess(magick, magick_args)));
		return plan;
	}

	// -----------------------------------------------------------------------
	// 3. DOCUMENTS & PDF
	// -----------------------------------------------------------------------
	private static ConversionPlan PlanDocument(string src, string dst, string src_ext, string dst_ext) {
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };

		if (src_ext == "typ" && dst_ext == "pdf") {
			var typst = RequireBackend("typst");
			string[] args = ["compile", src, dst];
			plan.Assessment.TriggerReason = "Typst 源码编译为不可逆版式 PDF";
			plan.Assessment.AddLoss("编译渲染", "将 Typst 源码排版编译为固定版式 PDF（不再保留源码结构）", Fidelity.PotentiallyLossy);
			plan.Steps.Add(new("Typst 编译 PDF", "typst", FormatCmd(typst, args), () => RunProcess(typst, args)));
			return plan;
		}

		if (src_ext == "pdf" && dst_ext is "png" or "jpg" or "jpeg" or "webp") {
			var vips = RequireBackend("vips");
			plan.Assessment.TriggerReason = "PDF 矢量文档光栅化为位图";
			plan.Assessment.AddLoss("矢量光栅化", $"PDF 将以 200 DPI 渲染全部页面为纵向拼接位图 .{dst_ext}（不再可复制文字）", Fidelity.PotentiallyLossy);
			if (dst_ext is "jpg" or "jpeg")
				plan.Assessment.AddLoss("有损图像压缩", "JPEG 输出会引入有损压缩");
			string[] args = ["copy", $"{src}[dpi=200,n=-1]", dst];
			plan.Steps.Add(new($"libvips 渲染 PDF 全部页面 -> {dst_ext.ToUpperInvariant()} (200 DPI)", "vips", FormatCmd(vips, args), () => RunProcess(vips, args)));
			return plan;
		}

		if (Config.ImageFormats.Contains(src_ext) && dst_ext == "pdf") {
			var magick = RequireBackend("magick");
			plan.Assessment.TriggerReason = src_ext == "svg" ? "SVG 经 ImageMagick 封装 PDF 可能触发矢量光栅化" : "图像重新封装为 PDF 页面";
			plan.Assessment.AddLoss("页面封装/重编码", "ImageMagick 封装 PDF 可能重编码像素或改变页面尺寸/透明通道", Fidelity.PotentiallyLossy);
			string[] args = [src, dst];
			plan.Steps.Add(new("ImageMagick 封装图像为 PDF", "magick", FormatCmd(magick, args), () => RunProcess(magick, args)));
			return plan;
		}

		// Multi-hop: Doc -> PDF -> Image
		if (Config.DocFormats.Contains(src_ext) && src_ext != "pdf" && dst_ext is "png" or "jpg" or "jpeg" or "webp") {
			var tmp_dir = MakeTmpDir("doc2img_");
			plan.TempPaths.Add(tmp_dir);
			try {
				var tmp_pdf = Path.Combine(tmp_dir, Path.GetFileNameWithoutExtension(src) + ".pdf");
				var p1 = PlanDocument(src, tmp_pdf, src_ext, "pdf");
				plan.TempPaths.AddRange(p1.TempPaths);
				var p2 = PlanDocument(tmp_pdf, dst, "pdf", dst_ext);
				plan.TempPaths.AddRange(p2.TempPaths);
				plan.Steps.AddRange(p1.Steps);
				plan.Steps.AddRange(p2.Steps);
				plan.Assessment = LossAssessment.Merge([p1.Assessment, p2.Assessment]);
				return plan;
			}
			catch {
				plan.Cleanup();
				throw;
			}
		}

		// Office via LibreOffice (confined D-drive UserInstallation!)
		string[] office_src = ["docx", "doc", "pptx", "ppt", "xlsx", "xls", "odt", "odp", "ods", "rtf"];
		if (office_src.Contains(src_ext) && dst_ext is "pdf" or "docx" or "odt" or "pptx" or "odp" or "xlsx" or "ods") {
			var soffice = Backends.Discover("soffice");
			if (soffice?.Path is not null) {
				var tmp_dir = MakeTmpDir("soffice_");
				plan.TempPaths.Add(tmp_dir);
				Directory.CreateDirectory(Config.LibreOfficeProfileDir);
				var lo_uri = "file:///" + Config.LibreOfficeProfileDir.Replace('\\', '/');
				string[] args = [$"--headless", $"-env:UserInstallation={lo_uri}", "--convert-to", dst_ext, "--outdir", tmp_dir, src];
				plan.Assessment.TriggerReason = $"Office 文档转换 ({src_ext} -> {dst_ext})";
				plan.Assessment.AddLoss("排版差异风险", "LibreOffice 无头渲染与 Microsoft Office 在复杂字体/公式/分页上可能存在轻微差异", Fidelity.PotentiallyLossy);
				plan.Steps.Add(new($"LibreOffice 转换 ({src_ext} -> {dst_ext})", "soffice", FormatCmd(soffice.Path, args), () => {
					RunProcess(soffice.Path, args);
					var produced = Directory.EnumerateFiles(tmp_dir, $"*.{dst_ext}").FirstOrDefault()
						?? throw new InvalidOperationException("LibreOffice 未生成目标文件");
					File.Move(produced, dst, true);
				}));
				return plan;
			}
		}

		// Pandoc (+ Typst for PDF)
		var pandoc = RequireBackend("pandoc");
		var pd_args = new List<string> { src, "-o", dst };
		if (dst_ext == "pdf") {
			var typst = Backends.Discover("typst");
			if (typst?.Path is not null)
				pd_args.Add($"--pdf-engine={typst.Path}");
			plan.Assessment.TriggerReason = $"文档排版转换 ({src_ext} -> pdf)";
			plan.Assessment.AddLoss("文档重排", "源文档将经由 Pandoc 重新排版为 PDF，原有自定义样式可能变化", Fidelity.PotentiallyLossy);
		}
		else {
			plan.Assessment.TriggerReason = $"跨标记语言转换 ({src_ext} -> {dst_ext})";
			plan.Assessment.AddLoss("格式语义差异", $"不同文档格式语义不完全等价，转换到 .{dst_ext} 可能丢失部分专属样式", Fidelity.PotentiallyLossy);
		}
		plan.Steps.Add(new($"Pandoc 文档转换 ({src_ext} -> {dst_ext})", "pandoc", FormatCmd(pandoc, pd_args), () => RunProcess(pandoc, pd_args)));
		return plan;
	}

	// -----------------------------------------------------------------------
	// 4. DATA / TABLES (native duckdb.exe CLI)
	// -----------------------------------------------------------------------
	private static ConversionPlan PlanData(string src, string dst, string src_ext, string dst_ext) {
		var duckdb = RequireBackend("duckdb");
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };

		if (src_ext == "parquet" && dst_ext is "csv" or "tsv") {
			plan.Assessment.TriggerReason = "强类型 Parquet 导出为纯文本 CSV/TSV";
			plan.Assessment.AddLoss("Schema/类型丢失", "Parquet 的精确列类型与 NULL 区分在纯文本 CSV/TSV 中将退化为文本", Fidelity.PotentiallyLossy);
		}
		else if (src_ext is "csv" or "tsv" && dst_ext is "parquet" or "json" or "jsonl" or "ndjson") {
			plan.Assessment.TriggerReason = $"纯文本 {src_ext.ToUpperInvariant()} 转换为 .{dst_ext} 需自动推断列类型";
			plan.Assessment.AddLoss("类型推断变更", "DuckDB 自动推断数值/日期类型可能改变前导零字符串或日期文本的原始表示", Fidelity.PotentiallyLossy);
		}

		var s = Path.GetFullPath(src).Replace("'", "''");
		var d = Path.GetFullPath(dst).Replace("'", "''");

		string read_fn = src_ext switch {
			"csv" => $"read_csv_auto('{s}', strict_mode=false)",
			"tsv" => $"read_csv_auto('{s}', delim='\\t', strict_mode=false)",
			"parquet" => $"read_parquet('{s}')",
			"json" => $"read_json_auto('{s}')",
			_ => $"read_json_auto('{s}', format='newline_delimited')"
		};
		string copy_opts = dst_ext switch {
			"csv" => "FORMAT CSV, HEADER TRUE",
			"tsv" => "FORMAT CSV, HEADER TRUE, DELIMITER '\\t'",
			"parquet" => "FORMAT PARQUET",
			"json" => "FORMAT JSON, ARRAY TRUE",
			_ => "FORMAT JSON"
		};

		var sql = $"COPY (SELECT * FROM {read_fn}) TO '{d}' ({copy_opts});";
		string[] args = ["-c", sql];
		plan.Steps.Add(new($"DuckDB 原生数据转换 ({src_ext} -> {dst_ext})", "duckdb", FormatCmd(duckdb, args), () => RunProcess(duckdb, args)));
		return plan;
	}

	// -----------------------------------------------------------------------
	// 5. ARCHIVES (Bandizip bz.exe)
	// -----------------------------------------------------------------------
	private static ConversionPlan PlanArchive(string src, string dst, string src_ext, string dst_ext) {
		var bz = RequireBackend("bz");
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };
		var tmp_dir = MakeTmpDir("arc_");
		plan.TempPaths.Add(tmp_dir);

		plan.Assessment.TriggerReason = $"归档跨格式解包并重打包 ({src_ext} -> {dst_ext})";
		plan.Assessment.AddLoss("归档元数据变更", "解包重打包不会保留原压缩包的加密密码、注释、UNIX 权限位或大小写重名条目", Fidelity.PotentiallyLossy);

		string[] ext_args = ["x", $"-o:{tmp_dir}", "-aoa", src];
		string[] pack_args = ["c", "-y", dst, Path.Combine(tmp_dir, "*")];
		plan.Steps.Add(new("Step 1/2: Bandizip 解包至 D 盘临时目录", "bz", FormatCmd(bz, ext_args), () => RunProcess(bz, ext_args)));
		plan.Steps.Add(new($"Step 2/2: Bandizip 重打包为 .{dst_ext}", "bz", FormatCmd(bz, pack_args), () => RunProcess(bz, pack_args)));
		return plan;
	}

	// -----------------------------------------------------------------------
	// 6. 3D MODELS (Blender headless, safe argv passing + --python-exit-code 1)
	// -----------------------------------------------------------------------
	private static ConversionPlan Plan3D(string src, string dst, string src_ext, string dst_ext) {
		var blender = RequireBackend("blender");
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };
		var tmp_dir = MakeTmpDir("b3d_");
		plan.TempPaths.Add(tmp_dir);
		var script = Path.Combine(tmp_dir, "convert_3d.py");

		const string py = """
import sys, bpy
argv = sys.argv[sys.argv.index("--") + 1:]
src, dst, src_ext, dst_ext = argv[0], argv[1], argv[2], argv[3]
bpy.ops.wm.read_factory_settings(use_empty=True)
if src_ext == 'blend': bpy.ops.wm.open_mainfile(filepath=src)
elif src_ext == 'fbx': bpy.ops.import_scene.fbx(filepath=src)
elif src_ext == 'obj': bpy.ops.wm.obj_import(filepath=src)
elif src_ext in ('glb', 'gltf'): bpy.ops.import_scene.gltf(filepath=src)
elif src_ext == 'stl': bpy.ops.wm.stl_import(filepath=src)
elif src_ext == 'ply': bpy.ops.wm.ply_import(filepath=src)
elif src_ext in ('usd', 'usdz'): bpy.ops.wm.usd_import(filepath=src)
else: raise RuntimeError(f"Unsupported 3D input: {src_ext}")

if dst_ext == 'blend': bpy.ops.wm.save_as_mainfile(filepath=dst)
elif dst_ext == 'fbx': bpy.ops.export_scene.fbx(filepath=dst)
elif dst_ext == 'obj': bpy.ops.wm.obj_export(filepath=dst)
elif dst_ext == 'glb': bpy.ops.export_scene.gltf(filepath=dst, export_format='GLB')
elif dst_ext == 'gltf': bpy.ops.export_scene.gltf(filepath=dst, export_format='GLTF_SEPARATE')
elif dst_ext == 'stl': bpy.ops.wm.stl_export(filepath=dst)
elif dst_ext == 'ply': bpy.ops.wm.ply_export(filepath=dst)
elif dst_ext in ('usd', 'usdz'): bpy.ops.wm.usd_export(filepath=dst)
else: raise RuntimeError(f"Unsupported 3D output: {dst_ext}")
""";

		string[] args = ["--background", "--python-exit-code", "1", "--python", script, "--", src, dst, src_ext, dst_ext];
		plan.Assessment.TriggerReason = $"3D 资产跨格式转换 ({src_ext} -> {dst_ext})";
		plan.Assessment.AddLoss("材质/骨骼/节点差异", $"跨 3D 格式转换为 .{dst_ext} 可能导致部分着色器节点或动画无法完全映射", Fidelity.PotentiallyLossy);
		plan.Steps.Add(new($"Blender 无头 3D 转换 ({src_ext} -> {dst_ext})", "blender", FormatCmd(blender, args), () => {
			File.WriteAllText(script, py);
			RunProcess(blender, args);
		}));
		return plan;
	}

	// -----------------------------------------------------------------------
	// 7. EBOOKS (Calibre)
	// -----------------------------------------------------------------------
	private static ConversionPlan PlanEbook(string src, string dst, string src_ext, string dst_ext) {
		var ebook = RequireBackend("ebook-convert");
		var plan = new ConversionPlan { Src = src, Dst = dst, SrcExt = src_ext, DstExt = dst_ext };
		string[] args = [src, dst];
		plan.Assessment.TriggerReason = $"电子书格式重排 ({src_ext} -> {dst_ext})";
		plan.Assessment.AddLoss("版式重排", $"电子书跨格式转为 .{dst_ext} 可能导致目录层级或 CSS 样式重排", Fidelity.PotentiallyLossy);
		plan.Steps.Add(new($"Calibre 电子书转换 ({src_ext} -> {dst_ext})", "ebook-convert", FormatCmd(ebook, args), () => RunProcess(ebook, args)));
		return plan;
	}
}
