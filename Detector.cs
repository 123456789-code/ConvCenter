using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace ConvCenter;

public class StreamInfo {
	public int Index { get; set; }
	public string CodecType { get; set; } = "";
	public string CodecName { get; set; } = "";
	public string PixFmt { get; set; } = "";
	public int Width { get; set; }
	public int Height { get; set; }
	public double Fps { get; set; }
	public int BitDepth { get; set; } = 8;
	public string ColorTransfer { get; set; } = "";
	public string ColorPrimaries { get; set; } = "";
	public int Channels { get; set; }
	public int SampleRate { get; set; }
	public long BitRate { get; set; }
	public string Language { get; set; } = "";

	public bool IsHdr =>
		ColorTransfer.Equals("smpte2084", StringComparison.OrdinalIgnoreCase) ||
		ColorTransfer.Equals("arib-std-b67", StringComparison.OrdinalIgnoreCase) ||
		ColorPrimaries.Equals("bt2020", StringComparison.OrdinalIgnoreCase);
}

public class MediaInfo {
	public required string FilePath { get; init; }
	public string FormatName { get; set; } = "";
	public double Duration { get; set; }
	public long SizeBytes { get; set; }
	public long BitRate { get; set; }
	public List<StreamInfo> VideoStreams { get; } = new();
	public List<StreamInfo> AudioStreams { get; } = new();
	public List<StreamInfo> SubtitleStreams { get; } = new();
	public int OtherStreamsCount { get; set; }
}

public class ImageInfo {
	public required string FilePath { get; init; }
	public string Format { get; set; } = "";
	public int Width { get; set; }
	public int Height { get; set; }
	public int BitDepth { get; set; } = 8;
	public bool HasAlpha { get; set; }
	public int Frames { get; set; } = 1;
}

public static class Detector {
	/// <summary>Deadlock-free bounded process execution draining stdout and stderr concurrently.</summary>
	public static (int ExitCode, string Stdout, string Stderr) RunBoundedCapture(
		string exe, IEnumerable<string> args, int timeout_ms = 15000) {
		var psi = new ProcessStartInfo(exe) {
			RedirectStandardOutput = true,
			RedirectStandardError = true,
			UseShellExecute = false,
			CreateNoWindow = true,
			StandardOutputEncoding = Encoding.UTF8,
			StandardErrorEncoding = Encoding.UTF8
		};
		Config.ApplyDDriveTempEnv(psi);
		foreach (var a in args)
			psi.ArgumentList.Add(a);

		using var p = Process.Start(psi);
		if (p is null)
			return (-1, "", "failed to start process");

		var out_task = p.StandardOutput.ReadToEndAsync();
		var err_task = p.StandardError.ReadToEndAsync();

		if (!p.WaitForExit(timeout_ms)) {
			try { p.Kill(entireProcessTree: true); }
			catch { }
			return (-1, "", "timeout");
		}

		Task.WaitAll([out_task, err_task], 2000);
		return (p.ExitCode, out_task.IsCompletedSuccessfully ? out_task.Result : "", err_task.IsCompletedSuccessfully ? err_task.Result : "");
	}

	private static double ParseFps(string? s) {
		if (string.IsNullOrWhiteSpace(s) || s == "0/0")
			return 0;
		var parts = s.Split('/');
		if (parts.Length == 2 &&
			double.TryParse(parts[0], CultureInfo.InvariantCulture, out var num) &&
			double.TryParse(parts[1], CultureInfo.InvariantCulture, out var den) &&
			den > 0)
			return num / den;
		return double.TryParse(s, CultureInfo.InvariantCulture, out var v) ? v : 0;
	}

	private static int InferBitDepth(string codec_type, string pix_fmt, string? raw_bits, int bits_per_sample) {
		if (int.TryParse(raw_bits, out var b) && b > 0)
			return b;
		if (codec_type == "audio" && bits_per_sample > 0)
			return bits_per_sample;
		var low = pix_fmt.ToLowerInvariant();
		if (low.Contains("16"))
			return 16;
		if (low.Contains("12"))
			return 12;
		if (low.Contains("10") || low.Contains("p010"))
			return 10;
		return 8;
	}

