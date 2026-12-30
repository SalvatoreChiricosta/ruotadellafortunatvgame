namespace Ruota.Engine;

/// <summary>La frase di un round: categoria, testo, disposizione sul tabellone e lettere scoperte.</summary>
public sealed class Puzzle
{
    private readonly HashSet<char> _revealed = [];
    private readonly HashSet<int> _revealedTiles = []; // caselle scoperte una alla volta (Triplete)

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

    /// <summary>Scopre una sola casella coperta a caso, anche se la stessa lettera compare altrove.</summary>
    public void RevealRandomTile(IRandomSource random)
    {
        var hidden = Enumerable.Range(0, Text.Length).Where(IsHidden).ToArray();
        if (hidden.Length > 0) _revealedTiles.Add(hidden[random.Next(hidden.Length)]);
    }

    private bool IsHidden(int index) =>
        Letters.BaseLetter(Text[index]) is { } l && !_revealed.Contains(l) && !_revealedTiles.Contains(index);

    private IEnumerable<char> HiddenLetters =>
        Enumerable.Range(0, Text.Length).Where(IsHidden).Select(i => Letters.BaseLetter(Text[i])!.Value);

    public bool HasHiddenConsonants => HiddenLetters.Any(Letters.IsConsonant);
    public bool HasHiddenVowels => HiddenLetters.Any(Letters.IsVowel);
    public bool IsFullyRevealed => !HiddenLetters.Any();

    /// <summary>Il testo come lo vede il pubblico: lettere coperte sostituite da '_', il resto visibile.</summary>
    public string Masked => string.Concat(Text.Select((c, i) => IsHidden(i) ? '_' : c));

    /// <summary>Le righe del tabellone come le vede il pubblico.</summary>
    public IReadOnlyList<BoardLine> MaskedLines
    {
        get
        {
            // Le righe, unite da uno spazio, ricompongono il testo: ognuna ne è un tratto
            var masked = Masked;
            var start = 0;
            var result = new List<BoardLine>();
            foreach (var line in Lines)
            {
                result.Add(line with { Text = masked.Substring(start, line.Text.Length) });
                start += line.Text.Length + 1;
            }
            return result;
        }
    }

    public bool IsSolution(string answer) => Letters.AnswerKey(answer) == Letters.AnswerKey(Text);
}
