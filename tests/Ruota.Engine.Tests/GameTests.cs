using Ruota.Engine;

namespace Ruota.Engine.Tests;

/// <summary>Casuale prevedibile: restituisce i valori in coda (indici degli spicchi).</summary>
internal sealed class FakeRandom(params int[] values) : IRandomSource
{
    private readonly Queue<int> _values = new(values);
    public int Next(int maxExclusive) => _values.Count > 0 ? _values.Dequeue() % maxExclusive : 0;
}

/// <summary>Frasi in ordine fisso.</summary>
internal sealed class FixedPuzzles(params string[] texts) : IPuzzleSource
{
    private readonly Queue<string> _texts = new(texts);
    public Puzzle Next(string? category = null) => Puzzle.Create(category ?? "Test", _texts.Dequeue());
}

public class GameTests
{
    // Ruota di prova: 0 = 300 €, 1 = Bancarotta, 2 = Passa, 3 = Jolly, 4 = 1000 €
    private static readonly Wheel TestWheel = new([
        new(WedgeKind.Money, 300), new(WedgeKind.Bankrupt), new(WedgeKind.Pass),
        new(WedgeKind.Jolly), new(WedgeKind.Money, 1000),
    ]);

    private const int M300 = 0, Bankrupt = 1, Pass = 2, Jolly = 3, M1000 = 4;

    private static (Game Game, PlayerState A, PlayerState B) NewGame(int[] spins, int? rounds = 3, params string[] phrases)
    {
        var a = new PlayerState(Guid.NewGuid(), "Anna");
        var b = new PlayerState(Guid.NewGuid(), "Bruno");
        var options = new GameOptions { Rounds = rounds, Wheel = TestWheel };
        var source = new FixedPuzzles(phrases.Length > 0 ? phrases : ["PIZZA MARGHERITA", "LA VITA È BELLA", "RITORNO AL FUTURO"]);
        return (new Game([a, b], options, source, new FakeRandom(spins)), a, b);
    }

    [Fact]
    public void Consonante_presente_vale_spicchio_per_occorrenze_e_mantiene_il_turno()
    {
        var (game, a, _) = NewGame([M300]);

        game.Spin(a.Id);
        var result = game.CallConsonant(a.Id, 'z'); // PIZZA MARGHERITA: 2 Z

        Assert.Equal(2, result.LettersFound);
        Assert.Equal(600, a.RoundMoney);
        Assert.Same(a, game.Current);
        Assert.Equal(GamePhase.ChooseAction, game.Phase);
    }

    [Fact]
    public void Consonante_assente_passa_il_turno()
    {
        var (game, a, b) = NewGame([M300]);

        game.Spin(a.Id);
        var result = game.CallConsonant(a.Id, 'b');

        Assert.Equal(TurnLoss.WrongConsonant, result.Loss);
        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Consonante_gia_chiamata_passa_il_turno()
    {
        var (game, a, b) = NewGame([M300, M300]);

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'p');
        game.Spin(a.Id);
        var result = game.CallConsonant(a.Id, 'P');

        Assert.Equal(TurnLoss.RepeatedConsonant, result.Loss);
        Assert.Same(b, game.Current);
        Assert.Equal(300, a.RoundMoney);
    }

    [Fact]
    public void Una_vocale_non_e_una_consonante()
    {
        var (game, a, _) = NewGame([M300]);
        game.Spin(a.Id);

        Assert.Throws<GameRuleException>(() => game.CallConsonant(a.Id, 'a'));
        Assert.Equal(GamePhase.CallConsonant, game.Phase);
    }

    [Fact]
    public void Bancarotta_azzera_solo_il_montepremi_del_round()
    {
        var (game, a, b) = NewGame([M1000, Bankrupt]);
        a.TotalMoney = 5000; // vinti nei round precedenti

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'r');
        game.Spin(a.Id);

