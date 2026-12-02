namespace ConvCenter;

public static class Config {
	public const string VERSION = "0.2.4";
	public static readonly string RootDir = @"D:\ProgramData\ConvTools";
	public static readonly string BinDir = Path.Combine(RootDir, "bin");
	public static readonly string BackendsDir = Path.Combine(RootDir, "backends");
	public static readonly string CacheDir = Path.Combine(RootDir, "cache");
	public static readonly string TmpDir = Path.Combine(CacheDir, "tmp");
	public static readonly string LibreOfficeProfileDir = Path.Combine(CacheDir, "lo_profile");

	public static readonly HashSet<string> VideoFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"mp4", "mkv", "mov", "webm", "avi", "flv", "ts", "m2ts", "wmv", "m4v", "gif"
	};

	public static readonly HashSet<string> AudioFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"mp3", "aac", "m4a", "flac", "wav", "ogg", "opus", "wma", "aiff", "mka", "ac3"
	};

	public static readonly HashSet<string> ImageFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"png", "jpg", "jpeg", "webp", "avif", "jxl", "heic", "heif", "bmp", "tif", "tiff",
		"ico", "psd", "tga", "svg", "gif"
	};

	public static readonly HashSet<string> DocFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"md", "markdown", "docx", "doc", "pptx", "ppt", "xlsx", "xls", "html", "htm",
		"tex", "rtf", "odt", "odp", "ods", "rst", "txt", "typ", "pdf"
	};

	public static readonly HashSet<string> EbookFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"epub", "mobi", "azw3", "fb2", "lit", "lrf", "pdb", "cbz", "cbr"
	};

	public static readonly HashSet<string> DataFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"csv", "tsv", "json", "jsonl", "ndjson", "parquet"
	};

	public static readonly HashSet<string> ArchiveFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"zip", "7z", "tar", "gz", "tgz", "bz2", "xz", "zst", "rar",
		"tar.gz", "tar.zst", "tar.xz", "tar.bz2"
	};

	public static readonly HashSet<string> Model3DFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"blend", "fbx", "obj", "glb", "gltf", "stl", "ply", "usdz", "usd"
	};

	public static readonly HashSet<string> LosslessAudioCodecs = new(StringComparer.OrdinalIgnoreCase)
	{
		"flac", "pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le",
		"pcm_s16be", "pcm_s24be", "alac", "wavpack", "ape", "truehd", "mlp"
	};

	public static readonly HashSet<string> LossyImageFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"jpg", "jpeg", "gif"
	};

	public static readonly HashSet<string> HybridImageFormats = new(StringComparer.OrdinalIgnoreCase)
	{
		"webp", "avif", "jxl", "heic", "heif"
	};

	public record ContainerRule(HashSet<string> Video, HashSet<string> Audio, HashSet<string> Subtitle);

	public static readonly Dictionary<string, ContainerRule> ContainerCompat = new(StringComparer.OrdinalIgnoreCase) {
		["mp4"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "av1", "mpeg4", "mpeg2video" },
			new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3", "ac3", "eac3", "alac" },
			new(StringComparer.OrdinalIgnoreCase) { "mov_text" }),
		["m4v"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "mpeg4" },
			new(StringComparer.OrdinalIgnoreCase) { "aac", "ac3", "alac" },
			new(StringComparer.OrdinalIgnoreCase) { "mov_text" }),
		["mov"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "prores", "dnxhd", "mjpeg", "mpeg4", "av1" },
			new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3", "pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le", "alac", "ac3" },
			new(StringComparer.OrdinalIgnoreCase) { "mov_text" }),
		["mkv"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "av1", "vp8", "vp9", "mpeg4", "mpeg2video", "prores", "dnxhd", "mjpeg", "theora", "ffv1", "huffyuv", "utvideo" },
			new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3", "opus", "vorbis", "flac", "ac3", "eac3", "dts", "truehd", "pcm_s16le", "pcm_s24le", "pcm_s32le", "pcm_f32le", "alac" },
			new(StringComparer.OrdinalIgnoreCase) { "subrip", "ass", "ssa", "hdmv_pgs_subtitle", "dvd_subtitle", "webvtt" }),
		["webm"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "vp8", "vp9", "av1" },
			new(StringComparer.OrdinalIgnoreCase) { "opus", "vorbis" },
			new(StringComparer.OrdinalIgnoreCase) { "webvtt" }),
		["ts"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "h264", "hevc", "mpeg2video" },
			new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3", "ac3", "eac3" },
			new(StringComparer.OrdinalIgnoreCase) { "dvb_subtitle" }),
		["flv"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "h264", "flv1", "vp6f" },
			new(StringComparer.OrdinalIgnoreCase) { "aac", "mp3" },
			new(StringComparer.OrdinalIgnoreCase)),
		["avi"] = new(
			new(StringComparer.OrdinalIgnoreCase) { "mpeg4", "mjpeg", "h264", "xvid", "huffyuv", "utvideo" },
			new(StringComparer.OrdinalIgnoreCase) { "mp3", "pcm_s16le", "ac3" },
			new(StringComparer.OrdinalIgnoreCase)),
	};

	/// <summary>Extract normalized lowercase extension from a file path (handles .\photo.png and .tar.gz).</summary>
	public static string NormalizePathExt(string file_path) {
		var name = Path.GetFileName(file_path.Trim()).ToLowerInvariant();
		if (name.EndsWith(".tar.gz"))
			return "tar.gz";
		if (name.EndsWith(".tar.zst"))
			return "tar.zst";
		if (name.EndsWith(".tar.xz"))
			return "tar.xz";
		if (name.EndsWith(".tar.bz2"))
			return "tar.bz2";
		return Path.GetExtension(name).TrimStart('.');
	}

	/// <summary>Normalize a format token like "mp4", ".mp4", "tar.zst".</summary>
	public static string NormalizeFormatToken(string token) {
		var s = token.Trim().TrimStart('.').ToLowerInvariant();
		if (s.Contains('/') || s.Contains('\\'))
			return NormalizePathExt(s);
		return s;
	}

	/// <summary>Confine child process temp/cache env vars strictly to D:\ProgramData\ConvTools\cache\tmp.</summary>
	public static void ApplyDDriveTempEnv(System.Diagnostics.ProcessStartInfo psi) {
		Directory.CreateDirectory(TmpDir);
		psi.Environment["TEMP"] = TmpDir;
		psi.Environment["TMP"] = TmpDir;
		psi.Environment["MAGICK_TEMPORARY_PATH"] = TmpDir;
	}
}
