using System.Text.Json.Serialization;
using System.Text.Json;
using GatedTask.Core.Enums;
using GatedTask.Core.Interfaces;
using GatedTask.Core.Models;
using GatedTask.Core.Services;
using GatedTask.Infrastructure.Persistence;
using GatedTask.Infrastructure.Storage;

// Resolve wwwroot cleanly whether launched via `dotnet run` or directly via `dotnet GatedTask.Web.dll`.
var webRoot = new[]
{
    Path.Combine(Directory.GetCurrentDirectory(), "wwwroot"),
    Path.Combine(AppContext.BaseDirectory, "wwwroot"),
    Path.Combine(Directory.GetCurrentDirectory(), "src", "GatedTask.Web", "wwwroot")
}.FirstOrDefault(Directory.Exists);

var builder = webRoot is not null
    ? WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, WebRootPath = webRoot })
    : WebApplication.CreateBuilder(args);

// Configure JSON serialization so domain enums render as readable strings in API responses.
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
});

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? "Data Source=data/GatedTask.db";
var dbProvider = builder.Configuration["Database:Provider"] ?? "Sqlite";
var proofRootPath = builder.Configuration["Storage:ProofRootPath"] ?? "data/uploads";
var seedDemoData = builder.Configuration.GetValue("Database:SeedDemoData", true);

builder.Services.AddSingleton(_ => new AppDbContext(connectionString, dbProvider));
builder.Services.AddSingleton<IProofStorage>(sp =>
    new LocalProofStorage(proofRootPath, sp.GetRequiredService<ILogger<LocalProofStorage>>()));
builder.Services.AddSingleton<ITaskCompletionGate, TaskCompletionGate>();
builder.Services.AddScoped<IGatedTaskRepository, EfTaskRepository>();
builder.Services.AddScoped<DbInitializer>();

var app = builder.Build();

// Initialize SQLite schema and optional demo data before accepting requests.
using (var scope = app.Services.CreateScope())
{
    var initializer = scope.ServiceProvider.GetRequiredService<DbInitializer>();
    await initializer.InitializeAsync(seedDemoData);
}

// Global structured exception middleware translating domain exceptions to safe HTTP responses.
app.Use(async (context, next) =>
{
    var logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("GatedTask.GlobalExceptionHandler");
    try
    {
        await next();
    }
    catch (DomainValidationException ex)
    {
        logger.LogWarning(ex, "Validation error on {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse("VALIDATION_ERROR", ex.Message));
    }
    catch (ResourceNotFoundException ex)
    {
        logger.LogWarning(ex, "Resource not found on {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status404NotFound;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse("NOT_FOUND", ex.Message));
    }
    catch (TaskCompletionBlockedException ex)
    {
        logger.LogInformation("Completion gate blocked on {Method} {Path}: {Message}", context.Request.Method, context.Request.Path, ex.Message);
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new GateBlockedErrorResponse("COMPLETION_BLOCKED", ex.Message, ex.Blockers));
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Unhandled server error on {Method} {Path}", context.Request.Method, context.Request.Path);
        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new ApiErrorResponse("INTERNAL_ERROR", "An unexpected server error occurred."));
    }
});

app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value;
    if (path == "/" ||
        path == "/index.html" ||
        path == "/js/app.js" ||
        path == "/js/enhance.js" ||
        path == "/css/variables.css" ||
        path == "/css/app.css" ||
        path == "/css/enhance.css")
    {
        context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
    }

    await next();
});

app.UseDefaultFiles();
app.UseStaticFiles();

const string SessionCookieName = "gatedtask_session";

// Attach authenticated UserAccount (when session cookie is valid) for automatic actor attribution.
app.Use(async (context, next) =>
{
    if (context.Request.Cookies.TryGetValue(SessionCookieName, out var token) && !string.IsNullOrWhiteSpace(token))
    {
        var repo = context.RequestServices.GetRequiredService<IGatedTaskRepository>();
        var user = await repo.GetUserBySessionTokenAsync(token, context.RequestAborted);
        if (user is not null)
        {
            context.Items["CurrentUser"] = user;
        }
    }

    await next();
});

var api = app.MapGroup("/api");

// Health endpoint for diagnostics and startup checks.
api.MapGet("/health", () => Results.Ok(new
{
    status = "Healthy",
    databaseProvider = dbProvider,
    timestampUtc = DateTime.UtcNow
}));

// --- Authentication & Registration ---

api.MapGet("/auth/me", (HttpContext httpContext) =>
{
    if (httpContext.Items["CurrentUser"] is not UserAccount currentUser)
    {
        return Results.Json(new ApiErrorResponse("UNAUTHORIZED", "Authentication required."), statusCode: StatusCodes.Status401Unauthorized);
    }

    return Results.Ok(MapUserDto(currentUser));
});

api.MapPost("/auth/register", async (
    RegisterRequest req,
    HttpResponse response,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    if (!PasswordPolicy.IsValid(req.Password))
    {
        return Results.BadRequest(new ApiErrorResponse("VALIDATION_ERROR", PasswordPolicy.ErrorMessage));
    }

    var passwordHash = PasswordHasher.Hash(req.Password);
    var user = UserAccount.Register(req.FullName, req.Email, passwordHash, req.Role ?? "Contributor");
    await repo.CreateUserAsync(user, ct);

    var session = AuthSession.Create(user.Id);
    await repo.CreateSessionAsync(session, ct);
    SetSessionCookie(response, session);

    return Results.Created($"/api/auth/me", MapUserDto(user));
});

api.MapPost("/auth/password", async (
    HttpContext httpContext,
    ChangePasswordRequest req,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    if (httpContext.Items["CurrentUser"] is not UserAccount currentUser)
    {
        return Results.Json(new ApiErrorResponse("UNAUTHORIZED", "Authentication required."), statusCode: StatusCodes.Status401Unauthorized);
    }

    if (!PasswordPolicy.IsValid(req.NewPassword))
    {
        return Results.BadRequest(new ApiErrorResponse("VALIDATION_ERROR", PasswordPolicy.ErrorMessage));
    }

    if (!PasswordHasher.Verify(req.CurrentPassword ?? string.Empty, currentUser.PasswordHash))
    {
        return Results.Json(new ApiErrorResponse("INVALID_CREDENTIALS", "Current password is incorrect."), statusCode: StatusCodes.Status400BadRequest);
    }

    currentUser.ChangePassword(PasswordHasher.Hash(req.NewPassword ?? string.Empty));
    await repo.UpdateUserPasswordAsync(currentUser, ct);
    return Results.NoContent();
});

api.MapPut("/auth/profile", async (
    HttpContext httpContext,
    UpdateProfileRequest req,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    if (httpContext.Items["CurrentUser"] is not UserAccount currentUser)
    {
        return Results.Json(new ApiErrorResponse("UNAUTHORIZED", "Authentication required."), statusCode: StatusCodes.Status401Unauthorized);
    }

    currentUser.UpdateProfileDetails(req.FullName);
    await repo.UpdateUserProfileAsync(currentUser, ct);
    return Results.Ok(MapUserDto(currentUser));
});

api.MapPost("/auth/login", async (
    LoginRequest req,
    HttpResponse response,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    var user = await repo.GetUserByEmailAsync(req.Email, ct);
    if (user is null || !PasswordHasher.Verify(req.Password ?? string.Empty, user.PasswordHash))
    {
        return Results.Json(new ApiErrorResponse("INVALID_CREDENTIALS", "Invalid email or password."), statusCode: StatusCodes.Status401Unauthorized);
    }

    var session = AuthSession.Create(user.Id);
    await repo.CreateSessionAsync(session, ct);
    SetSessionCookie(response, session);

    return Results.Ok(MapUserDto(user));
});

api.MapPost("/auth/logout", async (
    HttpRequest request,
    HttpResponse response,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    if (request.Cookies.TryGetValue(SessionCookieName, out var token) && !string.IsNullOrWhiteSpace(token))
    {
        await repo.DeleteSessionAsync(token, ct);
    }

    response.Cookies.Delete(SessionCookieName, new CookieOptions { Path = "/" });
    return Results.NoContent();
});

// --- Project Groups & Members CRUD ---

api.MapGet("/groups", async (IGatedTaskRepository repo, CancellationToken ct) =>
{
    var groups = await repo.GetGroupsAsync(ct);
    var taskCounts = await repo.GetGroupTaskCountsAsync(ct);
    return Results.Ok(groups.Select(g => MapGroupDto(g, taskCounts.GetValueOrDefault(g.Id))));
});

api.MapGet("/groups/{groupId:guid}", async (Guid groupId, IGatedTaskRepository repo, CancellationToken ct) =>
{
    var group = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");
    var taskCounts = await repo.GetGroupTaskCountsAsync(ct);
    return Results.Ok(MapGroupDto(group, taskCounts.GetValueOrDefault(group.Id)));
});

api.MapPost("/groups", async (HttpContext httpContext, CreateGroupRequest req, IGatedTaskRepository repo, CancellationToken ct) =>
{
    var group = ProjectGroup.Create(req.Name, req.CourseCode, req.Description ?? string.Empty, req.RepositorySlug);
    await repo.CreateGroupAsync(group, ct);

    if (!string.IsNullOrWhiteSpace(req.InitialLeadName) && !string.IsNullOrWhiteSpace(req.InitialLeadEmail))
    {
        var lead = GroupMember.Create(group.Id, req.InitialLeadName, req.InitialLeadEmail, "Lead");
        await repo.AddMemberAsync(lead, ct);
        group.AttachMember(lead);
    }
    else if (httpContext.Items["CurrentUser"] is UserAccount currentUser)
    {
        var lead = GroupMember.Create(group.Id, currentUser.FullName, currentUser.Email, "Lead");
        await repo.AddMemberAsync(lead, ct);
        group.AttachMember(lead);
    }

    return Results.Created($"/api/groups/{group.Id}", MapGroupDto(group));
});

api.MapMethods("/groups/{groupId:guid}", ["PUT", "PATCH"], async (Guid groupId, UpdateGroupRequest req, IGatedTaskRepository repo, CancellationToken ct) =>
{
    var existing = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");

    existing.UpdateDetails(req.Name, req.CourseCode, req.Description ?? string.Empty, req.RepositorySlug);
    var updated = await repo.UpdateGroupAsync(existing, ct);
    var taskCounts = await repo.GetGroupTaskCountsAsync(ct);
    return Results.Ok(MapGroupDto(updated, taskCounts.GetValueOrDefault(updated.Id)));
});

