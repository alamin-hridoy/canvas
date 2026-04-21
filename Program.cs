using System.Net.WebSockets;
using System.Text.Json;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<BoardStore>();
builder.Services.AddSingleton<BoardSocketHub>();

var app = builder.Build();

app.UseDefaultFiles();
app.UseStaticFiles();
app.UseWebSockets();

app.MapGet("/api/boards", (BoardStore store) => Results.Json(store.GetSummaries(), AppJson.Options));

app.MapPost("/api/boards", (CreateBoardRequest request, BoardStore store) =>
{
    if (string.IsNullOrWhiteSpace(request.Name))
    {
        return Results.ValidationProblem(new Dictionary<string, string[]>
        {
            ["name"] = ["Board name is required."]
        });
    }

    var board = store.CreateBoard(request.Name, request.Nickname);
    return Results.Created($"/api/boards/{board.Id}", board);
});

app.MapGet("/api/boards/{boardId}", (string boardId, string? nickname, BoardStore store) =>
{
    var board = store.GetBoard(boardId);
    if (board is null)
    {
        return Results.NotFound();
    }

    if (!store.CanViewBoard(boardId, nickname ?? ""))
    {
        return Results.StatusCode(StatusCodes.Status403Forbidden);
    }

    return Results.Json(board, AppJson.Options);
});

app.MapPost("/api/boards/{boardId}/permissions/mode", async (string boardId, PermissionModeRequest request, BoardStore store, BoardSocketHub hub) =>
{
    try
    {
        var board = store.SetPermissionMode(boardId, request.Actor, request.IsRestricted);
        await hub.BroadcastAsync(boardId, new BoardSocketEnvelope
        {
            Type = "boardReloaded",
            Actor = request.Actor,
            BoardId = boardId,
            Board = board
        }, CancellationToken.None);

        return Results.Json(board, AppJson.Options);
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapPost("/api/boards/{boardId}/permissions", async (string boardId, PermissionEntryRequest request, BoardStore store, BoardSocketHub hub) =>
{
    try
    {
        var permission = request.Role switch
        {
            "viewer" => new BoardPermissionEntry { CanView = true },
            "editor" => new BoardPermissionEntry { CanView = true, CanEdit = true },
            "pageManager" => new BoardPermissionEntry { CanView = true, CanEdit = true, CanManagePages = true },
            "admin" => new BoardPermissionEntry { CanView = true, CanEdit = true, CanManagePages = true, CanManagePermissions = true },
            _ => null
        };

        if (permission is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["role"] = ["Unknown permission role."]
            });
        }

        var board = store.UpsertPermission(boardId, request.Actor, request.Nickname, permission);
        await hub.BroadcastAsync(boardId, new BoardSocketEnvelope
        {
            Type = "boardReloaded",
            Actor = request.Actor,
            BoardId = boardId,
            Board = board
        }, CancellationToken.None);

        return Results.Json(board, AppJson.Options);
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.MapDelete("/api/boards/{boardId}/permissions/{nickname}", async (string boardId, string nickname, string actor, BoardStore store, BoardSocketHub hub) =>
{
    try
    {
        var board = store.RemovePermission(boardId, actor, nickname);
        await hub.BroadcastAsync(boardId, new BoardSocketEnvelope
        {
            Type = "boardReloaded",
            Actor = actor,
            BoardId = boardId,
            Board = board
        }, CancellationToken.None);

        return Results.Json(board, AppJson.Options);
    }
    catch (InvalidOperationException exception)
    {
        return Results.BadRequest(new { error = exception.Message });
    }
});

app.Map("/ws/boards/{boardId}", async (HttpContext context, string boardId, BoardStore store, BoardSocketHub hub) =>
{
    if (!context.WebSockets.IsWebSocketRequest)
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        return;
    }

    if (store.GetBoard(boardId) is null)
    {
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        return;
    }

    var nickname = context.Request.Query["nickname"].ToString();
    if (!store.CanViewBoard(boardId, nickname))
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return;
    }

    using var socket = await context.WebSockets.AcceptWebSocketAsync();
    var connectionId = hub.Register(boardId, socket);

    try
    {
        while (socket.State == WebSocketState.Open)
        {
            var json = await BoardSocketHub.ReceiveTextAsync(socket, context.RequestAborted);
            if (string.IsNullOrWhiteSpace(json))
            {
                break;
            }

            var request = JsonSerializer.Deserialize<BoardSocketRequest>(json, AppJson.Options);
            if (request is null)
            {
                continue;
            }

            BoardSocketEnvelope? message = request.Action switch
            {
                "addElement" when request.Element is not null && store.CanEditBoard(boardId, request.Actor) => new BoardSocketEnvelope
                {
                    Type = "elementAdded",
                    Actor = request.Actor,
                    BoardId = boardId,
                    PageId = request.PageId,
                    Element = store.AddElement(boardId, request.PageId, request.Element)
                },
                "removeElement" when store.CanEditBoard(boardId, request.Actor) &&
                    !string.IsNullOrWhiteSpace(request.ElementId) &&
                    store.RemoveElement(boardId, request.PageId, request.ElementId) => new BoardSocketEnvelope
                {
                    Type = "elementRemoved",
                    Actor = request.Actor,
                    BoardId = boardId,
                    PageId = request.PageId,
                    ElementId = request.ElementId
                },
                "addPage" when store.CanManagePages(boardId, request.Actor) => new BoardSocketEnvelope
                {
                    Type = "pageAdded",
                    Actor = request.Actor,
                    BoardId = boardId,
                    Page = store.AddPage(boardId, request.PageName)
                },
                "deletePage" when store.CanManagePages(boardId, request.Actor) && store.DeletePage(boardId, request.PageId) => new BoardSocketEnvelope
                {
                    Type = "pageDeleted",
                    Actor = request.Actor,
                    BoardId = boardId,
                    PageId = request.PageId
                },
                _ => null
            };

            if (message is not null)
            {
                await hub.BroadcastAsync(boardId, message, context.RequestAborted);
            }
        }
    }
    catch (OperationCanceledException)
    {
    }
    catch (WebSocketException)
    {
    }
    finally
    {
        await hub.UnregisterAsync(boardId, connectionId);
    }
});

app.MapFallbackToFile("index.html");

app.Run($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "10000"}");
