namespace Ruota.Engine;

/// <summary>Regole sulle lettere: vocali, consonanti, lettere accentate e confronto delle soluzioni.</summary>
public static class Letters
{
    public const string Vowels = "AEIOU";

    // Lettere accentate italiane (e le più comuni straniere) ricondotte alla lettera base.
    // Tabella esplicita invece di String.Normalize: funziona anche con InvariantGlobalization.
    private static readonly Dictionary<char, char> Accents = new()
    {
        ['À'] = 'A', ['Á'] = 'A', ['Â'] = 'A', ['Ä'] = 'A',
        ['È'] = 'E', ['É'] = 'E', ['Ê'] = 'E', ['Ë'] = 'E',
        ['Ì'] = 'I', ['Í'] = 'I', ['Î'] = 'I', ['Ï'] = 'I',
        ['Ò'] = 'O', ['Ó'] = 'O', ['Ô'] = 'O', ['Ö'] = 'O',
        ['Ù'] = 'U', ['Ú'] = 'U', ['Û'] = 'U', ['Ü'] = 'U',
        ['Ç'] = 'C', ['Ñ'] = 'N',
    };

    /// <summary>La lettera base A–Z di un carattere (È → E), oppure null se non è una lettera.</summary>
    public static char? BaseLetter(char c)
    {
        var upper = char.ToUpperInvariant(c);
        if (Accents.TryGetValue(upper, out var mapped)) return mapped;
        return upper is >= 'A' and <= 'Z' ? upper : null;
    }

    public static bool IsVowel(char letter) => Vowels.Contains(letter);

    public static bool IsConsonant(char letter) => letter is >= 'A' and <= 'Z' && !IsVowel(letter);

    /// <summary>
    /// Forma di confronto di una frase: solo le lettere base, senza spazi, punteggiatura, apostrofi e accenti.
    /// "C'è di mezzo il mare" e "ce di mezzo  il MARE" diventano uguali.
    /// </summary>
    public static string ComparisonKey(string text) =>
        string.Concat(text.Select(BaseLetter).Where(l => l is not null).Select(l => l!.Value));
}