api.MapDelete("/groups/{groupId:guid}", async (Guid groupId, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
{
    var existing = await repo.GetGroupByIdAsync(groupId, ct);
    await repo.DeleteGroupAsync(groupId, ct);
    if (existing?.BackgroundPhoto is not null && existing.BackgroundPhoto.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
    {
        await storage.DeleteFileAsync(existing.BackgroundPhoto[5..], ct);
    }
    return Results.NoContent();
});

// --- Space Square Thumbnail & Background Endpoints (Zero-405 Verb Alignment) ---

api.MapGet("/groups/{groupId:guid}/thumbnail", (Guid groupId, HttpResponse response, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
    StreamGroupImageAsync(groupId, response, repo, storage, ct));

api.MapMethods("/groups/{groupId:guid}/thumbnail", ["POST", "PUT"], (Guid groupId, HttpRequest httpRequest, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
    UploadGroupImageAsync(groupId, httpRequest, repo, storage, ct)).DisableAntiforgery();

api.MapDelete("/groups/{groupId:guid}/thumbnail", (Guid groupId, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
    ClearGroupImageAsync(groupId, repo, storage, ct));

api.MapPut("/groups/{groupId:guid}/background", async (
    Guid groupId,
    UpdateGroupBackgroundRequest req,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var existing = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");
    var previousPhoto = existing.BackgroundPhoto;

    var nextValue = string.IsNullOrWhiteSpace(req.PresetKey)
        ? null
        : $"preset:{req.PresetKey.Trim().ToLowerInvariant()}";

    var updated = await repo.UpdateGroupBackgroundAsync(groupId, nextValue, ct);
    if (!string.IsNullOrWhiteSpace(previousPhoto) && previousPhoto.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
    {
        await storage.DeleteFileAsync(previousPhoto[5..], ct);
    }

    var taskCounts = await repo.GetGroupTaskCountsAsync(ct);
    return Results.Ok(MapGroupDto(updated, taskCounts.GetValueOrDefault(updated.Id)));
});

api.MapPost("/groups/{groupId:guid}/background", (Guid groupId, HttpRequest httpRequest, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
    UploadGroupImageAsync(groupId, httpRequest, repo, storage, ct)).DisableAntiforgery();

api.MapGet("/groups/{groupId:guid}/background", (Guid groupId, HttpResponse response, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
    StreamGroupImageAsync(groupId, response, repo, storage, ct));

api.MapDelete("/groups/{groupId:guid}/background", (Guid groupId, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
    ClearGroupImageAsync(groupId, repo, storage, ct));

api.MapPost("/groups/{groupId:guid}/members", async (Guid groupId, AddMemberRequest req, IGatedTaskRepository repo, CancellationToken ct) =>
{
    var member = GroupMember.Create(groupId, req.FullName, req.Email, req.Role ?? "Contributor");
    await repo.AddMemberAsync(member, ct);
    return Results.Created($"/api/groups/{groupId}/members/{member.Id}", MapMemberDto(member));
});

api.MapDelete("/groups/{groupId:guid}/members/{memberId:guid}", async (Guid groupId, Guid memberId, IGatedTaskRepository repo, CancellationToken ct) =>
{
    await repo.DeleteMemberAsync(groupId, memberId, ct);
    return Results.NoContent();
});

// --- Tasks CRUD & Gate Evaluation ---

api.MapGet("/groups/{groupId:guid}/tasks", async (
    Guid groupId,
    TaskLifecycleStatus? status,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var group = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");
    var membersById = group.Members.ToDictionary(m => m.Id);
    var tasks = await repo.GetTasksByGroupAsync(groupId, status, ct);

    return Results.Ok(tasks.Select(t => MapTaskSummaryDto(t, gate.Evaluate(t, membersById))));
});

api.MapPost("/groups/{groupId:guid}/tasks", async (
    HttpContext httpContext,
    Guid groupId,
    CreateTaskRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var group = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");

    var nextNumber = await repo.GetNextTaskNumberAsync(groupId, ct);
    var task = GroupTask.Create(groupId, nextNumber, req.Title, req.Description ?? string.Empty, req.Priority ?? "Medium", req.AssignedMemberId, req.DueDateUtc);

    if (req.InitialRequirements is not null)
    {
        var order = 1;
        foreach (var r in req.InitialRequirements)
        {
            task.AttachRequirement(BuildRequirementFromRequest(task.Id, r, order++));
        }
    }

    var actor = await ResolveSessionActorAsync(httpContext, group, repo, req.ActorMemberId, ct);
    var initialEvent = TimelineEvent.Record(
        groupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.TaskCreated,
        $"Opened task #{nextNumber}: {task.Title}");

    var created = await repo.CreateTaskAsync(task, initialEvent, ct);
    var membersById = group.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{created.Id}", MapTaskDetailDto(created, group, gate.Evaluate(created, membersById)));
});

api.MapGet("/tasks/{taskId:guid}", async (
    Guid taskId,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{task.GroupId}' was not found.");

    var membersById = group.Members.ToDictionary(m => m.Id);
    var replyCounts = await repo.GetThreadReplyCountsByTaskAsync(taskId, ct);
    return Results.Ok(MapTaskDetailDto(task, group, gate.Evaluate(task, membersById), replyCounts));
});

api.MapMethods("/tasks/{taskId:guid}", ["PUT", "PATCH"], async (
    HttpContext httpContext,
    Guid taskId,
    UpdateTaskRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;

    task.UpdateDetails(req.Title, req.Description ?? string.Empty, req.Priority ?? task.Priority, req.AssignedMemberId, req.DueDateUtc);
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, req.ActorMemberId, ct) : null;
    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.TaskUpdated,
        $"Updated task #{task.TaskNumber} details.");

    var updated = await repo.UpdateTaskAsync(task, auditEvent, ct);
    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(updated, group!, gate.Evaluate(updated, membersById)));
});

api.MapDelete("/tasks/{taskId:guid}", async (Guid taskId, IGatedTaskRepository repo, IProofStorage storage, CancellationToken ct) =>
{
    var existing = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");

    await repo.DeleteTaskAsync(taskId, ct);

    foreach (var fileSub in existing.ProofSubmissions.Where(s => !string.IsNullOrWhiteSpace(s.StoredFilePath)))
    {
        await storage.DeleteFileAsync(fileSub.StoredFilePath!, ct);
    }

    foreach (var att in existing.Attachments.Where(a => !string.IsNullOrWhiteSpace(a.StoredFilePath)))
    {
        await storage.DeleteFileAsync(att.StoredFilePath, ct);
    }

    return Results.NoContent();
});

// --- Task Reference Files & Cover Photo Attachments ---

api.MapGet("/tasks/{taskId:guid}/attachments", async (
    Guid taskId,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    _ = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var attachments = await repo.GetTaskAttachmentsAsync(taskId, ct);
    return Results.Ok(attachments);
});

api.MapMethods("/tasks/{taskId:guid}/attachments", ["POST", "PUT"], async (
    HttpContext httpContext,
    Guid taskId,
    HttpRequest httpRequest,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    if (!httpRequest.HasFormContentType)
    {
        throw new DomainValidationException("Task attachment upload requires multipart/form-data.");
    }

    var form = await httpRequest.ReadFormAsync(ct);
    var files = form.Files.ToList();
    if (files.Count == 0)
    {
        throw new DomainValidationException("Please attach at least one file.");
    }

    var kind = string.Equals(form["kind"].ToString().Trim(), "cover", StringComparison.OrdinalIgnoreCase)
        ? "cover"
        : "reference";

    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{task.GroupId}' was not found.");

    Guid? actorId = Guid.TryParse(form["actorMemberId"], out var parsedActor) ? parsedActor : null;
    var actor = await ResolveSessionActorAsync(httpContext, group, repo, actorId, ct);
    var oldCoverPath = kind == "cover" ? task.CoverPhoto?.StoredFilePath : null;

    var filesToProcess = kind == "cover" ? files.Take(1) : files;
    foreach (var file in filesToProcess)
    {
        var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
        if (kind == "cover")
        {
            if (!TaskAttachment.IsCoverImageExtension(ext))
            {
                throw new DomainValidationException("Cover photo must be a .png, .jpg, .jpeg, .webp, or .gif image.");
            }
            if (file.Length <= 0 || file.Length > FileUploadRequirement.DefaultMaxFileSizeBytes)
            {
                throw new DomainValidationException("Cover photo size must be between 1 byte and 10 MB.");
            }
        }
        else
        {
            if (string.IsNullOrWhiteSpace(ext) || !CodeLanguageDetector.IsSupportedUploadExtension(ext))
            {
                throw new DomainValidationException($"Unsupported reference file type '{(string.IsNullOrWhiteSpace(ext) ? "(none)" : ext)}'.");
            }
            if (file.Length <= 0 || file.Length > LocalProofStorage.HardMaxUploadBytes)
            {
                throw new DomainValidationException("Reference file size must be between 1 byte and 25 MB.");
            }
        }

        await using var stream = file.OpenReadStream();
        var (storedPath, byteCount) = await storage.SaveFileAsync(taskId, file.FileName, stream, ct);
        var contentType = ResolveContentType(file.FileName, file.ContentType);

        var attachment = kind == "cover"
            ? TaskAttachment.CreateCover(taskId, file.FileName, storedPath, contentType, byteCount, actor?.Id, actor?.FullName)
            : TaskAttachment.CreateReference(taskId, file.FileName, storedPath, contentType, byteCount, actor?.Id, actor?.FullName);

        var auditEvent = TimelineEvent.Record(
            task.GroupId,
            task.Id,
            actor?.Id,
            actor?.FullName ?? "Team Member",
            TimelineEventType.TaskUpdated,
            kind == "cover"
                ? $"Updated cover photo '{file.FileName}'."
                : $"Attached reference file '{file.FileName}'.");

        try
        {
            await repo.AddTaskAttachmentAsync(attachment, auditEvent, ct);
        }
        catch
        {
            await storage.DeleteFileAsync(storedPath, ct);
            throw;
        }
    }

    if (!string.IsNullOrWhiteSpace(oldCoverPath))
    {
        await storage.DeleteFileAsync(oldCoverPath, ct);
    }

    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
}).DisableAntiforgery();

api.MapGet("/tasks/{taskId:guid}/attachments/{attachmentId:guid}/content", async (
    Guid taskId,
    Guid attachmentId,
    HttpResponse response,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var attachments = await repo.GetTaskAttachmentsAsync(taskId, ct);
    var attachment = attachments.FirstOrDefault(a => a.Id == attachmentId)
        ?? throw new ResourceNotFoundException($"Task attachment '{attachmentId}' was not found.");

    var stream = await storage.OpenReadAsync(attachment.StoredFilePath, ct);
    var safeName = attachment.FileName.Replace("\"", "_");
    response.Headers.ContentDisposition = $"inline; filename=\"{safeName}\"";
    return Results.Stream(stream, ResolveContentType(attachment.FileName, attachment.ContentType));
});

api.MapGet("/tasks/{taskId:guid}/attachments/{attachmentId:guid}/inspect", async (
    Guid taskId,
    Guid attachmentId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ILoggerFactory loggerFactory,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var attachment = task.Attachments.FirstOrDefault(a => a.Id == attachmentId)
        ?? throw new ResourceNotFoundException($"Task attachment '{attachmentId}' was not found.");

    var inspection = await InspectStoredFileAsync(
        attachment.FileName,
        attachment.StoredFilePath,
        storage,
        loggerFactory,
        ct);

    return Results.Ok(new
    {
        attachment.Id,
        attachment.TaskId,
        attachment.AttachmentKind,
        Title = CodeLanguageDetector.DeriveTitleFromFileName(attachment.FileName),
        OriginalFileName = attachment.FileName,
        attachment.FileSizeBytes,
        ContentType = ResolveContentType(attachment.FileName, attachment.ContentType),
        SubmittedByName = attachment.UploadedByName,
        SubmittedAtUtc = attachment.UploadedAtUtc,
        PreviewKind = inspection.PreviewKind,
        CodeLanguage = inspection.DetectedLanguage?.Key,
        CodeLanguageDisplayName = inspection.DetectedLanguage?.DisplayName,
        ContentUrl = $"/api/tasks/{taskId}/attachments/{attachmentId}/content",
        PdfPreview = inspection.PdfPreview,
        DocxPreview = inspection.DocxPreview,
        ZipEntries = inspection.ZipEntries,
        ContentText = inspection.ContentText
    });
});

api.MapDelete("/tasks/{taskId:guid}/attachments/{attachmentId:guid}", async (
    HttpContext httpContext,
    Guid taskId,
    Guid attachmentId,
    Guid? actorMemberId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, actorMemberId, ct) : null;

    var deleted = await repo.DeleteTaskAttachmentAsync(
        taskId,
        attachmentId,
        TimelineEvent.Record(
            task.GroupId,
            task.Id,
            actor?.Id,
            actor?.FullName ?? "Team Member",
            TimelineEventType.TaskUpdated,
            "Removed task attachment."),
        ct) ?? throw new ResourceNotFoundException($"Task attachment '{attachmentId}' was not found.");

    await storage.DeleteFileAsync(deleted.StoredFilePath, ct);

    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group!, gate.Evaluate(refreshed!, membersById)));
});

api.MapMethods("/tasks/{taskId:guid}/status", ["POST", "PUT", "PATCH"], async (
    HttpContext httpContext,
    Guid taskId,
    ChangeTaskStatusRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, req.ActorMemberId, ct) : null;

    var updated = await repo.TransitionTaskStatusAsync(
        taskId,
        req.TargetStatus,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        gate,
        ct);

    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(updated, group!, gate.Evaluate(updated, membersById)));
});

// --- Requirements CRUD ---

api.MapPost("/tasks/{taskId:guid}/requirements", async (
    HttpContext httpContext,
    Guid taskId,
    CreateRequirementRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;

    var nextOrder = task.Requirements.Count == 0 ? 1 : task.Requirements.Max(r => r.OrderIndex) + 1;
    var requirement = BuildRequirementFromRequest(taskId, req, req.OrderIndex ?? nextOrder);
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, req.ActorMemberId, ct) : null;

    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.RequirementAdded,
        $"Added {requirement.Kind} requirement: '{requirement.Title}'.");

    await repo.AddRequirementAsync(requirement, auditEvent, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group!, gate.Evaluate(refreshed!, membersById)));
});

