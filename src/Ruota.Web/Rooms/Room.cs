using System.Security.Cryptography;
using System.Text.Json;
using Ruota.Engine;

namespace Ruota.Web.Rooms;

/// <summary>Un posto in partita: un giocatore con il suo telefono, oppure "locale" (gioca dal telefono del conduttore).</summary>
public sealed class Seat(Guid id, string name, string avatar, string? token, bool local)
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public string Avatar { get; } = avatar;
    public string? Token { get; } = token;
    public bool Local { get; } = local;
    public bool IsHost { get; set; }
    /// <summary>Il conduttore può decidere di non giocare (es. se scrive lui le frasi).</summary>
    public bool Plays { get; set; } = true;
    public int Connections { get; set; }
}

/// <summary>Messaggio dal telefono. "As" = giocatore locale per cui agisce il conduttore.</summary>
public sealed record ClientMessage(
    string? T,
    string? Name = null,
    Guid? Id = null,
    int Dir = 0,
    int? Rounds = null,
    string? L = null,
    string? Text = null,
    bool Use = false,
    Guid? As = null);

/// <summary>
/// Una stanza di gioco: lobby, posti, partita in corso e connessioni (TV e telefoni).
/// Tutte le modifiche avvengono sotto lock; dopo ogni modifica lo stato viene inviato a tutti.
/// </summary>
public sealed class Room
{
    private const int MaxNameLength = 16;

    private readonly Lock _lock = new();
    private readonly List<Seat> _seats = [];
    private readonly List<Connection> _connections = [];
    private readonly IRandomSource _random;
    private readonly string _title;
    private Game? _game;
    private int _rounds = 3;
    private string? _nextCategory; // scelta del conduttore per il prossimo round (null = a caso)
    private PhraseEntry? _nextPhrase; // frase esatta scelta o scritta dal conduttore
    private int _eventSeq;
    private object? _lastEvent;
    private bool _finalRound = true;

    // Riepilogo per i telefoni: le ultime mosse, dalla più recente. Solo esiti già visibili a tutti
    private const int LogSize = 3;
    private readonly List<LogEntry> _log = [];
    private sealed record LogEntry(int Seq, string Player, string Text, bool? Good);
    private readonly TimeSpan _finalTime;
    private DateTimeOffset _finalDeadline;
    private ITimer? _finalTimer;

    // Poco più dell'animazione della ruota sulla TV (5 s in tv.css)
    private static readonly TimeSpan SpinTime = TimeSpan.FromSeconds(5.2);
    private sealed record SpinInProgress(Guid Player, int MoneyBefore, TurnLoss Loss, Wheel Wheel);
    private SpinInProgress? _spin; // non null mentre la ruota gira: l'esito è ancora segreto
    private ITimer? _spinTimer;

    // Un solo mazzo per stanza: anche nelle partite successive non si ripetono le frasi già uscite
    private readonly PhraseDeck _deck;
    private readonly TripletDeck _tripletDeck;

    private bool _triplete;
    private readonly TimeSpan _letterTime;
    private readonly TimeSpan _answerTime;
    private DateTimeOffset _answerDeadline;
    private ITimer? _tripleteTimer; // prossima casella, oppure scadenza della risposta
    private int _tripleteStep; // cambia a ogni avvio: un timer già scattato ma superato si riconosce e non fa niente

    public Room(string code, RuotaOptions options, IReadOnlyList<PhraseEntry> phrases, IReadOnlyList<Triplet> triplets, IRandomSource random, TimeProvider time)
    {
        Code = code;
        _title = options.Title;
        _random = random;
        _deck = new PhraseDeck(phrases, random);
        Time = time;
        _finalTime = TimeSpan.FromSeconds(options.FinalSeconds);
        _letterTime = TimeSpan.FromSeconds(options.TripleteLetterSeconds);
        _answerTime = TimeSpan.FromSeconds(options.TripleteAnswerSeconds);
        _tripletDeck = new TripletDeck(triplets, random);
        _triplete = !_tripletDeck.IsEmpty;
        LastActivity = time.GetUtcNow();
    }

    public string Code { get; }
    public TimeProvider Time { get; }
    public DateTimeOffset LastActivity { get; private set; }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---------- Connessioni ----------

