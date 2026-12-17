using System.Text.Json;

namespace MyWorkTodos;

public sealed class CanvasRepository
{
    public CanvasRepository()
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS canvas_folders (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                created_at INTEGER NOT NULL,
                parent_id TEXT NULL
            );
            CREATE TABLE IF NOT EXISTS canvases (
                id TEXT PRIMARY KEY,
                title TEXT NOT NULL,
                description TEXT NOT NULL DEFAULT '',
                created_at INTEGER NOT NULL,
                updated_at INTEGER NOT NULL,
                folder_id TEXT NULL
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
        EnsureFolderColumn(connection);
        EnsureFolderParentColumn(connection);
    }

    private static void EnsureFolderColumn(Microsoft.Data.Sqlite.SqliteConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(canvases);";
        using var reader = check.ExecuteReader();
        while (reader.Read())
            if (string.Equals(reader.GetString(1), "folder_id", StringComparison.OrdinalIgnoreCase))
                return;
        using var alter = connection.CreateCommand();
        alter.CommandText = "ALTER TABLE canvases ADD COLUMN folder_id TEXT NULL;";
        alter.ExecuteNonQuery();
    }

    private static void EnsureFolderParentColumn(Microsoft.Data.Sqlite.SqliteConnection connection)
    {
        using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA table_info(canvas_folders);";
        using var reader = check.ExecuteReader();
        while (reader.Read())
            if (string.Equals(reader.GetString(1), "parent_id", StringComparison.OrdinalIgnoreCase))
                return;
        using var alter = connection.CreateCommand();
        alter.CommandText = "ALTER TABLE canvas_folders ADD COLUMN parent_id TEXT NULL;";
        alter.ExecuteNonQuery();
    }

    public List<CanvasFolder> GetFolders()
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT f.id, f.name, COUNT(c.id), f.parent_id
            FROM canvas_folders f
            LEFT JOIN canvases c ON c.folder_id = f.id
            GROUP BY f.id, f.name, f.created_at, f.parent_id
            ORDER BY f.created_at ASC, f.id ASC
            """;
        using var reader = command.ExecuteReader();
        var folders = new List<CanvasFolder>();
        while (reader.Read())
            folders.Add(new(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetInt32(2),
                reader.IsDBNull(3) ? null : reader.GetString(3)));
        return folders;
    }

    public string SaveFolder(string? id, string name, string? parentId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var folderId = id ?? Ulid.NewUlid().ToString();
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = id is null
            ? "INSERT INTO canvas_folders (id, name, created_at, parent_id) VALUES ($id, $name, $now, $parent)"
            : "UPDATE canvas_folders SET name=$name, parent_id=$parent WHERE id=$id";
        command.Parameters.AddWithValue("$id", folderId);
        command.Parameters.AddWithValue("$name", name.Trim());
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
        if (command.ExecuteNonQuery() != 1)
            throw new InvalidOperationException("文件夹已不存在。");
        return folderId;
    }

    public void DeleteFolderCascade(IEnumerable<string> folderIds)
    {
        var ids = folderIds.Distinct().ToList();
        if (ids.Count == 0) return;

        using var connection = AppDatabase.Open();
        using var fk = connection.CreateCommand();
        fk.CommandText = "PRAGMA foreign_keys=ON;";
        fk.ExecuteNonQuery();

        using var tx = connection.BeginTransaction();
        using var delCanvas = connection.CreateCommand();
        delCanvas.Transaction = tx;
        delCanvas.CommandText = "DELETE FROM canvases WHERE folder_id = $id";
        var canvasFolderParam = delCanvas.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);

        using var delFolder = connection.CreateCommand();
        delFolder.Transaction = tx;
        delFolder.CommandText = "DELETE FROM canvas_folders WHERE id = $id";
        var folderParam = delFolder.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);

        foreach (var id in ids)
        {
            canvasFolderParam.Value = id;
            delCanvas.ExecuteNonQuery();
            folderParam.Value = id;
            delFolder.ExecuteNonQuery();
        }
        tx.Commit();
    }

    public List<CanvasDocument> GetAll()
    {
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.id, c.title, c.description, c.updated_at, c.folder_id, f.name
            FROM canvases c
            LEFT JOIN canvas_folders f ON f.id = c.folder_id
            ORDER BY c.updated_at DESC, c.id DESC
            """;
        using var reader = command.ExecuteReader();
        var documents = new List<CanvasDocument>();
        while (reader.Read())
            documents.Add(new(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(3)),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5)));
        return documents;
    }

    public void Save(string? id, string title, string description, string? folderId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        using var connection = AppDatabase.Open();
        using var command = connection.CreateCommand();
        command.CommandText = id is null
            ? "INSERT INTO canvases (id,title,description,created_at,updated_at,folder_id) VALUES ($id,$title,$description,$now,$now,$folder)"
            : "UPDATE canvases SET title=$title, description=$description, updated_at=$now, folder_id=$folder WHERE id=$id";
        command.Parameters.AddWithValue("$id", id ?? Ulid.NewUlid().ToString());
        command.Parameters.AddWithValue("$title", title.Trim());
        command.Parameters.AddWithValue("$description", description.Trim());
        command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        command.Parameters.AddWithValue("$folder", (object?)folderId ?? DBNull.Value);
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

    public void Delete(string id) => DeleteMany(new[] { id });

    public void DeleteMany(IEnumerable<string> ids)
    {
        var list = ids.Distinct().ToList();
        if (list.Count == 0) return;

        using var connection = AppDatabase.Open();
        using var fk = connection.CreateCommand();
        fk.CommandText = "PRAGMA foreign_keys=ON;";
        fk.ExecuteNonQuery();

        using var tx = connection.BeginTransaction();
        using var command = connection.CreateCommand();
        command.Transaction = tx;
        command.CommandText = "DELETE FROM canvases WHERE id=$id";
        var param = command.Parameters.Add("$id", Microsoft.Data.Sqlite.SqliteType.Text);
        foreach (var id in list)
        {
            param.Value = id;
            command.ExecuteNonQuery();
        }
        tx.Commit();
    }
}
