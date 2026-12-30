using System.Globalization;

namespace Ruota.Engine;

public enum WedgeKind
{
    Money,
    Bankrupt,
    Pass,
    Jolly,
}

public static class Money
{
    // Formato italiano esplicito (5.000): non dipende dalla lingua del server
    private static readonly NumberFormatInfo Euro = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    public static string Format(int value) => $"{value.ToString("N0", Euro)} €";
}

/// <summary>
/// Uno spicchio della ruota. Value conta solo per gli spicchi in euro.
/// Top è lo spicchio speciale: uno solo sulla ruota, il suo valore cresce di round in round.
/// </summary>
public sealed record Wedge(WedgeKind Kind, int Value = 0, bool Top = false)
{
    public string Label => Kind switch
    {
        WedgeKind.Money => Money.Format(Value),
        WedgeKind.Bankrupt => "BANCAROTTA",
        WedgeKind.Pass => "PASSA",
        WedgeKind.Jolly => "JOLLY",
        _ => Kind.ToString(),
    };
}

/// <summary>La ruota: un elenco ordinato di spicchi, in senso orario.</summary>
public sealed class Wheel
{
    public Wheel(IEnumerable<Wedge> wedges)
    {
        Wedges = wedges.ToArray();
        if (Wedges.Count == 0) throw new ArgumentException("La ruota deve avere almeno uno spicchio.", nameof(wedges));
    }

    public IReadOnlyList<Wedge> Wedges { get; }

    /// <summary>Valore dello spicchio che prende il posto del Jolly quando non è più in palio.</summary>
    public const int JollyReplacement = 500;

    /// <summary>Valori dello spicchio speciale nei round 1, 2, 3; dal terzo in poi resta l'ultimo.</summary>
    public static IReadOnlyList<int> TopValues { get; } = [1500, 2000, 5000];

    /// <summary>La stessa ruota con lo spicchio speciale al valore del round (da 1): le posizioni non cambiano.</summary>
    public Wheel ForRound(int round)
    {
        var value = TopValues[Math.Clamp(round, 1, TopValues.Count) - 1];
        return new(Wedges.Select(w => w.Top ? w with { Value = value } : w));
    }

    /// <summary>La stessa ruota con uno spicchio in euro al posto del Jolly: le posizioni non cambiano.</summary>
    public Wheel WithoutJolly() => new(Wedges.Select(w => w.Kind == WedgeKind.Jolly ? M(JollyReplacement) : w));

    private static Wedge M(int value) => new(WedgeKind.Money, value);

    /// <summary>
    /// Ruota predefinita a 24 spicchi: valori da 100 a 1.000, un solo spicchio speciale,
    /// 2 Bancarotta, 1 Passa, 1 Jolly, alternati per non avere spicchi uguali vicini.
    /// </summary>
    public static Wheel Default { get; } = new([
        new(WedgeKind.Money, TopValues[0], Top: true), M(300), M(500), new(WedgeKind.Bankrupt), M(200), M(800),
        M(400), M(100), new(WedgeKind.Jolly), M(600), M(300), M(800),
        M(200), new(WedgeKind.Pass), M(500), M(400), M(1000), M(100),
        new(WedgeKind.Bankrupt), M(300), M(500), M(200), M(600), M(400),
    ]);
}
