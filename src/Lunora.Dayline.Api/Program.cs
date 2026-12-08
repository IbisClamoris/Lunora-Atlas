using System.Security.Cryptography;
using System.Text;
using Lunora.Dayline.Core;

var dataDirectory = Environment.GetEnvironmentVariable("LUNORA_DAYLINE_DATA_DIR");
if (string.IsNullOrWhiteSpace(dataDirectory))
    dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Lunora", "Dayline");
Directory.CreateDirectory(dataDirectory);
var tokenPath = Path.Combine(dataDirectory, "assistant.key");
if (!File.Exists(tokenPath))
    await File.WriteAllTextAsync(tokenPath, Convert.ToHexString(RandomNumberGenerator.GetBytes(32)));
var assistantToken = (await File.ReadAllTextAsync(tokenPath)).Trim();

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(Environment.GetEnvironmentVariable("LUNORA_DAYLINE_API_URL") ?? "http://127.0.0.1:47631");
builder.Services.AddSingleton(new TaskStore(Path.Combine(dataDirectory, "tasks.json")));
builder.Services.AddSingleton(new TaskDependencyStore(Path.Combine(dataDirectory, "task-dependencies.json")));
builder.Services.AddSingleton(new CalendarBlockStore(Path.Combine(dataDirectory, "calendar-blocks.json")));
builder.Services.AddSingleton(new CalendarSourceStore(Path.Combine(dataDirectory, "calendar-sources.json")));
builder.Services.AddSingleton(new ProjectStore(Path.Combine(dataDirectory, "projects.json")));
builder.Services.AddSingleton(new ProjectStageStore(Path.Combine(dataDirectory, "ProjectStages")));
builder.Services.AddSingleton(new ProjectReferenceStore(Path.Combine(dataDirectory, "References")));
builder.Services.AddSingleton(new CanvasStore(Path.Combine(dataDirectory, "Canvas")));
builder.Services.AddSingleton(new CanvasConnectionStore(Path.Combine(dataDirectory, "CanvasConnections")));
builder.Services.AddSingleton(new CanvasSnapshotStore(Path.Combine(dataDirectory, "CanvasSnapshots")));
var app = builder.Build();

app.Use(async (context, next) =>
{
    if (context.Request.Path.StartsWithSegments("/api"))
    {
        var supplied = context.Request.Headers.Authorization.ToString();
        var expected = "Bearer " + assistantToken;
        var a = Encoding.UTF8.GetBytes(supplied);
        var b = Encoding.UTF8.GetBytes(expected);
        if (a.Length != b.Length || !CryptographicOperations.FixedTimeEquals(a, b))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "A valid local assistant token is required." });
            return;
        }
    }
    await next();
});

