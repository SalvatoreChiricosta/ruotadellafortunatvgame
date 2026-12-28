namespace Ruota.Engine;

/// <summary>La frase di un round: categoria, testo, disposizione sul tabellone e lettere scoperte.</summary>
public sealed class Puzzle
{
    private readonly HashSet<char> _revealed = [];

    private Puzzle(string category, string text, IReadOnlyList<BoardLine> lines)
    {
        Category = category;
        Text = text;
        Lines = lines;
    }

    public string Category { get; }
    public string Text { get; }
    public IReadOnlyList<BoardLine> Lines { get; }

    /// <summary>Crea la frase in maiuscolo; errore se non entra nel tabellone o non contiene lettere.</summary>
    public static Puzzle Create(string category, string text)
    {
        var normalized = string.Join(' ', text.Trim().ToUpperInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (Letters.ComparisonKey(normalized).Length == 0)
            throw new ArgumentException($"La frase \"{text}\" non contiene lettere.", nameof(text));

        var lines = BoardLayout.TryLayout(normalized)
            ?? throw new ArgumentException($"La frase \"{text}\" non entra nel tabellone.", nameof(text));

        return new Puzzle(category, normalized, lines);
    }

    /// <summary>Quante volte compare la lettera base (le accentate contano: È vale come E).</summary>
    public int Count(char letter) => Text.Count(c => Letters.BaseLetter(c) == letter);

    /// <summary>Scopre la lettera e restituisce quante caselle ha acceso.</summary>
    public int Reveal(char letter)
    {
        _revealed.Add(letter);
        return Count(letter);
    }

    public bool IsRevealed(char letter) => _revealed.Contains(letter);

    public void RevealAll()
    {
        foreach (var c in Text)
        {
            if (Letters.BaseLetter(c) is { } letter) _revealed.Add(letter);
        }
    }

    private IEnumerable<char> HiddenLetters =>
        Text.Select(Letters.BaseLetter).OfType<char>().Where(l => !_revealed.Contains(l));

    public bool HasHiddenConsonants => HiddenLetters.Any(Letters.IsConsonant);
    public bool HasHiddenVowels => HiddenLetters.Any(Letters.IsVowel);
    public bool IsFullyRevealed => !HiddenLetters.Any();

    /// <summary>Il testo come lo vede il pubblico: lettere coperte sostituite da '_', il resto visibile.</summary>
    public string Masked => string.Concat(Text.Select(c =>
        Letters.BaseLetter(c) is { } l && !_revealed.Contains(l) ? '_' : c));

    public bool IsSolution(string answer) => Letters.ComparisonKey(answer) == Letters.ComparisonKey(Text);
}
