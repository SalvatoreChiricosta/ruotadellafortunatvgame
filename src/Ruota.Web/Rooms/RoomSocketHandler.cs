using System.Net.WebSockets;
using System.Text.Json;
using Ruota.Engine;

namespace Ruota.Web.Rooms;

/// <summary>
/// WebSocket di una stanza: /ws?c=CODICE&amp;role=tv oppure /ws?c=CODICE&amp;t=TOKEN&amp;name=NOME&amp;avatar=ANIMALE.
/// Server → client: {"t":"state",…} dopo ogni modifica, {"t":"error","message":…} solo a chi ha sbagliato.
/// Client → server: {"t":"spin"}, {"t":"consonant","l":"R"}, … (vedi ClientMessage).
/// </summary>
public sealed class RoomSocketHandler(RoomManager rooms, ILogger<RoomSocketHandler> logger)
{
    private const int CloseRoomNotFound = 4001;
    private const int CloseRejected = 4004;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest)
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var query = context.Request.Query;
        var room = rooms.Get(query["c"]);
        if (room is null)
        {
            await CloseAsync(socket, CloseRoomNotFound, "Stanza non trovata");
            return;
        }

        Connection connection;
        if (query["role"] == "tv")
        {
            connection = room.ConnectTv(socket);
        }
        else
        {
            var token = query["t"].ToString();
            var (joined, error) = room.ConnectPlayer(socket, string.IsNullOrEmpty(token) ? null : token, query["name"], query["avatar"]);
            if (joined is null)
            {
                await SendAsync(socket, new { t = "error", message = error, fatal = true });
                await CloseAsync(socket, CloseRejected, "Ingresso rifiutato");
                return;
            }
            connection = joined;
        }

        await room.BroadcastAsync();

        var buffer = new byte[4096];
        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(buffer, context.RequestAborted);
                if (result.MessageType == WebSocketMessageType.Close) break;
                if (result.MessageType != WebSocketMessageType.Text || !result.EndOfMessage) continue;

                ClientMessage? msg;
                try
                {
                    msg = JsonSerializer.Deserialize<ClientMessage>(buffer.AsSpan(0, result.Count), Json);
                }
                catch (JsonException)
                {
                    continue;
                }
                if (msg is null) continue;

                try
                {
                    room.Handle(connection, msg);
                    await room.BroadcastAsync();
                }
                catch (GameRuleException ex)
                {
                    await connection.SendAsync(JsonSerializer.SerializeToUtf8Bytes(new { t = "error", message = ex.Message }, Json));
                }
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException)
        {
            logger.LogDebug(ex, "Connessione chiusa nella stanza {Code}", room.Code);
        }
        finally
        {
            room.Disconnect(connection);
            await room.BroadcastAsync();
        }
    }

    private static Task SendAsync(WebSocket socket, object message) =>
        socket.SendAsync(JsonSerializer.SerializeToUtf8Bytes(message, Json), WebSocketMessageType.Text, true, CancellationToken.None);

    private static Task CloseAsync(WebSocket socket, int code, string reason) =>
        socket.CloseAsync((WebSocketCloseStatus)code, reason, CancellationToken.None);
}
