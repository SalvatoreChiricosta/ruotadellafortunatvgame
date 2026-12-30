using System.Security.Cryptography;
using System.Text.Json;

namespace Ruota.Engine;

/// <summary>Sorgente di numeri casuali: sostituibile nei test per avere spicchi prevedibili.</summary>
public interface IRandomSource
{
    int Next(int maxExclusive);
}

/// <summary>Casuale crittografico: nessuno può prevedere lo spicchio osservando le estrazioni precedenti.</summary>
public sealed class SecureRandomSource : IRandomSource
{
    public int Next(int maxExclusive) => RandomNumberGenerator.GetInt32(maxExclusive);
}

/// <summary>Fornisce la frase di ogni round, eventualmente di una categoria scelta.</summary>
public interface IPuzzleSource
{
    /// <param name="category">Categoria voluta; null = a caso.</param>
    Puzzle Next(string? category = null);
}

/// <param name="Nerd">Frase su anime e videogiochi: entra in gioco solo se il conduttore attiva l'opzione.</param>
public sealed record PhraseEntry(string Category, string Text, bool Nerd = false);

/// <summary>
/// Mazzo di frasi mescolato: nessuna frase si ripete finché il mazzo non è finito,
/// e a caso non escono due round di fila della stessa categoria (se ce ne sono altre).
/// </summary>
public sealed class PhraseDeck : IPuzzleSource
{
    private readonly IReadOnlyList<PhraseEntry> _all;
    private readonly IRandomSource _random;
    private readonly List<PhraseEntry> _pending = [];
    private string? _lastCategory;

    public PhraseDeck(IEnumerable<PhraseEntry> phrases, IRandomSource random)
    {
        _all = phrases.ToArray();
        _random = random;
        if (_all.All(p => p.Nerd)) throw new ArgumentException("Serve almeno una frase non nerd.", nameof(phrases));
        Refill(_all);
    }

    /// <summary>Toglie dal mazzo una frase già giocata perché scelta dal conduttore.</summary>
    public void MarkUsed(string text) => _pending.RemoveAll(p => p.Text == text);

    /// <summary>Se attivo, il mazzo comprende anche le frasi nerd. Si può cambiare tra una partita e l'altra.</summary>
    public bool IncludeNerd { get; set; }

    /// <summary>Le frasi che si possono usare con le opzioni attuali, nell'ordine del file.</summary>
    public IEnumerable<PhraseEntry> Available => _all.Where(IsAvailable);

    /// <summary>Le categorie disponibili, nell'ordine del file.</summary>
    public IReadOnlyList<string> Categories => Available.Select(p => p.Category).Distinct().ToArray();

    private bool IsAvailable(PhraseEntry phrase) => IncludeNerd || !phrase.Nerd;

    public Puzzle Next(string? category = null)
    {
        if (category is not null && !Available.Any(p => p.Category == category))
            throw new ArgumentException($"Categoria sconosciuta: {category}", nameof(category));

        var entry = category is null ? NextRandom() : NextOf(category);
        _pending.Remove(entry);
        _lastCategory = entry.Category;
        return Puzzle.Create(entry.Category, entry.Text);
    }

    private PhraseEntry NextRandom()
    {
        if (!_pending.Any(IsAvailable)) Refill(Available);
        // La prima frase di un'altra categoria; se restano solo frasi della stessa, va bene anche quella
        return _pending.FirstOrDefault(p => IsAvailable(p) && p.Category != _lastCategory) ?? _pending.First(IsAvailable);
    }

    private PhraseEntry NextOf(string category)
    {
        if (!_pending.Any(p => IsAvailable(p) && p.Category == category)) Refill(Available.Where(p => p.Category == category));
        return _pending.First(p => IsAvailable(p) && p.Category == category);
    }

    private void Refill(IEnumerable<PhraseEntry> phrases)
    {
        // Fisher–Yates: le nuove frasi vanno in fondo, mescolate
        var items = phrases.ToArray();
        for (var i = items.Length - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
        _pending.AddRange(items);
    }
}

/// <summary>Tre frasi sullo stesso argomento, dalla più facile alla più difficile.</summary>
public sealed record Triplet(string Theme, IReadOnlyList<string> Phrases, bool Nerd = false);

/// <summary>Mazzo dei terzetti: nessuno si ripete finché non sono usciti tutti.</summary>
public sealed class TripletDeck(IReadOnlyList<Triplet> all, IRandomSource random)
{
    private readonly List<Triplet> _pending = [];

    public bool IsEmpty => all.All(t => t.Nerd);

    public IReadOnlyList<Puzzle> Next(bool includeNerd)
    {
        var candidates = _pending.Where(t => includeNerd || !t.Nerd).ToArray();
        if (candidates.Length == 0)
        {
            candidates = all.Where(t => includeNerd || !t.Nerd).ToArray();
            _pending.AddRange(candidates);
        }

        var chosen = candidates[random.Next(candidates.Length)];
        _pending.Remove(chosen);
        return chosen.Phrases.Select(p => Puzzle.Create(chosen.Theme, p)).ToArray();
    }
}

/// <summary>
/// Carica le frasi dal file JSON: { "categorie": [ { "nome": "...", "frasi": ["..."] } ] }.
/// Una categoria con "nerd": true entra in gioco solo con l'opzione attiva.
/// </summary>
public static class PhraseLoader
{
    private sealed record FileModel(List<CategoryModel> Categorie, List<TripletModel>? Triplete = null);
    private sealed record TripletModel(string Tema, List<string> Frasi, bool Nerd = false);
    private sealed record CategoryModel(string Nome, List<string> Frasi, bool Nerd = false);

    private static readonly JsonSerializerOptions Options = new() { PropertyNameCaseInsensitive = true };

    public static IReadOnlyList<PhraseEntry> Load(string json)
    {
        var model = JsonSerializer.Deserialize<FileModel>(json, Options)
            ?? throw new InvalidDataException("File delle frasi vuoto.");

        return model.Categorie
            .SelectMany(c => c.Frasi.Select(f => new PhraseEntry(c.Nome, f, c.Nerd)))
            .ToArray();
    }

    /// <summary>I terzetti del Triplete: "triplete": [ { "tema": "...", "frasi": [facile, media, difficile] } ]. Facoltativi.</summary>
    public static IReadOnlyList<Triplet> LoadTriplets(string json) =>
        (JsonSerializer.Deserialize<FileModel>(json, Options)?.Triplete ?? [])
            .Select(t => new Triplet(t.Tema, t.Frasi, t.Nerd))
            .ToArray();

    /// <summary>Un terzetto si può usare se ha tre frasi e tutte entrano nel tabellone.</summary>
    public static bool IsValid(Triplet triplet) =>
        triplet.Phrases.Count == Game.TripleteLength
        && Invalid(triplet.Phrases.Select(p => new PhraseEntry(triplet.Theme, p))).Count == 0;

    /// <summary>Le frasi che non si possono usare (non entrano nel tabellone o senza lettere).</summary>
    public static IReadOnlyList<PhraseEntry> Invalid(IEnumerable<PhraseEntry> phrases) =>
        phrases.Where(p => Letters.ComparisonKey(p.Text).Length == 0 || BoardLayout.TryLayout(p.Text.Trim()) is null).ToArray();
}
