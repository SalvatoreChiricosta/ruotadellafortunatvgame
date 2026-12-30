namespace Ruota.Engine;

/// <summary>Stato di un giocatore: montepremi del round, salvadanaio totale e Jolly.</summary>
public sealed class PlayerState(Guid id, string name)
{
    public Guid Id { get; } = id;
    public string Name { get; } = name;
    public int RoundMoney { get; internal set; }
    public int TotalMoney { get; internal set; }
    /// <summary>Ha un Jolly da usare: al massimo uno, resta anche nei round successivi.</summary>
    public bool HasJolly { get; internal set; }
}

/// <summary>Errore di regola: azione non permessa in quel momento (non è il tuo turno, lettera non valida...).</summary>
public sealed class GameRuleException(string message) : Exception(message);
