using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

public sealed class BoardStore : IDisposable
{
    private readonly string? _filePath;
    private readonly object _gate = new();
    private readonly JsonSerializerOptions _jsonOptions;
    private readonly NpgsqlDataSource? _dataSource;
    private readonly ILogger<BoardStore> _logger;
    private readonly bool _usePostgres;
    private BoardStoreModel _data;

    public BoardStore(IWebHostEnvironment environment, ILogger<BoardStore> logger)
    {
        _logger = logger;
        _jsonOptions = AppJson.IndentedOptions;

        var postgresConnectionString = ResolvePostgresConnectionString();
        if (!string.IsNullOrWhiteSpace(postgresConnectionString))
        {
            _usePostgres = true;
            _dataSource = NpgsqlDataSource.Create(postgresConnectionString);
            _data = new BoardStoreModel();
            EnsurePostgresState(environment);
            return;
        }

        var dataDirectory = ResolveDataDirectory(environment, logger);
        Directory.CreateDirectory(dataDirectory);
        _filePath = Path.Combine(dataDirectory, "boards.json");
        _data = LoadFromFile();
        EnsureSeedState();
    }

    public void Dispose()
    {
        _dataSource?.Dispose();
    }

    private string? ResolvePostgresConnectionString()
    {
        var configured = Environment.GetEnvironmentVariable("BOARD_DATABASE_URL")
            ?? Environment.GetEnvironmentVariable("DATABASE_URL");

        if (string.IsNullOrWhiteSpace(configured))
        {
            _logger.LogInformation("No Postgres connection string configured. Using file-backed storage.");
            return null;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(configured);

            _logger.LogInformation("Using Postgres-backed board storage.");
            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            var uri = new Uri(configured);
            var userInfo = uri.UserInfo.Split(':', 2);
            var builder = new NpgsqlConnectionStringBuilder
            {
                Host = uri.Host,
                Port = uri.Port > 0 ? uri.Port : 5432,
                Database = uri.AbsolutePath.Trim('/'),
                Username = Uri.UnescapeDataString(userInfo.ElementAtOrDefault(0) ?? ""),
                Password = Uri.UnescapeDataString(userInfo.ElementAtOrDefault(1) ?? "")
            };

            if (!string.IsNullOrWhiteSpace(uri.Query))
            {
                var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
                if (query["sslmode"] is { Length: > 0 } sslMode &&
                    Enum.TryParse<SslMode>(sslMode, true, out var parsedSslMode))
                {
                    builder.SslMode = parsedSslMode;
                }
            }

            _logger.LogInformation("Using Postgres-backed board storage from URL.");
            return builder.ConnectionString;
        }
    }

    private void EnsurePostgresState(IWebHostEnvironment environment)
    {
        lock (_gate)
        {
            using var command = _dataSource!.CreateCommand("""
                CREATE TABLE IF NOT EXISTS boards (
                    id text PRIMARY KEY,
                    updated_at_utc timestamptz NOT NULL,
                    document jsonb NOT NULL
                );

                CREATE INDEX IF NOT EXISTS idx_boards_updated_at ON boards (updated_at_utc DESC);
                """);
            command.ExecuteNonQuery();

            if (GetBoardCount() == 0)
            {
                ImportExistingFileDataIfPresent(environment);
            }

            if (GetBoardCount() == 0)
            {
                EnsureSeedState();
            }
        }
    }

    private void ImportExistingFileDataIfPresent(IWebHostEnvironment environment)
    {
        var dataDirectory = ResolveDataDirectory(environment, _logger);
        var filePath = Path.Combine(dataDirectory, "boards.json");
        if (!File.Exists(filePath))
        {
            return;
        }

        var json = File.ReadAllText(filePath);
        var imported = JsonSerializer.Deserialize<BoardStoreModel>(json, AppJson.Options);
        if (imported?.Boards.Count > 0)
        {
            foreach (var board in imported.Boards)
            {
                SaveBoard(board);
            }

            _logger.LogInformation("Imported {Count} boards from local JSON storage into Postgres.", imported.Boards.Count);
        }
    }

    private int GetBoardCount()
    {
        using var command = _dataSource!.CreateCommand("SELECT COUNT(*) FROM boards");
        return Convert.ToInt32(command.ExecuteScalar());
    }

    private static string ResolveDataDirectory(IWebHostEnvironment environment, ILogger<BoardStore> logger)
    {
        var configuredPath = Environment.GetEnvironmentVariable("BOARD_DATA_DIRECTORY");
        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            logger.LogInformation("Using board data directory from BOARD_DATA_DIRECTORY: {Path}", configuredPath);
            return configuredPath;
        }

