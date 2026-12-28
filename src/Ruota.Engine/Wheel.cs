using System.Globalization;

namespace Ruota.Engine;

public enum WedgeKind
{
    Money,
    Bankrupt,
    Pass,
    Jolly,
}

/// <summary>Uno spicchio della ruota. Value conta solo per gli spicchi in euro.</summary>
public sealed record Wedge(WedgeKind Kind, int Value = 0)
{
    // Formato italiano esplicito (5.000): non dipende dalla lingua del server
    private static readonly NumberFormatInfo Euro = new() { NumberGroupSeparator = ".", NumberDecimalSeparator = "," };

    public string Label => Kind switch
    {
        WedgeKind.Money => $"{Value.ToString("N0", Euro)} €",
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

    private static Wedge M(int value) => new(WedgeKind.Money, value);

    /// <summary>
    /// Ruota predefinita a 24 spicchi: tutti i valori richiesti, quelli bassi ripetuti,
    /// 2 Bancarotta, 1 Passa, 1 Jolly, alternati per non avere spicchi uguali vicini.
    /// </summary>
    public static Wheel Default { get; } = new([
        M(5000), M(300), M(500), new(WedgeKind.Bankrupt), M(200), M(800),
        M(400), M(100), new(WedgeKind.Jolly), M(600), M(300), M(1500),
        M(200), new(WedgeKind.Pass), M(500), M(400), M(1000), M(100),
        new(WedgeKind.Bankrupt), M(300), M(2000), M(200), M(600), M(400),
    ]);
}
