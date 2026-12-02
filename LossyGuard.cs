namespace ConvCenter;

public enum Fidelity {
	Lossless = 0,
	PotentiallyLossy = 1,
	Lossy = 2
}

public record LossWarning(string Category, string Detail);

public class LossAssessment {
	public Fidelity Fidelity { get; set; } = Fidelity.Lossless;
	public string TriggerReason { get; set; } = "";
	public List<LossWarning> Losses { get; } = new();
	public List<string> LosslessAlternatives { get; } = new();

	public bool RequiresConfirmation => Fidelity is Fidelity.Lossy or Fidelity.PotentiallyLossy;

	public void AddLoss(string category, string detail, Fidelity fidelity = Fidelity.Lossy) {
		var w = new LossWarning(category, detail);
		if (!Losses.Contains(w))
			Losses.Add(w);
		if (fidelity > Fidelity)
			Fidelity = fidelity;
	}

	public void AddAlternative(string suggestion) {
		if (!LosslessAlternatives.Contains(suggestion))
			LosslessAlternatives.Add(suggestion);
	}

	public static LossAssessment Merge(IEnumerable<LossAssessment> items) {
		var merged = new LossAssessment();
		var reasons = new List<string>();
		foreach (var a in items) {
			if (a.Fidelity > merged.Fidelity)
				merged.Fidelity = a.Fidelity;
			if (!string.IsNullOrWhiteSpace(a.TriggerReason) && !reasons.Contains(a.TriggerReason))
				reasons.Add(a.TriggerReason);
			foreach (var l in a.Losses)
				if (!merged.Losses.Contains(l))
					merged.Losses.Add(l);
			foreach (var alt in a.LosslessAlternatives)
				merged.AddAlternative(alt);
		}
		merged.TriggerReason = string.Join("；", reasons);
		return merged;
	}
}

public static class LossyGuard {
	public static void RenderPanel(LossAssessment assessment, string src_label, string dst_label) {
		var is_lossy = assessment.Fidelity == Fidelity.Lossy;
		var color = is_lossy ? ConsoleColor.Red : ConsoleColor.Yellow;
		var title = is_lossy ? "⚠ 有损转换警告 (Lossy Guard)" : "⚠ 可能有损警告 (Lossy Guard)";

		var orig = Console.ForegroundColor;
		Console.ForegroundColor = color;
		Console.WriteLine("======================================================================");
		Console.WriteLine($"  {title}");
		Console.WriteLine("======================================================================");
		Console.ForegroundColor = ConsoleColor.White;
		Console.WriteLine($"  转换任务: {src_label}  ->  {dst_label}");
		if (!string.IsNullOrWhiteSpace(assessment.TriggerReason)) {
			Console.ForegroundColor = ConsoleColor.Yellow;
			Console.Write("  触发原因: ");
			Console.ForegroundColor = orig;
			Console.WriteLine(assessment.TriggerReason);
		}

		if (assessment.Losses.Count > 0) {
			Console.ForegroundColor = color;
			Console.WriteLine("\n  具体有损/变更项:");
			Console.ForegroundColor = orig;
			for (int i = 0; i < assessment.Losses.Count; i++) {
				var item = assessment.Losses[i];
				Console.WriteLine($"    {i + 1}. [{item.Category}] {item.Detail}");
			}
		}

		if (assessment.LosslessAlternatives.Count > 0) {
			Console.ForegroundColor = ConsoleColor.Green;
			Console.WriteLine("\n  无损替代建议:");
			foreach (var alt in assessment.LosslessAlternatives)
				Console.WriteLine($"    • {alt}");
		}

		Console.ForegroundColor = color;
		Console.WriteLine("======================================================================");
		Console.ForegroundColor = orig;
	}

	public static bool ConfirmOrAbort(
		LossAssessment assessment,
		string src_label,
		string dst_label,
		bool allow_lossy,
		bool dry_run) {
		if (!assessment.RequiresConfirmation)
			return true;

		RenderPanel(assessment, src_label, dst_label);

		if (dry_run) {
			Console.ForegroundColor = ConsoleColor.DarkGray;
			Console.WriteLine("--dry-run 模式：仅展示有损风险与底层命令，不实际执行。");
			Console.ResetColor();
			return true;
		}

		if (allow_lossy) {
			Console.ForegroundColor = ConsoleColor.Yellow;
			Console.WriteLine("已显式指定 --allow-lossy，跳过交互确认并继续执行。");
			Console.ResetColor();
			return true;
		}

		int choice = ConsolePrompt.Select(
			"请选择操作（↑/↓ 切换，Enter 确认，Esc 取消）:",
			[
				"取消转换（默认，保护原画质/数据）",
				"确认继续执行此可能有损的转换"
			],
			default_index: 0);

		if (choice == 1)
			return true;

		Console.ForegroundColor = ConsoleColor.Red;
		Console.WriteLine("已取消转换（默认拒绝有损操作）。");
		Console.ResetColor();
		return false;
	}
}