	public static MediaInfo? ProbeMedia(string path) {
		var ffprobe = Backends.Discover("ffprobe");
		if (ffprobe?.Path is null)
			return null;

		try {
			var (code, json, _) = RunBoundedCapture(
				ffprobe.Path,
				["-v", "quiet", "-print_format", "json", "-show_format", "-show_streams", path],
				15000);
			if (code != 0 || string.IsNullOrWhiteSpace(json))
				return null;

			using var doc = JsonDocument.Parse(json);
			var root = doc.RootElement;
			var info = new MediaInfo { FilePath = path };

			if (root.TryGetProperty("format", out var fmt)) {
				info.FormatName = fmt.TryGetProperty("format_name", out var fn) ? fn.GetString() ?? "" : "";
				if (fmt.TryGetProperty("duration", out var dur) && double.TryParse(dur.GetString(), CultureInfo.InvariantCulture, out var d))
					info.Duration = d;
				if (fmt.TryGetProperty("size", out var sz) && long.TryParse(sz.GetString(), out var s))
					info.SizeBytes = s;
				if (fmt.TryGetProperty("bit_rate", out var br) && long.TryParse(br.GetString(), out var b))
					info.BitRate = b;
			}
			if (info.SizeBytes == 0 && File.Exists(path))
				info.SizeBytes = new FileInfo(path).Length;

			if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array) {
				foreach (var s in streams.EnumerateArray()) {
					var ctype = s.TryGetProperty("codec_type", out var ct) ? ct.GetString() ?? "" : "";
					var pix = s.TryGetProperty("pix_fmt", out var pf) ? pf.GetString() ?? "" : "";
					var raw_bits = s.TryGetProperty("bits_per_raw_sample", out var bp) ? bp.GetString() : null;
					int bps = s.TryGetProperty("bits_per_sample", out var bs) && bs.ValueKind == JsonValueKind.Number ? bs.GetInt32() : 0;

					var st = new StreamInfo {
						Index = s.TryGetProperty("index", out var ix) ? ix.GetInt32() : 0,
						CodecType = ctype,
						CodecName = (s.TryGetProperty("codec_name", out var cn) ? cn.GetString() ?? "" : "").ToLowerInvariant(),
						PixFmt = pix,
						Width = s.TryGetProperty("width", out var w) ? w.GetInt32() : 0,
						Height = s.TryGetProperty("height", out var h) ? h.GetInt32() : 0,
						Fps = ParseFps(s.TryGetProperty("avg_frame_rate", out var afr) ? afr.GetString() : null),
						BitDepth = InferBitDepth(ctype, pix, raw_bits, bps),
						ColorTransfer = s.TryGetProperty("color_transfer", out var ctr) ? ctr.GetString() ?? "" : "",
						ColorPrimaries = s.TryGetProperty("color_primaries", out var cp) ? cp.GetString() ?? "" : "",
						Channels = s.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 0,
						SampleRate = s.TryGetProperty("sample_rate", out var sr) && int.TryParse(sr.GetString(), out var srv) ? srv : 0,
						BitRate = s.TryGetProperty("bit_rate", out var sbr) && long.TryParse(sbr.GetString(), out var brv) ? brv : 0,
					};
					if (s.TryGetProperty("tags", out var tags) && tags.TryGetProperty("language", out var lang))
						st.Language = lang.GetString() ?? "";

					bool is_attached_pic = s.TryGetProperty("disposition", out var disp) &&
										 disp.TryGetProperty("attached_pic", out var ap) &&
										 ap.GetInt32() == 1;

					if (ctype == "video" && !is_attached_pic)
						info.VideoStreams.Add(st);
					else if (ctype == "audio")
						info.AudioStreams.Add(st);
					else if (ctype == "subtitle")
						info.SubtitleStreams.Add(st);
					else
						info.OtherStreamsCount++;
				}
			}

			return info;
		}
		catch {
			return null;
		}
	}

	public static ImageInfo? ProbeImage(string path) {
		var magick = Backends.Discover("magick");
		if (magick?.Path is null)
			return null;
		try {
			// %A returns True/False/Blend/Undefined for alpha channel (avoids 'gray' containing 'a' false positive!)
			var (code, out_str, _) = RunBoundedCapture(
				magick.Path,
				["identify", "-format", @"%m|%w|%h|%z|%A\n", path],
				10000);
			if (code != 0 || string.IsNullOrWhiteSpace(out_str))
				return null;

			var lines = out_str.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
			var first = lines[0].Split('|');
			if (first.Length < 5)
				return null;

			bool any_alpha = lines.Any(line => {
				var parts = line.Split('|');
				return parts.Length >= 5 && (parts[4].Equals("True", StringComparison.OrdinalIgnoreCase) || parts[4].Equals("Blend", StringComparison.OrdinalIgnoreCase));
			});

			return new ImageInfo {
				FilePath = path,
				Format = first[0],
				Width = int.TryParse(first[1], out var w) ? w : 0,
				Height = int.TryParse(first[2], out var h) ? h : 0,
				BitDepth = int.TryParse(first[3], out var z) ? z : 8,
				HasAlpha = any_alpha,
				Frames = lines.Length
			};
		}
		catch {
			return null;
		}
	}
}