api.MapPut("/tasks/{taskId:guid}/requirements/{requirementId:guid}", async (
    HttpContext httpContext,
    Guid taskId,
    Guid requirementId,
    CreateRequirementRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var existing = task.Requirements.FirstOrDefault(r => r.Id == requirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{requirementId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;

    var updatedReq = TaskRequirement.Create(
        existing.Kind,
        taskId,
        req.Title,
        req.Description ?? string.Empty,
        req.IsMandatory ?? existing.IsMandatory,
        req.OrderIndex ?? existing.OrderIndex,
        req.AllowedExtensionsCsv,
        req.MaxFileSizeBytes,
        req.RequiredHostPrefix,
        req.MinimumCharacterCount,
        req.RequiredApprovals,
        req.RequiredReviewerRole,
        req.RequireReviewerVerification ?? false,
        existingId: requirementId,
        createdAtUtc: existing.CreatedAtUtc);

    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, req.ActorMemberId, ct) : null;
    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.TaskUpdated,
        $"Updated requirement '{updatedReq.Title}'.");

    await repo.UpdateRequirementAsync(updatedReq, auditEvent, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group!, gate.Evaluate(refreshed!, membersById)));
});

api.MapDelete("/tasks/{taskId:guid}/requirements/{requirementId:guid}", async (
    HttpContext httpContext,
    Guid taskId,
    Guid requirementId,
    Guid? actorMemberId,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var reqItem = task.Requirements.FirstOrDefault(r => r.Id == requirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{requirementId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, actorMemberId, ct) : null;

    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.RequirementRemoved,
        $"Removed requirement '{reqItem.Title}'.");

    await repo.DeleteRequirementAsync(taskId, requirementId, auditEvent, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group!, gate.Evaluate(refreshed!, membersById)));
});

// --- Proof Submissions & Verification ---

api.MapPost("/tasks/{taskId:guid}/submissions/file", async (
    HttpContext httpContext,
    Guid taskId,
    HttpRequest httpRequest,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    if (!httpRequest.HasFormContentType)
    {
        throw new DomainValidationException("File upload requires multipart/form-data.");
    }

    var form = await httpRequest.ReadFormAsync(ct);
    var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault()
        ?? throw new DomainValidationException("No file was attached in the upload request.");

    if (!Guid.TryParse(form["requirementId"], out var requirementId))
    {
        throw new DomainValidationException("A valid requirementId is required.");
    }

    Guid? explicitMemberId = Guid.TryParse(form["submittedByMemberId"], out var parsedMemberId) ? parsedMemberId : null;

    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == requirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{requirementId}' was not found.");

    if (requirement.Kind == RequirementKind.Approval || requirement.Kind == RequirementKind.Link)
    {
        throw new DomainValidationException($"Requirement '{requirement.Title}' ({requirement.Kind}) does not accept direct file uploads.");
    }

    var ext = ValidateUploadedFile(file, requirement);

    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{task.GroupId}' was not found.");
    var actor = await ResolveSessionActorStrictAsync(httpContext, group, repo, explicitMemberId, ct);

    // If uploading a ZIP directory archive, verify it is a valid archive before writing to disk.
    if (ext == ".zip")
    {
        await using var verifyZipStream = file.OpenReadStream();
        ZipArchiveInspector.ListEntries(verifyZipStream, includeDirectories: false);
    }

    string? uploadedCodeText = null;
    string? detectedCodeLanguage = null;
    if (IsCodeOrTextExtension(ext))
    {
        await using var inspectTextStream = file.OpenReadStream();
        using var textReader = new StreamReader(inspectTextStream);
        uploadedCodeText = await textReader.ReadToEndAsync(ct);
        detectedCodeLanguage = CodeLanguageDetector.Detect(file.FileName, uploadedCodeText).Key;
    }

    await using var stream = file.OpenReadStream();
    var (storedPath, byteCount) = await storage.SaveFileAsync(taskId, file.FileName, stream, ct);

    var notes = form["notes"].ToString();
    var rawTitle = form["title"].ToString();
    var resolvedTitle = string.IsNullOrWhiteSpace(rawTitle)
        ? CodeLanguageDetector.DeriveTitleFromFileName(file.FileName)
        : rawTitle.Trim();
    var promote = bool.TryParse(form["promoteToReview"], out var p) && p;
    var resolvedContentType = ResolveContentType(file.FileName, file.ContentType);

    var submission = ProofSubmission.CreateFileProof(
        taskId,
        requirementId,
        actor.Id,
        file.FileName,
        storedPath,
        resolvedContentType,
        byteCount,
        notes,
        resolvedTitle,
        requirement.Kind,
        detectedCodeLanguage);

    // If this is a code/text file and an earlier code/text submission exists on the same requirement, capture prior snapshot for diffing.
    if (IsCodeOrTextExtension(ext))
    {
        var priorText = await TryReadLatestCodeTextAsync(task, requirementId, storage, ct);
        submission.SetPreviousTextSnapshot(priorText);
    }

    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor.Id,
        actor.FullName,
        TimelineEventType.ProofSubmitted,
        $"Uploaded file '{file.FileName}' for '{requirement.Title}'.");

    try
    {
        await repo.AddSubmissionAsync(submission, auditEvent, promote, ct);
    }
    catch
    {
        await storage.DeleteFileAsync(storedPath, ct);
        throw;
    }

    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
}).DisableAntiforgery();

api.MapPost("/tasks/{taskId:guid}/submissions/link", async (
    HttpContext httpContext,
    Guid taskId,
    SubmitLinkProofRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = await ResolveSessionActorStrictAsync(httpContext, group!, repo, req.SubmittedByMemberId, ct);
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == req.RequirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{req.RequirementId}' was not found.");

    var resolvedLinkTitle = string.IsNullOrWhiteSpace(req.Title)
        ? DeriveTitleFromUrl(req.ExternalUrl)
        : req.Title.Trim();

    var submission = ProofSubmission.CreateLinkProof(taskId, req.RequirementId, actor.Id, req.ExternalUrl, req.Notes, resolvedLinkTitle, requirement.Kind);
    var displayTarget = string.IsNullOrWhiteSpace(submission.Title) ? submission.ExternalUrl : submission.Title;
    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor.Id,
        actor.FullName,
        TimelineEventType.ProofSubmitted,
        $"Submitted link '{displayTarget}' for '{requirement.Title}'.");

    await repo.AddSubmissionAsync(submission, auditEvent, req.PromoteToReview, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
});

api.MapPost("/tasks/{taskId:guid}/submissions/code", async (
    HttpContext httpContext,
    Guid taskId,
    SubmitCodeProofRequest req,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = await ResolveSessionActorStrictAsync(httpContext, group!, repo, req.SubmittedByMemberId, ct);
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == req.RequirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{req.RequirementId}' was not found.");

    var detectedLang = CodeLanguageDetector.Detect(req.Title, req.CodeContent, req.CodeLanguage);
    var resolvedSnippetTitle = string.IsNullOrWhiteSpace(req.Title)
        ? $"Code Snippet ({detectedLang.DisplayName})"
        : req.Title.Trim();

    var priorCode = await TryReadLatestCodeTextAsync(task, req.RequirementId, storage, ct);
    var submission = ProofSubmission.CreateCodeSnippetProof(
        taskId,
        req.RequirementId,
        actor.Id,
        resolvedSnippetTitle,
        detectedLang.Key,
        req.CodeContent,
        priorCode,
        requirement.Kind);

    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor.Id,
        actor.FullName,
        TimelineEventType.ProofSubmitted,
        $"Submitted code snippet '{submission.Title}' (.{submission.CodeLanguage ?? "txt"}) for '{requirement.Title}'.");

    await repo.AddSubmissionAsync(submission, auditEvent, req.PromoteToReview, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
});

api.MapPost("/tasks/{taskId:guid}/submissions/text", async (
    HttpContext httpContext,
    Guid taskId,
    SubmitTextProofRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = await ResolveSessionActorStrictAsync(httpContext, group!, repo, req.SubmittedByMemberId, ct);
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == req.RequirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{req.RequirementId}' was not found.");

    var submission = ProofSubmission.CreateTextProof(taskId, req.RequirementId, actor.Id, req.TextContent);
    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor.Id,
        actor.FullName,
        TimelineEventType.ProofSubmitted,
        $"Submitted written proof ({submission.TextContent?.Length ?? 0} chars) for '{requirement.Title}'.");

    await repo.AddSubmissionAsync(submission, auditEvent, req.PromoteToReview, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
});

api.MapPost("/tasks/{taskId:guid}/submissions/approval", async (
    HttpContext httpContext,
    Guid taskId,
    SubmitApprovalProofRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = await ResolveSessionActorStrictAsync(httpContext, group!, repo, req.MemberId, ct);
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == req.RequirementId)
        ?? throw new ResourceNotFoundException($"Requirement '{req.RequirementId}' was not found.");

    if (requirement is not ReviewerSignOffRequirement signOffReq)
    {
        throw new DomainValidationException($"Requirement '{requirement.Title}' is not an Approval requirement.");
    }

    if (req.SignOffDirectly && !actor.HasReviewerAuthority(signOffReq.RequiredReviewerRole))
    {
        throw new DomainValidationException($"Member '{actor.FullName}' (Role: {actor.Role}) lacks authority for role '{signOffReq.RequiredReviewerRole}'.");
    }

    var submission = ProofSubmission.CreateApprovalProof(taskId, req.RequirementId, actor.Id, req.Notes, req.SignOffDirectly);
    var eventType = req.SignOffDirectly ? TimelineEventType.ProofVerified : TimelineEventType.ProofSubmitted;
    var summary = req.SignOffDirectly
        ? $"{actor.FullName} ({actor.Role}) recorded verified sign-off for '{requirement.Title}'."
        : $"{actor.FullName} requested approval sign-off for '{requirement.Title}'.";

    var auditEvent = TimelineEvent.Record(task.GroupId, task.Id, actor.Id, actor.FullName, eventType, summary);
    await repo.AddSubmissionAsync(submission, auditEvent, promoteTaskToReview: !req.SignOffDirectly, ct);

    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Created($"/api/tasks/{taskId}", MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
});

api.MapPost("/tasks/{taskId:guid}/submissions/{submissionId:guid}/verify", async (
    HttpContext httpContext,
    Guid taskId,
    Guid submissionId,
    ReviewSubmissionRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var reviewer = await ResolveSessionActorStrictAsync(httpContext, group!, repo, req.ReviewerMemberId, ct);
    var submission = task.ProofSubmissions.FirstOrDefault(s => s.Id == submissionId)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    var requirement = task.Requirements.FirstOrDefault(r => r.Id == submission.RequirementId);
    if (requirement is ReviewerSignOffRequirement signOffReq && !reviewer.HasReviewerAuthority(signOffReq.RequiredReviewerRole))
    {
        throw new DomainValidationException($"Member '{reviewer.FullName}' (Role: {reviewer.Role}) cannot sign off '{signOffReq.RequiredReviewerRole}' approval.");
    }

    submission.Verify(reviewer.Id, req.Notes);
    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        reviewer.Id,
        reviewer.FullName,
        TimelineEventType.ProofVerified,
        $"Verified {submission.Kind} proof for '{requirement?.Title ?? "requirement"}'.");

    await repo.UpdateSubmissionVerificationAsync(submission, auditEvent, null, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
});

api.MapPost("/tasks/{taskId:guid}/submissions/{submissionId:guid}/reject", async (
    HttpContext httpContext,
    Guid taskId,
    Guid submissionId,
    ReviewSubmissionRequest req,
    IGatedTaskRepository repo,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var reviewer = await ResolveSessionActorStrictAsync(httpContext, group!, repo, req.ReviewerMemberId, ct);
    var submission = task.ProofSubmissions.FirstOrDefault(s => s.Id == submissionId)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    submission.Reject(reviewer.Id, req.Notes ?? string.Empty);
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == submission.RequirementId);
    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        reviewer.Id,
        reviewer.FullName,
        TimelineEventType.ProofRejected,
        $"Rejected {submission.Kind} proof for '{requirement?.Title ?? "requirement"}': {submission.VerificationNotes}");

    await repo.UpdateSubmissionVerificationAsync(submission, auditEvent, TaskLifecycleStatus.ChangesRequested, ct);
    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
});

