using Microsoft.AspNetCore.HttpOverrides;
using QRCoder;
using Ruota.Web.Rooms;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<RuotaOptions>(builder.Configuration.GetSection("Ruota"));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<RoomManager>();
builder.Services.AddSingleton<RoomSocketHandler>();
builder.Services.AddHostedService<RoomCleanupService>();

// Dietro Caddy: schema (https) e host originali arrivano negli header X-Forwarded-*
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

app.MapGet("/", () => Results.Redirect("/tv"));
app.MapGet("/tv", (IWebHostEnvironment env, HttpContext ctx) => Page(env, ctx, "tv.html"));
app.MapGet("/gioca", (IWebHostEnvironment env, HttpContext ctx) => Page(env, ctx, "gioca.html"));
app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

// La TV crea una stanza nuova
app.MapPost("/api/rooms", (RoomManager rooms, HttpContext ctx) =>
{
    var room = rooms.Create();
    var joinUrl = $"{ctx.Request.Scheme}://{ctx.Request.Host}/gioca?c={room.Code}";
    return Results.Ok(new { code = room.Code, joinUrl });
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

app.Run();
