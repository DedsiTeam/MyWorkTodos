using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace MyWorkTodos;

/// <summary>SQLite 存储。线程安全：UI 线程和 MCP 服务线程可同时使用。</summary>
public sealed class TodoRepository
{
    private static readonly object Gate = new();

    /// <summary>数据目录。默认 %AppData%\MyWorkTodos，可用环境变量 MYWORKTODOS_DATA_DIR 覆盖（便携 / 测试用）。</summary>
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("MYWORKTODOS_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyWorkTodos");

    public static string DbPath { get; } = Path.Combine(DataDir, "todos.db");
    private static string LegacyJsonPath { get; } = Path.Combine(DataDir, "todos.json");

    private static string ConnectionString => new SqliteConnectionStringBuilder
    {
        DataSource = DbPath,
        DefaultTimeout = 15
    }.ToString();

    public TodoRepository()
    {
        Directory.CreateDirectory(DataDir);
        Initialize();
        MigrateFromJson();
    }

    // ---------- 初始化 / 迁移 ----------

    private void Initialize()
    {
        lock (Gate)
        {
            using var conn = Open();
            Exec(conn, "PRAGMA journal_mode=WAL;");
            Exec(conn, """
                CREATE TABLE IF NOT EXISTS todos (
                    id            TEXT PRIMARY KEY,          -- ULID
                    title         TEXT NOT NULL,
                    content_rtf   TEXT NOT NULL DEFAULT '',
                    content_text  TEXT NOT NULL DEFAULT '',
                    priority      INTEGER NOT NULL DEFAULT 1,
                    is_done       INTEGER NOT NULL DEFAULT 0,
                    status        INTEGER NOT NULL DEFAULT 0,
                    created_at    TEXT NOT NULL,
                    due_date      TEXT NULL,
                    completed_at  TEXT NULL
                );
                CREATE TABLE IF NOT EXISTS settings (
                    key   TEXT PRIMARY KEY,
                    value TEXT NOT NULL
                );
                """);

            EnsureStatusColumn(conn);
        }
    }

    /// <summary>兼容旧数据库：若缺少 status 列则补齐并按 is_done 迁移历史数据。</summary>
    private static void EnsureStatusColumn(SqliteConnection conn)
    {
        using var check = conn.CreateCommand();
        check.CommandText = "PRAGMA table_info(todos);";
        using var r = check.ExecuteReader();
        var hasStatus = false;
        while (r.Read())
        {
            if (string.Equals(r.GetString(1), "status", StringComparison.OrdinalIgnoreCase))
            {
                hasStatus = true;
                break;
            }
        }
        if (hasStatus) return;

        Exec(conn, "ALTER TABLE todos ADD COLUMN status INTEGER NOT NULL DEFAULT 0;");
        Exec(conn, "UPDATE todos SET status = CASE WHEN is_done != 0 THEN 2 ELSE 0 END;");
    }

    /// <summary>首次启动时把旧版 todos.json 导入数据库，导入后将其改名为 .migrated 保留备份。</summary>
    private void MigrateFromJson()
    {
        if (GetSetting("json_migrated") == "1" || !File.Exists(LegacyJsonPath)) return;

        try
        {
            var legacy = JsonSerializer.Deserialize<List<LegacyTodo>>(File.ReadAllText(LegacyJsonPath)) ?? new();

            lock (Gate)
            {
                using var conn = Open();
                using var tx = conn.BeginTransaction();
                foreach (var l in legacy.OrderBy(x => x.CreatedAt))
                {
                    Insert(conn, tx, new TodoItem
                    {
                        Id = Ulid.NewUlid(new DateTimeOffset(l.CreatedAt)).ToString(),
                        Title = l.Title ?? "",
                        IsDone = l.IsDone,
                        Priority = (Priority)Math.Clamp(l.Priority, 0, 2),
                        CreatedAt = l.CreatedAt,
                        DueDate = l.DueDate,
                        CompletedAt = l.CompletedAt,
                        Content = l.Content ?? "",
                        ContentText = l.Preview ?? ""
                    });
                }
                tx.Commit();
            }

            SetSetting("json_migrated", "1");
            File.Move(LegacyJsonPath, LegacyJsonPath + ".migrated", true);
        }
        catch
        {
            // 迁移失败不影响启动；旧文件保持原样，下次启动会再试
        }
    }

    private sealed class LegacyTodo
    {
        public string? Title { get; set; }
        public bool IsDone { get; set; }
        public int Priority { get; set; } = 1;
        public DateTime CreatedAt { get; set; } = DateTime.Now;
        public DateTime? DueDate { get; set; }
        public DateTime? CompletedAt { get; set; }
        public string? Content { get; set; }
        public string? Preview { get; set; }
    }

