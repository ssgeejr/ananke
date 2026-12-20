using System.Xml.Linq;
using System.Xml;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Ananke.Definition;

namespace Ananke;

public record Entry(string Name, Profile? Deployed, string Service, string Revision, bool Managed, string? Issue, bool Automatic);
public record Change(Profile Profile, string? Revision, string? Preview, bool RememberEngine = false, string? Description = null);
public record Target(string Name, string Revision);
public record DescriptionChange(Target Target, string Description);
public record Options(string ModelFolder = "", int? GufoContext = null, int? LlamaContext = null,
    Dictionary<string, EnginePaths>? Engines = null, Dictionary<string, string>? Descriptions = null);

public class Store(string root, string original)
{
    public static string UserHome => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static string AppFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ananke");
    public static string ConfigFolder => Path.Combine(UserHome, "config", "ananke");
    public static string Folder => Path.Combine(ConfigFolder, "models");
    public static string Source => Path.Combine(AppFolder, "WinSW-x64.exe");
    public string Root => root;
    public string FileFor(string name, string ext)
    {
        NameCheck(name);
        return Path.Combine(root, name + ext);
    }
    public string Wrapper(string name) => FileFor(name, ".exe");
    public string XmlPath(string name) => FileFor(name, ".xml");
    public string LogFolder(string name) { NameCheck(name); return Path.Combine(root, "logs", name); }
    public string SettingsPath => Path.Combine(Path.GetDirectoryName(root)!, "config.toml");
    public Options Settings() => File.Exists(SettingsPath) ? SettingsFile.Parse(Read(SettingsPath)) : new();
    public void Initialize()
    {
        Directory.CreateDirectory(root);
        if (!File.Exists(SettingsPath)) Write(SettingsPath, SettingsFile.Format(new()), false);
    }
    public void SaveSettings(Options opt)
    {
        if (opt.ModelFolder != "") Require(Directory.Exists(Local(opt.ModelFolder)), "Model folder does not exist.");
        foreach (var ctx in new[] { opt.GufoContext, opt.LlamaContext }) Require(ctx is null or >= 128 and <= 4194304, "Invalid default context.");
        foreach (var (engine, paths) in opt.Engines ?? [])
        {
            Require(Presets.ContainsKey(engine), "Unknown engine.");
            if (paths.Executable == "" && paths.WorkingDirectory == "") continue;
            CheckEnginePaths(engine, paths);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        Write(SettingsPath, SettingsFile.Format(opt with { Descriptions = Settings().Descriptions }), true);
    }

    public void SaveDescription(DescriptionChange change)
    {
        Current(change.Target);
        SetDescription(change.Target.Name, change.Description);
    }
    void SetDescription(string name, string description)
    {
        Require(description.Length <= 4000, "Description must be at most 4000 characters.");
        var options = Settings();
        var descriptions = new Dictionary<string, string>(options.Descriptions ?? [], StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(description)) descriptions.Remove(name);
        else descriptions[name] = description.Trim();
        Directory.CreateDirectory(Path.GetDirectoryName(SettingsPath)!);
        Write(SettingsPath, SettingsFile.Format(options with { Descriptions = descriptions }), true);
    }

    public static string Read(string path)
    {
        var info = new FileInfo(path);
        Require(info.Length <= 512 * 1024 && !info.Attributes.HasFlag(FileAttributes.ReparsePoint), "Invalid or oversized configuration file.");
        return File.ReadAllText(path);
    }

    static XElement Parse(string text)
    {
        using var r = XmlReader.Create(new StringReader(text), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 524288 });
        var x = XElement.Load(r);
        Require(x.Name == "service", "Expected a WinSW service definition.");
        return x;
    }

