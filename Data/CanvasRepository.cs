using System.Text.Json;

namespace MyWorkTodos;

internal sealed class CanvasRepository
{
    public CanvasRepository()
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS canvases (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                description TEXT NOT NULL DEFAULT '',
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS canvas_views (
                canvas_id TEXT PRIMARY KEY REFERENCES canvases(id) ON DELETE CASCADE,
                x REAL NOT NULL, y REAL NOT NULL, zoom REAL NOT NULL
            );
            CREATE TABLE IF NOT EXISTS canvas_elements (
                canvas_id TEXT NOT NULL REFERENCES canvases(id) ON DELETE CASCADE,
                id TEXT NOT NULL, payload TEXT NOT NULL,
                PRIMARY KEY (canvas_id, id)
            );
            """;
        command.ExecuteNonQuery();
    }

    public List<CanvasDocument> GetAll()
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, title, description, updated_at FROM canvases
            ORDER BY updated_at DESC, id DESC
            """;
        using var reader = command.ExecuteReader();
        var documents = new List<CanvasDocument>();
        while (reader.Read())
            documents.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3))));
        return documents;
    }

    public void Save(string? id, string title, string description)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = id is null
            ? "INSERT INTO canvases (id,title,description,created_at,updated_at) VALUES ($id,$title,$description,$now,$now)"
            : "UPDATE canvases SET title=$title, description=$description, updated_at=$now WHERE id=$id";
        command.Parameters.AddWithValue("$id", id ?? Ulid.NewUlid().ToString());
        command.Parameters.AddWithValue("$title", title.Trim());
        command.Parameters.AddWithValue("$description", description.Trim());
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("画布已不存在。");
    }

    public (CanvasView View, List<CanvasElement> Items) LoadContent(string id)
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.Parameters.AddWithValue("$id", id);
        command.CommandText = "SELECT x,y,zoom FROM canvas_views WHERE canvas_id=$id";
        var view = new CanvasView();
        using (var reader = command.ExecuteReader())
            if (reader.Read())
                view = new(reader.GetDouble(0), reader.GetDouble(1), reader.GetDouble(2));

        command.CommandText = "SELECT payload FROM canvas_elements WHERE canvas_id=$id ORDER BY id";
        var items = new List<CanvasElement>();
        using (var reader = command.ExecuteReader())
            while (reader.Read())
                items.Add(JsonSerializer.Deserialize(reader.GetString(0), CanvasJson.Default.CanvasElement)
                    ?? throw new InvalidDataException("无法读取画布元素。"));
        return (view, items);
    }

    public void SaveContent(string id, CanvasView view, IReadOnlyDictionary<string, CanvasElement> previous,
        IReadOnlyDictionary<string, CanvasElement> current)
    {
        using var connection = AppDatabase.Open();
        using var transaction = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.Parameters.AddWithValue("$canvas", id);
        command.CommandText = """
            INSERT INTO canvas_views VALUES ($canvas,$x,$y,$zoom)
            ON CONFLICT(canvas_id) DO UPDATE SET x=$x,y=$y,zoom=$zoom
            """;
        command.Parameters.AddWithValue("$x", view.X);
        command.Parameters.AddWithValue("$y", view.Y);
        command.Parameters.AddWithValue("$zoom", view.Zoom);
        command.ExecuteNonQuery();

        bool changed = false;
        command.CommandText = "DELETE FROM canvas_elements WHERE canvas_id=$canvas AND id=$id";
        var key = command.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
        foreach (var removed in previous.Keys.Except(current.Keys))
        {
            key.Value = removed;
            command.ExecuteNonQuery();
            changed = true;
        }

        command.CommandText = """
            INSERT INTO canvas_elements VALUES ($canvas,$id,$payload)
            ON CONFLICT(canvas_id,id) DO UPDATE SET payload=$payload
            """;
        var data = command.Parameters.Add("$payload", Microsoft.Data.Sqlite.SqliteType.Text);
        foreach (var element in current.Values)
        {
            if (previous.TryGetValue(element.Id, out var old) && old == element) continue;
            key.Value = element.Id;
            data.Value = JsonSerializer.Serialize(element, CanvasJson.Default.CanvasElement);
            command.ExecuteNonQuery();
            changed = true;
        }
        if (changed)
        {
            command.CommandText = "UPDATE canvases SET updated_at=$now WHERE id=$canvas";
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            command.ExecuteNonQuery();
        }
        transaction.Commit();
    }

    public void Delete(string id)
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys=ON; DELETE FROM canvases WHERE id=$id";
        command.Parameters.AddWithValue("$id", id);
        command.ExecuteNonQuery();
    }
}
