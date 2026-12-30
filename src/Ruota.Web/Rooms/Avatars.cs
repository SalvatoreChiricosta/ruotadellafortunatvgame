using Ruota.Engine;

namespace Ruota.Web.Rooms;

/// <summary>Un animale e se è ancora libero nella stanza.</summary>
public sealed record AvatarChoice(string Emoji, bool Free);

/// <summary>Gli animali tra cui scegliere all'ingresso: un elenco fisso, i giocatori non caricano immagini.</summary>
public static class Avatars
{
    public static readonly IReadOnlyList<string> All =
    [
        "🦊", "🐼", "🐸", "🦁", "🐙", "🦄", "🐧", "🐯", "🐨", "🦖", "🐝", "🐳",
        "🐶", "🐱", "🐰", "🐵", "🐮", "🐔", "🦉", "🐢", "🦋", "🦈", "🐺", "🦔",
    ];

    /// <summary>L'animale chiesto se è nell'elenco e libero, altrimenti uno libero a caso (finiti tutti, si ripetono).</summary>
    public static string Assign(string? wanted, IEnumerable<string> taken, IRandomSource random)
    {
        var free = All.Except(taken).ToArray();
        if (wanted is not null && free.Contains(wanted)) return wanted;
        IReadOnlyList<string> pool = free.Length > 0 ? free : All;
        return pool[random.Next(pool.Count)];
    }
}
