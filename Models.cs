public sealed class BoardStoreModel
{
    public List<BoardDocument> Boards { get; set; } = [];
}

public sealed class BoardDocument
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string Name { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public bool IsPermissionControlled { get; set; }
    public List<BoardPermissionEntry> Permissions { get; set; } = [];
    public List<BoardPage> Pages { get; set; } = [];
}

public sealed class BoardPermissionEntry
{
    public string Nickname { get; set; } = "";
    public bool CanView { get; set; } = true;
    public bool CanEdit { get; set; }
    public bool CanManagePages { get; set; }
    public bool CanManagePermissions { get; set; }
}

public sealed class BoardAccess
{
    public string Nickname { get; set; } = "";
    public bool CanView { get; set; }
    public bool CanEdit { get; set; }
    public bool CanManagePages { get; set; }
    public bool CanManagePermissions { get; set; }
    public bool IsOwner { get; set; }
}

public sealed class BoardPage
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string Name { get; set; } = "";
    public List<DrawElement> Elements { get; set; } = [];
}

public sealed class DrawElement
{
    public string Id { get; set; } = Guid.NewGuid().ToString("n");
    public string Type { get; set; } = "";
    public string Color { get; set; } = "#0f172a";
    public double StrokeWidth { get; set; } = 4;
    public double X { get; set; }
    public double Y { get; set; }
    public double Width { get; set; }
    public double Height { get; set; }
    public double FontSize { get; set; } = 32;
    public string Text { get; set; } = "";
    public List<PointSample> Points { get; set; } = [];
}

public sealed class PointSample
{
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class CreateBoardRequest
{
    public string Name { get; set; } = "";
    public string Nickname { get; set; } = "";
}

public sealed class BoardSummaryDto
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string CreatedBy { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public int PageCount { get; set; }
    public int ElementCount { get; set; }
    public bool IsPermissionControlled { get; set; }
    public List<DrawElement> PreviewElements { get; set; } = [];
}

public sealed class BoardSocketRequest
{
    public string Action { get; set; } = "";
    public string Actor { get; set; } = "";
    public string PageId { get; set; } = "";
    public string ElementId { get; set; } = "";
    public string PageName { get; set; } = "";
    public DrawElement? Element { get; set; }
}

public sealed class BoardSocketEnvelope
{
    public string Type { get; set; } = "";
    public string Actor { get; set; } = "";
    public string BoardId { get; set; } = "";
    public string PageId { get; set; } = "";
    public string ElementId { get; set; } = "";
    public BoardPage? Page { get; set; }
    public DrawElement? Element { get; set; }
    public BoardDocument? Board { get; set; }
    public DateTimeOffset SentAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class PermissionModeRequest
{
    public string Actor { get; set; } = "";
    public bool IsRestricted { get; set; }
}

public sealed class PermissionEntryRequest
{
    public string Actor { get; set; } = "";
    public string Nickname { get; set; } = "";
    public string Role { get; set; } = "";
}