api.MapMethods("/tasks/{taskId:guid}/submissions/{submissionId:guid}", ["PUT", "PATCH"], async (
    HttpContext httpContext,
    Guid taskId,
    Guid submissionId,
    HttpRequest httpRequest,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var submission = task.ProofSubmissions.FirstOrDefault(s => s.Id == submissionId)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var requirement = task.Requirements.FirstOrDefault(r => r.Id == submission.RequirementId);

    string? oldStoredPathToDelete = null;
    string? newStoredPathOnFailure = null;
    GroupMember? actor = null;

    if (httpRequest.HasFormContentType)
    {
        var form = await httpRequest.ReadFormAsync(ct);
        if (!Guid.TryParse(form["actorMemberId"], out var actorId))
        {
            actorId = submission.SubmittedByMemberId;
        }
        actor = await ResolveSessionActorAsync(httpContext, group!, repo, actorId, ct);

        var title = form.ContainsKey("title") ? form["title"].ToString() : submission.Title;
        var notes = form.ContainsKey("notes") ? form["notes"].ToString() : submission.TextContent;
        var replacementFile = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();

        if (replacementFile is not null)
        {
            var ext = requirement is not null
                ? ValidateUploadedFile(replacementFile, requirement)
                : ValidateUploadedFile(replacementFile, null);

            if (ext == ".zip")
            {
                await using var verifyZipStream = replacementFile.OpenReadStream();
                ZipArchiveInspector.ListEntries(verifyZipStream, includeDirectories: false);
            }

            string? priorFileText = null;
            string? detectedCodeLanguage = null;
            if (IsCodeOrTextExtension(ext))
            {
                await using var newCodeStream = replacementFile.OpenReadStream();
                using var newCodeReader = new StreamReader(newCodeStream);
                var newCodeText = await newCodeReader.ReadToEndAsync(ct);
                detectedCodeLanguage = CodeLanguageDetector.Detect(replacementFile.FileName, newCodeText).Key;

                if (!string.IsNullOrWhiteSpace(submission.StoredFilePath) &&
                    IsCodeOrTextExtension(Path.GetExtension(submission.OriginalFileName ?? string.Empty)) &&
                    storage.FileExists(submission.StoredFilePath))
                {
                    await using var oldStream = await storage.OpenReadAsync(submission.StoredFilePath, ct);
                    using var reader = new StreamReader(oldStream);
                    priorFileText = await reader.ReadToEndAsync(ct);
                }
            }

            await using var newStream = replacementFile.OpenReadStream();
            var (storedPath, byteCount) = await storage.SaveFileAsync(taskId, replacementFile.FileName, newStream, ct);
            newStoredPathOnFailure = storedPath;
            oldStoredPathToDelete = submission.StoredFilePath;

            submission.UpdateProof(
                title: title,
                textContent: notes,
                codeLanguage: detectedCodeLanguage,
                originalFileName: replacementFile.FileName,
                storedFilePath: storedPath,
                contentType: ResolveContentType(replacementFile.FileName, replacementFile.ContentType),
                fileSizeBytes: byteCount,
                previousTextSnapshot: priorFileText);
        }
        else
        {
            submission.UpdateProof(title: title, textContent: notes);
        }
    }
    else
    {
        var editReq = await httpRequest.ReadFromJsonAsync<EditSubmissionRequest>(cancellationToken: ct)
            ?? throw new DomainValidationException("Invalid proof edit payload.");
        actor = await ResolveSessionActorAsync(httpContext, group!, repo, editReq.ActorMemberId ?? submission.SubmittedByMemberId, ct);

        submission.UpdateProof(
            title: editReq.Title,
            textContent: editReq.TextContent,
            externalUrl: editReq.ExternalUrl,
            codeLanguage: editReq.CodeLanguage);
    }

    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.ProofEdited,
        $"Edited proof '{submission.Title ?? submission.OriginalFileName ?? submission.ExternalUrl ?? "submission"}' for '{requirement?.Title ?? "requirement"}'.");

    try
    {
        await repo.UpdateSubmissionContentAsync(submission, auditEvent, ct);
    }
    catch
    {
        if (!string.IsNullOrWhiteSpace(newStoredPathOnFailure))
        {
            await storage.DeleteFileAsync(newStoredPathOnFailure, ct);
        }
        throw;
    }

    if (!string.IsNullOrWhiteSpace(oldStoredPathToDelete))
    {
        await storage.DeleteFileAsync(oldStoredPathToDelete, ct);
    }

    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group, gate.Evaluate(refreshed!, membersById)));
}).DisableAntiforgery();

api.MapDelete("/tasks/{taskId:guid}/submissions/{submissionId:guid}", async (
    HttpContext httpContext,
    Guid taskId,
    Guid submissionId,
    Guid? actorMemberId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ITaskCompletionGate gate,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var submission = task.ProofSubmissions.FirstOrDefault(s => s.Id == submissionId)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, actorMemberId, ct) : null;

    var auditEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.TaskUpdated,
        $"Removed {submission.Kind} proof submission.");

    await repo.DeleteSubmissionAsync(taskId, submissionId, auditEvent, ct);
    if (!string.IsNullOrWhiteSpace(submission.StoredFilePath))
    {
        await storage.DeleteFileAsync(submission.StoredFilePath, ct);
    }

    var refreshed = await repo.GetTaskAggregateAsync(taskId, ct)!;
    var membersById = group?.Members.ToDictionary(m => m.Id);
    return Results.Ok(MapTaskDetailDto(refreshed!, group!, gate.Evaluate(refreshed!, membersById)));
});

api.MapGet("/submissions/{submissionId:guid}/download", async (
    Guid submissionId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var submission = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    if (submission.ArtifactType != ProofArtifactType.File || string.IsNullOrWhiteSpace(submission.StoredFilePath))
    {
        throw new DomainValidationException("The specified submission does not contain a downloadable file.");
    }

    var stream = await storage.OpenReadAsync(submission.StoredFilePath, ct);
    return Results.File(
        stream,
        ResolveContentType(submission.OriginalFileName ?? string.Empty, submission.ContentType),
        submission.OriginalFileName ?? "proof-artifact");
});

api.MapGet("/proofs/{submissionId:guid}/content", async (
    Guid submissionId,
    bool? inline,
    HttpResponse response,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var submission = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    if (submission.ArtifactType != ProofArtifactType.File || string.IsNullOrWhiteSpace(submission.StoredFilePath))
    {
        throw new DomainValidationException("The specified submission does not contain a file payload.");
    }

    var stream = await storage.OpenReadAsync(submission.StoredFilePath, ct);
    var contentType = ResolveContentType(submission.OriginalFileName ?? string.Empty, submission.ContentType);
    var fileName = submission.OriginalFileName ?? "proof-artifact";

    // Inline streaming allows PDFs, images, and text files to render directly inside the browser modal.
    if (inline ?? true)
    {
        response.Headers.ContentDisposition = $"inline; filename=\"{fileName.Replace("\"", "_")}\"";
        return Results.Stream(stream, contentType);
    }

    return Results.File(stream, contentType, fileName);
});

api.MapGet("/proofs/{submissionId:guid}/inspect", async (
    Guid submissionId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ILoggerFactory loggerFactory,
    CancellationToken ct) =>
{
    var submission = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    var task = await repo.GetTaskAggregateAsync(submission.TaskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{submission.TaskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var membersById = group!.Members.ToDictionary(m => m.Id);

    string previewKind;
    PdfDocumentPreview? pdfPreview = null;
    DocxDocumentPreview? docxPreview = null;
    IReadOnlyList<ZipArchiveEntryInfo>? zipEntries = null;
    string? contentText = null;
    string? previousContentText = submission.PreviousTextContent;
    object? linkMeta = null;
    DetectedCodeLanguage? detectedLang = null;

    if (submission.ArtifactType == ProofArtifactType.CodeSnippet)
    {
        previewKind = "code";
        contentText = submission.TextContent;
        detectedLang = CodeLanguageDetector.Detect(submission.Title, contentText, submission.CodeLanguage);
        previousContentText ??= await TryFindPreviousRevisionTextAsync(task, submission, storage, ct);
    }
    else if (submission.ArtifactType == ProofArtifactType.Link)
    {
        previewKind = "link";
        linkMeta = AnalyzeLinkPlatform(submission.ExternalUrl);
    }
    else if (submission.ArtifactType == ProofArtifactType.TextNote)
    {
        previewKind = "text";
        contentText = submission.TextContent;
    }
    else if (submission.ArtifactType == ProofArtifactType.Approval)
    {
        previewKind = "text";
        contentText = submission.TextContent;
    }
    else
    {
        var ext = Path.GetExtension(submission.OriginalFileName ?? string.Empty).ToLowerInvariant();
        if (ext == ".pdf")
        {
            previewKind = "pdf";
            try
            {
                await using var pdfStream = await storage.OpenReadAsync(submission.StoredFilePath!, ct);
                pdfPreview = PdfPreviewExtractor.Extract(pdfStream, submission.OriginalFileName ?? "document.pdf");
            }
            catch (Exception ex)
            {
                loggerFactory.CreateLogger("GatedTask.PdfPreview").LogWarning(ex, "Could not extract text layer from PDF {SubmissionId}.", submissionId);
            }
        }
        else if (ext == ".docx")
        {
            previewKind = "docx";
            await using var docxStream = await storage.OpenReadAsync(submission.StoredFilePath!, ct);
            docxPreview = DocxPreviewExtractor.Extract(docxStream, submission.OriginalFileName ?? "document.docx");
        }
        else if (ext is ".rtf" or ".xlsx" or ".pptx")
        {
            previewKind = "text";
            await using var documentStream = await storage.OpenReadAsync(submission.StoredFilePath!, ct);
            contentText = DocumentTextPreviewExtractor.Extract(documentStream, submission.OriginalFileName ?? "document");
        }
        else if (ext == ".zip")
        {
            previewKind = "zip";
            await using var zipStream = await storage.OpenReadAsync(submission.StoredFilePath!, ct);
            zipEntries = ZipArchiveInspector.ListEntries(zipStream, includeDirectories: true);
        }
        else if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif")
        {
            previewKind = "image";
        }
        else if (IsCodeOrTextExtension(ext))
        {
            previewKind = "code";
            await using var textStream = await storage.OpenReadAsync(submission.StoredFilePath!, ct);
            using var reader = new StreamReader(textStream);
            contentText = await reader.ReadToEndAsync(ct);
            detectedLang = CodeLanguageDetector.Detect(submission.OriginalFileName, contentText, submission.CodeLanguage);
            previousContentText ??= await TryFindPreviousRevisionTextAsync(task, submission, storage, ct);
        }
        else
        {
            previewKind = "binary";
        }
    }

    var annotations = await repo.GetAnnotationsBySubmissionAsync(submissionId, ct);
    var threadReplyCounts = await repo.GetThreadReplyCountsByTaskAsync(submission.TaskId, ct);

    return Results.Ok(new
    {
        submission.Id,
        submission.TaskId,
        submission.RequirementId,
        submission.Kind,
        submission.ArtifactType,
        Title = submission.Title ?? CodeLanguageDetector.DeriveTitleFromFileName(submission.OriginalFileName),
        CodeLanguage = detectedLang?.Key ?? submission.CodeLanguage,
        CodeLanguageDisplayName = detectedLang?.DisplayName,
        submission.TextContent,
        submission.ExternalUrl,
        submission.OriginalFileName,
        ContentType = ResolveContentType(submission.OriginalFileName ?? string.Empty, submission.ContentType),
        submission.FileSizeBytes,
        submission.VerificationStatus,
        submission.VerificationNotes,
        SubmittedByName = membersById.TryGetValue(submission.SubmittedByMemberId, out var subMember) ? subMember.FullName : "Unknown Member",
        VerifiedByName = submission.VerifiedByMemberId.HasValue && membersById.TryGetValue(submission.VerifiedByMemberId.Value, out var verMember)
            ? verMember.FullName
            : null,
        submission.SubmittedAtUtc,
        submission.UpdatedAtUtc,
        submission.VerifiedAtUtc,
        PreviewKind = previewKind,
        ContentUrl = submission.ArtifactType == ProofArtifactType.File ? $"/api/proofs/{submission.Id}/content?inline=true" : null,
        DownloadUrl = submission.ArtifactType == ProofArtifactType.File ? $"/api/submissions/{submission.Id}/download" : null,
        PdfPreview = pdfPreview,
        DocxPreview = docxPreview,
        ZipEntries = zipEntries,
        ContentText = contentText,
        PreviousContentText = previousContentText,
        LinkMeta = linkMeta,
        Annotations = annotations.Select(a => MapAnnotationDto(a, threadReplyCounts.GetValueOrDefault(a.Id)))
    });
});

api.MapGet("/proofs/{submissionId:guid}/zip-entry", async (
    Guid submissionId,
    string path,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var submission = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    if (submission.ArtifactType != ProofArtifactType.File ||
        string.IsNullOrWhiteSpace(submission.StoredFilePath) ||
        !string.Equals(Path.GetExtension(submission.OriginalFileName), ".zip", StringComparison.OrdinalIgnoreCase))
    {
        throw new DomainValidationException("The specified submission is not a ZIP archive.");
    }

    await using var zipStream = await storage.OpenReadAsync(submission.StoredFilePath, ct);
    var preview = await ZipArchiveInspector.ReadEntryPreviewAsync(zipStream, path, ct);
    var encodedPath = Uri.EscapeDataString(preview.FullPath);

    return Results.Ok(new
    {
        preview.FullPath,
        preview.Name,
        preview.UncompressedBytes,
        preview.PreviewKind,
        preview.Language,
        preview.LanguageDisplayName,
        preview.ContentText,
        preview.DocxPreview,
        preview.PdfPreview,
        ContentUrl = preview.PreviewKind is "image" or "pdf"
            ? $"/api/proofs/{submissionId}/zip-entry/content?path={encodedPath}"
            : null
    });
});

api.MapGet("/proofs/{submissionId:guid}/zip-entry/content", async (
    Guid submissionId,
    string path,
    HttpResponse response,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var submission = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");

    if (submission.ArtifactType != ProofArtifactType.File ||
        string.IsNullOrWhiteSpace(submission.StoredFilePath) ||
        !string.Equals(Path.GetExtension(submission.OriginalFileName), ".zip", StringComparison.OrdinalIgnoreCase))
    {
        throw new DomainValidationException("The specified submission is not a ZIP archive.");
    }

    await using var zipStream = await storage.OpenReadAsync(submission.StoredFilePath, ct);
    var (entryStream, fileName, contentType) = await ZipArchiveInspector.ReadEntryBinaryAsync(zipStream, path, ct);
    response.Headers.ContentDisposition = $"inline; filename=\"{fileName.Replace("\"", "_")}\"";
    return Results.Stream(entryStream, contentType);
});