    public Connection ConnectTv(System.Net.WebSockets.WebSocket socket)
    {
        lock (_lock)
        {
            var connection = new Connection(socket, null);
            _connections.Add(connection);
            Touch();
            return connection;
        }
    }

    /// <summary>
    /// Ingresso di un telefono: con un token noto riprende il suo posto; altrimenti, solo in lobby,
    /// crea un nuovo giocatore. Il primo che entra è il conduttore.
    /// </summary>
    public (Connection? Connection, string? Error) ConnectPlayer(System.Net.WebSockets.WebSocket socket, string? token, string? name, string? avatar)
    {
        lock (_lock)
        {
            var seat = token is null ? null : _seats.FirstOrDefault(s => s.Token == token);
            if (seat is null)
            {
                if (_game is not null) return (null, "La partita è già iniziata.");
                var clean = CleanName(name);
                if (clean is null) return (null, "Scrivi il tuo nome.");
                seat = new Seat(Guid.NewGuid(), clean, NewAvatar(avatar), NewToken(), local: false);
                _seats.Add(seat);
            }

            seat.Connections++;
            if (!_seats.Any(s => s.IsHost && !s.Local)) seat.IsHost = true;

            var connection = new Connection(socket, seat);
            _connections.Add(connection);
            Touch();
            return (connection, null);
        }
    }

    public void Disconnect(Connection connection)
    {
        lock (_lock)
        {
            _connections.Remove(connection);
            if (connection.Seat is { } seat) seat.Connections = Math.Max(0, seat.Connections - 1);
        }
    }

    // ---------- Azioni ----------