    // External XML contributes data only. Never run imported programs, scripts or service hooks.
    public static Profile Import(string text, string name = "")
    {
        Require(text.Length <= 524288, "Settings file too large.");
        if (!text.TrimStart().StartsWith('<')) return JsonSerializer.Deserialize<Profile>(text, Json) ?? throw new InvalidDataException();
        var x = Parse(text);
        var exe = x.Element("executable")?.Value.Trim() ?? "";
        string engine = Path.GetFileName(exe).ToLowerInvariant() switch
        {
            "gufo.exe" => (x.Element("description")?.Value.StartsWith("Gufo (Gemma-4) / ", StringComparison.Ordinal) == true ||
                exe.Contains("gemma4", StringComparison.OrdinalIgnoreCase))
                ? "Gufo (Gemma-4)" : "Gufo",
            "llama-server.exe" => "llama.cpp",
            _ => throw new InvalidDataException("Unrecognized engine executable.")
        };
        var args = x.Element("arguments")?.Value ?? "";
        string Arg(string keys, string fallback = "")
        {
            var m = Regex.Match(args, "(?:^|\\s)(?:" + keys + ")\\s+(?:\"([^\"]*)\"|(\\S+))", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value + m.Groups[2].Value : fallback;
        }
        int Int(string keys, int fallback = 0) => int.TryParse(Arg(keys), out var n) ? n : fallback;
        double? Number(string keys) => double.TryParse(Arg(keys), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        var model = Arg("--model|-m");
        Require(model != "", "Missing model argument.");
        var directory = x.Element("workingdirectory")?.Value.Trim() ?? Path.GetDirectoryName(exe);
        return new Profile
        {
            Name = name,
            Label = x.Element("name")?.Value ?? "Imported",
            Engine = engine,
            Executable = exe,
            WorkingDirectory = directory,
            PathMode = "manual",
            Model = model,
            Alias = Arg("--served-model-name|--alias", name),
            Host = Arg("--host", "127.0.0.1"),
            Port = Int("--port"),
            Sessions = Int("--sessions|--parallel|--n-parallel", 1),
            Context = Int("--context|--ctx-size|-c", 32768),
            Think = Arg("--think|--reasoning", "auto"),
            Projector = Arg("--mmproj"),
            Mtp = Arg("--mtp-model"),
            Gpu = Arg("--n-gpu-layers|-ngl", "auto").Replace("-1", "all"),
            Cache = Arg("--cache-type-k", "f16"),
            Threads = Int("--threads"),
            Batch = Int("--batch-size|-b"),
            TopK = (int?)Number("--top-k"),
            Temperature = Number("--temp|--temperature"),
            TopP = Number("--top-p"),
            MinP = Number("--min-p"),
            Repeat = Number("--repeat-penalty"),
            Presence = Number("--presence-penalty"),
            DiskGiB = (int)((Number("--cache-disk-bytes") ?? 0) / 1073741824)
        };
    }

    public Entry? Lookup(string name)
    {
        NameCheck(name);
        if (!File.Exists(XmlPath(name))) return null;
        Profile? deployed = null;
        string id = "", revision = "";
        bool managed = false, automatic = false;
        var issues = new List<string>();
        try
            {
                var raw = Read(XmlPath(name));
                revision = Hash(raw);
                var x = Parse(raw);
                automatic = x.Element("startmode")?.Value == "Automatic";
                id = x.Element("id")?.Value.Trim() ?? "";
                var data = x.Nodes().OfType<XComment>().FirstOrDefault(n => n.Value.StartsWith("Ananke1:"));
                if (data != null)
                {
                    var decoded = JsonSerializer.Deserialize<Profile>(Convert.FromBase64String(data.Value[8..]), Json)!;
                    var expected = Xml(decoded, root);
                    // Recognize exact pairs created by the previous manual-start build.
                    if (!automatic) expected = expected.Replace("<startmode>Automatic</startmode>", "<startmode>Manual</startmode>");
                    managed = decoded.Name == name && expected == raw;
                    if (managed) deployed = decoded;
                }
                if (!managed) { deployed = Import(raw, name); issues.Add("External or modified XML. Read only. Copy to a new profile to manage it."); }
                if (!File.Exists(Wrapper(name))) issues.Add("Matching WinSW wrapper is missing.");
            }
            catch (Exception ex) { issues.Add("XML — " + ex.Message); }
        return new(name, deployed, id, revision, managed, issues.Count > 0 ? string.Join(" ", issues) : null, automatic);
    }

    public List<Entry> All()
    {
        var list = new List<Entry>();
        if (!Directory.Exists(root)) return list;
        foreach (var name in Directory.EnumerateFiles(root, "*.xml").Select(f => Path.GetFileNameWithoutExtension(f))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            try { if (Lookup(name) is { } e) list.Add(e); }
            catch (Exception ex) { list.Add(new(name, null, "", "", false, ex.Message, false)); }
        }
        return list;
    }

    public Entry Current(Target t)
    {
        var e = Lookup(t.Name);
        Require(e != null && e.Revision == t.Revision, "Configuration changed. Refresh and review it again.");
        return e!;
    }
    public void VerifyWrapper(string name)
    {
        Require(File.Exists(original), "Missing WinSW source — " + original);
        Require(File.Exists(Wrapper(name)) && !File.GetAttributes(Wrapper(name)).HasFlag(FileAttributes.ReparsePoint) &&
            HashFile(Wrapper(name)) == HashFile(original), "Wrapper is missing or differs from the original WinSW binary.");
    }

    public (Entry? Previous, string Xml, Weights Weights) Check(Change c)
    {
        var p = ResolvePaths(c.Profile, Settings());
        var xml = Xml(p, root);
        var prior = Lookup(p.Name);
        Require(prior?.Revision == c.Revision && prior?.Issue == null && (prior == null || prior.Name == p.Name),
            "That name is already used or the configuration changed. Choose a new name or reopen the original.");
        if (prior?.Deployed == null)
        {
            Require(!Path.Exists(Wrapper(p.Name)) && !Path.Exists(XmlPath(p.Name)), "An output path already exists.");
            Require(Windows.Registration(Id(p)) == null && !Windows.DisplayConflict(p.Name), "That Windows service name is already registered.");
        }
        else VerifyWrapper(p.Name);
        Require(File.Exists(original), "Missing original WinSW executable.");
        CheckRuntime(p);
        var weights = Inspect(p.Model);
        Require(weights.First.Equals(p.Model, StringComparison.OrdinalIgnoreCase), "Use the first shard — " + weights.First);
        if (p.Projector != "") Gguf(p.Projector);
        if (p.Mtp != "") Gguf(p.Mtp);
        return (prior, xml, weights);
    }

    static void Write(string path, string text, bool replace)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(tmp, text); File.Move(tmp, path, replace); }
        finally { File.Delete(tmp); }
    }
    public string Backup(Entry e)
    {
        var dir = Path.Combine(root, "backups", e.Name, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fffffff"));
        Directory.CreateDirectory(dir);
        foreach (var f in new[] { Wrapper(e.Name), XmlPath(e.Name) })
        {
            var target = Path.Combine(dir, Path.GetFileName(f));
            File.Copy(f, target);
            Require(HashFile(f) == HashFile(target), "Could not verify backup.");
        }
        return dir;
    }
    string InstalledHash(Entry e) => Path.Combine(root, "backups", e.Name, "installed.sha256");
    public void RecordInstallation(Entry e)
    {
        var file = InstalledHash(e);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        Write(file, e.Revision, true);
    }
    public bool NeedsReinstall(Entry e, Registration? reg) => reg != null && e.Managed &&
        (!reg.Automatic || !e.Automatic || (File.Exists(InstalledHash(e)) && Read(InstalledHash(e)) != e.Revision));

    public void Delete(Target target)
    {
        var entry = Current(target);
        Require(entry.Managed && entry.Issue == null, "Only complete Ananke pairs can be deleted.");
        Require(Windows.Registration(entry.Service) == null, "Uninstall the service before deleting it.");
        VerifyWrapper(entry.Name);
        var backup = Path.Combine(root, "backups", entry.Name, "deleted-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(backup);
        var moved = new List<(string Source, string Destination)>();
        try
        {
            foreach (var source in new[] { Wrapper(entry.Name), XmlPath(entry.Name), FileFor(entry.Name, ".verified") })
            {
                if (source.EndsWith(".verified") && !File.Exists(source)) continue;
                var destination = Path.Combine(backup, Path.GetFileName(source));
                File.Move(source, destination);
                moved.Add((source, destination));
            }
            if (Settings().Descriptions?.ContainsKey(entry.Name) == true) SetDescription(entry.Name, "");
        }
        catch
        {
            foreach (var (source, destination) in moved.AsEnumerable().Reverse())
                File.Move(destination, source);
            throw;
        }
    }

    public void Save(Change c)
    {
        Require(c.Description == null || c.Description.Length <= 4000, "Description must be at most 4000 characters.");
        var (prior, xml, _) = Check(c);
        var p = ResolvePaths(c.Profile, Settings());
        Require(c.Preview == null || c.Preview == Hash(xml), "Preview changed. Review the current XML.");
        var registration = prior == null ? null : Windows.Registration(prior.Service);
        if (prior?.Deployed != null)
        {
            Require(prior.Managed && (registration == null || Windows.Matches(this, prior, registration)), "Service registration does not match this pair.");
            Require(registration == null || registration.Status == "Stopped" || prior.Deployed.Port == p.Port, "Stop the service before changing its port.");
        }
        // Persist a selected default only when the user explicitly requests it.
        if (c.RememberEngine)
        {
            var options = Settings();
            var engines = ConfiguredPaths(options);
            engines[p.Engine] = new(p.Executable, WorkDir(p));
            SaveSettings(options with { Engines = engines });
        }
        Directory.CreateDirectory(root);
        if (prior?.Deployed != null)
        {
            if (prior.Revision == Hash(xml))
            {
                if (c.Description != null) SetDescription(p.Name, c.Description);
                return;
            }
            Backup(prior);
            if (registration != null && !File.Exists(InstalledHash(prior))) RecordInstallation(prior);
            Write(XmlPath(p.Name), xml, true);
            if (c.Description != null) SetDescription(p.Name, c.Description);
        }
        else
        {
            var exe = Wrapper(p.Name);
            var tmp = exe + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.Copy(original, tmp);
                Require(HashFile(tmp) == HashFile(original), "WinSW copy verification failed.");
                File.Move(tmp, exe);
                bool wroteXml = false;
                try
                {
                    Write(XmlPath(p.Name), xml, false);
                    wroteXml = true;
                    if (c.Description != null) SetDescription(p.Name, c.Description);
                }
                catch { if (wroteXml) File.Delete(XmlPath(p.Name)); File.Delete(exe); throw; }
            }
            finally { File.Delete(tmp); }
        }
    }
}
