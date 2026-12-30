using System.Diagnostics;
using Microsoft.AspNetCore.HttpOverrides;
using QRCoder;
using Ruota.Web;
using Ruota.Web.Rooms;

// Controllo di salute del container: interroga il server già avviato ed esce (vedi Dockerfile)
if (args is ["--health", var healthUrl])
{
    try
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        return (await client.GetAsync(healthUrl)).IsSuccessStatusCode ? 0 : 1;
    }
    catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
    {
        return 1;
    }
}

// Attivo solo nell'eseguibile unico per Windows e macOS (vedi Ruota.Web.csproj)
var desktop = AppContext.TryGetSwitch("Ruota.Desktop", out var isDesktop) && isDesktop;
if (desktop) Console.OutputEncoding = System.Text.Encoding.UTF8; // accenti leggibili nella finestra

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    // Pagine e impostazioni stanno dove l'eseguibile si estrae, non nella cartella da cui è avviato
    ContentRootPath = desktop ? AppContext.BaseDirectory : null,
});

builder.Services.Configure<RuotaOptions>(builder.Configuration.GetSection("Ruota"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RoomManager>();
builder.Services.AddSingleton<RoomSocketHandler>();
builder.Services.AddHostedService<RoomCleanupService>();

// Dietro un proxy: schema (https) e host originali arrivano negli header X-Forwarded-*. Valgono solo da questo
// stesso computer; in un container li abilita ASPNETCORE_FORWARDEDHEADERS_ENABLED (vedi compose.proxy.yaml)
builder.Services.Configure<ForwardedHeadersOptions>(o =>
    o.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto | ForwardedHeaders.XForwardedHost);

var app = builder.Build();

app.UseForwardedHeaders();
app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(10) });

// no-cache: dopo un aggiornamento TV e telefoni non devono usare file vecchi
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => ctx.Context.Response.Headers.CacheControl = "no-cache",
});

IResult Page(IWebHostEnvironment env, HttpContext ctx, string file)
{
    ctx.Response.Headers.CacheControl = "no-cache";
    return Results.File(Path.Combine(env.WebRootPath, file), "text/html; charset=utf-8");
}

app.MapGet("/", (IWebHostEnvironment env, HttpContext ctx) => Page(env, ctx, "home.html"));
app.MapGet("/tv", (IWebHostEnvironment env, HttpContext ctx) =>
{
    // Da "localhost" il QR porterebbe ogni telefono a se stesso: si passa all'indirizzo di rete del PC
    if (LanAddress.IsLoopbackHost(ctx.Request.Host.Host)
        && LanAddress.OpenPort(app.Urls) is { } port
        && LanAddress.Find() is { } ip)
    {
        return Results.Redirect($"http://{ip}:{port}/tv{ctx.Request.QueryString}");
    }

    return Page(env, ctx, "tv.html");
});
app.MapGet("/gioca", (IWebHostEnvironment env, HttpContext ctx) => Page(env, ctx, "gioca.html"));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// La TV crea una stanza nuova
app.MapPost("/api/rooms", (RoomManager rooms, HttpContext ctx) =>
{
    var room = rooms.Create();
    var joinUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}/gioca?c={room.Code}";
    return Results.Ok(new { code = room.Code, joinUrl });
});

// Animali della stanza: la pagina d'ingresso mostra quali sono ancora liberi
app.MapGet("/api/rooms/{code}/avatars", (string code, RoomManager rooms, HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    return rooms.Get(code) is { } room ? Results.Ok(room.AvatarChoices()) : Results.NotFound();
});

// QR code del link d'ingresso, in SVG
app.MapGet("/api/rooms/{code}/qr.svg", (string code, RoomManager rooms, HttpContext ctx) =>
{
    var room = rooms.Get(code);
    if (room is null) return Results.NotFound();
    var joinUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}/gioca?c={room.Code}";
    using var generator = new QRCodeGenerator();
    using var data = generator.CreateQrCode(joinUrl, QRCodeGenerator.ECCLevel.M);
    var svg = new SvgQRCode(data).GetGraphic(10, "#000000", "#ffffff");
    return Results.Text(svg, "image/svg+xml");
});

app.Map("/ws", (HttpContext ctx, RoomSocketHandler handler) => handler.HandleAsync(ctx));

app.Lifetime.ApplicationStarted.Register(() =>
{
    if (LanAddress.OpenPort(app.Urls) is { } port && LanAddress.Find() is { } ip)
        app.Logger.LogInformation("Da tutti i dispositivi della rete: http://{Ip}:{Port}", ip, port);

    if (desktop && app.Configuration.GetValue("Ruota:OpenBrowser", true) && LanAddress.OpenPort(app.Urls) is { } localPort)
    {
        try
        {
            Process.Start(new ProcessStartInfo($"http://localhost:{localPort}/tv") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            app.Logger.LogWarning(ex, "Browser non aperto: apri a mano http://localhost:{Port}/tv", localPort);
        }
    }
});

try
{
    app.Run();
    return 0;
}
catch (IOException ex) when (desktop)
{
    // Di solito la porta è occupata perché il gioco è già aperto: senza pausa la finestra sparirebbe subito
    Console.Error.WriteLine($"Avvio non riuscito: {ex.Message}");
    Console.Error.WriteLine("Il gioco è già aperto in un'altra finestra? Premi Invio per chiudere.");
    Console.ReadLine();
    return 1;
}
