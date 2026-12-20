using Tomlyn;
using Tomlyn.Model;
using static Ananke.Definition;

namespace Ananke;

internal static class SettingsFile
{
    public static Options Parse(string text)
    {
        var table = Toml.ToModel(text);
        string String(TomlTable t, string key) => t.TryGetValue(key, out var value)
            ? value as string ?? throw new InvalidDataException($"Invalid TOML string: {key}") : "";
        int? Context(string key)
        {
            if (!table.TryGetValue(key, out var value)) return null;
            if (value is long n && n is >= 128 and <= 4194304) return (int)n;
            throw new InvalidDataException($"Invalid context length: {key}");
        }
        var engines = new Dictionary<string, EnginePaths>();
        if (table.TryGetValue("engines", out var value))
        {
            if (value is not TomlTable entries) throw new InvalidDataException("Invalid engines table.");
            foreach (var (name, _) in Presets)
            {
                if (!entries.TryGetValue(name, out var entry)) continue;
                if (entry is not TomlTable paths) throw new InvalidDataException($"Invalid engine table: {name}");
                var configured = new EnginePaths(String(paths, "executable"), String(paths, "working_directory"));
                if (configured.Executable != "" || configured.WorkingDirectory != "") engines[name] = configured;
            }
        }
        return new(String(table, "model_folder"), Context("gufo_context"), Context("llama_context"), engines);
    }

    public static string Format(Options options)
    {
        var table = new TomlTable { ["model_folder"] = options.ModelFolder };
        if (options.GufoContext is int gufo) table["gufo_context"] = (long)gufo;
        if (options.LlamaContext is int llama) table["llama_context"] = (long)llama;
        var engines = new TomlTable();
        foreach (var (name, paths) in options.Engines ?? [])
        {
            if (paths.Executable == "" && paths.WorkingDirectory == "") continue;
            engines[name] = new TomlTable { ["executable"] = paths.Executable, ["working_directory"] = paths.WorkingDirectory };
        }
        if (engines.Count > 0) table["engines"] = engines;
        return "# Ananke configuration. Engine paths are absolute Windows paths.\n" + Toml.FromModel(table);
    }
}
