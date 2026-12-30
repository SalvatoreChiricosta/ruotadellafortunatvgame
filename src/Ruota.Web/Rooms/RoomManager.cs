using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;
using Ruota.Engine;

namespace Ruota.Web.Rooms;

public sealed class RuotaOptions
{
    /// <summary>Titolo mostrato sulla TV e nelle pagine.</summary>
    public string Title { get; set; } = "La Ruota";

    public string PhrasesPath { get; set; } = "frasi/frasi-it.json";

    /// <summary>Secondi a disposizione per risolvere il round finale.</summary>
    public int FinalSeconds { get; set; } = 30;

    /// <summary>Triplete: secondi tra una casella scoperta e la successiva.</summary>
    public double TripleteLetterSeconds { get; set; } = 1.5;

    /// <summary>Triplete: secondi per rispondere dopo la prenotazione.</summary>
    public double TripleteAnswerSeconds { get; set; } = 30;

    /// <summary>Ore di inattività dopo le quali una stanza viene eliminata.</summary>
    public int RoomIdleHours { get; set; } = 6;
}

/// <summary>Elenco delle stanze attive, ognuna con un codice di 4 lettere.</summary>
public sealed class RoomManager
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ";

    private readonly ConcurrentDictionary<string, Room> _rooms = new();
    private readonly IReadOnlyList<PhraseEntry> _phrases;
    private readonly IReadOnlyList<Triplet> _triplets;
    private readonly RuotaOptions _options;
    private readonly TimeProvider _time;
    private readonly IRandomSource _random = new SecureRandomSource();

    public RoomManager(IOptions<RuotaOptions> options, IHostEnvironment env, TimeProvider time, ILogger<RoomManager> logger)
    {
        _options = options.Value;
        _time = time;

        var path = Path.IsPathRooted(_options.PhrasesPath)
            ? _options.PhrasesPath
            : Path.Combine(AppContext.BaseDirectory, _options.PhrasesPath);
        var json = File.ReadAllText(path);
        var triplets = PhraseLoader.LoadTriplets(json);
        _triplets = triplets.Where(PhraseLoader.IsValid).ToArray();
        foreach (var t in triplets.Except(_triplets)) logger.LogWarning("Terzetto scartato (servono tre frasi che entrano nel tabellone): {Theme}", t.Theme);
        var all = PhraseLoader.Load(json);
        var invalid = PhraseLoader.Invalid(all);
        foreach (var p in invalid) logger.LogWarning("Frase scartata (non entra nel tabellone): {Text}", p.Text);
        _phrases = all.Except(invalid).ToArray();
        logger.LogInformation("Caricate {Count} frasi da {Path}", _phrases.Count, path);
    }

    public Room Create()
    {
        while (true)
        {
            var code = string.Create(4, 0, static (span, _) =>
            {
                for (var i = 0; i < span.Length; i++) span[i] = Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)];
            });
            var room = new Room(code, _options, _phrases, _triplets, _random, _time);
            if (_rooms.TryAdd(code, room)) return room;
        }
    }

    public Room? Get(string? code) =>
        code is not null && _rooms.TryGetValue(code.Trim().ToUpperInvariant(), out var room) ? room : null;

    /// <summary>Elimina le stanze inattive da troppo tempo.</summary>
    public int RemoveIdle()
    {
        var limit = _time.GetUtcNow() - TimeSpan.FromHours(_options.RoomIdleHours);
        var removed = 0;
        foreach (var (code, room) in _rooms)
        {
            if (room.LastActivity < limit && _rooms.TryRemove(code, out _)) removed++;
        }
        return removed;
    }
}

/// <summary>Pulizia periodica delle stanze abbandonate.</summary>
public sealed class RoomCleanupService(RoomManager rooms, ILogger<RoomCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(10));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                var removed = rooms.RemoveIdle();
                if (removed > 0) logger.LogInformation("Eliminate {Count} stanze inattive", removed);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
