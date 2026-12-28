using System.Net.WebSockets;

namespace Ruota.Web.Rooms;

/// <summary>Una connessione WebSocket: la TV (nessun posto) o il telefono di un giocatore.</summary>
public sealed class Connection(WebSocket socket, Seat? seat)
{
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    public Seat? Seat { get; } = seat;

    /// <summary>WebSocket.SendAsync non accetta invii in parallelo: li mettiamo in fila.</summary>
    public async Task SendAsync(byte[] message, CancellationToken ct = default)
    {
        await _sendLock.WaitAsync(ct);
        try
        {
            if (socket.State == WebSocketState.Open)
                await socket.SendAsync(message, WebSocketMessageType.Text, endOfMessage: true, ct);
        }
        catch (WebSocketException)
        {
            // connessione già chiusa: la rimuove il gestore
        }
        finally
        {
            _sendLock.Release();
        }
    }
}