// --- Proof Highlights & Anchored Comments CRUD ---

api.MapGet("/proofs/{submissionId:guid}/annotations", async (
    Guid submissionId,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    _ = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");
    var items = await repo.GetAnnotationsBySubmissionAsync(submissionId, ct);
    return Results.Ok(items);
});

api.MapMethods("/proofs/{submissionId:guid}/annotations", ["POST", "PUT", "PATCH"], async (
    HttpContext httpContext,
    Guid submissionId,
    CreateAnnotationRequest req,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    var submission = await repo.GetSubmissionByIdAsync(submissionId, ct)
        ?? throw new ResourceNotFoundException($"Proof submission '{submissionId}' was not found.");
    var task = await repo.GetTaskAggregateAsync(submission.TaskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{submission.TaskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{task.GroupId}' was not found.");
    var author = await ResolveSessionActorStrictAsync(httpContext, group, repo, req.AuthorMemberId, ct);

    var annotation = ProofAnnotation.Create(
        submission.Id,
        task.Id,
        author.Id,
        author.FullName,
        req.AnnotationKind ?? "comment",
        req.HighlightColor ?? "yellow",
        req.SelectedText,
        req.PageOrBlockIndex,
        req.StartOffset,
        req.EndOffset,
        req.CommentBody,
        req.FileId,
        req.FileType,
        req.StartLine,
        req.StartCol,
        req.EndLine,
        req.EndCol,
        req.BoundingRectsJson);

    var proofLabel = submission.Title ?? submission.OriginalFileName ?? "proof";
    var summary = annotation.AnnotationKind == "highlight"
        ? $"Highlighted excerpt on '{proofLabel}'{(string.IsNullOrWhiteSpace(annotation.CommentBody) ? "." : $": {annotation.CommentBody}")}"
        : $"Commented on '{proofLabel}': {annotation.CommentBody}";

    var auditEvent = TimelineEvent.Record(
        group.Id,
        task.Id,
        author.Id,
        author.FullName,
        TimelineEventType.ProofCommented,
        summary,
        JsonSerializer.Serialize(new { annotationId = annotation.Id, submissionId = annotation.SubmissionId }));

    await repo.AddAnnotationAsync(annotation, auditEvent, ct);
    return Results.Created($"/api/proofs/{submissionId}/annotations/{annotation.Id}", MapAnnotationDto(annotation, 0));
});

api.MapDelete("/proofs/{submissionId:guid}/annotations/{annotationId:guid}", async (
    Guid submissionId,
    Guid annotationId,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    await repo.DeleteAnnotationAsync(submissionId, annotationId, ct);
    return Results.NoContent();
});

// --- Comment Threads (Nested Replies, Inline-Viewable Attachments & Module Jump Links) ---

api.MapGet("/threads/{threadRootId:guid}/replies", async (
    Guid threadRootId,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    var replies = await repo.GetThreadRepliesAsync(threadRootId, ct);
    return Results.Ok(replies.Select(MapThreadReplyDto));
});

api.MapMethods("/threads/{threadRootId:guid}/replies", ["POST", "PUT"], async (
    HttpContext httpContext,
    Guid threadRootId,
    HttpRequest httpRequest,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    Guid taskId;
    Guid? submissionId = null;
    Guid? explicitAuthorId = null;
    Guid? linkedTaskId = null;
    Guid? linkedRequirementId = null;
    string threadKind = "annotation";
    string? messageBody = null;
    string? linkedModuleTitle = null;
    IFormFile? uploadedFile = null;

    if (httpRequest.HasFormContentType)
    {
        var form = await httpRequest.ReadFormAsync(ct);
        if (!Guid.TryParse(form["taskId"], out taskId))
        {
            throw new DomainValidationException("A valid taskId is required for a thread reply.");
        }

        if (Guid.TryParse(form["submissionId"], out var parsedSubId)) submissionId = parsedSubId;
        if (Guid.TryParse(form["authorMemberId"], out var parsedAuthorId)) explicitAuthorId = parsedAuthorId;
        if (Guid.TryParse(form["linkedTaskId"], out var parsedLinkedTaskId)) linkedTaskId = parsedLinkedTaskId;
        if (Guid.TryParse(form["linkedRequirementId"], out var parsedLinkedReqId)) linkedRequirementId = parsedLinkedReqId;
        if (!string.IsNullOrWhiteSpace(form["threadKind"])) threadKind = form["threadKind"].ToString();
        messageBody = form["messageBody"].ToString();
        linkedModuleTitle = form["linkedModuleTitle"].ToString();
        uploadedFile = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
    }
    else
    {
        var req = await httpRequest.ReadFromJsonAsync<CreateThreadReplyRequest>(ct)
            ?? throw new DomainValidationException("Reply payload is required.");
        taskId = req.TaskId;
        submissionId = req.SubmissionId;
        explicitAuthorId = req.AuthorMemberId;
        linkedTaskId = req.LinkedTaskId;
        linkedRequirementId = req.LinkedRequirementId;
        threadKind = string.IsNullOrWhiteSpace(req.ThreadKind) ? "annotation" : req.ThreadKind!;
        messageBody = req.MessageBody;
        linkedModuleTitle = req.LinkedModuleTitle;
    }

    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{task.GroupId}' was not found.");
    var actor = await ResolveSessionActorStrictAsync(httpContext, group, repo, explicitAuthorId, ct);

    if (linkedRequirementId.HasValue && string.IsNullOrWhiteSpace(linkedModuleTitle))
    {
        var matchedReq = task.Requirements.FirstOrDefault(r => r.Id == linkedRequirementId.Value);
        if (matchedReq is not null)
        {
            linkedTaskId ??= task.Id;
            linkedModuleTitle = matchedReq.Title;
        }
        else if (linkedTaskId.HasValue)
        {
            var otherTask = await repo.GetTaskAggregateAsync(linkedTaskId.Value, ct);
            linkedModuleTitle = otherTask?.Requirements.FirstOrDefault(r => r.Id == linkedRequirementId.Value)?.Title;
        }
    }

    string? storedPath = null;
    string? fileName = null;
    string? contentType = null;
    long? fileSize = null;
    string? codeLang = null;

    if (uploadedFile is not null)
    {
        var ext = ValidateUploadedFile(uploadedFile, null);
        if (ext == ".zip")
        {
            await using var verifyZip = uploadedFile.OpenReadStream();
            ZipArchiveInspector.ListEntries(verifyZip, includeDirectories: false);
        }

        if (IsCodeOrTextExtension(ext))
        {
            await using var textStream = uploadedFile.OpenReadStream();
            using var reader = new StreamReader(textStream);
            var textContent = await reader.ReadToEndAsync(ct);
            codeLang = CodeLanguageDetector.Detect(uploadedFile.FileName, textContent).Key;
        }

        await using var uploadStream = uploadedFile.OpenReadStream();
        var (savedPath, savedBytes) = await storage.SaveFileAsync(taskId, uploadedFile.FileName, uploadStream, ct);
        storedPath = savedPath;
        fileName = uploadedFile.FileName;
        contentType = ResolveContentType(uploadedFile.FileName, uploadedFile.ContentType);
        fileSize = savedBytes;
    }

    var reply = CommentThreadReply.Create(
        threadRootId,
        threadKind,
        taskId,
        submissionId,
        actor.Id,
        actor.FullName,
        messageBody,
        fileName,
        storedPath,
        contentType,
        fileSize,
        codeLang,
        linkedTaskId,
        linkedRequirementId,
        linkedModuleTitle);

    var summaryParts = new List<string>();
    if (!string.IsNullOrWhiteSpace(reply.MessageBody)) summaryParts.Add(reply.MessageBody);
    if (!string.IsNullOrWhiteSpace(reply.AttachmentFileName)) summaryParts.Add($"attached '{reply.AttachmentFileName}'");
    if (!string.IsNullOrWhiteSpace(reply.LinkedModuleTitle)) summaryParts.Add($"linked module '{reply.LinkedModuleTitle}'");

    var auditEvent = TimelineEvent.Record(
        group.Id,
        task.Id,
        actor.Id,
        actor.FullName,
        TimelineEventType.ProofCommented,
        $"Replied in thread: {string.Join(" · ", summaryParts)}");

    try
    {
        await repo.AddThreadReplyAsync(reply, auditEvent, ct);
    }
    catch
    {
        if (!string.IsNullOrWhiteSpace(storedPath))
        {
            await storage.DeleteFileAsync(storedPath, ct);
        }
        throw;
    }

    return Results.Created($"/api/threads/{threadRootId}/replies/{reply.Id}", MapThreadReplyDto(reply));
}).DisableAntiforgery();

api.MapGet("/threads/replies/{replyId:guid}/content", async (
    Guid replyId,
    HttpResponse response,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var reply = await repo.GetThreadReplyByIdAsync(replyId, ct)
        ?? throw new ResourceNotFoundException($"Thread reply '{replyId}' was not found.");

    if (string.IsNullOrWhiteSpace(reply.AttachmentStoredPath) || string.IsNullOrWhiteSpace(reply.AttachmentFileName))
    {
        throw new ResourceNotFoundException("This thread reply has no file attachment.");
    }

    var stream = await storage.OpenReadAsync(reply.AttachmentStoredPath, ct);
    var safeName = reply.AttachmentFileName.Replace("\"", "_");
    response.Headers.ContentDisposition = $"inline; filename=\"{safeName}\"";
    return Results.Stream(stream, ResolveContentType(reply.AttachmentFileName, reply.AttachmentContentType));
});

api.MapGet("/threads/replies/{replyId:guid}/inspect", async (
    Guid replyId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    ILoggerFactory loggerFactory,
    CancellationToken ct) =>
{
    var reply = await repo.GetThreadReplyByIdAsync(replyId, ct)
        ?? throw new ResourceNotFoundException($"Thread reply '{replyId}' was not found.");

    if (string.IsNullOrWhiteSpace(reply.AttachmentStoredPath) || string.IsNullOrWhiteSpace(reply.AttachmentFileName))
    {
        throw new ResourceNotFoundException("This thread reply has no file attachment.");
    }

    var inspection = await InspectStoredFileAsync(
        reply.AttachmentFileName,
        reply.AttachmentStoredPath,
        storage,
        loggerFactory,
        ct);

    return Results.Ok(new
    {
        reply.Id,
        reply.TaskId,
        Title = CodeLanguageDetector.DeriveTitleFromFileName(reply.AttachmentFileName),
        OriginalFileName = reply.AttachmentFileName,
        FileSizeBytes = reply.AttachmentSizeBytes,
        ContentType = ResolveContentType(reply.AttachmentFileName, reply.AttachmentContentType),
        SubmittedByName = reply.AuthorName,
        SubmittedAtUtc = reply.CreatedAtUtc,
        PreviewKind = inspection.PreviewKind,
        CodeLanguage = inspection.DetectedLanguage?.Key ?? reply.CodeLanguage,
        CodeLanguageDisplayName = inspection.DetectedLanguage?.DisplayName,
        ContentUrl = $"/api/threads/replies/{replyId}/content",
        ZipEntryUrlPrefix = $"/api/threads/replies/{replyId}",
        PdfPreview = inspection.PdfPreview,
        DocxPreview = inspection.DocxPreview,
        ZipEntries = inspection.ZipEntries,
        ContentText = inspection.ContentText
    });
});

api.MapGet("/threads/replies/{replyId:guid}/zip-entry", async (
    Guid replyId,
    string path,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var reply = await repo.GetThreadReplyByIdAsync(replyId, ct)
        ?? throw new ResourceNotFoundException($"Thread reply '{replyId}' was not found.");

    if (string.IsNullOrWhiteSpace(reply.AttachmentStoredPath) ||
        !string.Equals(Path.GetExtension(reply.AttachmentFileName), ".zip", StringComparison.OrdinalIgnoreCase))
    {
        throw new DomainValidationException("The specified reply attachment is not a ZIP archive.");
    }

    await using var zipStream = await storage.OpenReadAsync(reply.AttachmentStoredPath, ct);
    var preview = await ZipArchiveInspector.ReadEntryPreviewAsync(zipStream, path, ct);
    var encodedPath = Uri.EscapeDataString(preview.FullPath);

    return Results.Ok(new
    {
        preview.FullPath,
        preview.Name,
        preview.UncompressedBytes,
        preview.PreviewKind,
        preview.Language,
        preview.LanguageDisplayName,
        preview.ContentText,
        preview.DocxPreview,
        preview.PdfPreview,
        ContentUrl = preview.PreviewKind is "image" or "pdf"
            ? $"/api/threads/replies/{replyId}/zip-entry/content?path={encodedPath}"
            : null
    });
});

api.MapGet("/threads/replies/{replyId:guid}/zip-entry/content", async (
    Guid replyId,
    string path,
    HttpResponse response,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var reply = await repo.GetThreadReplyByIdAsync(replyId, ct)
        ?? throw new ResourceNotFoundException($"Thread reply '{replyId}' was not found.");

    if (string.IsNullOrWhiteSpace(reply.AttachmentStoredPath) ||
        !string.Equals(Path.GetExtension(reply.AttachmentFileName), ".zip", StringComparison.OrdinalIgnoreCase))
    {
        throw new DomainValidationException("The specified reply attachment is not a ZIP archive.");
    }

    await using var zipStream = await storage.OpenReadAsync(reply.AttachmentStoredPath, ct);
    var (entryStream, fileName, contentType) = await ZipArchiveInspector.ReadEntryBinaryAsync(zipStream, path, ct);
    response.Headers.ContentDisposition = $"inline; filename=\"{fileName.Replace("\"", "_")}\"";
    return Results.Stream(entryStream, contentType);
});

