using Ruota.Engine;

namespace Ruota.Engine.Tests;

public class TripleteTests
{
    private static readonly string[] Phrases = ["IL MARE", "LA SPIAGGIA", "OMBRELLONE CHIUSO"];

    private static Game NewGame(out PlayerState a, out PlayerState b, int? rounds = 1, bool triplete = true)
    {
        a = new PlayerState(Guid.NewGuid(), "Anna");
        b = new PlayerState(Guid.NewGuid(), "Bruno");
        var options = new GameOptions { Rounds = rounds, FinalRound = true, Triplete = triplete };
        var game = new Game([a, b], options, new FixedPuzzles("PIZZA", "PASTA", "GELATO"), new FakeRandom());
        return game;
    }

    private static Game Started(out PlayerState a, out PlayerState b)
    {
        var game = NewGame(out a, out b);
        game.Solve(a.Id, "pizza");
        game.StartTriplete(Phrases.Select(p => Puzzle.Create("Mare", p)).ToArray());
        return game;
    }

    private static PlayResult Win(Game game, PlayerState player)
    {
        game.Book(player.Id);
        return game.AnswerTriplete(player.Id, game.Puzzle.Text);
    }

    [Fact]
    public void Si_gioca_solo_dopo_l_ultimo_round_e_se_attivo()
    {
        var two = NewGame(out var a, out _, rounds: 2);
        Assert.False(two.CanStartTriplete);
        two.Solve(a.Id, "pizza");
        Assert.False(two.CanStartTriplete);

        var off = NewGame(out a, out _, triplete: false);
        off.Solve(a.Id, "pizza");
        Assert.False(off.CanStartTriplete);
    }

    [Fact]
    public void Si_scopre_una_casella_alla_volta_anche_se_la_lettera_si_ripete()
    {
        var game = Started(out _, out _);
        game.AnswerWrongForAll();
        game.StartNextManche(); // LA SPIAGGIA: 4 A

        game.RevealTile(); // L
        game.RevealTile(); // la prima A

        Assert.Equal("LA ________", game.Puzzle.Masked);
        Assert.Equal(game.Puzzle.Masked, string.Join(' ', game.Puzzle.MaskedLines.Select(l => l.Text)));
    }

    [Fact]
    public void La_prima_prenotazione_ferma_il_tabellone()
    {
        var game = Started(out var a, out var b);

        game.Book(b.Id);

        Assert.Same(b, game.Current);
        Assert.Throws<GameRuleException>(() => game.Book(a.Id));
        Assert.Throws<GameRuleException>(() => game.RevealTile());
        Assert.Throws<GameRuleException>(() => game.AnswerTriplete(a.Id, "il mare"));
    }

    [Fact]
    public void Chi_sbaglia_e_fuori_per_quella_frase_e_rientra_nella_successiva()
    {
        var game = Started(out var a, out var b);
        game.Book(a.Id);
        game.AnswerTriplete(a.Id, "il cane");

        Assert.Equal(GamePhase.TripleteReveal, game.Phase);
        Assert.Throws<GameRuleException>(() => game.Book(a.Id));
        Assert.Equal(1000, Win(game, b).Earned);
        Assert.Equal(1000, b.TotalMoney);

        game.StartNextManche();
        game.Book(a.Id);
        Assert.Same(a, game.Current);
    }

    [Fact]
    public void Se_sbagliano_tutti_la_frase_non_la_vince_nessuno()
    {
        var game = Started(out var a, out var b);

        game.AnswerWrongForAll();

        Assert.Equal(GamePhase.TripleteOver, game.Phase);
        Assert.Equal([null], game.TripleteWinners);
        Assert.True(game.Puzzle.IsFullyRevealed);
        Assert.Equal(0, a.TotalMoney + b.TotalMoney);
    }

    [Fact]
    public void Tabellone_tutto_scoperto_senza_risposte_non_vince_nessuno()
    {
        var game = Started(out _, out _);

        for (var i = 0; i < 6; i++) game.RevealTile(); // IL MARE

        Assert.Equal(GamePhase.TripleteOver, game.Phase);
        Assert.Equal([null], game.TripleteWinners);
    }

