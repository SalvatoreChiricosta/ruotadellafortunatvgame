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

    /// <summary>
    /// Come ComparisonKey, ma i numeri in cifre diventano parole: la dettatura della tastiera
    /// scrive "7 nani" al posto di "sette nani".
    /// </summary>
    public static string AnswerKey(string text)
    {
        var expanded = new System.Text.StringBuilder();
        for (var i = 0; i < text.Length;)
        {
            var end = i;
            while (end < text.Length && char.IsAsciiDigit(text[end])) end++;
            if (end == i)
            {
                expanded.Append(text[i++]);
                continue;
            }
            // "20.000" è un numero solo: il punto separa le migliaia
            var digits = text[i..end];
            while (end + 3 < text.Length && text[end] == '.' && text[(end + 1)..(end + 4)].All(char.IsAsciiDigit)
                && (end + 4 == text.Length || !char.IsAsciiDigit(text[end + 4])))
            {
                digits += text[(end + 1)..(end + 4)];
                end += 4;
            }
            expanded.Append(digits.Length <= 6 ? NumberInWords(int.Parse(digits)) : digits);
            i = end;
        }
        return ComparisonKey(expanded.ToString());
    }

    private static readonly string[] Units =
    [
        "zero", "uno", "due", "tre", "quattro", "cinque", "sei", "sette", "otto", "nove", "dieci", "undici", "dodici",
        "tredici", "quattordici", "quindici", "sedici", "diciassette", "diciotto", "diciannove",
    ];
    private static readonly string[] Tens = ["", "", "venti", "trenta", "quaranta", "cinquanta", "sessanta", "settanta", "ottanta", "novanta"];

    /// <summary>Un numero da 0 a 999.999 in parole italiane.</summary>
    internal static string NumberInWords(int n)
    {
        if (n < 20) return Units[n];
        if (n < 100)
        {
            var unit = n % 10;
            var tens = Tens[n / 10];
            // ventuno, ventotto: davanti a vocale la decina perde l'ultima
            return unit == 0 ? tens : (unit is 1 or 8 ? tens[..^1] : tens) + Units[unit];
        }
        if (n < 1000)
        {
            var rest = n % 100;
            return (n < 200 ? "" : Units[n / 100]) + "cento" + (rest == 0 ? "" : NumberInWords(rest));
        }
        var thousands = n / 1000;
        return (thousands == 1 ? "mille" : NumberInWords(thousands) + "mila") + (n % 1000 == 0 ? "" : NumberInWords(n % 1000));
    }
}