api.MapDelete("/threads/replies/{replyId:guid}", async (
    Guid replyId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct) =>
{
    var deletedPath = await repo.DeleteThreadReplyAsync(replyId, ct);
    if (!string.IsNullOrWhiteSpace(deletedPath))
    {
        await storage.DeleteFileAsync(deletedPath, ct);
    }
    return Results.NoContent();
});

// --- Timeline Events CRUD ---

api.MapGet("/tasks/{taskId:guid}/timeline", async (Guid taskId, IGatedTaskRepository repo, CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    return Results.Ok(task.TimelineEvents);
});

api.MapPost("/tasks/{taskId:guid}/timeline", async (
    HttpContext httpContext,
    Guid taskId,
    CreateTimelineNoteRequest req,
    IGatedTaskRepository repo,
    CancellationToken ct) =>
{
    var task = await repo.GetTaskAggregateAsync(taskId, ct)
        ?? throw new ResourceNotFoundException($"Task '{taskId}' was not found.");
    var group = await repo.GetGroupByIdAsync(task.GroupId, ct)!;
    var actor = group is not null ? await ResolveSessionActorAsync(httpContext, group, repo, req.ActorMemberId, ct) : null;

    var timelineEvent = TimelineEvent.Record(
        task.GroupId,
        task.Id,
        actor?.Id,
        actor?.FullName ?? "Team Member",
        TimelineEventType.TaskUpdated,
        req.Summary);

    await repo.AddTimelineEventAsync(timelineEvent, ct);
    return Results.Created($"/api/tasks/{taskId}/timeline", timelineEvent);
});

// Prevent unmatched /api/* paths from falling back to index.html.
api.MapFallback(() => Results.NotFound(new ApiErrorResponse("NOT_FOUND", "API endpoint not found.")));

app.MapFallbackToFile("index.html");
app.Run();

// --- Local Helpers & DTOs ---

