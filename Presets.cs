using System.Globalization;
using System.Text.RegularExpressions;

namespace ConvCenter;

public record Preset(
	string Name,
	string TargetExt,
	string Domain,
	string Description,
	Fidelity Fidelity,
	string LossSummary,
	string[]? FfmpegArgs = null,
	double? MaxSizeMb = null,
	int? ImageQuality = null,
	bool? ImageLossless = null);

public record SizeTargetPlan(
	int VideoBitrateKbps,
	int AudioBitrateKbps,
	int? ScaleHeight,
	int? TargetFps,
	bool SevereDegradation);

public static class Presets {
	public static readonly Dictionary<string, Preset> All = new(StringComparer.OrdinalIgnoreCase) {
		["wechat"] = new("wechat", "mp4", "视频", "微信发送优化：<=1080p H.264 + AAC，目标体积 <= 24MB", Fidelity.Lossy,
			"视频将按 <=24MB 目标进行 H.264 2-pass 重编码，音频重编码为 AAC", MaxSizeMb: 24.0),
		["discord"] = new("discord", "mp4", "视频", "Discord/社交极速分享：目标体积 <= 9.5MB", Fidelity.Lossy,
			"视频将按 <=9.5MB 目标进行 H.264 2-pass 压缩重编码", MaxSizeMb: 9.5),
		["bilibili"] = new("bilibili", "mp4", "视频", "B 站高画质投稿：libx264 CRF 17 + AAC 320k + faststart", Fidelity.Lossy,
			"视频将重编码为 H.264 (CRF 17 高码率)，音频重编码为 AAC 320k",
			FfmpegArgs: ["-c:v", "libx264", "-preset", "slow", "-crf", "17", "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "320k", "-movflags", "+faststart"]),
		["fast-qsv"] = new("fast-qsv", "mp4", "视频", "Intel QSV 硬件极速转码 (适配本机 Intel UHD，跳过无 NVENC 的 MX250)", Fidelity.Lossy,
			"使用 Intel QSV 硬件编码器重编码为 H.264 (global_quality 22)",
			FfmpegArgs: ["-c:v", "h264_qsv", "-preset", "medium", "-global_quality", "22", "-c:a", "aac", "-b:a", "192k", "-movflags", "+faststart"]),
		["edit-prores"] = new("edit-prores", "mov", "视频", "Premiere 剪辑代理：Apple ProRes 422 LT + PCM 无损音频", Fidelity.Lossy,
			"视频将重编码为近无损剪辑编码 ProRes 422 LT（体积会显著增大），音频转为 PCM",
			FfmpegArgs: ["-c:v", "prores_ks", "-profile:v", "1", "-vendor", "apl0", "-pix_fmt", "yuv422p10le", "-c:a", "pcm_s16le"]),
		["tiny-av1"] = new("tiny-av1", "mkv", "视频", "SVT-AV1 极致压缩归档（省 40%-60% 空间）+ Opus 音频", Fidelity.Lossy,
			"视频将重编码为 SVT-AV1 (CRF 30)，音频重编码为 Opus 128k",
			FfmpegArgs: ["-c:v", "libsvtav1", "-preset", "6", "-crf", "30", "-pix_fmt", "yuv420p10le", "-c:a", "libopus", "-b:a", "128k"]),
		["gif-hq"] = new("gif-hq", "gif", "视频/动图", "高画质定制 256 色调色板 GIF (15fps, 宽 <= 720px)", Fidelity.Lossy,
			"视频将降帧至 15fps、缩放到 <=720px 宽，并量化为 256 色 GIF（丢弃音轨）"),
		["podcast"] = new("podcast", "mp3", "音频", "播客/语音标准化：EBU R128 响度均衡 (-16 LUFS) + MP3 128k", Fidelity.Lossy,
			"音频将进行响度标准化并重编码为有损 MP3 128k",
			FfmpegArgs: ["-vn", "-af", "loudnorm=I=-16:TP=-1.5:LRA=11", "-c:a", "libmp3lame", "-b:a", "128k"]),
		["flac-arch"] = new("flac-arch", "flac", "音频", "提取或转换为无损 FLAC 归档（压缩等级 8）", Fidelity.Lossless,
			"",
			FfmpegArgs: ["-vn", "-c:a", "flac", "-compression_level", "8"]),
		["web-img"] = new("web-img", "webp", "图像", "网页轻量 WebP (质量 82，显著减小体积)", Fidelity.Lossy,
			"图像将按有损 WebP (quality=82) 压缩", ImageQuality: 82, ImageLossless: false),
		["webp-lossless"] = new("webp-lossless", "webp", "图像", "严格无损 WebP（比 PNG 更小且零画质损失）", Fidelity.Lossless,
			"", ImageQuality: 100, ImageLossless: true),
		["ico"] = new("ico", "ico", "图像", "Windows 多尺寸图标 (16/32/48/64/128/256px)", Fidelity.PotentiallyLossy,
			"图像将缩放并打包为多分辨率 Windows ICO 图标"),
	};

	public static double ParseSizeMb(string size_str) {
		var m = Regex.Match(size_str.Trim().ToLowerInvariant(), @"^([0-9]+(?:\.[0-9]+)?)\s*(kb|k|mb|m|gb|g|b)?$");
		if (!m.Success)
			throw new ArgumentException($"无法解析目标体积: {size_str}（示例：5mb, 10m, 500kb）");
		var val = double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
		var unit = m.Groups[2].Value;
		return unit switch {
			"b" => val / (1024.0 * 1024.0),
			"k" or "kb" => val / 1024.0,
			"g" or "gb" => val * 1024.0,
			_ => val
		};
	}

	public static SizeTargetPlan CalculateSizeTarget(double duration_sec, double target_mb, int src_height, double src_fps, bool has_audio) {
		var dur = Math.Max(duration_sec, 1.0);
		var total_kbps = (int)((target_mb * 8192.0 * 0.95) / dur);
		int audio_kbps = 0;
		if (has_audio) {
			audio_kbps = total_kbps < 250 ? 48 : total_kbps < 600 ? 64 : total_kbps < 1500 ? 96 : 128;
		}
		var video_kbps = Math.Max(total_kbps - audio_kbps, 80);

		int? scale_h = video_kbps < 350 && src_height > 480 ? 480
			: video_kbps < 900 && src_height > 720 ? 720
			: video_kbps < 2500 && src_height > 1080 ? 1080
			: null;

		int? target_fps = video_kbps < 400 && src_fps > 24 ? 24
			: video_kbps < 1200 && src_fps > 30 ? 30
			: null;

		return new SizeTargetPlan(video_kbps, audio_kbps, scale_h, target_fps, video_kbps < 180);
	}
}
