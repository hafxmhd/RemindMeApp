using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Microsoft.Data.Sqlite;

namespace RemindMeApp
{
    public class DatabaseHelper
    {
        private readonly string _connectionString;

        public DatabaseHelper()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.LocalApplicationData),
                "RemindMeApp");

            Directory.CreateDirectory(folder);

            string databasePath = Path.Combine(folder, "remindme.db");

            _connectionString = $"Data Source={databasePath}";

            InitializeDatabase();
        }

        private void InitializeDatabase()
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Tasks
                (
                    Id INTEGER PRIMARY KEY AUTOINCREMENT,
                    Title TEXT NOT NULL,
                    Description TEXT,
                    DueAt TEXT NOT NULL,
                    IsCompleted INTEGER NOT NULL DEFAULT 0,
                    RepeatIntervalMinutes INTEGER NOT NULL DEFAULT 0,
                    StartTime TEXT,
                    EndTime TEXT,
                    PersonName TEXT
                );";
            command.ExecuteNonQuery();

            // Ensure columns exist if table was created in an earlier version
            AddColumnIfNotExists(connection, "Tasks", "RepeatIntervalMinutes", "INTEGER NOT NULL DEFAULT 0");
            AddColumnIfNotExists(connection, "Tasks", "StartTime", "TEXT");
            AddColumnIfNotExists(connection, "Tasks", "EndTime", "TEXT");
            AddColumnIfNotExists(connection, "Tasks", "PersonName", "TEXT");

            using var settingsCmd = connection.CreateCommand();
            settingsCmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS Settings
                (
                    Key TEXT PRIMARY KEY,
                    Value TEXT
                );";
            settingsCmd.ExecuteNonQuery();
        }

        private static void AddColumnIfNotExists(SqliteConnection connection, string table, string column, string columnDef)
        {
            using var checkCmd = connection.CreateCommand();
            checkCmd.CommandText = $"PRAGMA table_info({table});";
            using var reader = checkCmd.ExecuteReader();
            bool exists = false;
            while (reader.Read())
            {
                string colName = reader.GetString(1);
                if (string.Equals(colName, column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
            reader.Close();

            if (!exists)
            {
                using var alterCmd = connection.CreateCommand();
                alterCmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {columnDef};";
                alterCmd.ExecuteNonQuery();
            }
        }

        public string? GetSetting(string key)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = "SELECT Value FROM Settings WHERE Key = $key LIMIT 1;";
            command.Parameters.AddWithValue("$key", key);
            object? result = command.ExecuteScalar();
            if (result == null) return null;
            return result == DBNull.Value ? string.Empty : result.ToString();
        }

        public void SaveSetting(string key, string? value)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO Settings (Key, Value)
                VALUES ($key, $value)
                ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
            command.Parameters.AddWithValue("$key", key);
            command.Parameters.AddWithValue("$value", value ?? string.Empty);
            command.ExecuteNonQuery();
        }

        public string? GetSavedPersonName()
        {
            string? saved = GetSetting("PersonName");
            if (saved != null)
            {
                return saved;
            }

            // Fallback for databases created before Settings existed
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();
            using var fallbackCmd = connection.CreateCommand();
            fallbackCmd.CommandText = @"
                SELECT PersonName FROM Tasks
                WHERE PersonName IS NOT NULL AND TRIM(PersonName) != ''
                ORDER BY Id DESC
                LIMIT 1;";
            return fallbackCmd.ExecuteScalar()?.ToString();
        }

        public void SavePersonName(string? personName)
        {
            SaveSetting("PersonName", personName?.Trim() ?? string.Empty);
        }

        public string? GetSelectedCharacter()
        {
            return GetSetting("SelectedCharacter");
        }

        public void SaveSelectedCharacter(string source)
        {
            SaveSetting("SelectedCharacter", source);
        }

        public int SaveTask(ReminderTask task)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
                INSERT INTO Tasks
                    (Title, Description, DueAt, IsCompleted, RepeatIntervalMinutes, StartTime, EndTime, PersonName)
                VALUES
                    ($title, $description, $dueAt, 0, $interval, $startTime, $endTime, $personName);

                SELECT last_insert_rowid();";

            command.Parameters.AddWithValue("$title", task.Title);
            command.Parameters.AddWithValue("$description", task.Description);
            command.Parameters.AddWithValue("$dueAt", task.DueAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$interval", task.RepeatIntervalMinutes);
            command.Parameters.AddWithValue("$startTime", (object?)task.StartTime ?? DBNull.Value);
            command.Parameters.AddWithValue("$endTime", (object?)task.EndTime ?? DBNull.Value);
            command.Parameters.AddWithValue("$personName", (object?)task.PersonName ?? DBNull.Value);

            task.Id = Convert.ToInt32(command.ExecuteScalar());
            return task.Id;
        }

        public List<ReminderTask> GetTasks()
        {
            var tasks = new List<ReminderTask>();

            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
                SELECT Id, Title, Description, DueAt, IsCompleted, RepeatIntervalMinutes, StartTime, EndTime, PersonName
                FROM Tasks
                ORDER BY DueAt;";

            using var reader = command.ExecuteReader();
            while (reader.Read())
            {
                tasks.Add(new ReminderTask
                {
                    Id = reader.GetInt32(0),
                    Title = reader.GetString(1),
                    Description = reader.IsDBNull(2)
                        ? string.Empty
                        : reader.GetString(2),
                    DueAt = DateTime.Parse(
                        reader.GetString(3),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind),
                    IsCompleted = reader.GetInt32(4) == 1,
                    RepeatIntervalMinutes = reader.IsDBNull(5) ? 0 : reader.GetInt32(5),
                    StartTime = reader.IsDBNull(6) ? null : reader.GetString(6),
                    EndTime = reader.IsDBNull(7) ? null : reader.GetString(7),
                    PersonName = reader.IsDBNull(8) ? null : reader.GetString(8)
                });
            }

            return tasks;
        }

        public void MarkTaskCompleted(int taskId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Tasks SET IsCompleted = 1 WHERE Id = $id";
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        public void UpdateTaskDueAt(int taskId, DateTime dueAt)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE Tasks SET DueAt = $dueAt WHERE Id = $id";
            command.Parameters.AddWithValue(
                "$dueAt",
                dueAt.ToString("O", CultureInfo.InvariantCulture));
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }

        public void DeleteTask(int taskId)
        {
            using var connection = new SqliteConnection(_connectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM Tasks WHERE Id = $id";
            command.Parameters.AddWithValue("$id", taskId);
            command.ExecuteNonQuery();
        }
    }
}
