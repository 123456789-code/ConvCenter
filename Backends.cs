using System.Diagnostics;

namespace ConvCenter;

public record BackendSpec(
	string Name,
	string Tier,
	string Domain,
	string[] ExeNames,
	string[] SearchRoots,
	string[] VersionArgs);

public class BackendInfo {
	public required BackendSpec Spec { get; init; }
	public string? Path { get; set; }
	public string Source { get; set; } = "";
	public string Version { get; set; } = "";
}

public static class Backends {
	public static readonly BackendSpec[] Specs =
	[
		new("ffmpeg", "tier1", "视频/音频/动图", ["ffmpeg.exe"], [Path.Combine(Config.BackendsDir, "ffmpeg"), @"D:\Program Files\ffmpeg\bin"], ["-version"]),
		new("ffprobe", "tier1", "媒体流深度探测", ["ffprobe.exe"], [Path.Combine(Config.BackendsDir, "ffmpeg"), @"D:\Program Files\ffmpeg\bin"], ["-version"]),
		new("magick", "tier1", "图像全能 (200+ 格式)", ["magick.exe"], [Path.Combine(Config.BackendsDir, "imagemagick")], ["-version"]),
		new("pandoc", "tier1", "文档/标记语言互转", ["pandoc.exe"], [Path.Combine(Config.BackendsDir, "pandoc")], ["--version"]),
		new("typst", "tier1", "现代高速 PDF 排版", ["typst.exe"], [Path.Combine(Config.BackendsDir, "typst")], ["--version"]),
		new("mkvmerge", "tier1", "MKV 无损封装/抽轨/字幕", ["mkvmerge.exe"], [Path.Combine(Config.BackendsDir, "mkvtoolnix")], ["--version"]),
		new("qpdf", "tier1", "PDF 无损拆合/加密/线性化", ["qpdf.exe"], [Path.Combine(Config.BackendsDir, "qpdf")], ["--version"]),
		new("soffice", "tier1", "Office 文档批量转 PDF/ODF", ["soffice.com", "soffice.exe"], [Path.Combine(Config.BackendsDir, "libreoffice"), @"D:\Program Files\LibreOffice\program"], ["--version"]),
		new("bz", "local", "归档压缩 (Bandizip CLI)", ["bz.exe"], [@"D:\Program Files\Bandizip"], []),
		new("blender", "local", "3D 模型无头转换", ["blender.exe"], [@"D:\Program Files\Blender Foundation"], ["--version"]),
		new("duckdb", "tier2", "大数据表格/Parquet/CSV/JSON", ["duckdb.exe"], [Path.Combine(Config.BackendsDir, "duckdb")], ["--version"]),
		new("resvg", "tier2", "SVG 精准高速光栅化", ["resvg.exe"], [Path.Combine(Config.BackendsDir, "resvg")], ["--version"]),
		new("vips", "tier2", "超大图极速处理 (libvips)", ["vips.exe"], [Path.Combine(Config.BackendsDir, "libvips")], ["--version"]),
		new("exiftool", "tier2", "媒体元数据读写与清除", ["exiftool.exe"], [Path.Combine(Config.BackendsDir, "exiftool")], ["-ver"]),
		new("ebook-convert", "tier2", "电子书全格式互转 (Calibre)", ["ebook-convert.exe"], [Path.Combine(Config.BackendsDir, "calibre"), @"D:\Program Files\Calibre2"], ["--version"]),
	];

	private static string? FindExeInDir(string root, string[] exe_names) {
		if (!Directory.Exists(root))
			return null;
		try {
			foreach (var exe in exe_names) {
				var direct = Path.Combine(root, exe);
				if (File.Exists(direct))
					return direct;
			}
			foreach (var file in Directory.EnumerateFiles(root, "*.exe", SearchOption.AllDirectories)) {
				var fn = Path.GetFileName(file);
				if (exe_names.Any(e => fn.Equals(e, StringComparison.OrdinalIgnoreCase)))
					return file;
			}
			if (exe_names.Any(e => e.EndsWith(".com", StringComparison.OrdinalIgnoreCase))) {
				foreach (var file in Directory.EnumerateFiles(root, "*.com", SearchOption.AllDirectories)) {
					var fn = Path.GetFileName(file);
					if (exe_names.Any(e => fn.Equals(e, StringComparison.OrdinalIgnoreCase)))
						return file;
				}
			}
		}
		catch { }
		return null;
	}

