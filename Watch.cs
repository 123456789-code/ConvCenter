namespace ConvCenter;

public static class Watch {
	private static bool IsFileStable(string path) {
		try {
			var fi1 = new FileInfo(path);
			var s1 = fi1.Length;
			var t1 = fi1.LastWriteTimeUtc;
			Thread.Sleep(600);
			var fi2 = new FileInfo(path);
			if (s1 != fi2.Length || t1 != fi2.LastWriteTimeUtc || fi2.Length <= 0)
				return false;
			// Ensure no active exclusive writer holds the file
			using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
			return true;
		}
		catch { return false; }
	}

	public static void Run(
		string watch_dir,
		string? to_ext,
		string? preset_name,
		string? max_size_str,
		string? out_dir,
		bool allow_lossy,
		bool overwrite,
		bool once) {
		if (!Directory.Exists(watch_dir))
			throw new DirectoryNotFoundException($"监控目录不存在: {watch_dir}");
		if (preset_name is not null && !Presets.All.ContainsKey(preset_name))
			throw new ArgumentException($"未知预设: {preset_name}");

		var target_ext = to_ext
			?? (preset_name is not null ? Presets.All[preset_name].TargetExt : null)
			?? (max_size_str is not null ? "mp4" : null)
			?? throw new ArgumentException("watch 模式需要指定 --to <格式>、--preset <预设> 或 --max-size <体积>");

		double? max_size_mb = max_size_str is not null ? Presets.ParseSizeMb(max_size_str) : null;
		var output_root = out_dir ?? Path.Combine(watch_dir, "_converted");
		if (Path.GetFullPath(watch_dir).TrimEnd('\\').Equals(Path.GetFullPath(output_root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
			throw new ArgumentException("输出目录不能与监控目录相同，否则会引发无限循环转换");

		Directory.CreateDirectory(output_root);

		Console.ForegroundColor = ConsoleColor.Cyan;
		Console.WriteLine($"[Watch Folder] 监控: {watch_dir}  ->  输出: {output_root} (.{target_ext})");
		Console.WriteLine(allow_lossy
			? "  有损策略: 已显式允许 (--allow-lossy)"
			: "  有损策略: Lossy Guard 严格拦截（遇到有损将暂停并等待确认）");
		Console.ResetColor();

		var completed_or_declined = new HashSet<string>();

		void ScanOnce() {
			List<string> files;
			try { files = Directory.EnumerateFiles(watch_dir).OrderBy(x => x).ToList(); }
			catch (Exception ex) { Console.WriteLine($"扫描目录异常: {ex.Message}"); return; }

			foreach (var f in files) {
				string name = Path.GetFileName(f);
				if (name.StartsWith('.') || name.EndsWith(".part") || name.EndsWith(".tmp"))
					continue;

				string sig;
				try {
					var fi = new FileInfo(f);
					sig = $"{name}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
				}
				catch { continue; }

				if (completed_or_declined.Contains(sig))
					continue;

				var src_ext = Config.NormalizePathExt(name);
				if (src_ext.Equals(target_ext, StringComparison.OrdinalIgnoreCase) && preset_name is null && max_size_mb is null) {
					completed_or_declined.Add(sig);
					continue;
				}
				if (!IsFileStable(f))
					continue;

				var suffix = preset_name is not null ? $"_{preset_name}" : (max_size_mb is not null ? "_compressed" : "");
				var dst = Path.Combine(output_root, $"{Path.GetFileNameWithoutExtension(f)}{suffix}.{target_ext}");
				if (File.Exists(dst) && !overwrite) {
					var renamed = ConsolePrompt.NextAvailablePath(dst);
					Console.ForegroundColor = ConsoleColor.Yellow;
					Console.WriteLine($"⚠ 目标文件已存在: {dst}");
					Console.ResetColor();
					int ow_choice = ConsolePrompt.Select(
						"目标文件已存在，请选择处理方式（↑/↓ 切换，Enter 确认，Esc 跳过）:",
						[
							"跳过该文件（默认，不覆盖）",
							"覆盖已存在的目标文件",
							$"自动重命名保存为 {Path.GetFileName(renamed)}"
						],
						default_index: 0);
					if (ow_choice == 0) {
						Console.WriteLine($"已跳过: {name}");
						completed_or_declined.Add(sig);
						continue;
					}
					if (ow_choice == 2)
						dst = renamed;
				}

				ConversionPlan plan;
				try { plan = Planner.BuildPlan(f, dst, preset_name, max_size_mb); }
				catch (Exception ex) {
					Console.WriteLine($"跳过 {name}: {ex.Message}");
					completed_or_declined.Add(sig);
					continue;
				}

				try {
					if (plan.Assessment.RequiresConfirmation) {
						if (!LossyGuard.ConfirmOrAbort(plan.Assessment, name, Path.GetFileName(dst), allow_lossy, false)) {
							Console.WriteLine($"已跳过有损文件: {name}");
							completed_or_declined.Add(sig);
							continue;
						}
					}
					else {
						Console.ForegroundColor = ConsoleColor.Green;
						Console.WriteLine($"✓ [无损] {name} -> {Path.GetFileName(dst)}");
						Console.ResetColor();
					}

					foreach (var step in plan.Steps) {
						Console.WriteLine($"  {step.Description} ({step.Backend})");
						step.Execute();
					}
					completed_or_declined.Add(sig);
					Console.ForegroundColor = ConsoleColor.Green;
					Console.WriteLine($"✓ 完成: {dst}");
					Console.ResetColor();
				}
				catch (Exception ex) {
					Console.ForegroundColor = ConsoleColor.Red;
					Console.WriteLine($"✗ 转换失败 ({name}): {ex.Message}");
					Console.ResetColor();
				}
				finally { plan.Cleanup(); }
			}
		}

		if (once) { ScanOnce(); return; }

		Console.WriteLine("按 Ctrl+C 停止监控...");
		while (true) {
			ScanOnce();
			Thread.Sleep(1500);
		}
	}
}