    [Fact]
    public void Tre_su_tre_vale_5000_in_tutto_e_poi_si_va_al_finale()
    {
        var game = Started(out var a, out _);

        Win(game, a);
        game.StartNextManche();
        Win(game, a);
        game.StartNextManche();
        var last = Win(game, a);

        Assert.Equal(3000, last.Earned);
        Assert.Equal(5000, a.TotalMoney);
        Assert.Equal(GamePhase.RoundOver, game.Phase);
        Assert.False(game.CanStartTriplete);
        Assert.True(game.CanStartFinal);
    }

    [Theory]
    [InlineData(0, 0, 1)]
    [InlineData(0, 1, 0)]
    [InlineData(1, 0, 0)]
    public void Senza_tre_su_tre_ogni_frase_vale_1000(int first, int second, int third)
    {
        var game = Started(out var a, out var b);
        PlayerState[] players = [a, b];

        Win(game, players[first]);
        game.StartNextManche();
        Win(game, players[second]);
        game.StartNextManche();
        Win(game, players[third]);

        Assert.Equal(2000, a.TotalMoney);
        Assert.Equal(1000, b.TotalMoney);
    }

    [Fact]
    public void Con_round_infiniti_dopo_il_triplete_si_puo_giocare_un_altro_round()
    {
        var game = NewGame(out var a, out _, rounds: null);
        game.Solve(a.Id, "pizza");
        game.StartTriplete(Phrases.Select(p => Puzzle.Create("Mare", p)).ToArray());
        for (var i = 0; i < 3; i++)
        {
            if (i > 0) game.StartNextManche();
            game.AnswerWrongForAll();
        }

        game.StartNextRound();

        Assert.Equal(GamePhase.ChooseAction, game.Phase);
        Assert.Equal(2, game.RoundNumber);
    }

    [Fact]
    public void I_terzetti_del_repo_sono_validi_e_sempre_piu_lunghi()
    {
        var json = File.ReadAllText("frasi-it.json");
        var triplets = PhraseLoader.LoadTriplets(json);

        Assert.Contains(triplets, t => t.Nerd);
        Assert.Contains(triplets, t => !t.Nerd);
        Assert.Empty(triplets.Where(t => !PhraseLoader.IsValid(t)).Select(t => t.Theme));
        Assert.Empty(triplets.Where(t =>
        {
            var lengths = t.Phrases.Select(p => Letters.ComparisonKey(p).Length).ToArray();
            return !(lengths[0] < lengths[1] && lengths[1] < lengths[2]);
        }).Select(t => t.Theme));

        var all = PhraseLoader.Load(json).Select(p => p.Text).Concat(triplets.SelectMany(t => t.Phrases));
        Assert.Empty(all.GroupBy(Letters.ComparisonKey).Where(g => g.Count() > 1).Select(g => g.First()));
    }

    [Fact]
    public void Il_mazzo_dei_terzetti_non_ripete_e_rispetta_l_opzione_nerd()
    {
        Triplet[] all = [new("Mare", Phrases), new("Monti", ["LA NEVE", "IL RIFUGIO", "SCARPONI PESANTI"]), new("Giochi", ["TETRIS", "PAC MAN", "SPACE INVADERS"], Nerd: true)];
        var deck = new TripletDeck(all, new SecureRandomSource());

        var first = new[] { deck.Next(false)[0].Category, deck.Next(false)[0].Category };

        Assert.Equal(["Mare", "Monti"], first.Order());
        Assert.NotEqual("Giochi", deck.Next(false)[0].Category);
    }
}

internal static class TripleteTestExtensions
{
    public static void AnswerWrongForAll(this Game game)
    {
        foreach (var player in game.Players)
        {
            game.Book(player.Id);
            game.AnswerTriplete(player.Id, "sbagliata");
        }
    }
}
