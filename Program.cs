using System.Collections.Concurrent;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddSingleton<NoteStore>();

var app = builder.Build();

app.MapGet("/", () =>
{
    return Results.Ok(new
    {
        message = "IsLabApp is running",
        endpoints = new[]
        {
            "GET /health",
            "GET /version",
            "GET /api/notes",
            "GET /api/notes/{id}",
            "POST /api/notes",
            "DELETE /api/notes/{id}",
            "GET /db/ping"
        }
    });
});

app.MapGet("/health", () =>
{
    return Results.Ok(new
    {
        status = "ok",
        time = DateTimeOffset.UtcNow
    });
});

app.MapGet("/version", (IConfiguration configuration) =>
{
    var appName = configuration["App:Name"] ?? "IsLabApp";
    var appVersion = configuration["App:Version"] ?? "unknown";

    return Results.Ok(new
    {
        name = appName,
        version = appVersion
    });
});

app.MapPost("/api/notes", (CreateNoteRequest request, NoteStore store) =>
{
    var title = request.Title?.Trim();
    var text = request.Text?.Trim();

    if (string.IsNullOrWhiteSpace(title))
    {
        return Results.BadRequest(new
        {
            error = "Title is required"
        });
    }

    if (title.Length > 100)
    {
        return Results.BadRequest(new
        {
            error = "Title must be 100 characters or less"
        });
    }

    if (string.IsNullOrWhiteSpace(text))
    {
        return Results.BadRequest(new
        {
            error = "Text is required"
        });
    }

    var note = store.Create(title, text);

    return Results.Created($"/api/notes/{note.Id}", note);
});

app.MapGet("/api/notes", (NoteStore store) =>
{
    return Results.Ok(store.GetAll());
});

app.MapGet("/api/notes/{id:int}", (int id, NoteStore store) =>
{
    var note = store.GetById(id);

    if (note is null)
    {
        return Results.NotFound(new
        {
            error = $"Note with id {id} was not found"
        });
    }

    return Results.Ok(note);
});

app.MapDelete("/api/notes/{id:int}", (int id, NoteStore store) =>
{
    var deleted = store.Delete(id);

    if (!deleted)
    {
        return Results.NotFound(new
        {
            error = $"Note with id {id} was not found"
        });
    }

    return Results.NoContent();
});

app.MapGet("/db/ping", async (IConfiguration configuration) =>
{
    var connectionString = configuration.GetConnectionString("Postgresql");

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        return Results.Problem(
            title: "Database connection string is missing",
            detail: "ConnectionStrings:Postgresql is not configured"
        );
    }

    try
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();

        await using var command = new NpgsqlCommand("SELECT 1", connection);
        var result = await command.ExecuteScalarAsync();

        return Results.Ok(new
        {
            status = "ok",
            database = "postgresql",
            result
        });
    }
    catch (Exception ex)
    {
        return Results.Ok(new
        {
            status = "error",
            database = "postgresql",
            message = ex.Message
        });
    }
});

app.Run();

public sealed record CreateNoteRequest(
    string? Title,
    string? Text
);

public sealed record Note(
    int Id,
    string Title,
    string Text,
    DateTimeOffset CreatedAt
);

public sealed class NoteStore
{
    private readonly ConcurrentDictionary<int, Note> _notes = new();
    private int _nextId = 0;

    public Note Create(string title, string text)
    {
        var id = Interlocked.Increment(ref _nextId);

        var note = new Note(
            Id: id,
            Title: title,
            Text: text,
            CreatedAt: DateTimeOffset.UtcNow
        );

        _notes[id] = note;

        return note;
    }

    public IReadOnlyCollection<Note> GetAll()
    {
        return _notes
            .Values
            .OrderBy(note => note.Id)
            .ToList();
    }

    public Note? GetById(int id)
    {
        _notes.TryGetValue(id, out var note);
        return note;
    }

    public bool Delete(int id)
    {
        return _notes.TryRemove(id, out _);
    }
}