static async Task<GroupMember?> ResolveSessionActorAsync(
    HttpContext httpContext,
    ProjectGroup group,
    IGatedTaskRepository repo,
    Guid? explicitMemberId,
    CancellationToken ct)
{
    if (httpContext.Items["CurrentUser"] is UserAccount currentUser)
    {
        var existing = group.Members.FirstOrDefault(m =>
            string.Equals(m.Email, currentUser.Email, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var enrolled = GroupMember.Create(group.Id, currentUser.FullName, currentUser.Email, currentUser.DefaultRole);
        await repo.AddMemberAsync(enrolled, ct);
        group.AttachMember(enrolled);
        return enrolled;
    }

    return ResolveActor(group, explicitMemberId);
}

static async Task<GroupMember> ResolveSessionActorStrictAsync(
    HttpContext httpContext,
    ProjectGroup group,
    IGatedTaskRepository repo,
    Guid? explicitMemberId,
    CancellationToken ct)
{
    if (httpContext.Items["CurrentUser"] is UserAccount currentUser)
    {
        var existing = group.Members.FirstOrDefault(m =>
            string.Equals(m.Email, currentUser.Email, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        var enrolled = GroupMember.Create(group.Id, currentUser.FullName, currentUser.Email, currentUser.DefaultRole);
        await repo.AddMemberAsync(enrolled, ct);
        group.AttachMember(enrolled);
        return enrolled;
    }

    if (!explicitMemberId.HasValue || explicitMemberId.Value == Guid.Empty)
    {
        throw new DomainValidationException("Please sign in or provide a valid member ID.");
    }

    return ResolveMemberStrict(group, explicitMemberId.Value);
}

static void SetSessionCookie(HttpResponse response, AuthSession session)
{
    response.Cookies.Append(SessionCookieName, session.Token, new CookieOptions
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Lax,
        IsEssential = true,
        Path = "/",
        Expires = session.ExpiresAtUtc
    });
}

static object MapUserDto(UserAccount u) => new
{
    u.Id,
    u.FullName,
    u.Email,
    u.DefaultRole,
    u.AvatarInitials,
    u.CreatedAtUtc
};

static GroupMember? ResolveActor(ProjectGroup group, Guid? actorMemberId)
{
    if (!actorMemberId.HasValue || actorMemberId.Value == Guid.Empty)
    {
        return group.Members.FirstOrDefault();
    }

    return group.Members.FirstOrDefault(m => m.Id == actorMemberId.Value);
}

static GroupMember ResolveMemberStrict(ProjectGroup group, Guid memberId)
{
    return group.Members.FirstOrDefault(m => m.Id == memberId)
        ?? throw new DomainValidationException($"Member '{memberId}' does not belong to group '{group.Name}'.");
}

static TaskRequirement BuildRequirementFromRequest(Guid taskId, CreateRequirementRequest req, int orderIndex)
    => TaskRequirement.Create(
        req.Kind,
        taskId,
        req.Title,
        req.Description ?? string.Empty,
        req.IsMandatory ?? true,
        orderIndex,
        req.AllowedExtensionsCsv,
        req.MaxFileSizeBytes,
        req.RequiredHostPrefix,
        req.MinimumCharacterCount,
        req.RequiredApprovals,
        req.RequiredReviewerRole,
        req.RequireReviewerVerification ?? false);

static object MapGroupDto(ProjectGroup g, int taskCount = 0)
{
    var hasFileImage = !string.IsNullOrWhiteSpace(g.BackgroundPhoto) &&
        g.BackgroundPhoto.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
    var versionParam = hasFileImage ? $"?v={Uri.EscapeDataString(g.BackgroundPhoto!)}" : string.Empty;

    return new
    {
        g.Id,
        g.Name,
        g.CourseCode,
        g.Description,
        g.RepositorySlug,
        g.BackgroundPhoto,
        BackgroundPreset = !string.IsNullOrWhiteSpace(g.BackgroundPhoto) && g.BackgroundPhoto.StartsWith("preset:", StringComparison.OrdinalIgnoreCase)
            ? g.BackgroundPhoto[7..]
            : null,
        ThumbnailUrl = hasFileImage ? $"/api/groups/{g.Id}/thumbnail{versionParam}" : null,
        BackgroundUrl = hasFileImage ? $"/api/groups/{g.Id}/background{versionParam}" : null,
        TaskCount = taskCount,
        g.CreatedAtUtc,
        Members = g.Members.Select(MapMemberDto)
    };
}

static async Task<IResult> UploadGroupImageAsync(
    Guid groupId,
    HttpRequest httpRequest,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct)
{
    if (!httpRequest.HasFormContentType)
    {
        throw new DomainValidationException("Thumbnail upload requires multipart/form-data.");
    }

    var form = await httpRequest.ReadFormAsync(ct);
    var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault()
        ?? throw new DomainValidationException("Please choose an image file (.png, .jpg, .jpeg, .webp).");

    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
    if (!TaskAttachment.IsCoverImageExtension(ext))
    {
        throw new DomainValidationException("Space thumbnail must be a .png, .jpg, .jpeg, .webp, or .gif image.");
    }

    if (file.Length <= 0 || file.Length > FileUploadRequirement.DefaultMaxFileSizeBytes)
    {
        throw new DomainValidationException("Space thumbnail size must be between 1 byte and 10 MB.");
    }

    var existing = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");
    var previousPhoto = existing.BackgroundPhoto;

    await using var stream = file.OpenReadStream();
    var (storedPath, _) = await storage.SaveFileAsync(groupId, file.FileName, stream, ct);

    ProjectGroup updated;
    try
    {
        updated = await repo.UpdateGroupBackgroundAsync(groupId, $"file:{storedPath}", ct);
    }
    catch
    {
        await storage.DeleteFileAsync(storedPath, ct);
        throw;
    }

    if (!string.IsNullOrWhiteSpace(previousPhoto) && previousPhoto.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
    {
        await storage.DeleteFileAsync(previousPhoto[5..], ct);
    }

    var taskCounts = await repo.GetGroupTaskCountsAsync(ct);
    return Results.Ok(MapGroupDto(updated, taskCounts.GetValueOrDefault(updated.Id)));
}

static async Task<IResult> StreamGroupImageAsync(
    Guid groupId,
    HttpResponse response,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct)
{
    var group = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");

    if (string.IsNullOrWhiteSpace(group.BackgroundPhoto) ||
        !group.BackgroundPhoto.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
    {
        return Results.NotFound();
    }

    var storedPath = group.BackgroundPhoto[5..];
    var stream = await storage.OpenReadAsync(storedPath, ct);
    var contentType = ResolveContentType(storedPath, "image/png");
    response.Headers.CacheControl = "no-store";
    return Results.Stream(stream, contentType);
}

static async Task<IResult> ClearGroupImageAsync(
    Guid groupId,
    IGatedTaskRepository repo,
    IProofStorage storage,
    CancellationToken ct)
{
    var existing = await repo.GetGroupByIdAsync(groupId, ct)
        ?? throw new ResourceNotFoundException($"Project group '{groupId}' was not found.");
    var previousPhoto = existing.BackgroundPhoto;

    var updated = await repo.UpdateGroupBackgroundAsync(groupId, null, ct);
    if (!string.IsNullOrWhiteSpace(previousPhoto) && previousPhoto.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
    {
        await storage.DeleteFileAsync(previousPhoto[5..], ct);
    }

    var taskCounts = await repo.GetGroupTaskCountsAsync(ct);
    return Results.Ok(MapGroupDto(updated, taskCounts.GetValueOrDefault(updated.Id)));
}

static object MapMemberDto(GroupMember m) => new
{
    m.Id,
    m.GroupId,
    m.FullName,
    m.Email,
    m.Role,
    m.AvatarInitials,
    m.JoinedAtUtc
};

static object MapTaskSummaryDto(GroupTask t, TaskCompletionEvaluation eval) => new
{
    t.Id,
    t.GroupId,
    t.TaskNumber,
    t.Title,
    t.Description,
    t.Status,
    t.Priority,
    t.AssignedMemberId,
    t.DueDateUtc,
    t.CreatedAtUtc,
    t.UpdatedAtUtc,
    t.CompletedAtUtc,
    CoverUrl = t.CoverPhoto is not null ? $"/api/tasks/{t.Id}/attachments/{t.CoverPhoto.Id}/content" : null,
    ReferenceCount = t.ReferenceFiles.Count,
    GateEvaluation = new
    {
        eval.CanComplete,
        eval.TotalRequirements,
        eval.MandatoryRequirements,
        eval.SatisfiedMandatoryCount,
        eval.SatisfiedTotalCount,
        eval.ProgressPercentage,
        BlockerCount = eval.Blockers.Count
    }
};

static object MapTaskDetailDto(
    GroupTask t,
    ProjectGroup group,
    TaskCompletionEvaluation eval,
    IReadOnlyDictionary<Guid, int>? threadReplyCounts = null)
{
    var membersById = group.Members.ToDictionary(m => m.Id);
    var evalByReqId = eval.Evaluations.ToDictionary(e => e.RequirementId);
    var replyCounts = threadReplyCounts ?? new Dictionary<Guid, int>();

    return new
    {
        t.Id,
        t.GroupId,
        t.TaskNumber,
        t.Title,
        t.Description,
        t.Status,
        t.Priority,
        t.AssignedMemberId,
        AssignedMemberName = t.AssignedMemberId.HasValue && membersById.TryGetValue(t.AssignedMemberId.Value, out var assignee)
            ? assignee.FullName
            : null,
        t.DueDateUtc,
        t.CreatedAtUtc,
        t.UpdatedAtUtc,
        t.CompletedAtUtc,
        CoverPhoto = t.CoverPhoto is not null
            ? new
            {
                t.CoverPhoto.Id,
                t.CoverPhoto.FileName,
                t.CoverPhoto.FileSizeBytes,
                t.CoverPhoto.ContentType,
                ContentUrl = $"/api/tasks/{t.Id}/attachments/{t.CoverPhoto.Id}/content",
                t.CoverPhoto.UploadedAtUtc
            }
            : null,
        ReferenceFiles = t.ReferenceFiles.Select(a => new
        {
            a.Id,
            a.FileName,
            a.FileSizeBytes,
            a.ContentType,
            LanguageDisplayName = CodeLanguageDetector.IsCodeOrTextExtension(Path.GetExtension(a.FileName))
                ? CodeLanguageDetector.Detect(a.FileName, null).DisplayName
                : null,
            ContentUrl = $"/api/tasks/{t.Id}/attachments/{a.Id}/content",
            InspectUrl = $"/api/tasks/{t.Id}/attachments/{a.Id}/inspect",
            a.UploadedByName,
            a.UploadedAtUtc
        }),
        GateEvaluation = eval,
        Requirements = t.Requirements.Select(r =>
        {
            evalByReqId.TryGetValue(r.Id, out var reqEval);
            return new
            {
                r.Id,
                r.TaskId,
                r.Kind,
                r.Title,
                r.Description,
                r.IsMandatory,
                r.OrderIndex,
                r.RuleDescription,
                r.CreatedAtUtc,
                IsSatisfied = reqEval?.IsSatisfied ?? false,
                EvaluationSummary = reqEval?.Summary ?? string.Empty,
                BlockerReason = reqEval?.BlockerReason,
                AllowedExtensionsCsv = r is FileUploadRequirement f ? f.AllowedExtensionsCsv : null,
                MaxFileSizeBytes = r is FileUploadRequirement f2 ? (long?)f2.MaxFileSizeBytes : null,
                RequiredHostPrefix = r is LinkProofRequirement l ? l.RequiredHostPrefix : null,
                MinimumCharacterCount = r is TextNoteRequirement tn ? (int?)tn.MinimumCharacterCount : null,
                RequiredApprovals = r is ReviewerSignOffRequirement a ? (int?)a.RequiredApprovals : null,
                RequiredReviewerRole = r is ReviewerSignOffRequirement a2 ? a2.RequiredReviewerRole : null,
                RequireReviewerVerification = r switch
                {
                    FileUploadRequirement fr => fr.RequireReviewerVerification,
                    LinkProofRequirement lr => lr.RequireReviewerVerification,
                    TextNoteRequirement tr => tr.RequireReviewerVerification,
                    ReviewerSignOffRequirement => true,
                    _ => false
                }
            };
        }),
        ProofSubmissions = t.ProofSubmissions.Select(s => new
        {
            s.Id,
            s.TaskId,
            s.RequirementId,
            s.SubmittedByMemberId,
            SubmittedByName = membersById.TryGetValue(s.SubmittedByMemberId, out var subMember) ? subMember.FullName : "Unknown Member",
            SubmittedByInitials = membersById.TryGetValue(s.SubmittedByMemberId, out var subMember2) ? subMember2.AvatarInitials : "??",
            s.Kind,
            s.ArtifactType,
            s.Title,
            s.CodeLanguage,
            CodeLanguageDisplayName = !string.IsNullOrWhiteSpace(s.CodeLanguage)
                ? CodeLanguageDetector.GetDisplayName(s.CodeLanguage)
                : (s.ArtifactType == ProofArtifactType.File && CodeLanguageDetector.IsCodeOrTextExtension(Path.GetExtension(s.OriginalFileName ?? string.Empty))
                    ? CodeLanguageDetector.Detect(s.OriginalFileName, null).DisplayName
                    : null),
            s.TextContent,
            HasPreviousRevision = !string.IsNullOrEmpty(s.PreviousTextContent),
            s.ExternalUrl,
            PlatformLabel = s.ArtifactType == ProofArtifactType.Link ? DetectLinkPlatformLabel(s.ExternalUrl) : null,
            s.OriginalFileName,
            s.ContentType,
            s.FileSizeBytes,
            s.VerificationStatus,
            s.VerifiedByMemberId,
            VerifiedByName = s.VerifiedByMemberId.HasValue && membersById.TryGetValue(s.VerifiedByMemberId.Value, out var verMember)
                ? verMember.FullName
                : null,
            s.VerificationNotes,
            s.SubmittedAtUtc,
            s.UpdatedAtUtc,
            s.VerifiedAtUtc,
            ContentUrl = s.ArtifactType == ProofArtifactType.File ? $"/api/proofs/{s.Id}/content?inline=true" : null,
            DownloadUrl = s.ArtifactType == ProofArtifactType.File ? $"/api/submissions/{s.Id}/download" : null
        }),
        TimelineEvents = t.TimelineEvents.Select(ev => new
        {
            ev.Id,
            ev.GroupId,
            ev.TaskId,
            ev.ActorMemberId,
            ev.ActorName,
            ev.EventType,
            ev.Summary,
            ev.MetadataJson,
            ev.CreatedAtUtc,
            ReplyCount = replyCounts.GetValueOrDefault(ev.Id)
        })
    };
}

static object MapAnnotationDto(ProofAnnotation a, int replyCount = 0) => new
{
    a.Id,
    a.SubmissionId,
    a.TaskId,
    a.AuthorMemberId,
    a.AuthorName,
    a.AnnotationKind,
    a.HighlightColor,
    a.SelectedText,
    a.FileId,
    a.FileType,
    a.CommentThreadId,
    a.PageOrBlockIndex,
    a.StartOffset,
    a.EndOffset,
    a.StartLine,
    a.StartCol,
    a.EndLine,
    a.EndCol,
    a.BoundingRectsJson,
    a.CommentBody,
    a.CreatedAtUtc,
    ReplyCount = replyCount
};

static object MapThreadReplyDto(CommentThreadReply r)
{
    var ext = Path.GetExtension(r.AttachmentFileName ?? string.Empty).ToLowerInvariant();
    string? previewKind = null;
    if (!string.IsNullOrWhiteSpace(r.AttachmentFileName))
    {
        previewKind = ext switch
        {
            ".pdf" => "pdf",
            ".docx" => "docx",
            ".rtf" or ".xlsx" or ".pptx" => "text",
            ".zip" => "zip",
            ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" => "image",
            _ when CodeLanguageDetector.IsCodeOrTextExtension(ext) => "code",
            _ => "binary"
        };
    }

    return new
    {
        r.Id,
        r.ThreadRootId,
        r.ThreadKind,
        r.TaskId,
        r.SubmissionId,
        r.AuthorMemberId,
        r.AuthorName,
        r.MessageBody,
        r.AttachmentFileName,
        r.AttachmentContentType,
        r.AttachmentSizeBytes,
        r.CodeLanguage,
        LanguageDisplayName = !string.IsNullOrWhiteSpace(r.CodeLanguage)
            ? CodeLanguageDetector.GetDisplayName(r.CodeLanguage)
            : (!string.IsNullOrWhiteSpace(r.AttachmentFileName) && CodeLanguageDetector.IsCodeOrTextExtension(ext)
                ? CodeLanguageDetector.Detect(r.AttachmentFileName, null).DisplayName
                : null),
        PreviewKind = previewKind,
        AttachmentUrl = !string.IsNullOrWhiteSpace(r.AttachmentStoredPath) ? $"/api/threads/replies/{r.Id}/content" : null,
        AttachmentInspectUrl = !string.IsNullOrWhiteSpace(r.AttachmentStoredPath) ? $"/api/threads/replies/{r.Id}/inspect" : null,
        r.LinkedTaskId,
        r.LinkedRequirementId,
        r.LinkedModuleTitle,
        r.CreatedAtUtc
    };
}

static bool IsCodeOrTextExtension(string ext) => CodeLanguageDetector.IsCodeOrTextExtension(ext);

static string ValidateUploadedFile(IFormFile file, TaskRequirement? requirement)
{
    var ext = Path.GetExtension(file.FileName).ToLowerInvariant();
    if (string.IsNullOrWhiteSpace(ext) || !CodeLanguageDetector.IsSupportedUploadExtension(ext))
    {
        throw new DomainValidationException(
            $"Unsupported file type '{(string.IsNullOrWhiteSpace(ext) ? "(none)" : ext)}'. " +
            $"Allowed: {CodeLanguageDetector.DefaultSupportedUploadExtensionsCsv}.");
    }

    if (requirement is FileUploadRequirement fileReq)
    {
        if (fileReq.AllowedExtensions.Count > 0 && !fileReq.AllowedExtensions.Contains(ext, StringComparer.OrdinalIgnoreCase))
        {
            throw new DomainValidationException(
                $"File extension '{ext}' is not allowed for '{fileReq.Title}'. Allowed: {string.Join(", ", fileReq.AllowedExtensions)}.");
        }

        if (file.Length <= 0 || file.Length > fileReq.MaxFileSizeBytes)
        {
            var limitMb = Math.Max(1, fileReq.MaxFileSizeBytes / (1024 * 1024));
            throw new DomainValidationException($"File size must be between 1 byte and {limitMb} MB.");
        }
    }
    else if (file.Length <= 0 || file.Length > LocalProofStorage.HardMaxUploadBytes)
    {
        var limitMb = Math.Max(1, LocalProofStorage.HardMaxUploadBytes / (1024 * 1024));
        throw new DomainValidationException($"File size must be between 1 byte and {limitMb} MB.");
    }

    return ext;
}

static string DeriveTitleFromUrl(string? url)
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "External Link";
    var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
    if (segments.Length >= 2)
    {
        return $"{uri.Host}/{segments[0]}/{segments[1]}";
    }
    return uri.Host;
}

static string ResolveContentType(string fileName, string? fallback)
{
    var ext = Path.GetExtension(fileName).ToLowerInvariant();
    return ext switch
    {
        ".pdf" => "application/pdf",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".rtf" => "application/rtf",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".zip" => "application/zip",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".gif" => "image/gif",
        _ when CodeLanguageDetector.IsCodeOrTextExtension(ext) => "text/plain; charset=utf-8",
        _ => string.IsNullOrWhiteSpace(fallback) ? "application/octet-stream" : fallback
    };
}

static async Task<string?> TryReadLatestCodeTextAsync(GroupTask task, Guid requirementId, IProofStorage storage, CancellationToken ct)
{
    var previous = task.ProofSubmissions
        .Where(s => s.RequirementId == requirementId)
        .OrderByDescending(s => s.SubmittedAtUtc)
        .FirstOrDefault(s => s.ArtifactType == ProofArtifactType.CodeSnippet ||
            (s.ArtifactType == ProofArtifactType.File && IsCodeOrTextExtension(Path.GetExtension(s.OriginalFileName ?? string.Empty))));

    if (previous is null) return null;
    if (previous.ArtifactType == ProofArtifactType.CodeSnippet) return previous.TextContent;
    if (!string.IsNullOrWhiteSpace(previous.StoredFilePath) && storage.FileExists(previous.StoredFilePath))
    {
        await using var stream = await storage.OpenReadAsync(previous.StoredFilePath, ct);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    }

    return null;
}

static async Task<string?> TryFindPreviousRevisionTextAsync(GroupTask task, ProofSubmission current, IProofStorage storage, CancellationToken ct)
{
    var older = task.ProofSubmissions
        .Where(s => s.RequirementId == current.RequirementId && s.Id != current.Id && s.SubmittedAtUtc < current.SubmittedAtUtc)
        .OrderByDescending(s => s.SubmittedAtUtc)
        .FirstOrDefault(s => s.ArtifactType == ProofArtifactType.CodeSnippet ||
            (s.ArtifactType == ProofArtifactType.File && IsCodeOrTextExtension(Path.GetExtension(s.OriginalFileName ?? string.Empty))));

    if (older is null) return null;
    if (older.ArtifactType == ProofArtifactType.CodeSnippet) return older.TextContent;
    if (!string.IsNullOrWhiteSpace(older.StoredFilePath) && storage.FileExists(older.StoredFilePath))
    {
        await using var stream = await storage.OpenReadAsync(older.StoredFilePath, ct);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync(ct);
    }

    return null;
}

static string DetectLinkPlatformLabel(string? url)
{
    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return "External Link";
    var host = uri.Host.ToLowerInvariant();
    var path = uri.AbsolutePath.ToLowerInvariant();

    if (host.Contains("github.com")) return "GitHub Repository / PR";
    if (host.Contains("docs.google.com"))
    {
        if (path.Contains("/spreadsheets/")) return "Google Sheets";
        if (path.Contains("/presentation/")) return "Google Slides";
        return "Google Docs";
    }
    if (host.Contains("drive.google.com")) return "Google Drive";
    return "External Link";
}

static object AnalyzeLinkPlatform(string? url)
{
    var platform = DetectLinkPlatformLabel(url);
    string? embedUrl = null;
    string? ownerRepo = null;
    string? linkType = null;

    if (Uri.TryCreate(url, UriKind.Absolute, out var uri))
    {
        var host = uri.Host.ToLowerInvariant();
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);

        if (host.Contains("github.com") && segments.Length >= 2)
        {
            ownerRepo = $"{segments[0]}/{segments[1]}";
            linkType = segments.Length >= 3 ? segments[2] switch
            {
                "pull" => "Pull Request",
                "commit" => "Commit",
                "issues" => "Issue",
                "blob" or "tree" => "Source Tree",
                _ => "Repository"
            } : "Repository";
        }
        else if (host.Contains("docs.google.com"))
        {
            // Convert standard Google Docs/Sheets/Slides /edit or /view links into read-only /preview embed URLs.
            var raw = uri.GetLeftPart(UriPartial.Path);
            if (raw.Contains("/edit", StringComparison.OrdinalIgnoreCase))
            {
                embedUrl = System.Text.RegularExpressions.Regex.Replace(raw, "/edit.*$", "/preview", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            }
            else if (raw.EndsWith("/preview", StringComparison.OrdinalIgnoreCase))
            {
                embedUrl = raw;
            }
        }
    }

    return new
    {
        Platform = platform,
        EmbedUrl = embedUrl,
        OwnerRepo = ownerRepo,
        LinkType = linkType
    };
}

// --- Request & Error Contracts ---

internal sealed record ApiErrorResponse(string Code, string Error);
internal sealed record GateBlockedErrorResponse(string Code, string Error, IReadOnlyList<RequirementEvaluationResult> Blockers);

internal sealed record CreateGroupRequest(string Name, string CourseCode, string? Description, string? RepositorySlug, string? InitialLeadName, string? InitialLeadEmail);
internal sealed record UpdateGroupRequest(string Name, string CourseCode, string? Description, string? RepositorySlug);
internal sealed record AddMemberRequest(string FullName, string Email, string? Role);

internal sealed record CreateTaskRequest(
    string Title,
    string? Description,
    string? Priority,
    Guid? AssignedMemberId,
    DateTime? DueDateUtc,
    Guid? ActorMemberId,
    IReadOnlyList<CreateRequirementRequest>? InitialRequirements);

internal sealed record UpdateTaskRequest(
    string Title,
    string? Description,
    string? Priority,
    Guid? AssignedMemberId,
    DateTime? DueDateUtc,
    Guid? ActorMemberId);

internal sealed record ChangeTaskStatusRequest(TaskLifecycleStatus TargetStatus, Guid? ActorMemberId);

internal sealed record CreateRequirementRequest(
    RequirementKind Kind,
    string Title,
    string? Description,
    bool? IsMandatory,
    int? OrderIndex,
    string? AllowedExtensionsCsv,
    long? MaxFileSizeBytes,
    string? RequiredHostPrefix,
    int? MinimumCharacterCount,
    int? RequiredApprovals,
    string? RequiredReviewerRole,
    bool? RequireReviewerVerification,
    Guid? ActorMemberId);

internal sealed record SubmitLinkProofRequest(Guid RequirementId, Guid? SubmittedByMemberId, string ExternalUrl, string? Notes, string? Title = null, bool PromoteToReview = false);
internal sealed record SubmitTextProofRequest(Guid RequirementId, Guid? SubmittedByMemberId, string TextContent, bool PromoteToReview = false);
internal sealed record SubmitCodeProofRequest(Guid RequirementId, Guid? SubmittedByMemberId, string Title, string CodeLanguage, string CodeContent, bool PromoteToReview = false);
internal sealed record EditSubmissionRequest(Guid? ActorMemberId, string? Title, string? TextContent, string? ExternalUrl, string? CodeLanguage);
internal sealed record SubmitApprovalProofRequest(Guid RequirementId, Guid? MemberId, string? Notes, bool SignOffDirectly = false);
internal sealed record ReviewSubmissionRequest(Guid? ReviewerMemberId, string? Notes);
internal sealed record CreateAnnotationRequest(
    Guid? AuthorMemberId,
    string? AnnotationKind,
    string? HighlightColor,
    string? SelectedText,
    int? PageOrBlockIndex,
    int? StartOffset,
    int? EndOffset,
    string? CommentBody,
    string? FileId = null,
    string? FileType = null,
    int? StartLine = null,
    int? StartCol = null,
    int? EndLine = null,
    int? EndCol = null,
    string? BoundingRectsJson = null);
internal sealed record CreateTimelineNoteRequest(string Summary, Guid? ActorMemberId);
internal sealed record CreateThreadReplyRequest(
    Guid TaskId,
    Guid? SubmissionId,
    string? ThreadKind,
    string? MessageBody,
    Guid? LinkedTaskId,
    Guid? LinkedRequirementId,
    string? LinkedModuleTitle,
    Guid? AuthorMemberId);
internal sealed record UpdateGroupBackgroundRequest(string? PresetKey);
internal sealed record RegisterRequest(string FullName, string Email, string Password, string? Role = null);
internal sealed record ChangePasswordRequest(string? CurrentPassword, string? NewPassword);
internal sealed record UpdateProfileRequest(string FullName);
internal sealed record LoginRequest(string Email, string Password);

internal sealed record StoredFileInspection(
    string PreviewKind,
    PdfDocumentPreview? PdfPreview,
    DocxDocumentPreview? DocxPreview,
    IReadOnlyList<ZipArchiveEntryInfo>? ZipEntries,
    string? ContentText,
    DetectedCodeLanguage? DetectedLanguage);

/// <summary>Partial Program entry point exposed for integration testing.</summary>
public partial class Program
{
    internal static async Task<StoredFileInspection> InspectStoredFileAsync(
        string fileName,
        string storedFilePath,
        IProofStorage storage,
        ILoggerFactory loggerFactory,
        CancellationToken ct)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        if (ext == ".pdf")
        {
            PdfDocumentPreview? pdfPreview = null;
            try
            {
                await using var pdfStream = await storage.OpenReadAsync(storedFilePath, ct);
                pdfPreview = PdfPreviewExtractor.Extract(pdfStream, fileName);
            }
            catch (Exception ex)
            {
                loggerFactory.CreateLogger("GatedTask.PdfPreview").LogWarning(ex, "Could not extract text layer from PDF {FileName}.", fileName);
            }
            return new StoredFileInspection("pdf", pdfPreview, null, null, null, null);
        }

        if (ext == ".docx")
        {
            await using var docxStream = await storage.OpenReadAsync(storedFilePath, ct);
            var docxPreview = DocxPreviewExtractor.Extract(docxStream, fileName);
            return new StoredFileInspection("docx", null, docxPreview, null, null, null);
        }

        if (ext is ".rtf" or ".xlsx" or ".pptx")
        {
            await using var documentStream = await storage.OpenReadAsync(storedFilePath, ct);
            var contentText = DocumentTextPreviewExtractor.Extract(documentStream, fileName);
            return new StoredFileInspection("text", null, null, null, contentText, null);
        }

        if (ext == ".zip")
        {
            await using var zipStream = await storage.OpenReadAsync(storedFilePath, ct);
            var zipEntries = ZipArchiveInspector.ListEntries(zipStream, includeDirectories: true);
            return new StoredFileInspection("zip", null, null, zipEntries, null, null);
        }

        if (ext is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif")
        {
            return new StoredFileInspection("image", null, null, null, null, null);
        }

        if (CodeLanguageDetector.IsCodeOrTextExtension(ext))
        {
            await using var textStream = await storage.OpenReadAsync(storedFilePath, ct);
            using var reader = new StreamReader(textStream);
            var contentText = await reader.ReadToEndAsync(ct);
            var lang = CodeLanguageDetector.Detect(fileName, contentText);
            return new StoredFileInspection("code", null, null, null, contentText, lang);
        }

        return new StoredFileInspection("binary", null, null, null, null, null);
    }
}
