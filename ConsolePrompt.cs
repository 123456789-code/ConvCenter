namespace ConvCenter;

public static class ConsolePrompt {
	/// <summary>
	/// Interactive CLI arrow-key selector (Up/Down + Enter, Esc cancels to defaultIndex).
	/// Safely falls back to line input when stdin is redirected (pipes/scripts).
	/// </summary>
	public static int Select(string prompt, IReadOnlyList<string> options, int default_index = 0) {
		if (options.Count == 0)
			return -1;
		if (default_index < 0 || default_index >= options.Count)
			default_index = 0;

		if (Console.IsInputRedirected || Console.IsOutputRedirected) {
			Console.ForegroundColor = ConsoleColor.Yellow;
			Console.WriteLine(prompt);
			Console.ResetColor();
			for (int i = 0; i < options.Count; i++)
				Console.WriteLine($"  [{i}] {options[i]}{(i == default_index ? " (默认)" : "")}");
			var line = (Console.ReadLine() ?? "").Trim('\uFEFF', ' ', '\t', '\r', '\n').ToLowerInvariant();
			if (int.TryParse(line, out var idx) && idx >= 0 && idx < options.Count)
				return idx;
			if (line is "y" or "yes" && options.Count > 1)
				return 1;
			return default_index;
		}

		Console.ForegroundColor = ConsoleColor.Yellow;
		Console.WriteLine(prompt);
		Console.ResetColor();

		int selected = default_index;
		bool orig_cursor_visible = true;
		if (OperatingSystem.IsWindows()) {
			try { orig_cursor_visible = Console.CursorVisible; }
			catch { }
		}

		// Reserve lines first so scrolling at the bottom of the terminal never corrupts cursor positions
		for (int i = 0; i < options.Count; i++)
			Console.WriteLine();

		int start_top = Math.Max(0, Console.CursorTop - options.Count);

		void Render() {
			for (int i = 0; i < options.Count; i++) {
				Console.SetCursorPosition(0, start_top + i);
				int width = Math.Max(40, Console.BufferWidth - 1);
				if (i == selected) {
					Console.ForegroundColor = ConsoleColor.Cyan;
					var text = $"  ❯ {options[i]}";
					Console.Write(text.PadRight(Math.Min(width, Math.Max(text.Length, 48))));
				}
				else {
					Console.ForegroundColor = ConsoleColor.DarkGray;
					var text = $"    {options[i]}";
					Console.Write(text.PadRight(Math.Min(width, Math.Max(text.Length, 48))));
				}
			}
			Console.ResetColor();
		}

		try {
			try { Console.CursorVisible = false; }
			catch { }
			Render();

			while (true) {
				var key = Console.ReadKey(intercept: true);
				switch (key.Key) {
				case ConsoleKey.UpArrow or ConsoleKey.K:
					selected = (selected - 1 + options.Count) % options.Count;
					Render();
					break;
				case ConsoleKey.DownArrow or ConsoleKey.J:
					selected = (selected + 1) % options.Count;
					Render();
					break;
				case ConsoleKey.Enter:
					Console.SetCursorPosition(0, start_top + options.Count);
					return selected;
				case ConsoleKey.Escape:
					selected = default_index;
					Render();
					Console.SetCursorPosition(0, start_top + options.Count);
					return default_index;
				}
			}
		}
		finally {
			Console.ResetColor();
			try { Console.CursorVisible = orig_cursor_visible; }
			catch { }
		}
	}

	public static string NextAvailablePath(string dst) {
		var dir = Path.GetDirectoryName(dst) ?? ".";
		var stem = Path.GetFileNameWithoutExtension(dst);
		var ext = Path.GetExtension(dst);
		for (int n = 1; n < 10000; n++) {
			var candidate = Path.Combine(dir, $"{stem}_{n}{ext}");
			if (!File.Exists(candidate))
				return candidate;
		}
		return Path.Combine(dir, $"{stem}_{Guid.NewGuid():N}"[..Math.Min(stem.Length + 9, stem.Length + 33)] + ext);
	}
}
