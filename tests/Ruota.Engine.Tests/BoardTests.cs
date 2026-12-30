using Ruota.Engine;

namespace Ruota.Engine.Tests;

public class BoardTests
{
    [Fact]
    public void Una_frase_corta_sta_su_una_riga_centrale_centrata()
    {
        var lines = BoardLayout.TryLayout("PIZZA")!;

        var line = Assert.Single(lines);
        Assert.Equal(1, line.Row);
        Assert.Equal(4, line.Column); // (14 - 5) / 2
    }

    [Fact]
    public void Le_righe_rispettano_la_capienza_e_vanno_a_capo_per_parole()
    {
        var lines = BoardLayout.TryLayout("TRA IL DIRE E IL FARE C'È DI MEZZO IL MARE")!;

        Assert.All(lines, l => Assert.True(l.Text.Length <= BoardLayout.RowSizes[l.Row]));
        Assert.Equal("TRA IL DIRE E IL FARE C'È DI MEZZO IL MARE", string.Join(' ', lines.Select(l => l.Text)));
    }

    [Fact]
    public void Una_frase_troppo_lunga_non_entra()
    {
        Assert.Null(BoardLayout.TryLayout("QUESTA FRASE È DECISAMENTE TROPPO LUNGA PER STARE SUL TABELLONE CLASSICO A QUATTRO RIGHE"));
        Assert.Throws<ArgumentException>(() => Puzzle.Create("Test", "PRECIPITEVOLISSIMEVOLMENTE"));
    }

    [Fact]
    public void Il_tabellone_mostra_solo_le_lettere_scoperte_e_le_accentate_valgono_come_base()
    {
        var puzzle = Puzzle.Create("Cinema", "la vita è bella");

        puzzle.Reveal('E');

        Assert.Equal("__ ____ È _E___", puzzle.Masked);
        Assert.Equal(2, puzzle.Count('E'));
    }

    [Fact]
    public void Il_set_di_frasi_del_repo_e_tutto_valido()
    {
        var phrases = PhraseLoader.Load(File.ReadAllText("frasi-it.json"));

        Assert.NotEmpty(phrases);
        Assert.Empty(PhraseLoader.Invalid(phrases));
    }

    [Fact]
    public void Il_set_di_frasi_del_repo_non_ha_doppioni()
    {
        var phrases = PhraseLoader.Load(File.ReadAllText("frasi-it.json"));

        var duplicates = phrases.GroupBy(p => Letters.ComparisonKey(p.Text)).Where(g => g.Count() > 1).Select(g => g.First().Text);

        Assert.Empty(duplicates);
    }

    [Fact]
    public void Il_set_di_frasi_del_repo_ha_categorie_normali_e_nerd()
    {
        var phrases = PhraseLoader.Load(File.ReadAllText("frasi-it.json"));

        Assert.Contains(phrases, p => p is { Category: "Videogiochi", Nerd: true });
        Assert.Contains(phrases, p => p is { Category: "Anime e manga", Nerd: true });
        Assert.Contains(phrases, p => p is { Category: "Cinema", Nerd: false });
    }

    private static readonly PhraseEntry[] WithNerd =
    [
        new("Cucina", "PIZZA"), new("Storia", "ROMA"),
        new("Videogiochi", "TETRIS", Nerd: true), new("Anime", "NARUTO", Nerd: true),
    ];

    [Fact]
    public void Le_frasi_nerd_sono_escluse_finche_non_si_attivano()
    {
        var deck = new PhraseDeck(WithNerd, new SecureRandomSource());

        // Più estrazioni delle frasi normali: anche quando il mazzo si rimescola
        var drawn = Enumerable.Range(0, 20).Select(_ => deck.Next().Category).ToHashSet();

        Assert.Equal(["Cucina", "Storia"], drawn.Order());
        Assert.Equal(["Cucina", "Storia"], deck.Categories);
        Assert.Throws<ArgumentException>(() => deck.Next("Videogiochi"));
    }

    [Fact]
    public void Con_le_frasi_nerd_attive_il_mazzo_le_comprende_tutte_senza_ripetere()
    {
        var deck = new PhraseDeck(WithNerd, new SecureRandomSource()) { IncludeNerd = true };

        Assert.Equal("Videogiochi", deck.Next("Videogiochi").Category);
        var others = Enumerable.Range(0, 3).Select(_ => deck.Next().Text).Order();

        Assert.Equal(["NARUTO", "PIZZA", "ROMA"], others);
    }

    [Fact]
    public void Le_frasi_nerd_si_possono_spegnere_di_nuovo()
    {
        var deck = new PhraseDeck(WithNerd, new SecureRandomSource()) { IncludeNerd = true };
        deck.Next("Anime");

        deck.IncludeNerd = false;

        Assert.All(Enumerable.Range(0, 10), _ => Assert.Contains(deck.Next().Category, new[] { "Cucina", "Storia" }));
    }

    [Fact]
    public void Il_mazzo_non_ripete_le_frasi_finche_non_e_finito()
    {
        var phrases = new[] { new PhraseEntry("A", "UNO"), new PhraseEntry("A", "DUE"), new PhraseEntry("A", "TRE") };
        var deck = new PhraseDeck(phrases, new SecureRandomSource());

        var drawn = Enumerable.Range(0, 3).Select(_ => deck.Next().Text).ToHashSet();

        Assert.Equal(3, drawn.Count);
    }

    private static readonly PhraseEntry[] Mixed =
    [
        new("Cucina", "PIZZA"), new("Cucina", "PASTA"), new("Cucina", "GELATO"),
        new("Cinema", "TITANIC"), new("Storia", "ROMA"),
    ];

    [Fact]
    public void A_caso_non_escono_due_round_di_fila_della_stessa_categoria()
    {
        for (var run = 0; run < 50; run++)
        {
            var deck = new PhraseDeck(Mixed, new SecureRandomSource());
            var categories = Enumerable.Range(0, 3).Select(_ => deck.Next().Category).ToArray();

            // Con 3 frasi di cucina su 5, le prime 3 possono sempre alternare le categorie
            for (var i = 1; i < categories.Length; i++) Assert.NotEqual(categories[i - 1], categories[i]);
        }
    }

    [Fact]
    public void Il_conduttore_puo_scegliere_la_categoria()
    {
        var deck = new PhraseDeck(Mixed, new SecureRandomSource());

        Assert.Equal("Cinema", deck.Next("Cinema").Category);
        Assert.Equal("Cinema", deck.Next("Cinema").Category); // finita la categoria, si rimescola
        Assert.Throws<ArgumentException>(() => deck.Next("Sport"));
        Assert.Equal(new[] { "Cucina", "Cinema", "Storia" }, deck.Categories);
    }

    [Theory]
    [InlineData("Biancaneve e i sette nani", "biancaneve e i 7 nani")]
    [InlineData("La carica dei centouno", "la carica dei 101")]
    [InlineData("Ventimila leghe sotto i mari", "20.000 leghe sotto i mari")]
    [InlineData("Il giro del mondo in ottanta giorni", "il giro del mondo in 80 giorni.")]
    [InlineData("La spedizione dei mille", "la spedizione dei 1000")]
    [InlineData("Ventotto candeline", "28 candeline")]
    public void La_dettatura_scrive_i_numeri_in_cifre_e_la_risposta_vale_lo_stesso(string phrase, string answer)
    {
        var puzzle = Puzzle.Create("Test", phrase);

        Assert.True(puzzle.IsSolution(answer));
        Assert.False(puzzle.IsSolution(answer + " 5"));
    }
}
