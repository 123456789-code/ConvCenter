using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

namespace ConvCenter;

public static class WebUi {
	private class QueueJob {
		public string Id { get; set; } = "";
		public string Src { get; set; } = "";
		public string Dst { get; set; } = "";
		public string? Preset { get; set; }
		public string? MaxSize { get; set; }
		public string Status { get; set; } = "queued";
		public string Fidelity { get; set; } = "lossless";
		public List<string> Steps { get; set; } = new();
		public string Error { get; set; } = "";
		public long CreatedAt { get; set; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
	}

	private record PreflightRecord(
		string Token,
		string Src,
		string Dst,
		string? Preset,
		string? MaxSize,
		long SrcLength,
		long SrcMtimeTicks,
		bool RequiresConfirmation,
		string Fidelity,
		List<string> StepDescriptions,
		DateTime ExpiresUtc);

	private static readonly ConcurrentDictionary<string, QueueJob> Jobs = new();
	private static readonly ConcurrentDictionary<string, PreflightRecord> Preflights = new();
	private static readonly ConcurrentDictionary<string, byte> ReservedDestinations = new(StringComparer.OrdinalIgnoreCase);
	private static readonly SemaphoreSlim WorkerSlots = new(2, 2);
	private const int MAX_BODY_BYTES = 64 * 1024;

