using static Ananke.Definition;

namespace Ananke;

public record PickerItem(string Name, string Path, bool Folder, long? Bytes);
public record PickerListing(string Directory, string? Parent, PickerItem[] Items);

// A picker request returns metadata for one user-selected directory only.
// It never reads model contents or adds discovered files to the inventory.
public static class FilePicker
{
    public static string ModelHome => Store.UserHome;

    public static PickerListing List(string kind, string directory, Options settings)
    {
        Require(kind is "model" or "companion" or "gufo" or "gemma" or "llama" or "directory", "Unknown file type.");
        if (string.IsNullOrWhiteSpace(directory))
            directory = kind switch
            {
                "gufo" => ConfiguredPaths(settings)["Gufo"].WorkingDirectory,
                "gemma" => ConfiguredPaths(settings)["Gufo (Gemma-4)"].WorkingDirectory,
                "llama" => ConfiguredPaths(settings)["llama.cpp"].WorkingDirectory,
                _ => string.IsNullOrWhiteSpace(settings.ModelFolder) ? ModelHome : settings.ModelFolder
            };
        if (string.IsNullOrWhiteSpace(directory)) directory = ModelHome;

        var folder = new DirectoryInfo(Path.TrimEndingDirectorySeparator(Local(directory)));
        for (var dir = folder; dir != null; dir = dir.Parent)
        {
            Require(dir.Exists, "Folder unavailable. Enter another local folder.");
            Require(!dir.Attributes.HasFlag(FileAttributes.ReparsePoint), "Choose the original folder instead of a linked folder.");
        }

        bool Accept(string name) => kind switch
        {
            "model" => name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase) && !IsCompanion(name),
            "companion" => name.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase),
            "gufo" or "gemma" => name.Equals("gufo.exe", StringComparison.OrdinalIgnoreCase),
            "llama" => name.Equals("llama-server.exe", StringComparison.OrdinalIgnoreCase),
            _ => false
        };

        var items = new List<PickerItem>();
        const FileAttributes skip = FileAttributes.Hidden | FileAttributes.System | FileAttributes.ReparsePoint;
        foreach (var item in folder.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = skip, IgnoreInaccessible = false }))
        {
            if (item is DirectoryInfo) items.Add(new(item.Name, item.FullName, true, null));
            else if (item is FileInfo file && Accept(item.Name)) items.Add(new(item.Name, item.FullName, false, file.Length));
        }
        return new(folder.FullName, folder.Parent?.FullName, items.OrderByDescending(i => i.Folder)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToArray());
    }
}
