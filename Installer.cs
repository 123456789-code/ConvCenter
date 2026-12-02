using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ConvCenter;

public static class Installer {
	private record PortableSpec(string Name, string Tier, string TargetDir, Func<HttpClient, Task<(string Url, string FileName)>> Resolve);

	private static readonly Dictionary<string, PortableSpec> Specs = new(StringComparer.OrdinalIgnoreCase) {
		["pandoc"] = new("pandoc", "tier1", Path.Combine(Config.BackendsDir, "pandoc"),
			c => GhLatest(c, "jgm/pandoc", n => n.EndsWith("windows-x86_64.zip"))),
		["typst"] = new("typst", "tier1", Path.Combine(Config.BackendsDir, "typst"),
			c => GhLatest(c, "typst/typst", n => n.Contains("x86_64-pc-windows-msvc.zip"))),
		["qpdf"] = new("qpdf", "tier1", Path.Combine(Config.BackendsDir, "qpdf"),
			c => GhLatest(c, "qpdf/qpdf", n => n.EndsWith(".zip") && (n.Contains("msvc64") || n.Contains("mingw64")))),
		["magick"] = new("magick", "tier1", Path.Combine(Config.BackendsDir, "imagemagick"),
			c => GhLatest(c, "ImageMagick/ImageMagick", n => (n.EndsWith(".7z") || n.EndsWith(".zip")) && n.Contains("portable-Q16-HDRI-x64"))),
		["mkvmerge"] = new("mkvmerge", "tier1", Path.Combine(Config.BackendsDir, "mkvtoolnix"), ResolveMkvToolNix),
		["duckdb"] = new("duckdb", "tier2", Path.Combine(Config.BackendsDir, "duckdb"),
			c => GhLatest(c, "duckdb/duckdb", n => n is "duckdb-cli-windows-amd64.zip" or "duckdb_cli-windows-amd64.zip")),
		["resvg"] = new("resvg", "tier2", Path.Combine(Config.BackendsDir, "resvg"),
			c => GhLatest(c, "linebender/resvg", n => n == "resvg-win-x86_64.zip")),
		["vips"] = new("vips", "tier2", Path.Combine(Config.BackendsDir, "libvips"),
			c => GhLatest(c, "libvips/build-win64-mxe", n => n.EndsWith(".zip") && (n.Contains("vips-dev-x64-all-") || n.Contains("vips-dev-w64-all-")))),
		["exiftool"] = new("exiftool", "tier2", Path.Combine(Config.BackendsDir, "exiftool"), ResolveExifTool),
	};

	public static bool IsInstallable(string name) {
		return Specs.ContainsKey(name);
	}

	private static async Task<(string Url, string FileName)> GhLatest(HttpClient c, string repo, Func<string, bool> match) {
		var json = await c.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest");
		using var doc = JsonDocument.Parse(json);
		foreach (var asset in doc.RootElement.GetProperty("assets").EnumerateArray()) {
			var name = asset.GetProperty("name").GetString() ?? "";
			if (match(name))
				return (asset.GetProperty("browser_download_url").GetString()!, name);
		}
		throw new InvalidOperationException($"未在 {repo} 最新 Release 中找到匹配的 Windows Portable 资产");
	}

	private static async Task<(string Url, string FileName)> ResolveExifTool(HttpClient c) {
		var html = await c.GetStringAsync("https://exiftool.org/");
		var m = Regex.Matches(html, @"exiftool-[0-9.]+_64\.zip").Select(x => x.Value).Distinct().OrderBy(x => x).LastOrDefault()
			?? throw new InvalidOperationException("无法解析 ExifTool 便携包版本");
		return ($"https://downloads.sourceforge.net/project/exiftool/{m}", m);
	}

	private static async Task<(string Url, string FileName)> ResolveMkvToolNix(HttpClient c) {
		var html = await c.GetStringAsync("https://mkvtoolnix.download/windows/releases/");
		var versions = Regex.Matches(html, @"\b(\d+\.\d+(?:\.\d+)?)/")
			.Select(m => m.Groups[1].Value).Distinct()
			.OrderBy(v => v, Comparer<string>.Create((a, b) => {
				var pa = a.Split('.').Select(int.Parse).ToArray();
				var pb = b.Split('.').Select(int.Parse).ToArray();
				for (int i = 0; i < Math.Max(pa.Length, pb.Length); i++) {
					int va = i < pa.Length ? pa[i] : 0;
					int vb = i < pb.Length ? pb[i] : 0;
					if (va != vb)
						return va.CompareTo(vb);
				}
				return 0;
			})).ToList();
		var latest = versions.LastOrDefault() ?? throw new InvalidOperationException("无法解析 MKVToolNix 最新版本");
		var fname = $"mkvtoolnix-64-bit-{latest}.7z";
		return ($"https://mkvtoolnix.download/windows/releases/{latest}/{fname}", fname);
	}

