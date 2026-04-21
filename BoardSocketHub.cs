using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

public sealed class BoardSocketHub
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<Guid, WebSocket>> _connections = new();

    public Guid Register(string boardId, WebSocket socket)
    {
        var connectionId = Guid.NewGuid();
        var boardConnections = _connections.GetOrAdd(boardId, _ => new ConcurrentDictionary<Guid, WebSocket>());
        boardConnections[connectionId] = socket;
        return connectionId;
    }

    public async Task UnregisterAsync(string boardId, Guid connectionId)
    {
        if (_connections.TryGetValue(boardId, out var boardConnections) &&
            boardConnections.TryRemove(connectionId, out var socket))
        {
            if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
            {
                await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Closing", CancellationToken.None);
            }
        }
    }

    public async Task BroadcastAsync(string boardId, BoardSocketEnvelope message, CancellationToken cancellationToken)
    {
        if (!_connections.TryGetValue(boardId, out var boardConnections))
        {
            return;
        }

        var payload = JsonSerializer.SerializeToUtf8Bytes(message, AppJson.Options);
        var deadConnections = new List<Guid>();

        foreach (var connection in boardConnections)
        {
            if (connection.Value.State != WebSocketState.Open)
            {
                deadConnections.Add(connection.Key);
                continue;
            }

            try
            {
                await connection.Value.SendAsync(payload, WebSocketMessageType.Text, true, cancellationToken);
            }
            catch
            {
                deadConnections.Add(connection.Key);
            }
        }

        foreach (var deadConnection in deadConnections)
        {
            boardConnections.TryRemove(deadConnection, out _);
        }
    }

    public static async Task<string?> ReceiveTextAsync(WebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        using var stream = new MemoryStream();

        while (true)
        {
            var result = await socket.ReceiveAsync(buffer, cancellationToken);
            if (result.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }

            stream.Write(buffer.AsSpan(0, result.Count));
            if (result.EndOfMessage)
            {
                return Encoding.UTF8.GetString(stream.ToArray());
            }
        }
    }
}
