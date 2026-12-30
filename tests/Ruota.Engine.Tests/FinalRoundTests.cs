using Ruota.Engine;

namespace Ruota.Engine.Tests;

public class FinalRoundTests
{
    private const string FinalPhrase = "PIZZA MARGHERITA";

    /// <summary>Partita di un round con il round finale attivo; il primo round è risolto da Anna.</summary>
    private static (Game Game, PlayerState A, PlayerState B) AfterLastRound(int? rounds = 1, int totalA = 3000, int totalB = 1000, params int[] random)
    {
        var a = new PlayerState(Guid.NewGuid(), "Anna");
        var b = new PlayerState(Guid.NewGuid(), "Bruno");
        var options = new GameOptions { Rounds = rounds, FinalRound = true };
        var game = new Game([a, b], options, new FixedPuzzles("IL GLADIATORE", FinalPhrase), new FakeRandom(random));
        game.Solve(a.Id, "il gladiatore");
        a.TotalMoney = totalA;
        b.TotalMoney = totalB;
        return (game, a, b);
    }

    private static (Game Game, PlayerState A, PlayerState B) InFinalSolve()
    {
        var setup = AfterLastRound();
        setup.Game.StartFinal();
        setup.Game.ChooseFinalLetters(setup.A.Id, "PGMA");
        return setup;
    }

    [Fact]
    public void Dopo_l_ultimo_round_resta_solo_il_round_finale()
    {
        var (game, _, _) = AfterLastRound();

        Assert.Equal(GamePhase.RoundOver, game.Phase);
        Assert.True(game.CanStartFinal);
        Assert.True(game.RoundsFinished);
        Assert.Throws<GameRuleException>(() => game.StartNextRound());
    }

    [Fact]
    public void Il_finale_non_parte_prima_dell_ultimo_round()
    {
        var (game, _, _) = AfterLastRound(rounds: 2);

        Assert.False(game.CanStartFinal);
        Assert.Throws<GameRuleException>(() => game.StartFinal());
    }

    [Fact]
    public void Con_round_infiniti_si_puo_scegliere_tra_finale_e_altro_round()
    {
        var (game, _, _) = AfterLastRound(rounds: null);

        Assert.True(game.CanStartFinal);
        Assert.False(game.RoundsFinished);
        game.StartNextRound();
        Assert.Equal(GamePhase.ChooseAction, game.Phase);
    }

    [Fact]
    public void Gioca_il_salvadanaio_piu_alto_con_RST_scoperte()
    {
        var (game, _, b) = AfterLastRound(totalA: 1000, totalB: 3000);

        game.StartFinal();

        Assert.Same(b, game.Current);
        Assert.Equal(GamePhase.FinalLetters, game.Phase);
        Assert.Equal("RST", string.Concat(game.CalledLetters.Order()));
        Assert.Equal("_____ __R___R_T_", game.Puzzle.Masked);
    }

    [Fact]
    public void A_parita_il_finalista_e_estratto_a_sorte()
    {
        // FakeRandom restituisce 1: secondo dei due a pari merito
        var (game, _, b) = AfterLastRound(totalA: 2000, totalB: 2000, random: 1);

        game.StartFinal();

        Assert.Same(b, game.Current);
    }

    [Fact]
    public void Le_lettere_scelte_si_scoprono_e_si_passa_alla_soluzione()
    {
        var (game, a, _) = AfterLastRound();
        game.StartFinal();

        var result = game.ChooseFinalLetters(a.Id, "pgmà");

        Assert.Equal(6, result.LettersFound); // P, G, M e 3 A
        Assert.Equal("P___A MARG__R_TA", game.Puzzle.Masked);
        Assert.Equal(GamePhase.FinalSolve, game.Phase);
    }

    [Theory]
    [InlineData("PGM")]   // manca la vocale
    [InlineData("PGAI")]  // due vocali
    [InlineData("PGMZA")] // quattro consonanti
    [InlineData("PPGA")]  // consonante ripetuta
    [InlineData("PGRA")]  // R è già scoperta
    [InlineData("PGMT")]  // T è già scoperta, e manca la vocale
    public void Lettere_non_valide_rifiutate_senza_scoprire_niente(string letters)
    {
        var (game, a, _) = AfterLastRound();
        game.StartFinal();
        var before = game.Puzzle.Masked;

        Assert.Throws<GameRuleException>(() => game.ChooseFinalLetters(a.Id, letters));

        Assert.Equal(before, game.Puzzle.Masked);
        Assert.Equal(GamePhase.FinalLetters, game.Phase);
    }

    [Fact]
    public void Solo_il_finalista_puo_giocare()
    {
        var (game, a, b) = AfterLastRound();
        game.StartFinal();

        Assert.Throws<GameRuleException>(() => game.ChooseFinalLetters(b.Id, "PGMA"));
        game.ChooseFinalLetters(a.Id, "PGMA");
        Assert.Throws<GameRuleException>(() => game.SolveFinal(b.Id, FinalPhrase));
    }

    [Fact]
    public void Si_puo_sbagliare_e_riprovare_poi_la_soluzione_giusta_vale_il_premio()
    {
        var (game, a, b) = InFinalSolve();

        Assert.Equal(TurnLoss.WrongSolution, game.SolveFinal(a.Id, "pizza napoletana").Loss);
        Assert.Equal(GamePhase.FinalSolve, game.Phase);
        var result = game.SolveFinal(a.Id, "pizza margherita");

        Assert.True(result.RoundWon);
        Assert.Equal(3000 + game.FinalPrize, a.TotalMoney);
        Assert.Equal(1000, b.TotalMoney);
        Assert.Equal(GamePhase.FinalOver, game.Phase);
    }

    [Fact]
    public void A_tempo_scaduto_la_frase_si_scopre_e_il_salvadanaio_non_cambia()
    {
        var (game, a, _) = InFinalSolve();

        game.ExpireFinal();

        Assert.True(game.Puzzle.IsFullyRevealed);
        Assert.Equal(3000, a.TotalMoney);
        Assert.Throws<GameRuleException>(() => game.SolveFinal(a.Id, FinalPhrase));
        game.EndGame();
        Assert.Equal(GamePhase.GameOver, game.Phase);
    }

    [Fact]
    public void La_partita_si_puo_chiudere_durante_la_scelta_ma_non_durante_la_soluzione()
    {
        var (choosing, _, _) = AfterLastRound();
        choosing.StartFinal();
        choosing.EndGame();
        Assert.Equal(GamePhase.GameOver, choosing.Phase);

        var (solving, _, _) = InFinalSolve();
        Assert.Throws<GameRuleException>(() => solving.EndGame());
    }
}
