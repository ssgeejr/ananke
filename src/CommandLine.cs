using System.Reflection;
using System.Runtime.InteropServices;

namespace Ananke;

internal static class CommandLine
{
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(uint processId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int standardHandle);

    internal static string Version =>
        Assembly.GetExecutingAssembly().GetName().Version!.ToString(3);

    // WinExe has no console when launched from Explorer. Command-line invocations
    // attach to the caller's console while preserving redirected output.
    private static void AttachOutput()
    {
        var output = GetStdHandle(-11);
        if (output == IntPtr.Zero || output == new IntPtr(-1))
            AttachConsole(uint.MaxValue);
    }

    internal static async Task<int?> Handle(string[] args)
    {
        if (args.Length == 0 || args.SequenceEqual(new[] { "--no-browser" }))
            return null;

        AttachOutput();
        if (args.Length != 1)
        {
            Console.Error.WriteLine("Unknown arguments. Use --help.");
            return 2;
        }

        switch (args[0])
        {
            case "--help":
            case "-h":
                Console.WriteLine($"""
                    Ananke {Version}
                    Windows model service controller

                    Ananke.exe                Open the local controller
                    Ananke.exe --no-browser   Run the controller without opening a browser
                    Ananke.exe --version     Display the application version
                    Ananke.exe --status      Display local configuration and service status
                    Ananke.exe --help        Display this help

                    Management UI: http://127.0.0.1:8090/
                    """);
                return 0;
            case "--version":
            case "-v":
                Console.WriteLine($"Ananke {Version}");
                return 0;
            case "--status":
                try
                {
                    var store = new Store(Store.Folder, Store.Source);
                    var control = new Control(store);
                    Console.WriteLine($"Ananke {Version}");
                    Console.WriteLine($"Configuration directory: {Store.Folder}");
                    Console.WriteLine($"Settings: {store.SettingsPath}");
                    Console.WriteLine($"Management port 8090: {(Windows.Listening(8090) ? "Listening" : "Free")}");
                    Console.WriteLine($"WinSW: {(File.Exists(Store.Source) ? "Present" : "Missing")} ({Store.Source})");
                    var entries = store.All();
                    Console.WriteLine($"Configured models: {entries.Count}");
                    foreach (var entry in entries)
                    {
                        var live = await control.Probe(entry);
                        Console.WriteLine($"  {entry.Name}: {live.Status}");
                    }
                    return 0;
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine(ex.Message);
                    return 1;
                }
            default:
                Console.Error.WriteLine("Unknown argument. Use --help.");
                return 2;
        }
    }
}
