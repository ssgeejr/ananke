using System.Text.Json;
using System.Text.RegularExpressions;
using System.Collections.Concurrent;
using static Ananke.Definition;

namespace Ananke;

public record Activity(int Active, int Queued);
public record Live(string Status, string? Actual = null, Activity? Activity = null, bool Installed = false, bool Owned = false, string? Note = null);
public record Operation(string Action, Target Target, Target? Previous = null, bool Wait = false, bool Override = false, bool AllowMemory = false, bool StartAfter = false);
public record ProgressInfo(string Step, DateTime Since);

public class Control(Store store)
{
    static readonly HttpClient Http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
    { Timeout = TimeSpan.FromSeconds(3), MaxResponseContentBufferSize = 1_048_576 };
    readonly ConcurrentDictionary<int, ProgressInfo> progress = new();
    public readonly SemaphoreSlim Gate = new(1, 1);
    readonly ConcurrentDictionary<string, string> failures = new(StringComparer.OrdinalIgnoreCase);

    static async Task<Activity?> Traffic(int port)
    {
        try
        {
            var metrics = await Http.GetStringAsync($"http://127.0.0.1:{port}/metrics");
            int? Read(string keys)
            {
                var ms = Regex.Matches(metrics, @"(?m)^(?:llamacpp|gufo)[_:](?:" + keys + @")(?:\{[^}\r\n]*\})?[ \t]+(\d+)(?:\.0+)?[ \t]*\r?$");
                return ms.Count == 0 ? null : ms.Sum(m => int.Parse(m.Groups[1].Value));
            }
            var active = Read("requests_processing|requests_active|active_requests|sessions_active");
            var queued = Read("requests_deferred|requests_queued|queued_requests|requests_pending|pending_requests");
            if (active.HasValue && queued.HasValue) return new(active.Value, queued.Value);
        }
        catch { }
        return null;
    }
    public async Task<Live> Probe(Entry e)
    {
        var p = e.Deployed;
        if (p == null) return new(e.Issue == null ? "Saved" : "Unknown");
        var reg = Windows.Registration(e.Service);
        if (e.Issue != null || !e.Managed || (reg != null && !Windows.Matches(store, e, reg)))
            return new("Unknown", Installed: reg != null, Note: e.Issue ?? "Service registration mismatch.");
        if (reg == null) return new("Not installed");
        if (reg.Status == "Stopped") return failures.TryGetValue(e.Name, out var why) ? new("Failed", Installed: true, Note: why) : new("Stopped", Installed: true);
        if (reg.Status == "StopPending") return new("Stopping", Installed: true);
        if (reg.Status == "StartPending") return new("Starting", Installed: true);
        if (reg.Status != "Running" || !Windows.Owns(e.Service, p.Port)) return new("Unknown", Installed: true, Note: "Waiting for a listener owned by this service.");
        try
        {
            string url = $"http://127.0.0.1:{p.Port}";
            var health = Http.GetStringAsync(url + (IsGufo(p) ? "/ready" : "/health"));
            var model = Http.GetStringAsync(url + "/v1/models");
            var activity = Traffic(p.Port);
            await Task.WhenAll(health, model, activity);
            using var info = JsonDocument.Parse(await model);
            using var ready = JsonDocument.Parse(await health);
            string? actual = info.RootElement.GetProperty("data")[0].GetProperty("id").GetString();
            bool success = ready.RootElement.GetProperty("status").GetString() == (IsGufo(p) ? "ready" : "ok") && actual == p.Alias;
            return new(success ? "Ready" : "Unknown", actual, await activity, true, true, success ? null : "Check readiness and the served model ID.");
        }
        catch { return new("Unknown", Installed: true, Owned: true, Note: "Could not confirm readiness and model identity."); }
    }
    public async Task<object> Snapshot()
    {
        var entries = store.All();
        var selections = entries.Where(e => e.Managed && e.Deployed != null)
            .GroupBy(e => e.Deployed!.Port)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(e => File.GetLastWriteTimeUtc(store.FileFor(e.Name, ".verified"))).First().Name);
        var items = await Task.WhenAll(entries.Select(async entry =>
        {
            var live = await Probe(entry);
            var port = entry.Deployed?.Port ?? 0;
            var busy = progress.GetValueOrDefault(port);
            var verified = false;
            if (entry.Managed && entry.Deployed != null)
            {
                var stamp = store.FileFor(entry.Name, ".verified");
                verified = live.Status == "Ready" || (File.Exists(stamp) && Store.Read(stamp) == entry.Revision);
            }
            var registration = live.Installed ? Windows.Registration(entry.Service) : null;
            var reinstall = store.NeedsReinstall(entry, registration);
            return new { entry, live, busy, verified, reinstall, automatic = registration?.Automatic, selected = selections.GetValueOrDefault(port) == entry.Name };
        }));
        return new
        {
            folder = store.Root,
            items,
            settings = store.Settings(),
            presets = Presets,
            memory = entries.Count == 0 ? null : Windows.Resources(),
            time = DateTimeOffset.Now,
            occupied = entries.Where(e => e.Deployed != null).Select(e => e.Deployed!.Port).Distinct().Where(Windows.Listening).ToArray()
        };
    }

    public object Preview(Change c)
    {
        var (prior, xml, weights) = store.Check(c);
        var p = c.Profile;
        var mem = Windows.Resources();
        var warnings = new List<string>();
        if (Windows.Listening(p.Port)) warnings.Add("Port in use. Stop its owner or switch through Running before starting.");
        if (mem.ExceedsVram(weights.Size)) warnings.Add("Model weights exceed currently free VRAM. Check offload and cache settings.");
        if (mem.VramFree == null) warnings.Add("GPU memory counters unavailable. VRAM fit could not be checked.");
        if (p.Host != "127.0.0.1") warnings.Add("The model API will bind to all IPv4 interfaces.");
        if (prior?.Deployed != null) warnings.Add("Save backs up the pair and updates its XML. Use Re-Install to apply changes to an installed service.");
        return new { xml, preview = Hash(xml), wrapper = store.Wrapper(p.Name), destination = store.XmlPath(p.Name), weights, mem, warnings };
    }

    static async Task Until(Func<Task<bool>> check, int seconds, string message)
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        while (timer.Elapsed.TotalSeconds < seconds)
        {
            if (await check()) return;
            await Task.Delay(1000);
        }
        throw new TimeoutException(message);
    }

    async Task Start(Entry e)
    {
        var p = e.Deployed!;
        Require(!Windows.Listening(p.Port), "Port still occupied. No service was started.");
        await Windows.ServiceAction(store, e, "start");
        await Until(async () => (await Probe(e)).Status == "Ready", 240, "Readiness or model identity check timed out.");
        failures.TryRemove(e.Name, out _);
        try { File.WriteAllText(store.FileFor(e.Name, ".verified"), e.Revision); } catch (IOException) { }
    }

    async Task Stop(Entry e)
    {
        var p = e.Deployed!;
        await Windows.ServiceAction(store, e, "stop");
        await Until(() => Task.FromResult(Windows.Registration(e.Service)?.Status == "Stopped" && !Windows.Listening(p.Port)),
            p.StopSeconds + 30, "Service did not stop or the port is still occupied.");
    }

    static void ValidateFiles(Profile p)
    {
        CheckRuntime(p);
        Inspect(p.Model);
        if (p.Projector != "") Gguf(p.Projector);
        if (p.Mtp != "") Gguf(p.Mtp);
    }

    public static string[] RegistrationSteps(string action, bool running, bool startAfter) => action switch
    {
        "install" when !running => ["install"],
        "uninstall" => running ? ["stop", "uninstall"] : ["uninstall"],
        "reinstall" => [..(running ? new[] { "stop" } : Array.Empty<string>()), "uninstall", "install",
                        ..(startAfter ? new[] { "start" } : Array.Empty<string>())],
        _ => throw new InvalidOperationException("Invalid registration action.")
    };

    static void CheckVram(Profile p, bool allowMemory)
    {
        var size = Inspect(p.Model).Size;
        if (allowMemory) return;
        var memory = Windows.Resources();
        Require(!memory.ExceedsVram(size), "Weights exceed currently free VRAM. Review GPU usage and confirm the override to proceed.");
    }

    async Task Register(Entry e, bool install)
    {
        var reg = Windows.Registration(e.Service);
        Require(install ? reg == null : reg?.Status == "Stopped", "Registration changed. Refresh before continuing.");
        if (install)
        {
            Require(!Windows.DisplayConflict(e.Name), "Service name is already in use.");
        }
        await Windows.ServiceAction(store, e, install ? "install" : "uninstall");
        await Until(() =>
        {
            var current = Windows.Registration(e.Service);
            return Task.FromResult(install ? Windows.Matches(store, e, current) && current is { Automatic: true, Status: "Stopped" }
                : current == null);
        }, 20, "Registration change not confirmed. Refresh to check Windows service status.");
        if (install) store.RecordInstallation(e);
        failures.TryRemove(e.Name, out _);
    }

    async Task CheckIdle(Entry old, Operation op)
    {
        var port = old.Deployed!.Port;
        async Task<bool> Idle()
        {
            if (Windows.Listening(port)) Require(Windows.Owns(old.Service, port), "Another process owns this port.");
            var live = await Probe(old);
            return live.Activity is { Active: 0, Queued: 0 };
        }
        if (!await Idle() && !op.Override)
        {
            Require(op.Wait, "Requests are active or unknown. Wait for idle or confirm interruption.");
            await Until(Idle, 120, "Activity is still busy or unknown. Nothing was stopped.");
        }
    }

    public async Task<object> Run(Operation op)
    {
        var e = store.Current(op.Target);
        Require(e.Managed && e.Issue == null && e.Deployed != null, "Create a valid service pair first.");
        var p = e.Deployed!;
        var port = p.Port;
        var began = DateTime.UtcNow;
        string step = "";
        void Step(string s) { step = s; progress[port] = new(s, began); }
        Entry? old = null;
        bool stopped = false, starting = false;
        try
        {
            Step("Checking configuration");
            Require(op.Action is "install" or "uninstall" or "reinstall" or "start" or "stop" or "restart" or "switch", "Unknown service action.");
            store.VerifyWrapper(e.Name);
            var reg = Windows.Registration(e.Service);
            if (op.Action == "install") Require(reg == null && !Windows.DisplayConflict(e.Name), "Service already registered.");
            else Require(Windows.Matches(store, e, reg), "Service is not installed or has a different registration.");
            if (op.Action is "install" or "uninstall" or "reinstall")
            {
                Require(reg == null || reg.Status is "Stopped" or "Running", "Wait for the service to finish its current operation.");
                var steps = RegistrationSteps(op.Action, reg?.Status == "Running", op.StartAfter);
                if (steps.Contains("install"))
                {
                    ValidateFiles(p);
                    Directory.CreateDirectory(store.LogFolder(e.Name));
                    if (p.DiskGiB > 0) Directory.CreateDirectory(Path.Combine(store.Root, "cache", p.Name));
                }
                if (steps.Contains("start") && reg?.Status == "Stopped")
                {
                    Require(!Windows.Listening(port), "Another application owns this port.");
                    CheckVram(p, op.AllowMemory);
                }
                store.Backup(e);
                foreach (var action in steps)
                {
                    Step(action + " " + e.Name);
                    if (action == "stop")
                    {
                        await CheckIdle(e, op);
                        await Stop(e);
                    }
                    else if (action == "start")
                    {
                        CheckVram(p, op.AllowMemory);
                        starting = true;
                        await Start(e);
                        starting = false;
                    }
                    else
                    {
                        if (action == "install" && !e.Automatic)
                        {
                            store.Save(new(p, e.Revision, null));
                            e = store.Lookup(e.Name)!;
                        }
                        await Register(e, action == "install");
                    }
                }
                return new { message = op.Action switch {
                    "uninstall" => "Uninstalled. The service files were kept.",
                    "reinstall" when op.StartAfter => "Re-installed and ready · " + p.Alias,
                    "reinstall" => "Re-installed. The service is stopped.",
                    _ => "Installed. The service is stopped."
                }};
            }
            if (op.Action is "start" or "switch") Require(reg?.Status == "Stopped", "The target must be stopped.");
            if (op.Action is "stop" or "restart") old = e;
            if (op.Action == "switch")
            {
                old = store.Current(op.Previous ?? throw new ArgumentException("Choose the current service."));
                Require(old.Managed && old.Issue == null && old.Name != e.Name && old.Deployed?.Port == port, "Incompatible switch.");
            }
            if (op.Action != "stop")
            {
                ValidateFiles(p);
                Require(!store.NeedsReinstall(e, reg), "Re-Install to apply the saved XML before starting.");
                if (old == null) Require(!Windows.Listening(port), "Another application owns this port.");
            }
            if (old != null)
            {
                store.VerifyWrapper(old.Name);
                Require(Windows.Matches(store, old, Windows.Registration(old.Service)) && Windows.Registration(old.Service)?.Status == "Running",
                    "The current service changed. Refresh first.");
                Step("Checking active and queued requests");
                await CheckIdle(old, op);
                store.Backup(old);
                Step("Stopping " + old.Name);
                await Stop(old); stopped = true;
                if (op.Action == "stop") return new { message = "Service stopped." };
            }
            if (e != old) store.Backup(e);
            Step("Checking available VRAM");
            CheckVram(p, op.AllowMemory);
            Step("Starting " + e.Name);
            starting = true;
            await Start(e);
            starting = false;
            return new { message = "Ready · " + p.Alias };
        }
        catch (Exception ex)
        {
            var message = step + " — " + ex.Message;
            if (starting || stopped)
            {
                Step("Checking recovery");
                failures[e.Name] = message;
                try
                {
                    if (starting && Windows.Registration(e.Service)?.Status == "Running") await Stop(e);
                    if (stopped && old != null)
                    {
                        // Switching never overwrites the original pair. Revalidate it before recovery.
                        await Start(old);
                        message += " Restored " + old.Name + ".";
                    }
                    else message += " The model did not start successfully.";
                }
                catch (Exception recovery) { message += " Recovery failed — " + recovery.Message; }
            }
            throw new InvalidOperationException(message, ex);
        }
        finally { progress.TryRemove(port, out _); }
    }

    public string Logs(Target t)
    {
        var e = store.Current(t);
        Require(e.Managed, "Logs are available for managed pairs.");
        var folder = store.LogFolder(e.Name);
        if (!Directory.Exists(folder)) return "";
        var lines = new List<string>();
        foreach (var path in Directory.EnumerateFiles(folder, "*.log").OrderByDescending(File.GetLastWriteTimeUtc).Take(4))
        {
            if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint)) continue;
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            file.Seek(Math.Max(0, file.Length - 24000), SeekOrigin.Begin);
            using var reader = new StreamReader(file);
            lines.Add(Path.GetFileName(path) + "\n" + reader.ReadToEnd());
        }
        return string.Join("\n\n", lines);
    }
}
