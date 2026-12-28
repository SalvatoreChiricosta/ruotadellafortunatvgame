namespace Ruota.Engine;

/// <summary>Una riga del tabellone: riga (0–3), prima colonna (sulla griglia larga 14) e testo.</summary>
public sealed record BoardLine(int Row, int Column, string Text);

/// <summary>
/// Disposizione della frase sul tabellone classico a 4 righe da 12, 14, 14 e 12 caselle.
/// Le righe da 12 sono rientrate di una casella per lato rispetto a quelle da 14.
/// </summary>
public static class BoardLayout
{
    public const int Width = 14;
    public static readonly IReadOnlyList<int> RowSizes = [12, 14, 14, 12];

    // Per ogni numero di righe usate, le righe di partenza da provare (le frasi corte stanno al centro)
    private static readonly Dictionary<int, int[]> Starts = new()
    {
        [1] = [1, 2],
        [2] = [1],
        [3] = [0, 1],
        [4] = [0],
    };

    /// <summary>Dispone la frase andando a capo per parole intere; null se non entra.</summary>
    public static IReadOnlyList<BoardLine>? TryLayout(string text)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (words.Length == 0) return null;

        for (var lineCount = 1; lineCount <= RowSizes.Count; lineCount++)
        {
            foreach (var start in Starts[lineCount])
            {
                var lines = Wrap(words, start, lineCount);
                if (lines is not null) return lines;
            }
        }

        return null;
    }

    private static List<BoardLine>? Wrap(string[] words, int startRow, int lineCount)
    {
        var result = new List<BoardLine>();
        var next = 0;

        for (var row = startRow; row < startRow + lineCount; row++)
        {
            var capacity = RowSizes[row];
            var line = "";
            while (next < words.Length)
            {
                var candidate = line.Length == 0 ? words[next] : $"{line} {words[next]}";
                if (candidate.Length > capacity) break;
                line = candidate;
                next++;
            }

            if (line.Length == 0) return null;

            // Centrata nella riga, poi spostata sulla griglia larga 14
            var rowOffset = (Width - capacity) / 2;
            var column = rowOffset + (capacity - line.Length) / 2;
            result.Add(new BoardLine(row, column, line));
        }

        return next == words.Length ? result : null;
    }
}