    // ---------- 查询 ----------

    private const string Columns =
        "id, title, content_rtf, content_text, priority, is_done, status, created_at, due_date, completed_at";

    public List<TodoItem> GetAll()
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM todos ORDER BY id";
            using var r = cmd.ExecuteReader();
            var list = new List<TodoItem>();
            while (r.Read()) list.Add(Read(r));
            return list;
        }
    }

    public TodoItem? Get(string id)
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = $"SELECT {Columns} FROM todos WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", NormalizeId(id));
            using var r = cmd.ExecuteReader();
            return r.Read() ? Read(r) : null;
        }
    }

    // ---------- 写入 ----------

    public void Insert(TodoItem item)
    {
        lock (Gate)
        {
            using var conn = Open();
            Insert(conn, null, item);
        }
    }

    public bool Update(TodoItem item)
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE todos SET title = $title, content_rtf = $rtf, content_text = $text,
                    priority = $priority, is_done = $done, status = $status, due_date = $due, completed_at = $completed
                WHERE id = $id
                """;
            Bind(cmd, item);
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public bool Delete(string id)
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM todos WHERE id = $id";
            cmd.Parameters.AddWithValue("$id", NormalizeId(id));
            return cmd.ExecuteNonQuery() > 0;
        }
    }

    public int DeleteDone()
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM todos WHERE status = 2 OR is_done = 1";
            return cmd.ExecuteNonQuery();
        }
    }

    // ---------- 设置 ----------

    public string? GetSetting(string key)
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM settings WHERE key = $k";
            cmd.Parameters.AddWithValue("$k", key);
            return cmd.ExecuteScalar() as string;
        }
    }

    public void SetSetting(string key, string value)
    {
        lock (Gate)
        {
            using var conn = Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "INSERT INTO settings(key, value) VALUES($k, $v) ON CONFLICT(key) DO UPDATE SET value = $v";
            cmd.Parameters.AddWithValue("$k", key);
            cmd.Parameters.AddWithValue("$v", value);
            cmd.ExecuteNonQuery();
        }
    }

    // ---------- 内部辅助 ----------

    public static string NormalizeId(string id) => id.Trim().ToUpperInvariant();

    private static SqliteConnection Open()
    {
        var conn = new SqliteConnection(ConnectionString);
        conn.Open();
        Exec(conn, "PRAGMA synchronous=NORMAL;");
        return conn;
    }

    private static void Exec(SqliteConnection conn, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private static void Insert(SqliteConnection conn, SqliteTransaction? tx, TodoItem item)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO todos (id, title, content_rtf, content_text, priority, is_done, status, created_at, due_date, completed_at)
            VALUES ($id, $title, $rtf, $text, $priority, $done, $status, $created, $due, $completed)
            """;
        Bind(cmd, item);
        cmd.Parameters.AddWithValue("$created", item.CreatedAt.ToString("o", CultureInfo.InvariantCulture));
        cmd.ExecuteNonQuery();
    }

    private static void Bind(SqliteCommand cmd, TodoItem item)
    {
        cmd.Parameters.AddWithValue("$id", NormalizeId(item.Id));
        cmd.Parameters.AddWithValue("$title", item.Title);
        cmd.Parameters.AddWithValue("$rtf", item.Content);
        cmd.Parameters.AddWithValue("$text", item.ContentText);
        cmd.Parameters.AddWithValue("$priority", (int)item.Priority);
        cmd.Parameters.AddWithValue("$done", item.IsDone ? 1 : 0);
        cmd.Parameters.AddWithValue("$status", (int)item.Status);
        cmd.Parameters.AddWithValue("$due", item.DueDate is { } d ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : DBNull.Value);
        cmd.Parameters.AddWithValue("$completed", item.CompletedAt is { } c ? c.ToString("o", CultureInfo.InvariantCulture) : DBNull.Value);
    }

    private static TodoItem Read(SqliteDataReader r) => new()
    {
        Id = r.GetString(0),
        Title = r.GetString(1),
        Content = r.GetString(2),
        ContentText = r.GetString(3),
        Priority = (Priority)r.GetInt32(4),
        Status = (TodoStatus)Math.Clamp(r.GetInt32(6), 0, 2),
        CreatedAt = DateTime.Parse(r.GetString(7), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
        DueDate = r.IsDBNull(8) ? null : DateTime.ParseExact(r.GetString(8), "yyyy-MM-dd", CultureInfo.InvariantCulture),
        CompletedAt = r.IsDBNull(9) ? null : DateTime.Parse(r.GetString(9), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind)
    };
}