	private const string HTML_PAGE = """
<!DOCTYPE html>
<html lang="zh-CN">
<head>
<meta charset="utf-8" />
<title>ConvCenter 本地格式转换队列</title>
<style>
  :root { --bg: #0f1117; --card: #181b23; --border: #2a2f3d; --text: #e6e8ef; --muted: #94a3b8; --accent: #38bdf8; --ok: #22c55e; --warn: #f59e0b; --err: #ef4444; }
  * { box-sizing: border-box; font-family: "Segoe UI", system-ui, sans-serif; }
  body { margin: 0; background: var(--bg); color: var(--text); padding: 24px; max-width: 980px; margin-inline: auto; }
  h1 { margin: 0 0 6px; font-size: 22px; color: var(--accent); }
  .sub { color: var(--muted); font-size: 13px; margin-bottom: 20px; }
  .card { background: var(--card); border: 1px solid var(--border); border-radius: 10px; padding: 18px; margin-bottom: 16px; }
  .row { display: grid; grid-template-columns: 1fr 1fr; gap: 12px; margin-bottom: 12px; }
  label { display: block; font-size: 12px; color: var(--muted); margin-bottom: 4px; }
  input, select { width: 100%; background: #0b0d12; color: var(--text); border: 1px solid var(--border); border-radius: 6px; padding: 8px 10px; font-size: 13px; }
  button { background: var(--accent); color: #081018; border: none; border-radius: 6px; padding: 9px 16px; font-weight: 600; cursor: pointer; font-size: 13px; }
  button.secondary { background: #262c3a; color: var(--text); }
  button.danger { background: var(--err); color: #fff; }
  .badge { display: inline-block; padding: 2px 8px; border-radius: 999px; font-size: 11px; font-weight: 600; }
  .b-ok { background: rgba(34,197,94,.18); color: var(--ok); }
  .b-warn { background: rgba(245,158,11,.18); color: var(--warn); }
  .b-err { background: rgba(239,68,68,.18); color: var(--err); }
  .b-run { background: rgba(56,189,248,.18); color: var(--accent); }
  table { width: 100%; border-collapse: collapse; font-size: 13px; }
  th, td { text-align: left; padding: 8px; border-bottom: 1px solid var(--border); }
  .modal-bg { position: fixed; inset: 0; background: rgba(0,0,0,.72); display: none; align-items: center; justify-content: center; padding: 20px; }
  .modal { background: var(--card); border: 2px solid var(--err); border-radius: 12px; max-width: 580px; width: 100%; padding: 20px; }
  .modal h2 { margin: 0 0 10px; color: var(--err); font-size: 17px; }
  .loss-list { margin: 10px 0; padding-left: 18px; line-height: 1.6; font-size: 13px; }
  .alt-box { background: rgba(34,197,94,.1); border: 1px solid rgba(34,197,94,.35); border-radius: 6px; padding: 10px; font-size: 12px; color: #86efac; margin: 10px 0; }
  .actions { display: flex; justify-content: flex-end; gap: 10px; margin-top: 14px; }
</style>
</head>
<body>
  <h1>ConvCenter 本地格式转换队列 (C# Native)</h1>
  <div class="sub">纯本地运行 (127.0.0.1) · 工具后端位于 D:\ProgramData\ConvTools\backends · 强制 Lossy Guard 服务端令牌确认</div>
  <div class="card">
    <div class="row">
      <div><label>源文件路径</label><input id="src" placeholder="D:\path\to\input.mkv" /></div>
      <div><label>目标格式（选预设可留空）</label><input id="to_ext" placeholder="mp4" /></div>
    </div>
    <div class="row">
      <div><label>场景预设</label><select id="preset"><option value="">（不使用预设）</option></select></div>
      <div><label>目标体积上限（可选，如 10mb）</label><input id="max_size" placeholder="可选：例如 10mb" /></div>
    </div>
    <button onclick="preflight()">预检并加入队列</button>
    <span id="msg" style="margin-left:12px;font-size:13px;color:var(--muted);"></span>
  </div>
  <div class="card">
    <div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:10px;">
      <strong>转换队列</strong><button class="secondary" onclick="refreshJobs()">刷新状态</button>
    </div>
    <table><thead><tr><th>源文件</th><th>目标文件</th><th>保真度</th><th>状态</th><th>详情</th></tr></thead><tbody id="jobs"></tbody></table>
  </div>
  <div class="modal-bg" id="modalBg"><div class="modal">
    <h2>⚠ 有损转换警告 (Lossy Guard)</h2>
    <div id="modalReason" style="font-size:13px;color:var(--warn);"></div>
    <ul class="loss-list" id="modalLosses"></ul>
    <div class="alt-box" id="modalAlts" style="display:none;"></div>
    <div class="actions">
      <button class="secondary" onclick="closeModal()">取消（默认拒绝）</button>
      <button class="danger" onclick="confirmSubmit()">我已知晓损失，确认执行</button>
    </div>
  </div></div>
<script>
let pendingToken = null;
async function loadPresets() {
  const data = await (await fetch('/api/presets')).json();
  const sel = document.getElementById('preset');
  data.presets.forEach(p => { const o = document.createElement('option'); o.value = p.name; o.textContent = `${p.name} (.${p.targetExt}) - ${p.description}`; sel.appendChild(o); });
}
async function preflight() {
  const msg = document.getElementById('msg'); msg.textContent = '正在探测...';
  const payload = { src: document.getElementById('src').value.trim().replace(/^"|"$/g,''), to_ext: document.getElementById('to_ext').value.trim(), preset: document.getElementById('preset').value, max_size: document.getElementById('max_size').value.trim() };
  const r = await fetch('/api/preflight', { method:'POST', headers:{'Content-Type':'application/json'}, body: JSON.stringify(payload) });
  const data = await r.json();
  if (!r.ok) { msg.textContent = '错误: ' + data.error; return; }
  msg.textContent = '';
  if (data.requiresConfirmation) {
    pendingToken = data.preflightToken;
    document.getElementById('modalReason').textContent = '触发原因：' + (data.triggerReason || '可能有损');
    const ul = document.getElementById('modalLosses'); ul.replaceChildren();
    data.losses.forEach(l => {
      const li = document.createElement('li');
      const strong = document.createElement('strong'); strong.textContent = `[${l.category}] `;
      li.appendChild(strong); li.appendChild(document.createTextNode(l.detail));
      ul.appendChild(li);
    });
    const alt = document.getElementById('modalAlts'); alt.replaceChildren();
    if (data.losslessAlternatives.length) {
      alt.style.display = 'block';
      const title = document.createElement('strong'); title.textContent = '无损替代建议：';
      alt.appendChild(title);
      data.losslessAlternatives.forEach(a => { const d = document.createElement('div'); d.textContent = '• ' + a; alt.appendChild(d); });
    } else { alt.style.display = 'none'; }
    document.getElementById('modalBg').style.display = 'flex';
  } else { await submitJob(data.preflightToken, false); }
}
function closeModal() { pendingToken = null; document.getElementById('modalBg').style.display = 'none'; }
async function confirmSubmit() { if (!pendingToken) return; const t = pendingToken; closeModal(); await submitJob(t, true); }
async function submitJob(token, confirmLossy) {
  const r = await fetch('/api/submit', { method:'POST', headers:{'Content-Type':'application/json'}, body: JSON.stringify({ preflightToken: token, confirmLossy }) });
  const data = await r.json();
  document.getElementById('msg').textContent = r.ok ? `已加入队列: ${data.dst}` : ('提交失败: ' + data.error);
  refreshJobs();
}
async function refreshJobs() {
  const data = await (await fetch('/api/jobs')).json();
  const tb = document.getElementById('jobs'); tb.replaceChildren();
  if (!data.jobs.length) {
    const tr = document.createElement('tr'); const td = document.createElement('td'); td.colSpan = 5; td.textContent = '暂无任务'; td.style.color = 'var(--muted)'; tr.appendChild(td); tb.appendChild(tr); return;
  }
  data.jobs.forEach(j => {
    const tr = document.createElement('tr');
    const c1 = document.createElement('td'); c1.textContent = j.src.split(/[\\/]/).pop();
    const c2 = document.createElement('td'); c2.textContent = j.dst.split(/[\\/]/).pop();
    const c3 = document.createElement('td'); const b1 = document.createElement('span'); b1.className = 'badge ' + (j.fidelity==='lossless'?'b-ok':'b-warn'); b1.textContent = j.fidelity; c3.appendChild(b1);
    const c4 = document.createElement('td'); const b2 = document.createElement('span'); b2.className = 'badge ' + (j.status==='done'?'b-ok':(j.status==='failed'?'b-err':'b-run')); b2.textContent = j.status; c4.appendChild(b2);
    const c5 = document.createElement('td'); c5.style.color = 'var(--muted)'; c5.style.fontSize = '12px'; c5.textContent = j.error || j.steps.join(' → ');
    tr.append(c1, c2, c3, c4, c5); tb.appendChild(tr);
  });
}
loadPresets(); refreshJobs(); setInterval(refreshJobs, 2500);
</script>
</body>
</html>
""";