	private static string? FindInPath(string[] exe_names) {
		var path_env = Environment.GetEnvironmentVariable("PATH") ?? "";
		foreach (var dir in path_env.Split(';', StringSplitOptions.RemoveEmptyEntries)) {
			var d = dir.Trim();
			foreach (var exe in exe_names) {
				var full = Path.Combine(d, exe);
				if (File.Exists(full))
					return full;
			}
		}
		return null;
	}

	private static string ProbeVersion(string exe_path, string[] args) {
		if (args.Length == 0)
			return "installed";
		var (code, stdout, stderr) = Detector.RunBoundedCapture(exe_path, args, 4000);
		if (code != 0 && string.IsNullOrWhiteSpace(stdout))
			return "installed";
		var text = string.IsNullOrWhiteSpace(stdout) ? stderr : stdout;
		var first = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.Trim() ?? "installed";
		return first.Length > 68 ? first[..68] + "..." : first;
	}

	public static BackendInfo? Discover(string name, bool with_version = false) {
		var spec = Specs.FirstOrDefault(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
		if (spec is null)
			return null;
		var info = new BackendInfo { Spec = spec };

		foreach (var root in spec.SearchRoots) {
			var found = FindExeInDir(root, spec.ExeNames);
			if (found is not null) {
				info.Path = found;
				info.Source = found.StartsWith(Config.BackendsDir, StringComparison.OrdinalIgnoreCase) ? "ConvTools" : "Local D:";
				break;
			}
		}

		if (info.Path is null) {
			var found = FindInPath(spec.ExeNames);
			if (found is not null) {
				info.Path = found;
				info.Source = "PATH";
			}
		}

		if (info.Path is not null && with_version)
			info.Version = ProbeVersion(info.Path, spec.VersionArgs);

		return info;
	}

	public static List<BackendInfo> DiscoverAll(bool with_version = true) {
		return Specs.Select(s => Discover(s.Name, with_version)!).ToList();
	}

	public static (string Gpus, string RecH264, string RecHevc) DetectGpu() {
		string gpus = "unknown";
		string h264 = "libx264 (CPU)";
		string hevc = "libx265 (CPU)";
		try {
			var psi = new ProcessStartInfo("powershell") {
				RedirectStandardOutput = true,
				UseShellExecute = false,
				CreateNoWindow = true
			};
			psi.ArgumentList.Add("-NoProfile");
			psi.ArgumentList.Add("-Command");
			psi.ArgumentList.Add("(Get-CimInstance Win32_VideoController | Select-Object -ExpandProperty Name) -join ' + '");
			using var p = Process.Start(psi);
			if (p is not null) {
				var out_str = p.StandardOutput.ReadToEnd().Trim();
				p.WaitForExit(4000);
				if (!string.IsNullOrWhiteSpace(out_str)) {
					gpus = out_str;
					var low = out_str.ToLowerInvariant();
					if (low.Contains("intel")) {
						h264 = "h264_qsv (Intel Quick Sync)";
						hevc = "hevc_qsv (Intel Quick Sync)";
					}
					if (low.Contains("nvidia") && !new[] { "mx150", "mx250", "mx330", "mx350", "gt 1030" }.Any(low.Contains)) {
						h264 = "h264_nvenc (NVIDIA NVENC)";
						hevc = "hevc_nvenc (NVIDIA NVENC)";
					}
				}
			}
		}
		catch { }
		return (gpus, h264, hevc);
	}
}