        var contentRootDataPath = Path.Combine(environment.ContentRootPath, "App_Data");
        if (CanWriteToDirectory(contentRootDataPath))
        {
            logger.LogInformation("Using board data directory under content root: {Path}", contentRootDataPath);
            return contentRootDataPath;
        }

        var fallbackPath = Path.Combine(Path.GetTempPath(), "canvas-room-data");
        logger.LogWarning("Content root data directory is not writable. Falling back to {Path}", fallbackPath);
        return fallbackPath;
    }

    private static bool CanWriteToDirectory(string path)
    {
        try
        {
            Directory.CreateDirectory(path);
            var probeFilePath = Path.Combine(path, $".write-test-{Guid.NewGuid():n}.tmp");
            File.WriteAllText(probeFilePath, "ok");
            File.Delete(probeFilePath);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public IReadOnlyList<BoardSummaryDto> GetSummaries()
    {
        lock (_gate)
        {
            return LoadBoards()
                .OrderByDescending(board => board.UpdatedAtUtc)
                .Select(board => new BoardSummaryDto
                {
                    Id = board.Id,
                    Name = board.Name,
                    CreatedBy = board.CreatedBy,
                    CreatedAtUtc = board.CreatedAtUtc,
                    UpdatedAtUtc = board.UpdatedAtUtc,
                    PageCount = board.Pages.Count,
                    ElementCount = board.Pages.Sum(page => page.Elements.Count),
                    IsPermissionControlled = board.IsPermissionControlled,
                    PreviewElements = Clone(board.Pages.FirstOrDefault()?.Elements.Take(16).ToList() ?? []) ?? []
                })
                .ToList();
        }
    }

    public BoardDocument? GetBoard(string boardId)
    {
        lock (_gate)
        {
            return Clone(FindBoardOrDefault(boardId));
        }
    }

    public BoardDocument CreateBoard(string name, string createdBy)
    {
        lock (_gate)
        {
            var board = new BoardDocument
            {
                Id = Guid.NewGuid().ToString("n"),
                Name = name.Trim(),
                CreatedBy = string.IsNullOrWhiteSpace(createdBy) ? "Anonymous" : createdBy.Trim(),
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                IsPermissionControlled = false,
                Pages =
                [
                    new BoardPage
                    {
                        Id = Guid.NewGuid().ToString("n"),
                        Name = "Page 1"
                    }
                ]
            };

            SaveBoard(board);
            return Clone(board)!;
        }
    }

    public BoardDocument SetPermissionMode(string boardId, string actor, bool isRestricted)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            RequirePermission(board, actor, access => access.CanManagePermissions);
            board.IsPermissionControlled = isRestricted;
            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return Clone(board)!;
        }
    }

    public BoardDocument UpsertPermission(string boardId, string actor, string nickname, BoardPermissionEntry permission)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            RequirePermission(board, actor, access => access.CanManagePermissions);

            var normalizedNickname = NormalizeNickname(nickname);
            if (string.IsNullOrWhiteSpace(normalizedNickname))
            {
                throw new InvalidOperationException("Nickname is required.");
            }

            if (string.Equals(normalizedNickname, NormalizeNickname(board.CreatedBy), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The board owner always keeps full access.");
            }

            var existing = board.Permissions.FirstOrDefault(entry =>
                string.Equals(NormalizeNickname(entry.Nickname), normalizedNickname, StringComparison.OrdinalIgnoreCase));

            if (existing is null)
            {
                permission.Nickname = normalizedNickname;
                board.Permissions.Add(permission);
            }
            else
            {
                existing.Nickname = normalizedNickname;
                existing.CanView = permission.CanView;
                existing.CanEdit = permission.CanEdit;
                existing.CanManagePages = permission.CanManagePages;
                existing.CanManagePermissions = permission.CanManagePermissions;
            }

            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return Clone(board)!;
        }
    }

    public BoardDocument RemovePermission(string boardId, string actor, string nickname)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            RequirePermission(board, actor, access => access.CanManagePermissions);

            var normalizedNickname = NormalizeNickname(nickname);
            if (string.Equals(normalizedNickname, NormalizeNickname(board.CreatedBy), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("The board owner permission cannot be removed.");
            }

            board.Permissions.RemoveAll(entry =>
                string.Equals(NormalizeNickname(entry.Nickname), normalizedNickname, StringComparison.OrdinalIgnoreCase));

            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return Clone(board)!;
        }
    }

    public BoardAccess GetAccess(string boardId, string nickname)
    {
        lock (_gate)
        {
            return BuildAccess(FindBoard(boardId), nickname);
        }
    }

    public bool CanViewBoard(string boardId, string nickname)
    {
        lock (_gate)
        {
            return BuildAccess(FindBoard(boardId), nickname).CanView;
        }
    }

    public bool CanEditBoard(string boardId, string nickname)
    {
        lock (_gate)
        {
            return BuildAccess(FindBoard(boardId), nickname).CanEdit;
        }
    }

    public bool CanManagePages(string boardId, string nickname)
    {
        lock (_gate)
        {
            return BuildAccess(FindBoard(boardId), nickname).CanManagePages;
        }
    }

    public BoardPage AddPage(string boardId, string pageName)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            var page = new BoardPage
            {
                Id = Guid.NewGuid().ToString("n"),
                Name = string.IsNullOrWhiteSpace(pageName) ? $"Page {board.Pages.Count + 1}" : pageName.Trim()
            };
            board.Pages.Add(page);
            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return Clone(page)!;
        }
    }

    public bool DeletePage(string boardId, string pageId)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            if (board.Pages.Count <= 1)
            {
                return false;
            }

            var removed = board.Pages.RemoveAll(page => page.Id == pageId);
            if (removed == 0)
            {
                return false;
            }

            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return true;
        }
    }

    public DrawElement AddElement(string boardId, string pageId, DrawElement element)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            var page = FindPage(board, pageId);
            element.Id = string.IsNullOrWhiteSpace(element.Id) ? Guid.NewGuid().ToString("n") : element.Id;
            page.Elements.Add(element);
            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return Clone(element)!;
        }
    }

    public bool RemoveElement(string boardId, string pageId, string elementId)
    {
        lock (_gate)
        {
            var board = FindBoard(boardId);
            var page = FindPage(board, pageId);
            var removed = page.Elements.RemoveAll(element => element.Id == elementId);
            if (removed == 0)
            {
                return false;
            }

            board.UpdatedAtUtc = DateTimeOffset.UtcNow;
            SaveBoard(board);
            return true;
        }
    }

    private void EnsureSeedState()
    {
        if (LoadBoards().Count > 0)
        {
            return;
        }

        var board = new BoardDocument
        {
            Id = Guid.NewGuid().ToString("n"),
            Name = "Launch Wall",
            CreatedBy = "Studio",
            CreatedAtUtc = DateTimeOffset.UtcNow,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
            IsPermissionControlled = false,
            Pages =
            [
                new BoardPage
                {
                    Id = Guid.NewGuid().ToString("n"),
                    Name = "Moodboard",
                    Elements =
                    [
                        new DrawElement
                        {
                            Type = "rect",
                            Color = "#ffd84d",
                            StrokeWidth = 10,
                            X = 200,
                            Y = 220,
                            Width = 400,
                            Height = 220
                        },
                        new DrawElement
                        {
                            Type = "ellipse",
                            Color = "#36cfc9",
                            StrokeWidth = 10,
                            X = 760,
                            Y = 260,
                            Width = 300,
                            Height = 180
                        },
                        new DrawElement
                        {
                            Type = "stroke",
                            Color = "#f97316",
                            StrokeWidth = 12,
                            Points =
                            [
                                new PointSample { X = 150, Y = 780 },
                                new PointSample { X = 300, Y = 670 },
                                new PointSample { X = 420, Y = 740 },
                                new PointSample { X = 560, Y = 600 }
                            ]
                        },
                        new DrawElement
                        {
                            Type = "text",
                            Color = "#0f172a",
                            X = 180,
                            Y = 140,
                            FontSize = 48,
                            Text = "Sketch bold ideas here"
                        }
                    ]
                }
            ]
        };

        SaveBoard(board);
    }

    private IReadOnlyList<BoardDocument> LoadBoards()
    {
        if (_usePostgres)
        {
            using var command = _dataSource!.CreateCommand("SELECT document FROM boards ORDER BY updated_at_utc DESC");
            using var reader = command.ExecuteReader();
            var boards = new List<BoardDocument>();

            while (reader.Read())
            {
                var json = reader.GetString(0);
                var board = JsonSerializer.Deserialize<BoardDocument>(json, AppJson.Options);
                if (board is not null)
                {
                    boards.Add(board);
                }
            }

            return boards;
        }

        return _data.Boards;
    }

    private BoardStoreModel LoadFromFile()
    {
        if (_filePath is null || !File.Exists(_filePath))
        {
            return new BoardStoreModel();
        }

        var json = File.ReadAllText(_filePath);
        return JsonSerializer.Deserialize<BoardStoreModel>(json, AppJson.Options) ?? new BoardStoreModel();
    }

    private void SaveBoard(BoardDocument board)
    {
        if (_usePostgres)
        {
            using var command = _dataSource!.CreateCommand("""
                INSERT INTO boards (id, updated_at_utc, document)
                VALUES ($1, $2, $3)
                ON CONFLICT (id) DO UPDATE
                SET updated_at_utc = EXCLUDED.updated_at_utc,
                    document = EXCLUDED.document
                """);
            command.Parameters.AddWithValue(board.Id);
            command.Parameters.AddWithValue(board.UpdatedAtUtc.UtcDateTime);
            command.Parameters.Add(new NpgsqlParameter<string>
            {
                TypedValue = JsonSerializer.Serialize(board, AppJson.Options),
                NpgsqlDbType = NpgsqlDbType.Jsonb
            });
            command.ExecuteNonQuery();
            return;
        }

        var index = _data.Boards.FindIndex(existing => existing.Id == board.Id);
        if (index >= 0)
        {
            _data.Boards[index] = Clone(board)!;
        }
        else
        {
            _data.Boards.Add(Clone(board)!);
        }

        PersistFile();
    }

    private void PersistFile()
    {
        if (_filePath is null)
        {
            return;
        }

        File.WriteAllText(_filePath, JsonSerializer.Serialize(_data, _jsonOptions));
    }

    private BoardDocument FindBoard(string boardId)
    {
        return FindBoardOrDefault(boardId)
            ?? throw new InvalidOperationException("Board not found.");
    }

    private BoardDocument? FindBoardOrDefault(string boardId)
    {
        if (_usePostgres)
        {
            using var command = _dataSource!.CreateCommand("SELECT document FROM boards WHERE id = $1");
            command.Parameters.AddWithValue(boardId);
            var result = command.ExecuteScalar() as string;
            return result is null
                ? null
                : JsonSerializer.Deserialize<BoardDocument>(result, AppJson.Options);
        }

        return Clone(_data.Boards.FirstOrDefault(board => board.Id == boardId));
    }

    private static BoardPage FindPage(BoardDocument board, string pageId)
    {
        return board.Pages.FirstOrDefault(page => page.Id == pageId)
            ?? throw new InvalidOperationException("Page not found.");
    }

    private static BoardAccess BuildAccess(BoardDocument board, string nickname)
    {
        var normalizedNickname = NormalizeNickname(nickname);
        var normalizedOwner = NormalizeNickname(board.CreatedBy);

        if (!string.IsNullOrWhiteSpace(normalizedNickname) &&
            string.Equals(normalizedNickname, normalizedOwner, StringComparison.OrdinalIgnoreCase))
        {
            return new BoardAccess
            {
                Nickname = normalizedNickname,
                CanView = true,
                CanEdit = true,
                CanManagePages = true,
                CanManagePermissions = true,
                IsOwner = true
            };
        }

        var permission = board.Permissions.FirstOrDefault(entry =>
            string.Equals(NormalizeNickname(entry.Nickname), normalizedNickname, StringComparison.OrdinalIgnoreCase));

        if (permission is not null)
        {
            return new BoardAccess
            {
                Nickname = normalizedNickname,
                CanView = permission.CanView,
                CanEdit = permission.CanEdit,
                CanManagePages = permission.CanManagePages,
                CanManagePermissions = permission.CanManagePermissions
            };
        }

        if (!board.IsPermissionControlled)
        {
            return new BoardAccess
            {
                Nickname = normalizedNickname,
                CanView = true,
                CanEdit = true,
                CanManagePages = false,
                CanManagePermissions = false
            };
        }

        return new BoardAccess
        {
            Nickname = normalizedNickname,
            CanView = false,
            CanEdit = false,
            CanManagePages = false,
            CanManagePermissions = false
        };
    }

    private static string NormalizeNickname(string? nickname)
    {
        return (nickname ?? "").Trim();
    }

    private static void RequirePermission(BoardDocument board, string actor, Func<BoardAccess, bool> requirement)
    {
        if (!requirement(BuildAccess(board, actor)))
        {
            throw new InvalidOperationException("You do not have permission to perform this action.");
        }
    }

    private static T? Clone<T>(T? value)
    {
        if (value is null)
        {
            return default;
        }

        var json = JsonSerializer.Serialize(value, AppJson.Options);
        return JsonSerializer.Deserialize<T>(json, AppJson.Options);
    }
}