	private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

	public static async Task RunAsync(int port = 18765, CancellationToken ct = default) {
		using var listener = new HttpListener();
		var prefix = $"http://127.0.0.1:{port}/";
		listener.Prefixes.Add(prefix);
		listener.Start();
		Console.ForegroundColor = ConsoleColor.Cyan;
		Console.WriteLine($"ConvCenter 本地队列界面已启动: {prefix}  (按 Ctrl+C 停止)");
		Console.ResetColor();

		while (!ct.IsCancellationRequested) {
			HttpListenerContext ctx;
			try { ctx = await listener.GetContextAsync().WaitAsync(ct); }
			catch (OperationCanceledException) { break; }
			_ = Task.Run(() => SafeHandleRequest(ctx), ct);
		}
	}

	private static void SendJson(HttpListenerResponse resp, object payload, int status = 200) {
		var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, JsonOpts));
		resp.StatusCode = status;
		resp.ContentType = "application/json; charset=utf-8";
		resp.ContentLength64 = bytes.Length;
		resp.OutputStream.Write(bytes);
	}

	private static string ReadBoundedBody(HttpListenerRequest req) {
		if (req.ContentLength64 > MAX_BODY_BYTES)
			throw new InvalidOperationException("请求体超过限制");
		using var ms = new MemoryStream();
		var buf = new byte[4096];
		int total = 0, read;
		while ((read = req.InputStream.Read(buf, 0, buf.Length)) > 0) {
			total += read;
			if (total > MAX_BODY_BYTES)
				throw new InvalidOperationException("请求体超过限制");
			ms.Write(buf, 0, read);
		}
		return Encoding.UTF8.GetString(ms.ToArray());
	}

	private static void SafeHandleRequest(HttpListenerContext ctx) {
		var req = ctx.Request;
		var resp = ctx.Response;
		var path = req.Url?.AbsolutePath ?? "/";

		try {
			if (req.HttpMethod == "GET" && path == "/") {
				var bytes = Encoding.UTF8.GetBytes(HTML_PAGE);
				resp.StatusCode = 200;
				resp.ContentType = "text/html; charset=utf-8";
				resp.ContentLength64 = bytes.Length;
				resp.OutputStream.Write(bytes);
				return;
			}
			if (req.HttpMethod == "GET" && path == "/api/health") {
				SendJson(resp, new { ok = true, version = Config.VERSION, root = Config.RootDir });
				return;
			}
			if (req.HttpMethod == "GET" && path == "/api/presets") {
				var list = Presets.All.Values.Select(p => new { name = p.Name, targetExt = p.TargetExt, domain = p.Domain, description = p.Description });
				SendJson(resp, new { presets = list });
				return;
			}
			if (req.HttpMethod == "GET" && path == "/api/jobs") {
				var list = Jobs.Values.OrderByDescending(j => j.CreatedAt).Take(100).ToList();
				SendJson(resp, new { jobs = list });
				return;
			}

			if (req.HttpMethod == "POST" && path == "/api/preflight") {
				JsonDocument doc;
				try { doc = JsonDocument.Parse(ReadBoundedBody(req)); }
				catch (Exception ex) { SendJson(resp, new { error = $"无效 JSON: {ex.Message}" }, 400); return; }

				using (doc) {
					var root = doc.RootElement;
					string GetStr(string k) => root.TryGetProperty(k, out var v) ? (v.GetString() ?? "").Trim() : "";

					var src = GetStr("src");
					if (!File.Exists(src)) { SendJson(resp, new { error = $"源文件不存在: {src}" }, 400); return; }

					var preset = GetStr("preset").ToLowerInvariant();
					if (string.IsNullOrEmpty(preset))
						preset = null;
					if (preset is not null && !Presets.All.ContainsKey(preset)) { SendJson(resp, new { error = $"未知预设: {preset}" }, 400); return; }

					var max_size = GetStr("max_size");
					if (string.IsNullOrEmpty(max_size))
						max_size = null;

					var to_ext = Config.NormalizeFormatToken(GetStr("to_ext"));
					if (string.IsNullOrEmpty(to_ext) && preset is not null)
						to_ext = Presets.All[preset].TargetExt;
					if (string.IsNullOrEmpty(to_ext) && max_size is not null)
						to_ext = "mp4";
					if (string.IsNullOrEmpty(to_ext)) { SendJson(resp, new { error = "请填写目标格式或选择一个预设" }, 400); return; }

					var suffix = preset is not null ? $"_{preset}" : (max_size is not null ? "_compressed" : "");
					var dst = Path.Combine(Path.GetDirectoryName(src) ?? ".", $"{Path.GetFileNameWithoutExtension(src)}{suffix}.{to_ext}");
					if (Path.GetFullPath(dst).Equals(Path.GetFullPath(src), StringComparison.OrdinalIgnoreCase))
						dst = Path.Combine(Path.GetDirectoryName(src) ?? ".", $"{Path.GetFileNameWithoutExtension(src)}_converted.{to_ext}");
					if (File.Exists(dst)) { SendJson(resp, new { error = $"目标文件已存在，拒绝覆盖: {dst}" }, 409); return; }

					double? max_mb = max_size is not null ? Presets.ParseSizeMb(max_size) : null;
					var plan = Planner.BuildPlan(src, dst, preset, max_mb);
					try {
						var fi = new FileInfo(src);
						var token = Guid.NewGuid().ToString("N");
						var rec = new PreflightRecord(
							token, src, dst, preset, max_size, fi.Length, fi.LastWriteTimeUtc.Ticks,
							plan.Assessment.RequiresConfirmation,
							plan.Assessment.Fidelity.ToString().ToLowerInvariant(),
							plan.Steps.Select(s => s.Description).ToList(),
							DateTime.UtcNow.AddMinutes(10));
						Preflights[token] = rec;

						SendJson(resp, new {
							preflightToken = token,
							dst,
							fidelity = rec.Fidelity,
							requiresConfirmation = rec.RequiresConfirmation,
							triggerReason = plan.Assessment.TriggerReason,
							losses = plan.Assessment.Losses.Select(l => new { category = l.Category, detail = l.Detail }),
							losslessAlternatives = plan.Assessment.LosslessAlternatives,
							steps = rec.StepDescriptions
						});
					}
					finally { plan.Cleanup(); }
				}
				return;
			}

			if (req.HttpMethod == "POST" && path == "/api/submit") {
				JsonDocument doc;
				try { doc = JsonDocument.Parse(ReadBoundedBody(req)); }
				catch (Exception ex) { SendJson(resp, new { error = $"无效 JSON: {ex.Message}" }, 400); return; }

				using (doc) {
					var root = doc.RootElement;
					var token = root.TryGetProperty("preflightToken", out var tv) ? tv.GetString() ?? "" : "";
					bool confirm_lossy = root.TryGetProperty("confirmLossy", out var cv) && cv.ValueKind == JsonValueKind.True;

					if (string.IsNullOrEmpty(token) || !Preflights.TryRemove(token, out var rec) || rec.ExpiresUtc < DateTime.UtcNow) { SendJson(resp, new { error = "无效或已过期的预检令牌，请重新预检" }, 403); return; }

					if (rec.RequiresConfirmation && !confirm_lossy) { SendJson(resp, new { error = "Lossy Guard 拒绝未确认的有损任务" }, 403); return; }

					if (!File.Exists(rec.Src)) { SendJson(resp, new { error = "源文件已不存在" }, 400); return; }

					var fi = new FileInfo(rec.Src);
					if (fi.Length != rec.SrcLength || fi.LastWriteTimeUtc.Ticks != rec.SrcMtimeTicks) { SendJson(resp, new { error = "源文件在预检后发生变化，请重新预检" }, 409); return; }

					var full_dst = Path.GetFullPath(rec.Dst);
					if (File.Exists(full_dst) || !ReservedDestinations.TryAdd(full_dst, 0)) { SendJson(resp, new { error = $"目标文件已存在或正被其他任务占用: {rec.Dst}" }, 409); return; }

					var job = new QueueJob {
						Id = Guid.NewGuid().ToString("N")[..8],
						Src = rec.Src,
						Dst = rec.Dst,
						Preset = rec.Preset,
						MaxSize = rec.MaxSize,
						Fidelity = rec.Fidelity,
						Steps = rec.StepDescriptions
					};
					Jobs[job.Id] = job;

					_ = Task.Run(async () => {
						await WorkerSlots.WaitAsync();
						job.Status = "running";
						try {
							var cur_fi = new FileInfo(rec.Src);
							if (!cur_fi.Exists || cur_fi.Length != rec.SrcLength || cur_fi.LastWriteTimeUtc.Ticks != rec.SrcMtimeTicks)
								throw new InvalidOperationException("排队期间源文件已变更或被删除，已中止执行");
							if (File.Exists(full_dst))
								throw new InvalidOperationException("排队期间目标文件已被创建，拒绝覆盖");
							double? max_mb = rec.MaxSize is not null ? Presets.ParseSizeMb(rec.MaxSize) : null;
							var run_plan = Planner.BuildPlan(rec.Src, rec.Dst, rec.Preset, max_mb);
							try {
								// Re-verify fidelity did not escalate from lossless -> lossy
								if (run_plan.Assessment.RequiresConfirmation && !confirm_lossy)
									throw new InvalidOperationException("执行前复检发现有损风险升级，已中止任务");
								foreach (var step in run_plan.Steps)
									step.Execute();
								job.Status = "done";
							}
							finally { run_plan.Cleanup(); }
						}
						catch (Exception ex) { job.Status = "failed"; job.Error = ex.Message; }
						finally {
							ReservedDestinations.TryRemove(full_dst, out _);
							WorkerSlots.Release();
						}
					});

					SendJson(resp, new { id = job.Id, dst = rec.Dst });
				}
				return;
			}

			SendJson(resp, new { error = "Not found" }, 404);
		}
		catch (Exception ex) {
			try { SendJson(resp, new { error = ex.Message }, 400); }
			catch { }
		}
		finally {
			try { resp.Close(); }
			catch { }
		}
	}
}
