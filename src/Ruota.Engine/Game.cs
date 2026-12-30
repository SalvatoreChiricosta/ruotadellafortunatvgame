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
    /// <summary>Triplete: il tabellone si scopre da solo e chiunque può prenotarsi.</summary>
    TripleteReveal,
    /// <summary>Triplete: chi si è prenotato deve rispondere; il tabellone è fermo.</summary>
    TripleteAnswer,
    /// <summary>Triplete: manche conclusa, si attende la prossima frase.</summary>
    TripleteOver,
    /// <summary>Round finale: il finalista sceglie le sue lettere in più.</summary>
    FinalLetters,
    /// <summary>Round finale: il finalista prova la soluzione, senza limite di tentativi, finché c'è tempo.</summary>
    FinalSolve,
    /// <summary>Round finale concluso: la frase è scoperta, si attende la classifica.</summary>
    FinalOver,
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

    /// <summary>Dopo l'ultimo round, chi ha il salvadanaio più alto gioca da solo contro il tempo.</summary>
    public bool FinalRound { get; init; }

    /// <summary>Premio aggiunto al salvadanaio se il finalista risolve in tempo.</summary>
    public int FinalPrize { get; init; } = 10_000;

    /// <summary>Dopo l'ultimo round, prima del finale: tre frasi a prenotazione.</summary>
    public bool Triplete { get; init; }

    /// <summary>Premio per ogni frase del Triplete.</summary>
    public int TripletePrize { get; init; } = 1_000;

    /// <summary>Premio complessivo per chi le indovina tutte e tre.</summary>
    public int TripleteSweepPrize { get; init; } = 5_000;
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
    /// <summary>Lettere già scoperte all'inizio del round finale.</summary>
    public const string FinalGivenLetters = "RST";
    public const int FinalConsonants = 3;
    public const int FinalVowels = 1;
    public const int TripleteLength = 3;

    private readonly GameOptions _options;
    private readonly IPuzzleSource _puzzles;
    private readonly IRandomSource _random;
    private readonly HashSet<char> _called = [];
    private readonly List<PlayerState> _players;
    private Puzzle _puzzle;
    private bool _jollyTaken; // il Jolly di questo round è già stato vinto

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

    public int FinalPrize => _options.FinalPrize;

    /// <summary>
    /// La ruota per chi è di turno. C'è un solo Jolly per round: una volta vinto, il suo spicchio vale soldi.
    /// Vale soldi anche per chi ha ancora un Jolly da un round precedente: non se ne può avere più di uno.
    /// </summary>
    public Wheel Wheel
    {
        get
        {
            var wheel = _options.Wheel.ForRound(RoundNumber);
            return _jollyTaken || Current.HasJolly ? wheel.WithoutJolly() : wheel;
        }
    }

    /// <summary>I round normali sono finiti (o sono infiniti) e il conduttore può avviare il round finale.</summary>
    public bool CanStartFinal => _options.FinalRound && Phase == GamePhase.RoundOver
        && (_options.Rounds is null || RoundNumber >= _options.Rounds);

    /// <summary>L'ultimo round è stato risolto: restano solo il round finale (se attivo) e la classifica.</summary>
    public bool RoundsFinished => Phase == GamePhase.RoundOver && RoundNumber >= _options.Rounds;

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

        var index = _random.Next(Wheel.Wedges.Count);
        LastWedgeIndex = index;
        LastWedge = Wheel.Wedges[index];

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
            // Lo spicchio Jolly non vale soldi: il premio è il gettone, unico nel round
            Current.HasJolly = true;
            _jollyTaken = true;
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

        // Anche dopo l'ultimo round: la frase resta visibile finché il conduttore non va avanti
        Phase = GamePhase.RoundOver;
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
            Current.HasJolly = false;
            Phase = GamePhase.ChooseAction;
            return new PlayResult(TurnLoss.None);
        }

        ApplyLoss(loss);
        return new PlayResult(loss);
    }

    /// <summary>
    /// Salta il turno del giocatore corrente (es. telefono scollegato). Come Passa: i soldi restano e il Jolly
    /// non si usa. Se però una perdita era in attesa della decisione sul Jolly, si applica.
    /// </summary>
    public void SkipTurn()
    {
        if (Phase is not (GamePhase.ChooseAction or GamePhase.CallConsonant or GamePhase.JollyDecision))
            throw new GameRuleException("Non c'è un turno da saltare.");

        var loss = PendingLoss == TurnLoss.None ? TurnLoss.Pass : PendingLoss;
        PendingLoss = TurnLoss.None;
        ApplyLoss(loss);
    }

    /// <summary>
    /// Passa al round successivo dopo una frase risolta.
    /// puzzle = frase scelta o scritta dal conduttore; altrimenti dal mazzo, della categoria indicata (null = a caso).
    /// </summary>
    public void StartNextRound(string? category = null, Puzzle? puzzle = null)
    {
        if (Phase != GamePhase.RoundOver) throw new GameRuleException("Il round non è finito.");
        if (RoundsFinished) throw new GameRuleException("I round sono finiti.");

        RoundNumber++;
        _jollyTaken = false;
        _tripleteWinners.Clear();
        _puzzle = puzzle ?? _puzzles.Next(category);
        _called.Clear();
        LastWedge = null;
        LastWedgeIndex = null;
        // A ogni round inizia il giocatore successivo rispetto al round precedente
        CurrentIndex = (RoundNumber - 1) % _players.Count;
        Phase = GamePhase.ChooseAction;
    }

    // ---------- Triplete ----------

    private IReadOnlyList<Puzzle> _tripletePuzzles = [];
    private readonly List<Guid?> _tripleteWinners = [];
    private readonly HashSet<Guid> _lockedOut = [];

    /// <summary>Si gioca una volta sola per partita, quando i round normali sono finiti (o sono infiniti).</summary>
    public bool CanStartTriplete => _options.Triplete && _tripletePuzzles.Count == 0 && Phase == GamePhase.RoundOver
        && (_options.Rounds is null || RoundNumber >= _options.Rounds);

    public bool InTriplete => Phase is GamePhase.TripleteReveal or GamePhase.TripleteAnswer or GamePhase.TripleteOver;

    /// <summary>Chi ha vinto ogni manche già conclusa; null = nessuno.</summary>
    public IReadOnlyList<Guid?> TripleteWinners => _tripleteWinners;

    /// <summary>Chi ha già sbagliato la frase in corso.</summary>
    public IReadOnlyCollection<Guid> LockedOut => _lockedOut;

    public int TripletePrize => _options.TripletePrize;
    public int TripleteSweepPrize => _options.TripleteSweepPrize;

    public void StartTriplete(IReadOnlyList<Puzzle> puzzles)
    {
        if (!CanStartTriplete) throw new GameRuleException("Il Triplete non si può avviare adesso.");
        if (puzzles.Count != TripleteLength) throw new ArgumentException("Servono tre frasi.", nameof(puzzles));
        _tripletePuzzles = puzzles;
        StartManche();
    }

    public void StartNextManche()
    {
        if (Phase != GamePhase.TripleteOver) throw new GameRuleException("La frase non è finita.");
        StartManche();
    }

    private void StartManche()
    {
        _puzzle = _tripletePuzzles[_tripleteWinners.Count];
        _called.Clear();
        _lockedOut.Clear();
        LastWedge = null;
        LastWedgeIndex = null;
        Phase = GamePhase.TripleteReveal;
    }

    /// <summary>Scopre la prossima casella. Se era l'ultima, la frase è andata: non vince nessuno.</summary>
    public void RevealTile()
    {
        if (Phase != GamePhase.TripleteReveal) throw new GameRuleException("Il tabellone è fermo.");
        _puzzle.RevealRandomTile(_random);
        if (_puzzle.IsFullyRevealed) EndManche(null);
    }

    /// <summary>Prenotazione: vale la prima che arriva, poi il tabellone si ferma.</summary>
    public void Book(Guid playerId)
    {
        if (Phase == GamePhase.TripleteAnswer) throw new GameRuleException($"Ha prenotato prima {Current.Name}.");
        if (Phase != GamePhase.TripleteReveal) throw new GameRuleException("Adesso non ci si può prenotare.");
        if (_lockedOut.Contains(playerId)) throw new GameRuleException("Hai già sbagliato questa frase.");
        var index = _players.FindIndex(p => p.Id == playerId);
        if (index < 0) throw new GameRuleException("Non stai giocando.");
        CurrentIndex = index;
        Phase = GamePhase.TripleteAnswer;
    }

    /// <summary>Risposta di chi si è prenotato. La terza frase vinta dallo stesso giocatore porta il totale al premio pieno.</summary>
    public PlayResult AnswerTriplete(Guid playerId, string answer)
    {
        EnsureTurn(playerId, GamePhase.TripleteAnswer);
        if (!_puzzle.IsSolution(answer))
        {
            ExpireBooking();
            return new PlayResult(TurnLoss.WrongSolution);
        }

        var sweep = _tripleteWinners.Count == TripleteLength - 1 && _tripleteWinners.All(w => w == playerId);
        var earned = sweep
            ? _options.TripleteSweepPrize - (TripleteLength - 1) * _options.TripletePrize
            : _options.TripletePrize;
        Current.TotalMoney += earned;
        EndManche(playerId);
        return new PlayResult(TurnLoss.None, Earned: earned, RoundWon: true);
    }

    /// <summary>Risposta sbagliata o tempo scaduto: fuori per questa frase, gli altri continuano.</summary>
    public void ExpireBooking()
    {
        if (Phase != GamePhase.TripleteAnswer) throw new GameRuleException("Nessuno si è prenotato.");
        _lockedOut.Add(Current.Id);
        if (_lockedOut.Count == _players.Count) EndManche(null);
        else Phase = GamePhase.TripleteReveal;
    }

    private void EndManche(Guid? winner)
    {
        _puzzle.RevealAll();
        _tripleteWinners.Add(winner);
        // Dopo la terza si torna al menu di fine round: finale, altro round o classifica
        Phase = _tripleteWinners.Count == TripleteLength ? GamePhase.RoundOver : GamePhase.TripleteOver;
    }

    // ---------- Round finale ----------

    /// <summary>
    /// Avvia il round finale: gioca il salvadanaio più alto (a parità si estrae a sorte),
    /// con R S T già scoperte.
    /// </summary>
    public void StartFinal(string? category = null, Puzzle? puzzle = null)
    {
        if (!CanStartFinal) throw new GameRuleException("Il round finale non si può avviare adesso.");

        var leaders = Leaders();
        var finalist = leaders.Count == 1 ? leaders[0] : leaders[_random.Next(leaders.Count)];
        CurrentIndex = _players.IndexOf(finalist);

        _puzzle = puzzle ?? _puzzles.Next(category);
        _tripleteWinners.Clear();
        _called.Clear();
        LastWedge = null;
        LastWedgeIndex = null;
        foreach (var letter in FinalGivenLetters) RevealCalled(letter);
        Phase = GamePhase.FinalLetters;
    }

    /// <summary>Il finalista sceglie in un colpo solo 3 consonanti e 1 vocale, diverse da quelle già scoperte.</summary>
    public PlayResult ChooseFinalLetters(Guid playerId, IEnumerable<char> letters)
    {
        EnsureTurn(playerId, GamePhase.FinalLetters);

        var chosen = letters.Select(Letters.BaseLetter).OfType<char>().Distinct().ToArray();
        if (chosen.Count(Letters.IsConsonant) != FinalConsonants || chosen.Count(Letters.IsVowel) != FinalVowels)
            throw new GameRuleException($"Scegli {FinalConsonants} consonanti e {FinalVowels} vocale.");
        if (chosen.Any(_called.Contains))
            throw new GameRuleException("Hai scelto una lettera già scoperta.");

        var found = chosen.Sum(RevealCalled);
        Phase = GamePhase.FinalSolve;
        return new PlayResult(TurnLoss.None, found);
    }

    /// <summary>Tentativo di soluzione nel round finale: se è sbagliato si può riprovare.</summary>
    public PlayResult SolveFinal(Guid playerId, string answer)
    {
        EnsureTurn(playerId, GamePhase.FinalSolve);
        if (!_puzzle.IsSolution(answer)) return new PlayResult(TurnLoss.WrongSolution);

        _puzzle.RevealAll();
        Current.TotalMoney += _options.FinalPrize;
        Phase = GamePhase.FinalOver;
        return new PlayResult(TurnLoss.None, Earned: _options.FinalPrize, RoundWon: true);
    }

    /// <summary>Tempo scaduto: niente premio, il salvadanaio resta com'era. Il tempo lo misura il server.</summary>
    public void ExpireFinal()
    {
        if (Phase != GamePhase.FinalSolve) throw new GameRuleException("Il round finale non è in corso.");
        _puzzle.RevealAll();
        Phase = GamePhase.FinalOver;
    }

    /// <summary>
    /// Chiude la partita a fine round o dopo il round finale. Si può chiudere anche mentre il finalista
    /// sceglie le lettere, perché quella fase non ha un tempo limite (es. telefono scollegato).
    /// </summary>
    public void EndGame()
    {
        if (Phase is not (GamePhase.RoundOver or GamePhase.FinalLetters or GamePhase.FinalOver)) throw new GameRuleException("Si può chiudere solo a fine round.");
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

    private int RevealCalled(char letter)
    {
        _called.Add(letter);
        return _puzzle.Reveal(letter);
    }

    private PlayResult LoseTurn(TurnLoss loss)
    {
        if (Current.HasJolly)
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