        Assert.Equal(0, a.RoundMoney);
        Assert.Equal(5000, a.TotalMoney);
        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Passa_mantiene_i_soldi_e_passa_il_turno()
    {
        var (game, a, b) = NewGame([M300, Pass]);

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'p');
        var result = game.Spin(a.Id);

        Assert.Equal(TurnLoss.Pass, result.Loss);
        Assert.Equal(300, a.RoundMoney);
        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Spicchio_jolly_con_consonante_giusta_da_il_gettone_e_nessun_soldo()
    {
        var (game, a, _) = NewGame([Jolly]);

        game.Spin(a.Id);
        var result = game.CallConsonant(a.Id, 'z');

        Assert.True(result.JollyWon);
        Assert.True(a.HasJolly);
        Assert.Equal(0, a.RoundMoney);
        Assert.Same(a, game.Current);
    }

    [Fact]
    public void Spicchio_jolly_con_consonante_sbagliata_non_da_il_gettone()
    {
        var (game, a, b) = NewGame([Jolly]);

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'b');

        Assert.False(a.HasJolly);
        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Il_jolly_vinto_diventa_uno_spicchio_in_denaro_per_tutti_fino_a_fine_round()
    {
        var (game, a, b) = NewGame([Jolly, Jolly, Jolly]);
        Assert.Equal(WedgeKind.Jolly, game.Wheel.Wedges[Jolly].Kind);
        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'z');

        Assert.Equal(new Wedge(WedgeKind.Money, Wheel.JollyReplacement), game.Wheel.Wedges[Jolly]);
        Assert.Equal(TestWheel.Wedges.Count, game.Wheel.Wedges.Count);

        game.Spin(a.Id);
        var result = game.CallConsonant(a.Id, 'p');
        Assert.False(result.JollyWon);
        Assert.Equal(Wheel.JollyReplacement, a.RoundMoney);

