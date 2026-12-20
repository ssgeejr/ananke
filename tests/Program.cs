using System.Text.Json;
using System.Xml.Linq;
using Ananke;
using static Ananke.Definition;

int passed = 0;
void Check(bool value, string title)
{
    if (!value) throw new Exception("FAILED " + title);
    Console.WriteLine("PASS " + title); passed++;
}
void Reject(Action a, string title)
{
    try { a(); }
    catch (InvalidOperationException) { Check(true, title); return; }
    catch (ArgumentException) { Check(true, title); return; }
    throw new Exception("Unexpected success: " + title);
}
var tmp = Directory.CreateTempSubdirectory("AnankeTest-");
try
{
    var wrapper = Environment.GetEnvironmentVariable("ANANKE_TEST_WRAPPER") ?? Store.Source;
    Check(File.Exists(wrapper), "WinSW fixture is available");
    Check(Store.AppFolder == Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ananke") &&
          Store.Source == Path.Combine(Store.AppFolder, "WinSW-x64.exe"), "Application and WinSW reside in Local AppData");
    var folder = Path.Combine(tmp.FullName, "empty");
    var store = new Store(folder, wrapper);
    var control = new Ananke.Control(store);
    var state = JsonSerializer.SerializeToElement(await control.Snapshot(), Json);
    Check(!Directory.Exists(folder) && state.GetProperty("items").GetArrayLength() == 0, "No first-run writes or seeded services");
    Directory.CreateDirectory(folder);
    File.WriteAllText(Path.Combine(tmp.FullName, "outside.xml"), "<service/>");
    Directory.CreateDirectory(Path.Combine(folder, "backups"));
    File.WriteAllText(Path.Combine(folder, "backups", "old.xml"), "<service/>");
    File.WriteAllText(Path.Combine(folder, "legacy.profile.json"), "{}");
    Check(store.All().Count == 0, "JSON drafts never populate the service inventory");
    File.Delete(Path.Combine(folder, "legacy.profile.json"));
    var gpu = new Ananke.Memory(20L<<30, 32L<<30, "test", 96L<<30, 1L<<30, 6L<<30);
    Check(gpu.VramFree == 95L<<30 && !gpu.ExceedsVram(60L<<30) && gpu.ExceedsVram(96L<<30), "VRAM excludes shared usage and Windows RAM");
    Check((gpu with { Dedicated = null }).VramFree == null, "No false VRAM estimate when driver counters are missing");
    Check(Ananke.Control.RegistrationSteps("reinstall", true, false).SequenceEqual(["stop","uninstall","install"]), "Re-install running service, leave stopped");
    Check(Ananke.Control.RegistrationSteps("reinstall", false, true).SequenceEqual(["uninstall","install","start"]), "Re-install stopped service with start checked");
    Check(Ananke.Control.RegistrationSteps("reinstall", true, true).SequenceEqual(["stop","uninstall","install","start"]), "Re-install and start in order");
    Check(Ananke.Control.RegistrationSteps("uninstall", true, false).SequenceEqual(["stop","uninstall"]), "Stop before uninstall");
    Check(Ananke.Control.RegistrationSteps("install", false, true).SequenceEqual(["install"]), "Install never starts");
    string f1 = Path.Combine(tmp.FullName, "weights & test-00001-of-00002.gguf");
    string f2 = f1.Replace("00001", "00002");
    string exe = Path.Combine(tmp.FullName, "gufo.exe");
    File.Copy(Environment.ProcessPath!, exe);
    File.WriteAllBytes(f1, "GGUF\x03\0\0\0"u8.ToArray());
    Reject(() => Inspect(f1), "Detect missing shard");
    File.Copy(f1, f2);
    Check(Inspect(f2).First == f1 && Inspect(f1).Size == 16, "Resolve split set from any part");
    Check(store.All().Count == 0 && !Directory.EnumerateFiles(folder).Any(), "Exclude loose files, parent configurations and backups");
    var library = Path.Combine(tmp.FullName, "Local models & files");
    Directory.CreateDirectory(library);
    string sample = Path.Combine(library, "Sample.GGUF");
    File.Copy(f1, sample);
    File.Copy(f1, Path.Combine(library, "mmproj-BF16.gguf"));
    File.Copy(f1, Path.Combine(library, "mtp-example.gguf"));
    File.WriteAllText(Path.Combine(library, "notes.txt"), "unrelated");
    var pickerOptions = new Options(ModelFolder: tmp.FullName);
    var listing = FilePicker.List("model", "", pickerOptions);
    Check(listing.Directory == tmp.FullName && listing.Items.Any(i => i.Folder && i.Path == library), "Browse opens configured starting folder");
    Check(listing.Items.Where(i => !i.Folder).Select(i => i.Path).SequenceEqual([f1, f2]), "Picker shows only GGUFs in the selected folder");
    Check(Inspect(listing.Items.Single(i => i.Path == f2).Path).First == f1, "Picking any shard resolves the whole model");
    var nested = FilePicker.List("model", library, pickerOptions);
    Check(nested.Parent == tmp.FullName && nested.Items.Single() == new PickerItem("Sample.GGUF", sample, false, 8), "Browse subfolder, omit companions and show file size");
    Check(FilePicker.List("companion", library, pickerOptions).Items.Length == 3, "Companion picker includes sidecars");
    Check(FilePicker.List("directory", tmp.FullName, pickerOptions).Items.All(i => i.Folder), "Working directory picker shows folders only");
    Check(FilePicker.List("gufo", tmp.FullName, pickerOptions).Items.Single(i => !i.Folder).Path == exe, "Manual executable picker filters by engine");
    Reject(() => FilePicker.List("model", @"\\remote\share", pickerOptions), "Disallow network paths in picker");
    Reject(() => FilePicker.List("model", library + @"\..", pickerOptions), "Reject traversal in picker");
    Reject(() => FilePicker.List("all", library, pickerOptions), "Reject unrecognized picker kinds");
    Reject(() => FilePicker.List("model", Path.Combine(library, "missing"), pickerOptions), "Report unavailable folder");
    Check(FilePicker.List("model", library, pickerOptions).Items.Length == 1 && store.All().Count == 0 && !File.Exists(store.SettingsPath), "Reopen after error without seeding inventory or settings");
    var p = new Profile { Name = "Test " + Guid.NewGuid().ToString("N")[..10], Engine = "Gufo", Model = f1, Executable = exe, Alias = "API & test", Port = 48661 };
    foreach (var bad in new[] { "..\\folder", "Lpt2", "NUL.log", "dir/file", "bad ", "bad.", "a:b", "COM1", "x%PATH%" })
        Reject(() => NameCheck(bad), "Block " + bad);
    Check(Xml(p with { Port = 8081 }, folder).Contains("--port 8081 "), "Allow Gufo on a user-selected port");
    Check(XElement.Parse(Xml(p with { Port = 80 }, folder)).Element("arguments")!.Value.Contains("--port 80 "), "Gufo accepts HTTP port 80");
    Check(XElement.Parse(Xml(p with { Port = 1 }, folder)).Element("arguments")!.Value.Contains("--port 1 "), "Allow minimum port");
    Check(XElement.Parse(Xml(p with { Port = 65535 }, folder)).Element("arguments")!.Value.Contains("--port 65535 "), "Allow maximum port");
    Reject(() => Xml(p with { Port = 0 }, folder), "Reject port zero");
    Reject(() => Xml(p with { Port = 65536 }, folder), "Reject port beyond maximum");
    Reject(() => Xml(p with { Port = 8090 }, folder), "Reserve controller port");
    var llama = p with { Engine = "llama.cpp", Executable = Path.Combine(tmp.FullName, "llama-server.exe") };
    var gemmaDirectory = Directory.CreateDirectory(Path.Combine(tmp.FullName, "gemma")).FullName;
    var gemmaExe = Path.Combine(gemmaDirectory, "gufo.exe");
    File.Copy(exe, gemmaExe);
    File.Copy(exe, llama.Executable);
    var gemma = p with { Engine = "Gufo (Gemma-4)", Executable = gemmaExe, WorkingDirectory = gemmaDirectory };
    var gemmaXml = XElement.Parse(Xml(gemma, folder));
    Check(gemmaXml.Element("executable")!.Value == gemmaExe &&
          gemmaXml.Element("workingdirectory")!.Value == gemmaDirectory &&
          gemmaXml.Element("arguments")!.Value.StartsWith("serve "), "Gemma-4 preset selects its own Gufo runtime");
    Check(Store.Import(gemmaXml.ToString()).Engine == "Gufo (Gemma-4)", "Import identifies Gemma-4 preset");
    var defaults = new Options(tmp.FullName, 16384, 8192, new()
    {
        ["Gufo"] = new(exe, tmp.FullName),
        ["Gufo (Gemma-4)"] = new(gemmaExe, gemmaDirectory),
        ["llama.cpp"] = new(llama.Executable, tmp.FullName)
    });
    Check(!File.Exists(store.SettingsPath) && store.All().Count == 0, "Read-only inventory creates no settings");
    Check(state.GetProperty("presets").EnumerateObject().All(e => e.Value.GetProperty("executable").GetString() == ""), "Fresh defaults have no machine-specific paths");
    store.Initialize();
    Check(File.Exists(store.SettingsPath) && store.All().Count == 0, "Initializes TOML but no model profiles");
    Check(store.Settings().Engines!.Count == 0 && !File.ReadAllText(store.SettingsPath).Contains("[engines"), "New installation contains no configured engines");
    store.SaveSettings(defaults);
    Check(File.ReadAllText(store.SettingsPath).Contains("[engines.") && store.Settings().Engines!["Gufo (Gemma-4)"] == defaults.Engines!["Gufo (Gemma-4)"], "TOML persists all engine defaults");
    Check(store.Settings().ModelFolder == tmp.FullName && store.Settings().GufoContext == 16384 && store.Settings().LlamaContext == 8192, "TOML round-trips settings");
    store.SaveSettings(defaults with { Engines = new() { ["Gufo"] = defaults.Engines!["Gufo"] } });
    Check(store.Settings().Engines!.Count == 1 && !File.ReadAllText(store.SettingsPath).Contains("llama.cpp"), "Deleting engine removes its TOML section");
    store.SaveSettings(defaults);
    state = JsonSerializer.SerializeToElement(await control.Snapshot(), Json);
    foreach (var profile in new[] { p, gemma, llama })
    {
        var engine = profile.Engine;
        var (binary, directory) = defaults.Engines![engine];
        var preset = state.GetProperty("presets").GetProperty(engine);
        Check(preset.GetProperty("executable").GetString() == binary &&
              preset.GetProperty("workingDirectory").GetString() == directory, engine + " UI path preset");
        var fresh = profile with { Executable = "" };
        var standard = XElement.Parse(Xml(ResolvePaths(fresh, store.Settings()), folder));
        Check(standard.Element("executable")!.Value == binary && standard.Element("workingdirectory")!.Value == directory,
            engine + " supplies both user-configured paths");
        var manual = profile with { PathMode = "manual", WorkingDirectory = folder };
        var alternate = XElement.Parse(Xml(manual, folder));
        Check(alternate.Element("executable")!.Value == profile.Executable && alternate.Element("workingdirectory")!.Value == folder,
            engine + " manual paths are independent");
        var remembered = ResolvePaths(fresh, store.Settings());
        var changedDefaults = new Options(Engines: new() { [engine] = new(exe, folder) });
        Check(ResolvePaths(remembered, changedDefaults) == remembered, engine + " deployed paths remain stable across settings changes");
        var imported = Store.Import(alternate.ToString());
        Check(imported.PathMode == "manual" && imported.WorkingDirectory == folder, engine + " import retains manual directory");
    }
    Reject(() => Xml(p with { PathMode = "manual", WorkingDirectory = "" }, folder), "Require explicit manual directory");
    Reject(() => store.Check(new(p with { PathMode = "manual", WorkingDirectory = Path.Combine(folder, "absent") }, null, null)), "Reject missing working directory");
    Reject(() => Xml(p with { PathMode = "manual", WorkingDirectory = @"..\outside" }, folder), "Reject relative working directory");
    Reject(() => Xml(p with { PathMode = "other" }, folder), "Reject unsupported path mode");
    Check(File.Exists(store.SettingsPath) && store.All().Count == 0, "Settings never seed model inventory");
    Check(Xml(llama with { Port = 8080 }, folder).Contains("--port 8080 "), "Allow llama.cpp on a user-selected port");
    Check(XElement.Parse(Xml(llama with { Port = 80 }, folder)).Element("arguments")!.Value.Contains("--port 80 "), "llama.cpp accepts HTTP port 80");
    Check(Xml(llama with { Port = 8081 }, folder).Contains("--port 8081 "), "Allow any llama.cpp model on port 8081");
    Check(Xml(llama, folder).Contains("--alias") && !Xml(llama, folder).Contains("--sessions"), "Separate engine argument formats");
    Reject(() => Xml(p with { Extra = "--port 4422" }, folder), "Block conflicting flags");
    Reject(() => Xml(p with { Extra = "--max-tokens 10 & whoami" }, folder), "Allow only supported tokens");
    var change = new Change(p, null, null);
    string xml = Xml(p, folder);
    var preview = JsonSerializer.SerializeToElement(control.Preview(change), Json);
    Check(preview.GetProperty("xml").GetString() == xml && store.All().Count == 0, "Preview writes nothing");
    Console.WriteLine(preview.GetProperty("mem"));
    var x = XElement.Parse(xml);
    Check(x.Element("workingdirectory")!.Value == tmp.FullName && x.Element("arguments")!.Value.Contains('"' + f1 + '"') && xml.Contains("&amp;"), "Working directory, quoting and escaping");
    Check(x.Element("startmode")?.Value == "Automatic", "Automatic WinSW startup");
    Reject(() => store.Save(change with { Preview = "wrong" }), "Reject stale preview");
    store.Save(change);
    var e = store.All().Single();
    Check(Directory.GetFiles(folder).Length == 2 && e.Automatic && e.Managed && e.Deployed == p && e.Issue == null, "One save creates exactly the managed automatic pair");
    store.SaveDescription(new(new(e.Name, e.Revision), "Security research\nhttps://example.com/model"));
    Check(store.Settings().Descriptions![e.Name] == "Security research\nhttps://example.com/model" &&
          store.All().Single().Revision == e.Revision, "Description persists in TOML without modifying service XML");
    store.SaveSettings(defaults);
    Check(store.Settings().Descriptions!.ContainsKey(e.Name), "Saving engine settings preserves descriptions");
    Ananke.Windows.PrepareServiceAccess(store, e);
    Check(Directory.Exists(store.LogFolder(e.Name)) &&
          File.Exists(store.Wrapper(e.Name)) && store.All().Single().Revision == e.Revision,
          "Prepare LocalService access within isolated fixture without changing the pair");
    var restarted = new Ananke.Control(new Store(folder, wrapper));
    var restored = JsonSerializer.SerializeToElement(await restarted.Snapshot(), Json).GetProperty("items").EnumerateArray().Single();
    Check(restored.GetProperty("entry").GetProperty("deployed").Deserialize<Profile>(Json) == p &&
          restored.GetProperty("live").GetProperty("status").GetString() == "Not installed", "Saved pair survives a controller restart");
    restarted.Preview(new(p, e.Revision, null));
    Check(store.All().Single().Revision == e.Revision, "Preview leaves saved service files alone");
    Reject(() => store.Save(change), "Reject stale write");
    Check(File.ReadAllText(store.XmlPath(p.Name)) == xml && HashFile(store.Wrapper(p.Name)) == HashFile(wrapper), "Byte-identical WinSW copy and exact XML");
    Check((await control.Probe(e)).Status == "Not installed", "Creation does not register or launch");
    var statusInfo = new System.Diagnostics.ProcessStartInfo(store.Wrapper(e.Name), "status")
    {
        WorkingDirectory = folder,
        UseShellExecute = false,
        CreateNoWindow = true,
        RedirectStandardOutput = true,
        RedirectStandardError = true
    };
    using (var proc = System.Diagnostics.Process.Start(statusInfo)!)
    {
        var stdout = await proc.StandardOutput.ReadToEndAsync();
        var stderr = await proc.StandardError.ReadToEndAsync();
        await proc.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
        Console.WriteLine("WinSW status: " + stdout.Trim() + " " + stderr.Trim());
        Check(stdout.Contains("NonExistent", StringComparison.OrdinalIgnoreCase), "WinSW reads the generated XML without installation");
    }
    Reject(() => store.Save(new(p with { Name = p.Name.ToUpperInvariant() }, null, null)), "Block Windows case collision");
    var registration = new Registration(store.Wrapper(e.Name), "Stopped", @"NT AUTHORITY\LocalService", true);
    store.RecordInstallation(e);
    store.Save(new(p with { Sessions = 2 }, e.Revision, null));
    e = store.All().Single();
    Check(e.Deployed?.Sessions == 2 && store.NeedsReinstall(e, registration), "Edit writes XML and flags installation drift");
    Check(File.ReadAllText(Directory.GetFiles(Path.Combine(folder, "backups", e.Name), "*.xml", SearchOption.AllDirectories).Single()) == xml, "Save keeps prior XML");
    store.RecordInstallation(e);
    Check(!store.NeedsReinstall(e, registration) && store.NeedsReinstall(e, registration with { Automatic = false }), "Fresh install clears drift, manual startup requires re-installation");
    File.WriteAllText(store.XmlPath(p.Name), xml.Replace(">Automatic<", ">Manual<"));
    e = store.All().Single();
    Check(e.Managed && !e.Automatic, "Previous manual pair remains manageable");
    store.Save(new(p, e.Revision, null));
    e = store.All().Single();
    Check(e.Automatic && File.ReadAllText(store.XmlPath(p.Name)) == xml, "Save upgrades manual startup without changing engine arguments");
    string backup = store.Backup(e);
    Check(Directory.GetFiles(backup).Length == 2 && store.All().Count == 1, "Back up both files outside inventory");
    File.WriteAllText(store.XmlPath(p.Name), xml.Replace("--sessions 1", "--sessions 2"));
    Check(!store.All().Single().Managed, "Modified XML cannot trigger service actions");
    Reject(() => store.Delete(new(p.Name, store.All().Single().Revision)), "Deletion rejects modified XML");
    File.WriteAllText(store.XmlPath(p.Name), xml);
    e = store.All().Single();
    File.WriteAllText(store.FileFor(e.Name, ".verified"), e.Revision);
    Reject(() => store.Delete(new(e.Name, "stale")), "Deletion rejects stale revision");
    store.Delete(new(e.Name, e.Revision));
    Check(!store.Settings().Descriptions!.ContainsKey(e.Name), "Deleting a model removes its description");
    Check(store.All().Count == 0 && !File.Exists(store.Wrapper(e.Name)) &&
          !File.Exists(store.FileFor(e.Name, ".verified")), "Delete removes pair and verification stamp from inventory");
    var deleted = Directory.GetDirectories(Path.Combine(folder, "backups", e.Name), "deleted-*").Single();
    Check(File.ReadAllText(Path.Combine(deleted, e.Name + ".xml")) == xml &&
          HashFile(Path.Combine(deleted, e.Name + ".exe")) == HashFile(wrapper) && File.Exists(f1),
          "Deletion archives pair and preserves weights");
    var other = new Store(Path.Combine(tmp.FullName, "independent", "models"), wrapper);
    Check(other.All().Count == 0, "Another root cannot inherit models or configuration");
    Check(!Directory.Exists(other.Root), "Empty reads leave folder absent");
    Console.WriteLine($"{passed} checks passed.");
}
finally { tmp.Delete(true); }
