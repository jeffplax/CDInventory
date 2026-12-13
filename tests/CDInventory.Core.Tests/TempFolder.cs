using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace CDInventory.Core.Tests;

// A throwaway folder for test databases, deleted afterwards
public sealed class TempFolder : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "cdinv-tests-" + Guid.NewGuid().ToString("N"));

    public TempFolder() => Directory.CreateDirectory(Path);

    public string File(string name) => System.IO.Path.Combine(Path, name);

    // An empty inventory.db created from docs/database/inventory.db.sql
    public string NewInventory(string name = "inventory.db")
    {
        string path = File(name);
        using var conn = new SqliteConnection($"Data Source={path};Pooling=False");
        conn.Open();
        using var cmd = new SqliteCommand(System.IO.File.ReadAllText(System.IO.Path.Combine(AppContext.BaseDirectory, "inventory.db.sql")), conn);
        cmd.ExecuteNonQuery();
        return path;
    }

    // Runs SQL directly against a database file, for setting up cases the apps' own methods can't create
    public static void Execute(string dbPath, string sql, params (string Name, object? Value)[] parameters)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        foreach (var (name, value) in parameters) cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    public static long Scalar(string dbPath, string sql)
    {
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        using var cmd = new SqliteCommand(sql, conn);
        return Convert.ToInt64(cmd.ExecuteScalar());
    }

    public void Dispose()
    {
        // Read-only library connections are pooled; let go of the files before deleting them
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { }
    }
}
