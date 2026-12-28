namespace Ruota.Engine;

public enum GamePhase
{
    /// <summary>Il giocatore di turno sceglie: gira, compra una vocale o risolve.</summary>
    ChooseAction,
    /// <summary>È uscito un valore in euro o il Jolly: il giocatore deve chiamare una consonante.</summary>
    CallConsonant,
    /// <summary>Il giocatore sta per perdere il turno e ha un Jolly: decide se usarlo.</summary>
    JollyDecision,
    /// <summary>Frase risolta: si attende il round successivo.</summary>
    RoundOver,
    GameOver,
}

/// <summary>Motivo per cui il giocatore perde il turno (salvo Jolly).</summary>
public enum TurnLoss
{
    None,
    WrongConsonant,
    RepeatedConsonant,
    WrongVowel,
    WrongSolution,
    Pass,
    Bankrupt,
}

public sealed class GameOptions
{
    /// <summary>Numero di round; null = infiniti, finché il conduttore non chiude la partita.</summary>
    public int? Rounds { get; init; } = 3;

    public int VowelCost { get; init; } = 500;

    public Wheel Wheel { get; init; } = Wheel.Default;
}

/// <summary>Esito di una giocata, per aggiornare TV e telefoni.</summary>
public sealed record PlayResult(
    TurnLoss Loss,
    int LettersFound = 0,
    int Earned = 0,
    bool JollyWon = false,
    bool RoundWon = false);

/// <summary>
/// Motore della partita: regole, turni e punteggi. Non sa niente di rete o grafica:
/// riceve le azioni dei giocatori, le valida e aggiorna lo stato.
/// </summary>
public sealed class Game
{
    private readonly GameOptions _options;
    private readonly IPuzzleSource _puzzles;
    private readonly IRandomSource _random;
    private readonly HashSet<char> _called = [];
    private readonly List<PlayerState> _players;
    private Puzzle _puzzle;

    public Game(IEnumerable<PlayerState> players, GameOptions options, IPuzzleSource puzzles, IRandomSource random, string? firstCategory = null, Puzzle? firstPuzzle = null)
    {
        _players = players.ToList();
        if (_players.Count == 0) throw new ArgumentException("Serve almeno un giocatore.", nameof(players));
        if (options.Rounds is < 1) throw new ArgumentException("I round devono essere almeno 1.", nameof(options));

        _options = options;
        _puzzles = puzzles;
        _random = random;
        RoundNumber = 1;
        _puzzle = firstPuzzle ?? _puzzles.Next(firstCategory);
        CurrentIndex = 0;
        Phase = GamePhase.ChooseAction;
    }

    public IReadOnlyList<PlayerState> Players => _players;
    public int RoundNumber { get; private set; }
    public int? TotalRounds => _options.Rounds;
    public Puzzle Puzzle => _puzzle;
    public GamePhase Phase { get; private set; }
    public int CurrentIndex { get; private set; }
    public PlayerState Current => _players[CurrentIndex];
    public IReadOnlyCollection<char> CalledLetters => _called;

    /// <summary>Ultimo spicchio estratto e la sua posizione sulla ruota (la TV anima la ruota fin lì).</summary>
    public Wedge? LastWedge { get; private set; }
    public int? LastWedgeIndex { get; private set; }

    /// <summary>Perdita in attesa della decisione sul Jolly.</summary>
    public TurnLoss PendingLoss { get; private set; }

    // ---------- Azioni ----------

    /// <summary>Gira la ruota. Non permesso quando le consonanti nascoste sono finite.</summary>
    public PlayResult Spin(Guid playerId)
    {
        EnsureTurn(playerId, GamePhase.ChooseAction);
        if (!_puzzle.HasHiddenConsonants)
            throw new GameRuleException("Le consonanti sono finite: compra una vocale o dai la soluzione.");

        var index = _random.Next(_options.Wheel.Wedges.Count);
        LastWedgeIndex = index;
        LastWedge = _options.Wheel.Wedges[index];

        switch (LastWedge.Kind)
        {
            case WedgeKind.Money:
            case WedgeKind.Jolly:
                Phase = GamePhase.CallConsonant;
                return new PlayResult(TurnLoss.None);
            case WedgeKind.Pass:
                return LoseTurn(TurnLoss.Pass);
            case WedgeKind.Bankrupt:
                return LoseTurn(TurnLoss.Bankrupt);
            default:
                throw new InvalidOperationException($"Spicchio sconosciuto: {LastWedge.Kind}");
        }
    }

    /// <summary>Chiama una consonante dopo un valore in euro o il Jolly.</summary>
    public PlayResult CallConsonant(Guid playerId, char letter)
    {
        EnsureTurn(playerId, GamePhase.CallConsonant);
        var l = Letters.BaseLetter(letter) is { } b && Letters.IsConsonant(b)
            ? b
            : throw new GameRuleException("Scegli una consonante.");

        if (!_called.Add(l)) return LoseTurn(TurnLoss.RepeatedConsonant);

        var found = _puzzle.Reveal(l);
        if (found == 0) return LoseTurn(TurnLoss.WrongConsonant);

        Phase = GamePhase.ChooseAction;
        var wedge = LastWedge!;
        if (wedge.Kind == WedgeKind.Jolly)
        {
            // Lo spicchio Jolly non vale soldi: il premio è il gettone
            Current.JollyTokens++;
            return new PlayResult(TurnLoss.None, found, JollyWon: true);
        }

        var earned = wedge.Value * found;
        Current.RoundMoney += earned;
        return new PlayResult(TurnLoss.None, found, earned);
    }