	public static async Task<bool> InstallTargetsAsync(string target, bool force) {
		var t = target.Trim().ToLowerInvariant();
		var names = t switch {
			"tier1" => Specs.Values.Where(v => v.Tier == "tier1").Select(v => v.Name).ToList(),
			"tier2" => Specs.Values.Where(v => v.Tier == "tier2").Select(v => v.Name).ToList(),
			"all" => Specs.Keys.ToList(),
			_ => [t]
		};

		using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(3) };
		client.DefaultRequestHeaders.UserAgent.ParseAdd("ConvCenter/0.2");

		int ok = 0;
		foreach (var name in names) {
			if (!Specs.TryGetValue(name, out var spec)) {
				Console.WriteLine($"'{name}' 暂无自动便携包配置，请手动将官方 Portable 包解压至 {Config.BackendsDir}");
				continue;
			}
			var existing = Backends.Discover(name);
			if (existing?.Path is not null && !force) {
				Console.ForegroundColor = ConsoleColor.Green;
				Console.WriteLine($"✓ {name} 已就绪: {existing.Path}");
				Console.ResetColor();
				ok++;
				continue;
			}

			var stage_dir = Path.Combine(Config.TmpDir, $"install_{name}_{Guid.NewGuid():N}");
			var backup_dir = spec.TargetDir + $".bak_{Guid.NewGuid():N}"[..16];
			try {
				Directory.CreateDirectory(stage_dir);
				Console.ForegroundColor = ConsoleColor.Cyan;
				Console.WriteLine($"→ 正在解析 {name} 官方 Portable 下载地址（仅落盘至 D 盘）...");
				Console.ResetColor();
				var (url, fname) = await spec.Resolve(client);
				var archive_path = Path.Combine(stage_dir, fname);
				var extract_dir = Path.Combine(stage_dir, "extracted");
				Directory.CreateDirectory(extract_dir);

				Console.WriteLine($"  下载 {fname} ...");
				await using (var s = await client.GetStreamAsync(url))
				await using (var fs = File.Create(archive_path))
					await s.CopyToAsync(fs);

				Console.WriteLine($"  在暂存目录校验并解压 ...");
				if (archive_path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
					ZipFile.ExtractToDirectory(archive_path, extract_dir, true);
				else {
					var bz = Backends.Discover("bz")?.Path ?? throw new InvalidOperationException("需要 Bandizip (bz.exe) 解压 .7z");
					Planner.RunProcess(bz, ["x", $"-o:{extract_dir}", "-aoa", archive_path]);
				}

				foreach (var kexe in Directory.EnumerateFiles(extract_dir, "exiftool(-k).exe", SearchOption.AllDirectories))
					File.Move(kexe, Path.Combine(Path.GetDirectoryName(kexe)!, "exiftool.exe"), true);

				// Validate expected executable exists inside staging BEFORE touching live dir
				var backend_spec = Backends.Specs.First(b => b.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
				var staged_exe = Directory.EnumerateFiles(extract_dir, "*", SearchOption.AllDirectories)
					.FirstOrDefault(f => backend_spec.ExeNames.Any(e => Path.GetFileName(f).Equals(e, StringComparison.OrdinalIgnoreCase)))
					?? throw new InvalidOperationException("解压包中未找到预期可执行文件，已保留原安装不受影响");

				// Atomic-style swap with rollback
				Directory.CreateDirectory(Config.BackendsDir);
				bool backed_up = false;
				if (Directory.Exists(spec.TargetDir)) {
					Directory.Move(spec.TargetDir, backup_dir);
					backed_up = true;
				}
				try {
					Directory.Move(extract_dir, spec.TargetDir);
					if (backed_up)
						Directory.Delete(backup_dir, true);
				}
				catch {
					if (backed_up && !Directory.Exists(spec.TargetDir) && Directory.Exists(backup_dir))
						Directory.Move(backup_dir, spec.TargetDir);
					throw;
				}

				var verified = Backends.Discover(name, with_version: true);
				Console.ForegroundColor = ConsoleColor.Green;
				Console.WriteLine($"✓ {name} 安装完成: {verified?.Path} ({verified?.Version})");
				Console.ResetColor();
				ok++;
			}
			catch (Exception ex) {
				Console.ForegroundColor = ConsoleColor.Red;
				Console.WriteLine($"✗ 安装 {name} 失败: {ex.Message}");
				Console.ResetColor();
			}
			finally {
				try { if (Directory.Exists(stage_dir)) Directory.Delete(stage_dir, true); }
				catch { }
			}
		}
		Console.WriteLine($"\n便携安装汇总：成功 {ok}/{names.Count}（全部位于 {Config.BackendsDir}，零 C 盘写入）");
		return ok == names.Count;
	}
}
