using Microsoft.Data.Sqlite;

namespace MyWorkTodos;

internal static class AppDatabase
{
    public static string DataDir { get; } =
        Environment.GetEnvironmentVariable("MYWORKTODOS_DATA_DIR") is { Length: > 0 } custom
            ? custom
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MyWorkTodos");

    public static string DbPath { get; } = Path.Combine(DataDir, "todos.db");

    private static readonly string ConnectionString = new SqliteConnectionStringBuilder
    {
        DataSource = DbPath,
        DefaultTimeout = 15
    }.ToString();

    public static SqliteConnection Open()
    {
        Directory.CreateDirectory(DataDir);
        var connection = new SqliteConnection(ConnectionString);
        try
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA synchronous=NORMAL;";
            command.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