    /// <summary>Compra una vocale: costa sempre, anche se non c'è.</summary>
    public PlayResult BuyVowel(Guid playerId, char letter)
    {
        EnsureTurn(playerId, GamePhase.ChooseAction);
        var l = Letters.BaseLetter(letter) is { } b && Letters.IsVowel(b)
            ? b
            : throw new GameRuleException("Scegli una vocale.");

        if (Current.RoundMoney < _options.VowelCost)
            throw new GameRuleException($"Servono almeno {_options.VowelCost} € per comprare una vocale.");

        Current.RoundMoney -= _options.VowelCost;

        if (!_called.Add(l)) return LoseTurn(TurnLoss.WrongVowel);

        var found = _puzzle.Reveal(l);
        if (found == 0) return LoseTurn(TurnLoss.WrongVowel);

        return new PlayResult(TurnLoss.None, found);
    }

    /// <summary>Prova la soluzione: confronto senza maiuscole, accenti, spazi e punteggiatura.</summary>
    public PlayResult Solve(Guid playerId, string answer)
    {
        EnsureTurn(playerId, GamePhase.ChooseAction);
        if (!_puzzle.IsSolution(answer)) return LoseTurn(TurnLoss.WrongSolution);

        _puzzle.RevealAll();
        Current.TotalMoney += Current.RoundMoney;
        var won = Current.RoundMoney;
        foreach (var p in _players) p.RoundMoney = 0;

        Phase = _options.Rounds is { } rounds && RoundNumber >= rounds ? GamePhase.GameOver : GamePhase.RoundOver;
        return new PlayResult(TurnLoss.None, Earned: won, RoundWon: true);
    }

    /// <summary>Decide se usare il Jolly: salva il turno e i soldi (anche dopo Bancarotta e Passa).</summary>
    public PlayResult DecideJolly(Guid playerId, bool useJolly)
    {
        EnsureTurn(playerId, GamePhase.JollyDecision);
        var loss = PendingLoss;
        PendingLoss = TurnLoss.None;

        if (useJolly)
        {
            Current.JollyTokens--;
            Phase = GamePhase.ChooseAction;
            return new PlayResult(TurnLoss.None);
        }

        ApplyLoss(loss);
        return new PlayResult(loss);
    }

    /// <summary>
    /// Passa al round successivo dopo una frase risolta.
    /// puzzle = frase scelta o scritta dal conduttore; altrimenti dal mazzo, della categoria indicata (null = a caso).
    /// </summary>
    public void StartNextRound(string? category = null, Puzzle? puzzle = null)
    {
        if (Phase != GamePhase.RoundOver) throw new GameRuleException("Il round non è finito.");

        RoundNumber++;
        _puzzle = puzzle ?? _puzzles.Next(category);
        _called.Clear();
        LastWedge = null;
        LastWedgeIndex = null;
        // A ogni round inizia il giocatore successivo rispetto al round precedente
        CurrentIndex = (RoundNumber - 1) % _players.Count;
        Phase = GamePhase.ChooseAction;
    }

    /// <summary>Chiude la partita (per i round infiniti), solo a round finito.</summary>
    public void EndGame()
    {
        if (Phase != GamePhase.RoundOver) throw new GameRuleException("Si può chiudere solo a fine round.");
        Phase = GamePhase.GameOver;
    }

    /// <summary>Chi ha il salvadanaio più alto (più giocatori in caso di pareggio).</summary>
    public IReadOnlyList<PlayerState> Leaders()
    {
        var best = _players.Max(p => p.TotalMoney);
        return _players.Where(p => p.TotalMoney == best).ToArray();
    }

    // ---------- Regole interne ----------

    private void EnsureTurn(Guid playerId, GamePhase expected)
    {
        if (Phase != expected) throw new GameRuleException("Azione non permessa in questo momento.");
        if (Current.Id != playerId) throw new GameRuleException("Non è il tuo turno.");
    }

    private PlayResult LoseTurn(TurnLoss loss)
    {
        if (Current.JollyTokens > 0)
        {
            // Decide il giocatore: niente è ancora perso
            PendingLoss = loss;
            Phase = GamePhase.JollyDecision;
            return new PlayResult(loss);
        }

        ApplyLoss(loss);
        return new PlayResult(loss);
    }

    private void ApplyLoss(TurnLoss loss)
    {
        if (loss == TurnLoss.Bankrupt) Current.RoundMoney = 0;
        CurrentIndex = (CurrentIndex + 1) % _players.Count;
        Phase = GamePhase.ChooseAction;
    }
}