    /// <summary>Applica un messaggio del telefono. Errori di regola → GameRuleException con il motivo.</summary>
    public void Handle(Connection from, ClientMessage msg)
    {
        var seat = from.Seat ?? throw new GameRuleException("La TV non può giocare.");

        lock (_lock)
        {
            Touch();
            switch (msg.T)
            {
                // --- Lobby (solo conduttore) ---
                case "add":
                    RequireHost(seat);
                    RequireLobby();
                    var name = CleanName(msg.Name) ?? throw new GameRuleException("Scrivi un nome.");
                    _seats.Add(new Seat(Guid.NewGuid(), name, NewAvatar(msg.Text), null, local: true));
                    break;

                case "remove":
                    RequireHost(seat);
                    RequireLobby();
                    var removed = FindSeat(msg.Id);
                    if (removed.IsHost) throw new GameRuleException("Il conduttore non può togliersi.");
                    _seats.Remove(removed);
                    break;

                case "move":
                    RequireHost(seat);
                    RequireLobby();
                    var moving = FindSeat(msg.Id);
                    var index = _seats.IndexOf(moving);
                    var target = Math.Clamp(index + Math.Sign(msg.Dir), 0, _seats.Count - 1);
                    _seats.RemoveAt(index);
                    _seats.Insert(target, moving);
                    break;

                case "rounds":
                    RequireHost(seat);
                    RequireLobby();
                    _rounds = msg.Rounds is >= 0 and <= 20 ? msg.Rounds.Value : _rounds;
                    break;

                case "finalRound":
                    RequireHost(seat);
                    RequireLobby();
                    _finalRound = msg.Use;
                    break;

                case "tripleteOption":
                    RequireHost(seat);
                    RequireLobby();
                    if (msg.Use && _tripletDeck.IsEmpty) throw new GameRuleException("Nel file delle frasi non ci sono terzetti per il Triplete.");
                    _triplete = msg.Use;
                    break;

                case "nerd":
                    // Frasi su anime e videogiochi: da spente spariscono anche dalle scelte già fatte
                    RequireHost(seat);
                    RequireLobby();
                    _deck.IncludeNerd = msg.Use;
                    if (_nextCategory is not null && !_deck.Categories.Contains(_nextCategory)) _nextCategory = null;
                    if (_nextPhrase is { Nerd: true } && !msg.Use) _nextPhrase = null;
                    break;

                case "plays":
                    RequireHost(seat);
                    RequireLobby();
                    seat.Plays = msg.Use;
                    break;

                case "category":
                    // Categoria del prossimo round: in lobby (primo round) o a round finito
                    RequireHost(seat);
                    RequireBetweenRounds();
                    _nextCategory = string.IsNullOrEmpty(msg.Name) ? null
                        : _deck.Categories.Contains(msg.Name) ? msg.Name
                        : throw new GameRuleException("Categoria sconosciuta.");
                    break;

                case "pick":
                    // Frase esatta dall'elenco
                    RequireHost(seat);
                    RequireBetweenRounds();
                    _nextPhrase = _deck.Available.FirstOrDefault(p => p.Text == msg.Text)
                        ?? throw new GameRuleException("Frase non trovata.");
                    break;

                case "phrase":
                    // Frase scritta al momento dal conduttore
                    RequireHost(seat);
                    RequireBetweenRounds();
                    var category = string.IsNullOrWhiteSpace(msg.Name) ? "Frase speciale" : msg.Name.Trim();
                    var text = msg.Text?.Trim() ?? "";
                    try
                    {
                        Puzzle.Create(category, text); // controlla che entri nel tabellone
                    }
                    catch (ArgumentException)
                    {
                        throw new GameRuleException("La frase non entra nel tabellone (4 righe da 12-14 lettere) o è vuota.");
                    }
                    _nextPhrase = new PhraseEntry(category, text);
                    break;

                case "clearPhrase":
                    RequireHost(seat);
                    _nextPhrase = null;
                    break;

                case "start":
                    RequireHost(seat);
                    RequireLobby();
                    var playing = _seats.Where(s => s.Plays).ToList();
                    if (playing.Count < 1) throw new GameRuleException("Serve almeno un giocatore.");
                    var options = new GameOptions { Rounds = _rounds == 0 ? null : _rounds, FinalRound = _finalRound, Triplete = _triplete };
                    _game = new Game(
                        playing.Select(s => new PlayerState(s.Id, s.Name)),
                        options,
                        _deck,
                        _random,
                        _nextCategory,
                        TakeNextPuzzle());
                    _nextCategory = null;
                    _log.Clear();
                    Event(new { kind = "start" });
                    break;

                // --- Partita ---
                case "spin":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        var moneyBefore = game.Current.RoundMoney;
                        var wheel = game.Wheel;
                        var result = game.Spin(actor);
                        _spin = new SpinInProgress(actor, moneyBefore, result.Loss, wheel);
                        _spinTimer = Time.CreateTimer(_ => _ = OnWheelStoppedAsync(), null, SpinTime, Timeout.InfiniteTimeSpan);
                        Event(new { kind = "spin", player = actor, index = game.LastWedgeIndex });
                        break;
                    }

                case "skip":
                    {
                        RequireHost(seat);
                        var game = RequireGame();
                        // Il turno può essere già passato mentre il conduttore toccava il pulsante
                        if (game.Current.Id != msg.Id) throw new GameRuleException("Il turno è già cambiato.");
                        var skipped = game.Current.Id;
                        game.SkipTurn();
                        Log(skipped, "turno saltato dal conduttore", null);
                        Event(new { kind = "skip", player = msg.Id });
                        break;
                    }

                case "consonant":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        var letter = OneLetter(msg.L);
                        var result = game.CallConsonant(actor, letter);
                        var wedge = game.LastWedge!.Label;
                        var called = char.ToUpperInvariant(letter);
                        Log(actor, result switch
                        {
                            { JollyWon: true } => $"{called} × {result.LettersFound}: vince il Jolly!",
                            { Loss: TurnLoss.None } => $"{wedge}, {called} × {result.LettersFound} = +{Money.Format(result.Earned)}",
                            { Loss: TurnLoss.RepeatedConsonant } => $"{wedge}, {called} già chiamata",
                            _ => $"{wedge}, {called} non c'è",
                        }, result.Loss == TurnLoss.None);
                        Event(new { kind = "letter", player = actor, letter, found = result.LettersFound, earned = result.Earned, jolly = result.JollyWon, loss = result.Loss.ToString() });
                        break;
                    }

                case "vowel":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        var letter = OneLetter(msg.L);
                        var result = game.BuyVowel(actor, letter);
                        var bought = char.ToUpperInvariant(letter);
                        Log(actor, result.Loss == TurnLoss.None ? $"compra {bought}: × {result.LettersFound}" : $"compra {bought}: non c'è",
                            result.Loss == TurnLoss.None);
                        Event(new { kind = "letter", player = actor, letter, found = result.LettersFound, earned = 0, jolly = false, loss = result.Loss.ToString() });
                        break;
                    }

