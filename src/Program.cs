using System.Diagnostics;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ananke;
using static Ananke.Definition;

if (await CommandLine.Handle(args) is int exitCode)
{
    Environment.ExitCode = exitCode;
    return;
}

const string address = "http://127.0.0.1:8090";
void Open() { if (!args.Contains("--no-browser")) Process.Start(new ProcessStartInfo(address) { UseShellExecute = true }); }
using var single = new Mutex(false, @"Local\Ananke.Controller.8090", out var first);
if (!first) { Open(); return; }
try
{
    if (Ananke.Windows.Listening(8090)) throw new InvalidOperationException("Port 8090 is already in use. Ananke did not start.");
    var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions { ApplicationName = "Ananke", ContentRootPath = AppContext.BaseDirectory });
    builder.WebHost.UseKestrelCore().UseSockets().ConfigureKestrel(k =>
    {
        k.AddServerHeader = false;
        k.Limits.MaxRequestBodySize = 1024 * 1024;
        k.Listen(IPAddress.Loopback, 8090);
    });
    builder.Services.AddRouting();
    builder.Services.AddLogging();
    var app = builder.Build();
    var store = new Store(Store.Folder, Store.Source);
    store.Initialize();
    var control = new Ananke.Control(store);
    string nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    var assets = new Dictionary<string, string>();
    foreach (string asset in new[] { "index.html", "style.css", "app.js" })
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("Ananke.Web." + asset)
            ?? throw new FileNotFoundException(asset);
        using var reader = new StreamReader(stream);
        assets[asset] = reader.ReadToEnd().Replace("{{TOKEN}}", nonce);
    }
    app.Use(async (ctx, next) =>
    {
        var request = ctx.Request;
        ctx.Response.Headers["Content-Security-Policy"] = "default-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'; object-src 'none'; img-src 'self' data:";
        ctx.Response.Headers.CacheControl = "no-store";
        ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
        ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
        if (request.Host.Value != "127.0.0.1:8090" ||
            (request.Headers.Origin.Count > 0 && request.Headers.Origin != address) ||
            (request.Path.StartsWithSegments("/api") && (request.Headers["X-Ananke"] != nonce ||
                (request.Method == "POST" && (!request.HasJsonContentType() || request.Headers.Origin != address)))))
        { ctx.Response.StatusCode = 403; return; }
        try { await next(ctx); }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            ctx.Response.StatusCode = 400;
            await ctx.Response.WriteAsJsonAsync(new { error = ex.Message });
        }
    });
    app.MapGet("/", () => Results.Content(assets["index.html"], "text/html; charset=utf-8"));
    app.MapGet("/app.js", () => Results.Content(assets["app.js"], "text/javascript; charset=utf-8"));
    app.MapGet("/style.css", () => Results.Content(assets["style.css"], "text/css; charset=utf-8"));
    app.MapGet("/ananke.ico", () => Results.File(
        Assembly.GetExecutingAssembly().GetManifestResourceStream("Ananke.Assets.Ananke.ico")
        ?? throw new FileNotFoundException("Ananke.ico"), "image/x-icon"));
    app.MapGet("/api/state", () => control.Snapshot());
    app.MapGet("/api/memory", () => Ananke.Windows.Resources());
    app.MapPost("/api/{action}", async (string action, JsonElement data) =>
    {
        T Input<T>() => data.Deserialize<T>(Definition.Json) ?? throw new ArgumentException("Missing input.");
        string Field(string key) => data.GetProperty(key).GetString() ?? "";
        switch (action)
        {
            case "browse": return Results.Ok(FilePicker.List(Field("kind"), Field("directory"), store.Settings()));
            case "inspect": return Results.Ok(Inspect(Field("path")));
            case "import": return Results.Ok(Store.Import(Field("text")));
            case "preview": return Results.Ok(control.Preview(Input<Change>()));
            case "logs": return Results.Ok(new { text = control.Logs(Input<Target>()) });
            case "xml":
                var e = store.Current(Input<Target>());
                Require(e.Managed, "Only managed XML can be shown.");
                return Results.Ok(new { xml = Store.Read(store.XmlPath(e.Name)) });
        }
        Require(await control.Gate.WaitAsync(0), "Another change is in progress. Wait for it to finish.");
        try
        {
            switch (action)
            {
                case "save": store.Save(Input<Change>()); break;
                case "delete": store.Delete(Input<Target>()); break;
                case "settings": store.SaveSettings(Input<Options>()); break;
                case "description": store.SaveDescription(Input<DescriptionChange>()); break;
                case "service": return Results.Ok(await control.Run(Input<Operation>()));
                case "shutdown":
                    _ = Task.Run(async () => { await Task.Delay(500); app.Lifetime.StopApplication(); });
                    break;
                default: return Results.NotFound();
            }
            return Results.Ok(new { success = true });
        }
        finally { control.Gate.Release(); }
    });
    await app.StartAsync();
    Open();
    await app.WaitForShutdownAsync();
}
catch (Exception ex)
{
    if (args.Contains("--no-browser")) { Console.Error.WriteLine(ex); Environment.ExitCode = 1; }
    else MessageBox.Show(ex.Message, "Ananke", MessageBoxButtons.OK, MessageBoxIcon.Error);
}