        game.SkipTurn();
        Assert.Same(b, game.Current);
        Assert.DoesNotContain(game.Wheel.Wedges, w => w.Kind == WedgeKind.Jolly);
        game.Spin(b.Id);
        game.CallConsonant(b.Id, 'm');
        Assert.False(b.HasJolly);
    }

    [Fact]
    public void Usare_il_jolly_non_lo_rimette_sulla_ruota_nello_stesso_round()
    {
        var (game, a, _) = NewGame([Jolly, Pass]);
        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'z');
        game.Spin(a.Id);
        game.DecideJolly(a.Id, true);

        Assert.False(a.HasJolly);
        Assert.DoesNotContain(game.Wheel.Wedges, w => w.Kind == WedgeKind.Jolly);
    }

    [Fact]
    public void Nel_round_successivo_il_jolly_torna_ma_non_per_chi_ne_ha_gia_uno()
    {
        var (game, a, b) = NewGame([Jolly]);
        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'z');
        game.Solve(a.Id, "PIZZA MARGHERITA");
        game.StartNextRound();

        Assert.Same(b, game.Current);
        Assert.Equal(WedgeKind.Jolly, game.Wheel.Wedges[Jolly].Kind);
        game.SkipTurn();
        Assert.Same(a, game.Current);
        Assert.True(a.HasJolly);
        Assert.DoesNotContain(game.Wheel.Wedges, w => w.Kind == WedgeKind.Jolly);
    }

    [Fact]
    public void Un_jolly_non_vinto_resta_sulla_ruota()
    {
        var (game, a, b) = NewGame([Jolly]);
        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'b'); // non c'è

        Assert.Same(b, game.Current);
        Assert.Equal(WedgeKind.Jolly, game.Wheel.Wedges[Jolly].Kind);
    }

    [Fact]
    public void Con_il_jolly_il_giocatore_sceglie_e_salva_turno_e_soldi_dalla_bancarotta()
    {
        var (game, a, _) = NewGame([M1000, Bankrupt]);
        a.HasJolly = true;

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'r'); // 2 R = 2000 €
        game.Spin(a.Id);

        Assert.Equal(GamePhase.JollyDecision, game.Phase);
        Assert.Equal(TurnLoss.Bankrupt, game.PendingLoss);
        Assert.Equal(2000, a.RoundMoney); // non ancora perso

        game.DecideJolly(a.Id, useJolly: true);

        Assert.Equal(2000, a.RoundMoney);
        Assert.False(a.HasJolly);
        Assert.Same(a, game.Current);
        Assert.Equal(GamePhase.ChooseAction, game.Phase);
    }

    [Fact]
    public void Rifiutando_il_jolly_la_perdita_si_applica_e_il_gettone_resta()
    {
        var (game, a, b) = NewGame([M1000, Bankrupt]);
        a.HasJolly = true;

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'r');
        game.Spin(a.Id);
        game.DecideJolly(a.Id, useJolly: false);

        Assert.Equal(0, a.RoundMoney);
        Assert.True(a.HasJolly);
        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Il_jolly_salva_anche_il_passa_e_la_soluzione_sbagliata()
    {
        var (game, a, _) = NewGame([Pass]);
        a.HasJolly = true;

        game.Spin(a.Id);
        game.DecideJolly(a.Id, true);
        Assert.False(a.HasJolly);
        a.HasJolly = true;
        game.Solve(a.Id, "PIZZA NAPOLETANA");
        Assert.Equal(GamePhase.JollyDecision, game.Phase);
        game.DecideJolly(a.Id, true);

        Assert.Same(a, game.Current);
        Assert.False(a.HasJolly);
    }

    [Fact]
    public void Vocale_costa_500_e_serve_averli()
    {
        var (game, a, _) = NewGame([M300]);

        Assert.Throws<GameRuleException>(() => game.BuyVowel(a.Id, 'a'));

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'z'); // 600 €
        var result = game.BuyVowel(a.Id, 'à');

        Assert.Equal(3, result.LettersFound); // PIZZA MARGHERITA: 3 A
        Assert.Equal(100, a.RoundMoney);
        Assert.Same(a, game.Current);
    }

    [Fact]
    public void Vocale_assente_costa_comunque_e_passa_il_turno()
    {
        var (game, a, b) = NewGame([M300]);

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'z');
        var result = game.BuyVowel(a.Id, 'u');

        Assert.Equal(TurnLoss.WrongVowel, result.Loss);
        Assert.Equal(100, a.RoundMoney);
        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Soluzione_giusta_mette_il_montepremi_nel_salvadanaio_e_azzera_gli_altri()
    {
        var (game, a, b) = NewGame([M300, M1000]);

        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'b'); // sbagliata: tocca a Bruno
        game.Spin(b.Id);
        game.CallConsonant(b.Id, 'r'); // 2000 €
        a.RoundMoney = 700; // montepremi del round di Anna (non vinto)

        var result = game.Solve(b.Id, "pizza  margherita!");

        Assert.True(result.RoundWon);
        Assert.Equal(2000, b.TotalMoney);
        Assert.Equal(0, a.RoundMoney);
        Assert.Equal(0, b.RoundMoney);
        Assert.Equal(GamePhase.RoundOver, game.Phase);
        Assert.True(game.Puzzle.IsFullyRevealed);
    }

    [Fact]
    public void La_soluzione_ignora_accenti_apostrofi_e_maiuscole()
    {
        var (game, a, _) = NewGame([], 3, "C'È DI MEZZO IL MARE");

        var result = game.Solve(a.Id, "ce di mezzo il mare");

        Assert.True(result.RoundWon);
    }

    [Fact]
    public void Non_si_gira_quando_le_consonanti_sono_finite()
    {
        var (game, a, _) = NewGame([M300], 3, "AEIOU");

        Assert.Throws<GameRuleException>(() => game.Spin(a.Id));
    }

    [Fact]
    public void Solo_il_giocatore_di_turno_puo_agire()
    {
        var (game, _, b) = NewGame([M300]);

        Assert.Throws<GameRuleException>(() => game.Spin(b.Id));
    }

    [Fact]
    public void Ogni_round_inizia_un_giocatore_diverso_e_la_partita_finisce_al_numero_di_round()
    {
        var (game, a, b) = NewGame([], rounds: 2);

        game.Solve(a.Id, "pizza margherita");
        game.StartNextRound();
        Assert.Same(b, game.Current);
        Assert.Equal(2, game.RoundNumber);

        game.Solve(b.Id, "la vita è bella");
        // L'ultima frase resta visibile finché il conduttore non passa alla classifica
        Assert.Equal(GamePhase.RoundOver, game.Phase);
        Assert.True(game.RoundsFinished);
        Assert.Throws<GameRuleException>(() => game.StartNextRound());

        game.EndGame();
        Assert.Equal(GamePhase.GameOver, game.Phase);
    }

    [Fact]
    public void Saltare_il_turno_mantiene_soldi_e_jolly()
    {
        var (game, a, b) = NewGame([M300, M300]);
        a.HasJolly = true;
        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'p');
        game.Spin(a.Id);

        game.SkipTurn(); // mentre deve chiamare una consonante

        Assert.Same(b, game.Current);
        Assert.Equal(GamePhase.ChooseAction, game.Phase);
        Assert.Equal(300, a.RoundMoney);
        Assert.True(a.HasJolly);
    }

    [Fact]
    public void Saltare_il_turno_durante_la_scelta_del_jolly_applica_la_bancarotta()
    {
        var (game, a, b) = NewGame([M300, Bankrupt]);
        a.HasJolly = true;
        game.Spin(a.Id);
        game.CallConsonant(a.Id, 'p');
        game.Spin(a.Id);

        game.SkipTurn();

        Assert.Same(b, game.Current);
        Assert.Equal(0, a.RoundMoney);
        Assert.True(a.HasJolly);
        Assert.Equal(TurnLoss.None, game.PendingLoss);
    }

    [Fact]
    public void A_round_finito_non_c_e_un_turno_da_saltare()
    {
        var (game, a, _) = NewGame([]);
        game.Solve(a.Id, "pizza margherita");

        Assert.Throws<GameRuleException>(() => game.SkipTurn());
    }

    [Fact]
    public void Il_valore_dello_spicchio_usa_il_punto_delle_migliaia()
    {
        Assert.Equal("5.000 €", new Wedge(WedgeKind.Money, 5000).Label);
        Assert.Equal("300 €", new Wedge(WedgeKind.Money, 300).Label);
    }

    [Fact]
    public void Una_frase_scelta_dal_conduttore_non_esce_di_nuovo_dal_mazzo()
    {
        var deck = new PhraseDeck([new("A", "UNO"), new("A", "DUE"), new("A", "TRE")], new SecureRandomSource());

        deck.MarkUsed("DUE");

        Assert.Equal(["TRE", "UNO"], new[] { deck.Next().Text, deck.Next().Text }.Order());
    }

    [Fact]
    public void Con_round_infiniti_la_partita_si_chiude_a_mano()
    {
        var (game, a, _) = NewGame([], rounds: null);

        game.Solve(a.Id, "pizza margherita");
        Assert.Equal(GamePhase.RoundOver, game.Phase);

        game.EndGame();
        Assert.Equal(GamePhase.GameOver, game.Phase);
    }

    [Fact]
    public void Vince_il_salvadanaio_piu_alto()
    {
        var (game, a, b) = NewGame([]);
        a.TotalMoney = 3000;
        b.TotalMoney = 4500;

        Assert.Same(b, Assert.Single(game.Leaders()));
    }

    [Fact]
    public void Il_conduttore_puo_imporre_la_frase_del_round()
    {
        var (game, a, _) = NewGame([], rounds: 2);

        game.Solve(a.Id, "pizza margherita");
        game.StartNextRound(puzzle: Puzzle.Create("Famiglia", "Zio Pino in cucina"));

        Assert.Equal("Famiglia", game.Puzzle.Category);
        Assert.Equal("ZIO PINO IN CUCINA", game.Puzzle.Text);
    }
}
