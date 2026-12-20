using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text;
using System.Security.Cryptography;

namespace Ananke;

public record Profile
{
    public string Name { get; init; } = "";
    public string Label { get; init; } = "Default";
    public string Engine { get; init; } = "";
    public string Executable { get; init; } = "";
    // Omit these fields for earlier snapshots so their XML still compares byte for byte.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PathMode { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? WorkingDirectory { get; init; }
    public string Version { get; init; } = "";
    public string Model { get; init; } = "";
    public string Alias { get; init; } = "";
    public int Port { get; init; }
    public string Host { get; init; } = "127.0.0.1";
    public int Context { get; init; } = 32768;
    public int Sessions { get; init; } = 1;
    public string Think { get; init; } = "auto";
    public string Projector { get; init; } = "";
    public string Mtp { get; init; } = "";
    public string Gpu { get; init; } = "auto";
    public string Cache { get; init; } = "f16";
    public int Threads { get; init; }
    public int Batch { get; init; }
    public int DiskGiB { get; init; }
    public double? Temperature { get; init; }
    public int? TopK { get; init; }
    public double? TopP { get; init; }
    public double? MinP { get; init; }
    public double? Repeat { get; init; }
    public double? Presence { get; init; }
    public string Extra { get; init; } = "";
    public int StopSeconds { get; init; } = 60;
    public int LogFiles { get; init; } = 10;
    public bool Recovery { get; init; }
}

public record Weights(string First, string[] Parts, long Size);
public record EnginePaths(string Executable, string WorkingDirectory);
public static class Definition
{
    public static readonly IReadOnlyDictionary<string, EnginePaths> Presets = new Dictionary<string, EnginePaths>
    {
        ["Gufo"] = new("", ""),
        ["Gufo (Gemma-4)"] = new("", ""),
        ["llama.cpp"] = new("", "")
    };

    public static Dictionary<string, EnginePaths> ConfiguredPaths(Options options) =>
        Presets.ToDictionary(e => e.Key, e => options.Engines?.GetValueOrDefault(e.Key) ?? e.Value);

    public static Profile ResolvePaths(Profile p, Options? options = null)
    {
        if (!Presets.ContainsKey(p.Engine)) throw new ArgumentException("Choose an engine.");
        var preset = ConfiguredPaths(options ?? new())[p.Engine];
        return p.PathMode switch
        {
            // A saved profile always retains its executable and directory.
            null or "default" when !string.IsNullOrEmpty(p.Executable) => p,
            null or "default" => p with { PathMode = "default", Executable = preset.Executable, WorkingDirectory = preset.WorkingDirectory },
            "manual" => p,
            _ => throw new ArgumentException("Choose Default or Manual engine paths.")
        };
    }

    public static string WorkDir(Profile p) => p.WorkingDirectory ?? Path.GetDirectoryName(p.Executable)!;

    public static void CheckEnginePaths(string engine, EnginePaths paths)
    {
        var expected = engine == "llama.cpp" ? "llama-server.exe" : "gufo.exe";
        Require(Path.GetFileName(Local(paths.Executable)).Equals(expected, StringComparison.OrdinalIgnoreCase), $"Choose {expected}.");
        CheckExecutable(paths.Executable);
        Require(Directory.Exists(Local(paths.WorkingDirectory)), "Working directory does not exist — " + paths.WorkingDirectory);
    }

