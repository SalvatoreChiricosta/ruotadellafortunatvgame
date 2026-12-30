using Ruota.Engine;

namespace Ruota.Engine.Tests;

public class WheelTests
{
    [Theory]
    [InlineData(1, 1500)]
    [InlineData(2, 2000)]
    [InlineData(3, 5000)]
    [InlineData(4, 5000)]
    [InlineData(10, 5000)]
    public void Un_solo_spicchio_sopra_i_mille_che_cresce_a_ogni_round(int round, int expected)
    {
        var wheel = Wheel.Default.ForRound(round);

        Assert.Equal(24, wheel.Wedges.Count);
        Assert.Equal(new Wedge(WedgeKind.Money, expected, Top: true), Assert.Single(wheel.Wedges, w => w.Value > 1000));
        Assert.Equal(expected, wheel.WithoutJolly().Wedges.Max(w => w.Value));
    }

    [Fact]
    public void Nessuno_spicchio_uguale_vicino_nemmeno_senza_jolly()
    {
        foreach (var wheel in new[] { Wheel.Default, Wheel.Default.WithoutJolly() })
        {
            for (var i = 0; i < wheel.Wedges.Count; i++)
                Assert.NotEqual(wheel.Wedges[i], wheel.Wedges[(i + 1) % wheel.Wedges.Count]);
        }
    }

    [Fact]
    public void In_partita_il_valore_segue_il_round()
    {
        PlayerState a = new(Guid.NewGuid(), "Anna"), b = new(Guid.NewGuid(), "Bruno");
        var game = new Game([a, b], new GameOptions { Rounds = null }, new FixedPuzzles("PIZZA", "PASTA", "GELATO"), new FakeRandom());
        var values = new List<int>();

        foreach (var solution in new[] { "pizza", "pasta", "gelato" })
        {
            values.Add(game.Wheel.Wedges.Single(w => w.Top).Value);
            game.Solve(game.Current.Id, solution);
            if (values.Count < 3) game.StartNextRound();
        }

        Assert.Equal([1500, 2000, 5000], values);
    }
}
