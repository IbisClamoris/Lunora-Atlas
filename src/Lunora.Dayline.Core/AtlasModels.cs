namespace Lunora.Dayline.Core;

public sealed record AtlasProject(
    Guid Id, string Name, string? Description, string Status,
    DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record CreateProjectRequest(string Name, string? Description = null);

public sealed record UpdateProjectRequest(string? Name = null, string? Description = null, string? Status = null);

public sealed record ProjectReference(
    Guid Id, Guid ProjectId, string FileName, string StoredFileName,
    string Extension, long SizeBytes, string Category, string? Notes,
    Guid? TaskId, Guid? CanvasNodeId, DateTimeOffset AddedAt);

public sealed record AddProjectReferenceRequest(
    Guid ProjectId, string SourcePath, string Category = "Референс",
    string? Notes = null, Guid? TaskId = null, Guid? CanvasNodeId = null);

public sealed record AtlasCanvasNode(
    Guid Id, Guid ProjectId, string Kind, string Title, string? Body,
    Guid? ReferenceId, double X, double Y, DateTimeOffset UpdatedAt, Guid? GroupId = null, string? Color = null, bool IsCollapsed = false, bool IsLocked = false, Guid? TaskId = null);

public sealed record CreateCanvasNodeRequest(
    Guid ProjectId, string Kind, string Title, string? Body = null,
    Guid? ReferenceId = null, double X = 24, double Y = 24);

public sealed record UpdateCanvasNodeRequest(
    string? Title = null, string? Body = null, double? X = null, double? Y = null,
    Guid? ReferenceId = null, bool ClearReference = false, Guid? GroupId = null, bool SetGroup = false, string? Color = null, bool SetColor = false, bool? IsCollapsed = null, bool? IsLocked = null, Guid? TaskId = null, bool SetTask = false);

public sealed record AtlasCanvasConnection(
    Guid Id, Guid ProjectId, Guid FromNodeId, Guid ToNodeId, string Label,
    DateTimeOffset UpdatedAt);

public sealed record CreateCanvasConnectionRequest(
    Guid ProjectId, Guid FromNodeId, Guid ToNodeId, string? Label = null);

public sealed record UpdateCanvasConnectionRequest(string? Label = null);



public sealed record AtlasCanvasSnapshot(Guid Id, Guid ProjectId, string Name, DateTimeOffset CreatedAt, IReadOnlyList<AtlasCanvasNode> Nodes, IReadOnlyList<AtlasCanvasConnection> Connections);

public sealed record CreateCanvasSnapshotRequest(Guid ProjectId, string Name);