    public static void CheckRuntime(Profile p)
    {
        CheckExecutable(p.Executable);
        Require(Directory.Exists(Local(WorkDir(p))), "Working directory does not exist — " + WorkDir(p));
    }
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Hash(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public static string HashFile(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f));
    }

    public static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }

    public static void NameCheck(string name)
    {
        Require(!string.IsNullOrWhiteSpace(name) && name.Length <= 100 && name == name.Trim() &&
            name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && !name.EndsWith('.') &&
            !name.Contains('%') && !name.Contains("..") &&
            !Regex.IsMatch(name, @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)", RegexOptions.IgnoreCase),
            "Choose a valid Windows filename without a path, reserved name, trailing dot or surrounding spaces.");
    }

    public static string Local(string path)
    {
        Require(Regex.IsMatch(path, @"^[A-Za-z]:\\") && !path[2..].Any(c => c is ':' or '"' or '%' || char.IsControl(c)) &&
            Path.GetFullPath(path) == path && new DriveInfo(path[..3]).DriveType == DriveType.Fixed,
            "Enter an absolute local file path without variables or traversal.");
        return path;
    }

    public static void Gguf(string path)
    {
        Require(Local(path).EndsWith(".gguf", StringComparison.OrdinalIgnoreCase), "Select a GGUF file.");
        using var file = File.OpenRead(path);
        Span<byte> header = stackalloc byte[8];
        Require(file.Read(header) == 8 && header[..4].SequenceEqual("GGUF"u8) &&
            BitConverter.ToUInt32(header[4..]) is 2 or 3, "Invalid GGUF header in " + path);
    }

    public static void CheckExecutable(string path)
    {
        using var file = File.OpenRead(Local(path));
        using var pe = new System.Reflection.PortableExecutable.PEReader(file);
        var header = pe.PEHeaders;
        Require(header.PEHeader != null && !header.IsDll &&
            header.CoffHeader.Machine is System.Reflection.PortableExecutable.Machine.Amd64 or System.Reflection.PortableExecutable.Machine.I386,
            "Choose a Windows engine executable compatible with this PC.");
    }

    public static bool IsCompanion(string file) =>
        Regex.IsMatch(file, @"(^|[-_.])(mmproj|vision-proj|projector|mtp)([-_.]|$)", RegexOptions.IgnoreCase);

    // Resolve only the exact file chosen by the user and its numbered siblings.
    public static Weights Inspect(string path)
    {
        Local(path);
        var file = Path.GetFileName(path);
        Require(!IsCompanion(file),
            "Select model weights here. Add the companion in Advanced configuration.");
        var m = Regex.Match(file, @"^(.*)-(\d{5})-of-(\d{5})\.gguf$", RegexOptions.IgnoreCase);
        string[] parts = [path];
        if (m.Success)
        {
            int total = int.Parse(m.Groups[3].Value), part = int.Parse(m.Groups[2].Value);
            Require(total is > 0 and <= 1024 && part > 0 && part <= total, "Invalid split file numbering.");
            parts = Enumerable.Range(1, total).Select(i => Path.Combine(Path.GetDirectoryName(path)!,
                $"{m.Groups[1].Value}-{i:D5}-of-{total:D5}.gguf")).ToArray();
        }
        var missing = parts.Where(p => !File.Exists(p)).ToArray();
        Require(missing.Length == 0, "Missing model file(s) — " + string.Join(", ", missing.Take(6)));
        foreach (var f in parts) Gguf(f);
        return new(parts[0], parts, parts.Sum(f => new FileInfo(f).Length));
    }

    public static string Id(Profile p) => "Ananke." + p.Name;
    public static bool IsGufo(Profile p) => p.Engine is "Gufo" or "Gufo (Gemma-4)";

    public static void Validate(Profile p)
    {
        NameCheck(p.Name);
        Require(Presets.ContainsKey(p.Engine), "Choose an engine.");
        bool gufo = IsGufo(p);
        var expected = gufo ? "gufo.exe" : "llama-server.exe";
        Require(Path.GetFileName(Local(p.Executable)).Equals(expected, StringComparison.OrdinalIgnoreCase),
            $"Choose {expected} for this engine.");
        if (p.PathMode == "manual") Require(!string.IsNullOrWhiteSpace(p.WorkingDirectory), "Enter the manual working directory.");
        Local(WorkDir(p));
        Local(p.Model);
        foreach (var s in new[] { p.Alias, p.Label, p.Version })
            Require(s.Length <= 150 && !s.Any(c => char.IsControl(c) || c is '%' or '"'), "Invalid profile, model ID or version.");
        Require(!string.IsNullOrWhiteSpace(p.Label) && !string.IsNullOrWhiteSpace(p.Alias) && !p.Alias.StartsWith('-'),
            "Provide a profile name and served model ID.");
        Require(p.Port is >= 1 and <= 65535 && p.Port != 8090, "Choose a port between 1 and 65535, excluding 8090.");
        Require(p.Host is "127.0.0.1" or "0.0.0.0", "Choose a supported bind address.");
        Require(p.Context is >= 128 and <= 4194304 && p.Sessions is >= 1 and <= 128, "Review context length and sessions.");
        Require(p.Think is "auto" or "on" or "off", "Unknown reasoning option.");
        Require(p.StopSeconds is >= 5 and <= 600 && p.LogFiles is >= 1 and <= 100, "Review stop timeout and log retention.");
        Require(p.TopK is not (< 0 or > 100000) && p.Temperature is not (< 0 or > 10) && p.TopP is not (< 0 or > 1) &&
            p.MinP is not (< 0 or > 1) && p.Repeat is not (< 0 or > 10) && p.Presence is not (< -2 or > 2), "Review sampling ranges.");
        if (p.Projector.Length > 0) Local(p.Projector);
        if (p.Mtp.Length > 0) Local(p.Mtp);
        Require(p.DiskGiB is >= 0 and <= 4096 && p.Threads is >= 0 and <= 1024 && p.Batch is >= 0 and <= 1048576, "Invalid cache, thread or batch limit.");
        Require(gufo ? p.Threads == 0 && p.Batch == 0 && p.Gpu == "auto" && p.Cache == "f16" : p.Mtp == "" && p.DiskGiB == 0,
            "Remove options for the other engine.");
        Require(Regex.IsMatch(p.Gpu, @"^(auto|all|\d{1,4})$") && p.Cache is "f16" or "q8_0" or "q4_0" or "bf16", "Invalid GPU or KV cache value.");
        if (p.Mtp != "") Require(!p.Executable.Contains("gemma4", StringComparison.OrdinalIgnoreCase), "MTP is unavailable on the Gemma-only runtime.");
    }

    static IEnumerable<string> Extras(Profile p)
    {
        var allowed = IsGufo(p)
            ? new Dictionary<string, string>
            {
                ["--max-tokens"] = @"\d+",
                ["--max-pending"] = @"\d+",
                ["--max-pending-per-client"] = @"\d+",
                ["--cache-ram-bytes"] = @"off|\d+",
                ["--repeat-last-n"] = @"\d+",
                ["--reasoning-budget"] = @"-?\d+",
                ["--prefill-weights"] = "off|compact|decoded"
            }
            : new Dictionary<string, string>
            {
                ["--threads-batch"] = @"\d+",
                ["--ubatch-size"] = @"\d+",
                ["--flash-attn"] = "on|off|auto",
                ["--load-mode"] = "auto|mmap|mlock",
                ["--reasoning-format"] = "none|deepseek|auto",
                ["--keep"] = @"-?\d+",
                ["--repeat-last-n"] = @"-?\d+",
                ["--cache-prompt"] = "",
                ["--cont-batching"] = ""
            };
        var seen = new HashSet<string>();
        foreach (var line in p.Extra.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var fields = Regex.Split(line, @"\s+");
            if (!allowed.TryGetValue(fields[0], out var rule) || !seen.Add(fields[0]) ||
                (rule == "" ? fields.Length != 1 : fields.Length != 2 || !Regex.IsMatch(fields[1], "^(" + rule + ")$")))
                throw new ArgumentException("Unsupported, duplicate or invalid extra option — " + line);
            yield return string.Join(" ", fields);
        }
    }

    public static string Xml(Profile p, string root)
    {
        p = ResolvePaths(p);
        Validate(p);
        var gufo = IsGufo(p);
        var a = new List<string>();
        void Add(string flag, object? val)
        {
            if (val != null) a.Add(flag + " " + Convert.ToString(val, CultureInfo.InvariantCulture));
        }
        if (gufo) a.Add("serve");
        Add("--host", p.Host); Add("--port", p.Port);
        if (gufo) { Add("--sessions", p.Sessions); a.Add("--log-level info llm --log-progress"); }
        Add("--model", '"' + p.Model + '"');
        Add(gufo ? "--served-model-name" : "--alias", '"' + p.Alias + '"');
        Add(gufo ? "--context" : "--ctx-size", p.Context);
        if (p.Projector != "") Add("--mmproj", '"' + p.Projector + '"');
        if (gufo)
        {
            if (p.Mtp != "") { a.Add("--speculative mtp"); Add("--mtp-model", '"' + p.Mtp + '"'); }
            if (p.DiskGiB > 0)
            {
                Add("--cache-disk", '"' + Path.Combine(root, "cache", p.Name) + '"');
                Add("--cache-disk-bytes", p.DiskGiB * 1073741824L);
            }
        }
        else
        {
            Add("--parallel", p.Sessions); Add("--n-gpu-layers", p.Gpu);
            Add("--cache-type-k", p.Cache); Add("--cache-type-v", p.Cache);
            if (p.Threads > 0) Add("--threads", p.Threads);
            if (p.Batch > 0) Add("--batch-size", p.Batch);
            a.Add("--metrics --jinja");
        }
        Add(gufo ? "--think" : "--reasoning", p.Think);
        Add(gufo ? "--temperature" : "--temp", p.Temperature);
        Add("--top-k", p.TopK); Add("--top-p", p.TopP); Add("--min-p", p.MinP);
        Add("--presence-penalty", p.Presence); Add("--repeat-penalty", p.Repeat);
        a.AddRange(Extras(p));
        // Keep an editable snapshot in the XML itself. Never pass through imported service directives.
        var xml = new XElement("service",
            new XElement("id", Id(p)), new XElement("name", "Ananke · " + p.Name),
            new XElement("description", $"{p.Engine} / {p.Label} / {p.Alias} on {p.Port}"),
            new XElement("executable", p.Executable), new XElement("workingdirectory", WorkDir(p)),
            new XElement("startmode", "Automatic"), new XElement("stoptimeout", $"{p.StopSeconds} sec"),
            new XElement("serviceaccount", new XElement("domain", "NT AUTHORITY"), new XElement("user", "LocalService")),
            new XElement("arguments", string.Join(" ", a)),
            new XElement("logpath", Path.Combine(root, "logs", p.Name)),
            new XElement("log", new XAttribute("mode", "roll-by-size"), new XElement("sizeThreshold", 10240), new XElement("keepFiles", p.LogFiles)),
            p.Recovery ? new XElement("onfailure", new XAttribute("action", "restart"), new XAttribute("delay", "30 sec")) : null,
            new XElement("onfailure", new XAttribute("action", "none")), new XElement("resetfailure", "1 hour"),
            new XComment("Ananke1:" + Convert.ToBase64String(JsonSerializer.SerializeToUtf8Bytes(p, Json))));
        return xml.ToString();
    }
}