app.MapGet("/health", () => Results.Ok(new { app = "Lunora Atlas", status = "ready", version = "1.0.0" }));
app.MapGet("/api/tasks", async (TaskStore store, CancellationToken ct) => Results.Ok(await store.GetAllAsync(ct)));
app.MapGet("/api/calendar/sources", async (CalendarSourceStore store, CancellationToken ct) =>
{
    await store.EnsureLocalAsync(ct);
    return Results.Ok(await store.GetAllAsync(ct));
});
app.MapPost("/api/calendar/sources", async (CreateCalendarSourceRequest request, CalendarSourceStore store, CancellationToken ct) =>
{
    try { return Results.Created("/api/calendar/sources", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/calendar/sources/{id:guid}", async (Guid id, UpdateCalendarSourceRequest request, CalendarSourceStore store, CancellationToken ct) =>
{
    try { var item = await store.UpdateAsync(id, request, ct); return item is null ? Results.NotFound() : Results.Ok(item); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/calendar/sources/{id:guid}", async (Guid id, CalendarSourceStore store, CancellationToken ct) =>
    await store.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());
app.MapGet("/api/calendar/blocks", async (DateTimeOffset? from, DateTimeOffset? to, CalendarBlockStore store, CancellationToken ct) =>
{
    var start = from ?? DateTimeOffset.Now.Date; var end = to ?? start.AddDays(30);
    if (end <= start) return Results.BadRequest(new { error = "The end of the range must be after its start." });
    return Results.Ok(await store.GetRangeAsync(start, end, ct));
});
app.MapPost("/api/calendar/blocks", async (CreateCalendarBlockRequest request, CalendarBlockStore store, CancellationToken ct) =>
{
    try { return Results.Created("/api/calendar/blocks", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/calendar/blocks/{id:guid}", async (Guid id, UpdateCalendarBlockRequest request, CalendarBlockStore store, CancellationToken ct) =>
{
    try { var item = await store.UpdateAsync(id, request, ct); return item is null ? Results.NotFound() : Results.Ok(item); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/calendar/blocks/{id:guid}", async (Guid id, CalendarBlockStore store, CancellationToken ct) => await store.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound());
app.MapPut("/api/calendar/blocks/external/{provider}/{externalId}", async (string provider, string externalId, CreateCalendarBlockRequest request, CalendarBlockStore store, CancellationToken ct) =>
{
    try { return Results.Ok(await store.UpsertExternalAsync(provider, externalId, request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/calendar/blocks/external/{provider}/{externalId}", async (string provider, string externalId, CalendarBlockStore store, CancellationToken ct) =>
    await store.DeleteExternalAsync(provider, externalId, ct) ? Results.NoContent() : Results.NotFound());
app.MapPost("/api/tasks", async (CreateTaskRequest request, TaskStore store, CancellationToken ct) =>
{
    try { return Results.Created("/api/tasks", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/tasks/{id:guid}", async (Guid id, UpdateTaskRequest request, TaskStore store, CancellationToken ct) =>
{
    try
    {
        var task = await store.UpdateAsync(id, request, ct);
        return task is null ? Results.NotFound() : Results.Ok(task);
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/tasks/{id:guid}", async (Guid id, TaskStore store, TaskDependencyStore dependencies, CancellationToken ct) =>
{
    if (!await store.DeleteAsync(id, ct)) return Results.NotFound();
    await dependencies.DeleteForTaskAsync(id, ct);
    return Results.NoContent();
});
app.MapGet("/api/projects", async (ProjectStore store, CancellationToken ct) => Results.Ok(await store.GetAllAsync(ct)));
app.MapPost("/api/projects", async (CreateProjectRequest request, ProjectStore store, CancellationToken ct) =>
{
    try { return Results.Created("/api/projects", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/projects/{id:guid}", async (Guid id, UpdateProjectRequest request, ProjectStore store, CancellationToken ct) =>
{
    try
    {
        var project = await store.UpdateAsync(id, request, ct);
        return project is null ? Results.NotFound() : Results.Ok(project);
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/projects/{id:guid}", async (Guid id, ProjectStore projects, TaskStore tasks, TaskDependencyStore dependencies, ProjectStageStore stages, ProjectReferenceStore references, CanvasStore canvas, CanvasConnectionStore connections, CanvasSnapshotStore snapshots, CancellationToken ct) =>
{
    var project = (await projects.GetAllAsync(ct)).FirstOrDefault(x => x.Id == id);
    if (project is null) return Results.NotFound();

    var linkedTasks = (await tasks.GetAllAsync(ct)).Where(x => string.Equals(x.Project, project.Name, StringComparison.OrdinalIgnoreCase)).ToList();
    foreach (var task in linkedTasks)
    {
        await dependencies.DeleteForTaskAsync(task.Id, ct);
        await tasks.UpdateAsync(task.Id, new UpdateTaskRequest(ClearProject: true), ct);
    }

    foreach (var reference in await references.GetForProjectAsync(id, ct)) await references.DeleteAsync(id, reference.Id, ct);
    await stages.DeleteForProjectAsync(id, ct);
    foreach (var node in await canvas.GetForProjectAsync(id, ct)) await canvas.DeleteAsync(id, node.Id, ct);
    foreach (var connection in await connections.GetForProjectAsync(id, ct)) await connections.DeleteAsync(id, connection.Id, ct);
    foreach (var snapshot in await snapshots.GetForProjectAsync(id, ct)) await snapshots.DeleteAsync(id, snapshot.Id, ct);

    var projectKey = id.ToString("N");
    foreach (var folder in new[] { "Canvas", "CanvasConnections", "CanvasSnapshots", "CanvasHistory" })
    {
        var file = Path.Combine(dataDirectory, folder, projectKey + ".json");
        if (File.Exists(file)) File.Delete(file);
    }
    var referenceFolder = Path.Combine(dataDirectory, "References", projectKey);
    if (Directory.Exists(referenceFolder)) Directory.Delete(referenceFolder, true);

    return await projects.DeleteAsync(id, ct) ? Results.NoContent() : Results.NotFound();
});
app.MapGet("/api/projects/{id:guid}/stages", async (Guid id, ProjectStageStore store, CancellationToken ct) =>
    Results.Ok(await store.GetForProjectAsync(id, ct)));
app.MapPost("/api/projects/{id:guid}/stages", async (Guid id, CreateProjectStageRequest request, ProjectStageStore store, CancellationToken ct) =>
{
    if (request.ProjectId != id) return Results.BadRequest(new { error = "Project id mismatch." });
    try { return Results.Created($"/api/projects/{id}/stages", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/projects/{projectId:guid}/stages/{stageId:guid}", async (Guid projectId, Guid stageId, UpdateProjectStageRequest request, ProjectStageStore store, CancellationToken ct) =>
{
    try { var stage = await store.UpdateAsync(projectId, stageId, request, ct); return stage is null ? Results.NotFound() : Results.Ok(stage); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/projects/{projectId:guid}/stages/{stageId:guid}", async (Guid projectId, Guid stageId, ProjectStageStore store, CancellationToken ct) =>
    await store.DeleteAsync(projectId, stageId, ct) ? Results.NoContent() : Results.NotFound());
app.MapGet("/api/projects/{id:guid}/references", async (Guid id, ProjectReferenceStore store, CancellationToken ct) =>
    Results.Ok(await store.GetForProjectAsync(id, ct)));
app.MapDelete("/api/projects/{projectId:guid}/references/{referenceId:guid}", async (Guid projectId, Guid referenceId, ProjectReferenceStore store, CancellationToken ct) =>
    await store.DeleteAsync(projectId, referenceId, ct) ? Results.NoContent() : Results.NotFound());

app.MapGet("/api/projects/{id:guid}/canvas", async (Guid id, CanvasStore store, CancellationToken ct) =>
    Results.Ok(await store.GetForProjectAsync(id, ct)));
app.MapPost("/api/projects/{id:guid}/canvas", async (Guid id, CreateCanvasNodeRequest request, CanvasStore store, CancellationToken ct) =>
{
    if (request.ProjectId != id) return Results.BadRequest(new { error = "Project id mismatch." });
    try { return Results.Created($"/api/projects/{id}/canvas", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/projects/{projectId:guid}/canvas/{nodeId:guid}", async (Guid projectId, Guid nodeId, UpdateCanvasNodeRequest request, CanvasStore store, CancellationToken ct) =>
{
    try
    {
        var node = await store.UpdateAsync(projectId, nodeId, request, ct);
        return node is null ? Results.NotFound() : Results.Ok(node);
    }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapDelete("/api/projects/{projectId:guid}/canvas/{nodeId:guid}", async (Guid projectId, Guid nodeId, CanvasStore store, CanvasConnectionStore connections, CancellationToken ct) =>
{
    var nodes = await store.GetForProjectAsync(projectId, ct);
    var node = nodes.FirstOrDefault(x => x.Id == nodeId);
    if (node is null) return Results.NotFound();
    if (node.Kind == "group")
    {
        foreach (var member in nodes.Where(x => x.GroupId == nodeId))
            await store.UpdateAsync(projectId, member.Id, new UpdateCanvasNodeRequest(GroupId: null, SetGroup: true), ct);
    }
    var deleted = await store.DeleteAsync(projectId, nodeId, ct);
    if (!deleted) return Results.NotFound();
    await connections.DeleteForNodeAsync(projectId, nodeId, ct);
    return Results.NoContent();
});

app.MapGet("/api/projects/{id:guid}/canvas/snapshots", async (Guid id, CanvasSnapshotStore store, CancellationToken ct) => Results.Ok(await store.GetForProjectAsync(id, ct)));
app.MapPost("/api/projects/{id:guid}/canvas/snapshots", async (Guid id, CreateCanvasSnapshotRequest request, CanvasStore nodes, CanvasConnectionStore connections, CanvasSnapshotStore snapshots, CancellationToken ct) =>
{
    if (request.ProjectId != id) return Results.BadRequest(new { error = "Project id mismatch." });
    return Results.Created($"/api/projects/{id}/canvas/snapshots", await snapshots.CreateAsync(id, request.Name, await nodes.GetForProjectAsync(id, ct), await connections.GetForProjectAsync(id, ct), ct));
});
app.MapDelete("/api/projects/{projectId:guid}/canvas/snapshots/{snapshotId:guid}", async (Guid projectId, Guid snapshotId, CanvasSnapshotStore store, CancellationToken ct) => await store.DeleteAsync(projectId, snapshotId, ct) ? Results.NoContent() : Results.NotFound());
app.MapGet("/api/projects/{id:guid}/canvas/connections", async (Guid id, CanvasConnectionStore store, CancellationToken ct) =>
    Results.Ok(await store.GetForProjectAsync(id, ct)));
app.MapPost("/api/projects/{id:guid}/canvas/connections", async (Guid id, CreateCanvasConnectionRequest request, CanvasStore nodes, CanvasConnectionStore store, CancellationToken ct) =>
{
    if (request.ProjectId != id) return Results.BadRequest(new { error = "Project id mismatch." });
    var existing = await nodes.GetForProjectAsync(id, ct);
    if (!existing.Any(x => x.Id == request.FromNodeId) || !existing.Any(x => x.Id == request.ToNodeId))
        return Results.BadRequest(new { error = "Both connection endpoints must exist in this project." });
    try { return Results.Created($"/api/projects/{id}/canvas/connections", await store.CreateAsync(request, ct)); }
    catch (ArgumentException ex) { return Results.BadRequest(new { error = ex.Message }); }
});
app.MapPatch("/api/projects/{projectId:guid}/canvas/connections/{connectionId:guid}", async (Guid projectId, Guid connectionId, UpdateCanvasConnectionRequest request, CanvasConnectionStore store, CancellationToken ct) =>
{
    var updated = await store.UpdateLabelAsync(projectId, connectionId, request.Label ?? "", ct);
    return updated is null ? Results.NotFound() : Results.Ok(updated);
});
app.MapDelete("/api/projects/{projectId:guid}/canvas/connections/{connectionId:guid}", async (Guid projectId, Guid connectionId, CanvasConnectionStore store, CancellationToken ct) =>
    await store.DeleteAsync(projectId, connectionId, ct) ? Results.NoContent() : Results.NotFound());

app.MapGet("/api/plan/{date}", async (string date, TaskStore store, CancellationToken ct) =>
    DateOnly.TryParse(date, out var day) ? Results.Ok(await store.GetPlanAsync(day, ct)) : Results.BadRequest(new { error = "Use yyyy-MM-dd." }));
app.MapGet("/api/schedule/{date}", async (string date, TaskStore store, CalendarBlockStore calendar, CancellationToken ct) =>
{
    if (!DateOnly.TryParse(date, out var day)) return Results.BadRequest(new { error = "Use yyyy-MM-dd." });
    var planner = new DayPlanner();
    var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(day.ToDateTime(TimeOnly.MinValue)));
    var end = new DateTimeOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeZoneInfo.Local.GetUtcOffset(day.AddDays(1).ToDateTime(TimeOnly.MinValue)));
    var busy = await calendar.GetRangeAsync(start, end, ct);
    return Results.Ok(planner.Build(await store.GetAllAsync(ct), day, busyBlocks: busy));
});

app.Run();