                case "solve":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        if (game.Phase == GamePhase.TripleteAnswer)
                        {
                            AnswerTriplete(game, actor, msg.Text ?? "");
                            break;
                        }
                        if (game.Phase == GamePhase.FinalSolve)
                        {
                            SolveFinal(game, actor, msg.Text ?? "");
                            break;
                        }
                        var result = game.Solve(actor, msg.Text ?? "");
                        Log(actor, result.RoundWon ? $"risolve! +{Money.Format(result.Earned)}" : "soluzione sbagliata", result.RoundWon);
                        Event(result.RoundWon
                            ? new { kind = "solved", player = actor, earned = result.Earned }
                            : new { kind = "wrong", player = actor, earned = 0 });
                        break;
                    }

                case "jolly":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        var decision = game.DecideJolly(actor, msg.Use);
                        Log(actor, msg.Use ? "usa il Jolly e resta in gioco"
                            : decision.Loss == TurnLoss.Bankrupt ? "tiene il Jolly e perde i soldi del round"
                            : "tiene il Jolly e perde il turno", msg.Use);
                        Event(new { kind = "jolly", player = actor, used = msg.Use });
                        break;
                    }

                case "next":
                    RequireHost(seat);
                    RequireGame().StartNextRound(_nextCategory, TakeNextPuzzle());
                    _nextCategory = null;
                    _log.Clear();
                    Event(new { kind = "round" });
                    break;

                case "triplete":
                    {
                        RequireHost(seat);
                        var game = RequireGame();
                        // Controllo prima di consumare un terzetto del mazzo
                        if (!game.CanStartTriplete) throw new GameRuleException("Il Triplete non si può avviare adesso.");
                        game.StartTriplete(_tripletDeck.Next(_deck.IncludeNerd));
                        StartManche();
                        break;
                    }

                case "nextManche":
                    RequireHost(seat);
                    RequireGame().StartNextManche();
                    StartManche();
                    break;

                case "book":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        game.Book(actor);
                        _answerDeadline = Time.GetUtcNow() + _answerTime;
                        ScheduleTriplete(_answerTime);
                        Event(new { kind = "book", player = actor });
                        break;
                    }

                case "final":
                    {
                        RequireHost(seat);
                        var game = RequireGame();
                        // Controllo prima di consumare la frase scelta dal conduttore
                        if (!game.CanStartFinal) throw new GameRuleException("Il round finale non si può avviare adesso.");
                        game.StartFinal(_nextCategory, TakeNextPuzzle());
                        _nextCategory = null;
                        _log.Clear();
                        Event(new { kind = "final", player = game.Current.Id });
                        break;
                    }

                case "finalLetters":
                    {
                        var game = RequireGame();
                        var actor = Actor(seat, msg.As);
                        var result = game.ChooseFinalLetters(actor, msg.Text ?? "");
                        StartFinalTimer(game);
                        Log(actor, $"sceglie le lettere: {result.LettersFound} caselle scoperte", result.LettersFound > 0);
                        Event(new { kind = "finalLetters", player = actor, found = result.LettersFound });
                        break;
                    }

                case "end":
                    RequireHost(seat);
                    RequireGame().EndGame();
                    Event(new { kind = "over" });
                    break;

                case "lobby":
                    // Nuova partita con gli stessi giocatori
                    RequireHost(seat);
                    if (_game is { Phase: not GamePhase.GameOver }) throw new GameRuleException("La partita è in corso.");
                    _game = null;
                    Event(new { kind = "lobby" });
                    break;

                default:
                    throw new GameRuleException("Comando sconosciuto.");
            }
        }
    }

    // ---------- Giro della ruota ----------

    /// <summary>La ruota si è fermata: ora l'esito si può mostrare a tutti.</summary>
    private async Task OnWheelStoppedAsync()
    {
        lock (_lock)
        {
            if (_spin is not { } spin || _game is not { } game) return;
            _spin = null;
            _spinTimer?.Dispose();
            _spinTimer = null;
            if (spin.Loss != TurnLoss.None)
            {
                // Con un Jolly in mano niente è ancora perso: la scelta avrà la sua riga
                var lost = spin.Loss == TurnLoss.Bankrupt && game.PendingLoss == TurnLoss.None && spin.MoneyBefore > 0
                    ? $", perde {Money.Format(spin.MoneyBefore)}" : "";
                Log(spin.Player, $"{game.LastWedge!.Label}{lost}", false);
            }
            Event(new { kind = "wedge", player = spin.Player, label = game.LastWedge!.Label, loss = spin.Loss.ToString() });
        }

        await BroadcastAsync();
    }

    // ---------- Triplete ----------

    private void StartManche()
    {
        _log.Clear();
        ScheduleTriplete(_letterTime * 2); // il tempo di leggere l'argomento
        Event(new { kind = "manche", number = _game!.TripleteWinners.Count + 1 });
    }

    private void AnswerTriplete(Game game, Guid actor, string answer)
    {
        // Il timer può scattare con un attimo di ritardo: fa fede la scadenza
        if (Time.GetUtcNow() >= _answerDeadline)
        {
            LoseBooking(game, "tempo scaduto");
            return;
        }

        var result = game.AnswerTriplete(actor, answer);
        if (!result.RoundWon)
        {
            AfterLostBooking(game, actor, "risposta sbagliata");
            return;
        }

        StopTripleteTimer();
        var sweep = game.TripleteWinners.Count == Game.TripleteLength && game.TripleteWinners.All(w => w == actor);
        Log(actor, sweep ? $"fa tripletta! {Money.Format(game.TripleteSweepPrize)} in tutto" : $"indovina! +{Money.Format(result.Earned)}", true);
        Event(new { kind = "mancheWon", player = actor, earned = result.Earned, sweep });
    }

    private void LoseBooking(Game game, string reason)
    {
        var player = game.Current.Id;
        game.ExpireBooking();
        AfterLostBooking(game, player, reason);
    }

    private void AfterLostBooking(Game game, Guid player, string reason)
    {
        Log(player, reason, false);
        if (game.Phase == GamePhase.TripleteReveal) ScheduleTriplete(_letterTime);
        else StopTripleteTimer();
        Event(new { kind = "bookLost", player, reason, over = game.Phase != GamePhase.TripleteReveal });
    }

    private void ScheduleTriplete(TimeSpan delay)
    {
        StopTripleteTimer();
        var step = _tripleteStep;
        _tripleteTimer = Time.CreateTimer(_ => _ = OnTripleteTimerAsync(step), null, delay, Timeout.InfiniteTimeSpan);
    }

    private void StopTripleteTimer()
    {
        _tripleteStep++;
        _tripleteTimer?.Dispose();
        _tripleteTimer = null;
    }

    private async Task OnTripleteTimerAsync(int step)
    {
        lock (_lock)
        {
            // Mentre il timer scattava può essere arrivata una prenotazione o una risposta
            if (step != _tripleteStep || _game is not { } game) return;

            if (game.Phase == GamePhase.TripleteAnswer)
            {
                LoseBooking(game, "tempo scaduto");
            }
            else if (game.Phase == GamePhase.TripleteReveal)
            {
                game.RevealTile();
                if (game.Phase == GamePhase.TripleteReveal)
                {
                    ScheduleTriplete(_letterTime);
                    Event(new { kind = "tile" });
                }
                else
                {
                    StopTripleteTimer();
                    Event(new { kind = "mancheLost" });
                }
            }
        }

        await BroadcastAsync();
    }

    // ---------- Tempo del round finale ----------

    private void SolveFinal(Game game, Guid actor, string answer)
    {
        // Il timer può scattare con un attimo di ritardo: fa fede la scadenza
        if (Time.GetUtcNow() >= _finalDeadline)
        {
            ExpireFinal(game);
            return;
        }

        var result = game.SolveFinal(actor, answer);
        if (result.RoundWon)
        {
            StopFinalTimer();
            Log(actor, $"vince il round finale! +{Money.Format(result.Earned)}", true);
            Event(new { kind = "finalWon", player = actor, earned = result.Earned });
        }
        else
        {
            Event(new { kind = "finalWrong", player = actor });
        }
    }

    private void StartFinalTimer(Game game)
    {
        StopFinalTimer();
        _finalDeadline = Time.GetUtcNow() + _finalTime;
        _finalTimer = Time.CreateTimer(_ => _ = OnFinalTimeoutAsync(game), null, _finalTime, Timeout.InfiniteTimeSpan);
    }

    private async Task OnFinalTimeoutAsync(Game game)
    {
        lock (_lock)
        {
            // Nel frattempo la frase può essere stata risolta
            if (_game != game || game.Phase != GamePhase.FinalSolve) return;
            ExpireFinal(game);
        }

        await BroadcastAsync();
    }

    private void ExpireFinal(Game game)
    {
        StopFinalTimer();
        game.ExpireFinal();
        Log(game.Current.Id, "tempo scaduto", false);
        Event(new { kind = "finalLost", player = game.Current.Id });
    }

    private void StopFinalTimer()
    {
        _finalTimer?.Dispose();
        _finalTimer = null;
    }

    // ---------- Stato inviato a TV e telefoni ----------

    /// <summary>Prepara (sotto lock) il messaggio di stato per ogni connessione, poi lo invia.</summary>
    public async Task BroadcastAsync()
    {
        List<(Connection Connection, byte[] Message)> outgoing;
        lock (_lock)
        {
            outgoing = _connections.Select(c => (c, JsonSerializer.SerializeToUtf8Bytes(Snapshot(c.Seat), Json))).ToList();
        }

        await Task.WhenAll(outgoing.Select(o => o.Connection.SendAsync(o.Message)));
    }

    private object Snapshot(Seat? viewer)
    {
        var game = _game;
        var puzzle = game?.Puzzle;

        return new
        {
            t = "state",
            code = Code,
            title = _title,
            // Mentre la ruota gira si invia la situazione di prima: esito, soldi persi e turno restano segreti
            phase = game is null ? "Lobby" : _spin is not null ? "Spinning" : game.Phase.ToString(),
            rounds = _rounds,
            finalRound = _finalRound,
            nerd = _deck.IncludeNerd,
            triplete = _triplete,
            canStartTriplete = game?.CanStartTriplete ?? false,
            manche = game is null || (!game.InTriplete && game.TripleteWinners.Count == 0) ? null : new
            {
                number = game.TripleteWinners.Count + (game.Phase is GamePhase.TripleteReveal or GamePhase.TripleteAnswer ? 1 : 0),
                winners = game.TripleteWinners,
                lockedOut = game.LockedOut,
                prize = game.TripletePrize,
                sweepPrize = game.TripleteSweepPrize,
                answerMsLeft = game.Phase == GamePhase.TripleteAnswer
                    ? Math.Max(0, (long)(_answerDeadline - Time.GetUtcNow()).TotalMilliseconds)
                    : (long?)null,
            },
            canStartFinal = game?.CanStartFinal ?? false,
            roundsFinished = game?.RoundsFinished ?? false,
            finalPrize = game?.FinalPrize,
            // Tempo rimasto e non ora di scadenza: gli orologi di TV e telefoni possono essere sfasati
            finalMsLeft = game is { Phase: GamePhase.FinalSolve }
                ? Math.Max(0, (long)(_finalDeadline - Time.GetUtcNow()).TotalMilliseconds)
                : (long?)null,
            categories = _deck.Categories,
            nextCategory = _nextCategory,
            // Solo il conduttore vede l'elenco delle frasi e quella scelta per il prossimo round
            phrases = viewer is { IsHost: true } ? _deck.Available.Select(p => new { category = p.Category, text = p.Text }) : null,
            nextPhrase = viewer is { IsHost: true } && _nextPhrase is { } np ? new { category = np.Category, text = np.Text } : null,
            avatars = game is null ? AvatarList() : null,
            round = game?.RoundNumber,
            totalRounds = game?.TotalRounds,
            players = _seats.Select(s =>
            {
                var p = game?.Players.FirstOrDefault(x => x.Id == s.Id);
                return new
                {
                    id = s.Id,
                    name = s.Name,
                    avatar = s.Avatar,
                    host = s.IsHost,
                    local = s.Local,
                    online = s.Local || s.Connections > 0,
                    plays = s.Plays,
                    roundMoney = _spin?.Player == s.Id ? _spin.MoneyBefore : p?.RoundMoney ?? 0,
                    total = p?.TotalMoney ?? 0,
                    jolly = p?.HasJolly ?? false,
                };
            }),
            // Nel Triplete non è il turno di nessuno finché qualcuno non si prenota
            currentId = game?.Phase is GamePhase.TripleteReveal or GamePhase.TripleteOver ? null : _spin?.Player ?? game?.Current.Id,
            category = puzzle?.Category,
            // La frase viaggia solo mascherata: nessun telefono può leggere la soluzione
            board = puzzle?.MaskedLines.Select(l => new { row = l.Row, col = l.Column, text = l.Text }),
            called = game is null ? "" : string.Concat(game.CalledLetters.OrderBy(c => c)),
            canSpin = puzzle?.HasHiddenConsonants ?? false,
            vowelCost = 500,
            log = _log,
            // Mentre gira resta quella di prima: il cambio dello spicchio Jolly anticiperebbe il turno
            wheel = (_spin?.Wheel ?? game?.Wheel ?? Wheel.Default).Wedges.Select(w => new { label = w.Label, kind = w.Kind.ToString(), value = w.Value, top = w.Top }),
            wedge = _spin is null ? game?.LastWedge?.Label : null,
            pendingLoss = _spin is null ? game?.PendingLoss.ToString() : null,
            leaders = game is { Phase: GamePhase.GameOver } ? game.Leaders().Select(p => p.Id) : null,
            // Solo alla TV: serve alle animazioni e contiene lo spicchio su cui fermare la ruota
            @event = viewer is null ? _lastEvent : null,
            you = viewer is null ? null : new { id = viewer.Id, host = viewer.IsHost, token = viewer.Token },
        };
    }

    // ---------- Supporto ----------

    private void Event(object payload)
    {
        _eventSeq++;
        _lastEvent = new { seq = _eventSeq, data = payload };
    }

    private void Log(Guid player, string text, bool? good)
    {
        _log.Insert(0, new LogEntry(_eventSeq, FindSeat(player).Name, text, good));
        if (_log.Count > LogSize) _log.RemoveAt(LogSize);
    }

    private void Touch() => LastActivity = Time.GetUtcNow();

    private static void RequireHost(Seat seat)
    {
        if (!seat.IsHost) throw new GameRuleException("Solo il conduttore può farlo.");
    }

    private void RequireLobby()
    {
        if (_game is not null) throw new GameRuleException("La partita è già iniziata.");
    }

    private void RequireBetweenRounds()
    {
        if (_game is not null && _game.Phase != GamePhase.RoundOver)
            throw new GameRuleException("Si sceglie prima del round.");
    }

    private Puzzle? TakeNextPuzzle()
    {
        var phrase = _nextPhrase;
        _nextPhrase = null;
        if (phrase is null) return null;
        _deck.MarkUsed(phrase.Text);
        return Puzzle.Create(phrase.Category, phrase.Text);
    }

    private Game RequireGame()
    {
        if (_game is null) throw new GameRuleException("La partita non è iniziata.");
        if (_spin is not null) throw new GameRuleException("Aspetta che la ruota si fermi.");
        return _game;
    }

    private Seat FindSeat(Guid? id) =>
        _seats.FirstOrDefault(s => s.Id == id) ?? throw new GameRuleException("Giocatore non trovato.");

    /// <summary>Chi sta agendo: il giocatore stesso, o un giocatore locale per mano del conduttore.</summary>
    private Guid Actor(Seat sender, Guid? asPlayer)
    {
        if (asPlayer is null || asPlayer == sender.Id) return sender.Id;
        var target = FindSeat(asPlayer);
        if (!sender.IsHost || !target.Local) throw new GameRuleException("Non puoi giocare per un altro.");
        return target.Id;
    }

    private static char OneLetter(string? value) =>
        value is { Length: 1 } ? value[0] : throw new GameRuleException("Scegli una lettera.");

    private static string? CleanName(string? name)
    {
        var trimmed = name?.Trim();
        if (string.IsNullOrEmpty(trimmed)) return null;
        return trimmed.Length > MaxNameLength ? trimmed[..MaxNameLength] : trimmed;
    }

    /// <summary>Gli animali della stanza, per la pagina d'ingresso.</summary>
    public IReadOnlyList<AvatarChoice> AvatarChoices()
    {
        lock (_lock) return AvatarList();
    }

    private AvatarChoice[] AvatarList() =>
        Avatars.All.Select(a => new AvatarChoice(a, _seats.All(s => s.Avatar != a))).ToArray();

    private string NewAvatar(string? wanted) => Avatars.Assign(wanted, _seats.Select(s => s.Avatar), _random);

    private static string NewToken() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
}
