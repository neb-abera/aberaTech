using aberaTech.Server.Tests.Support;
using Npgsql;
using Xunit;

namespace aberaTech.Server.Tests.Security;

/// <summary>
/// `make up-live` copies the production fitness database as the role
/// preview-reader.sql makes. The copy must be able to read every table and
/// must never be able to change one. The script runs here as an
/// administrator that, like the Entra administrator in Azure, can create
/// roles and grant the owner but is not a superuser and holds no membership
/// in the owner.
/// </summary>
public sealed class DatabasePreviewReaderTests : IDisposable
{
    private const string Password = "test-only";

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private readonly TestDatabase? _scheduling;
    private readonly TestDatabase? _fitness;

    public DatabasePreviewReaderTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;

        var admin = TestPostgres.AdminConnectionString!;
        TestDatabase.Execute(admin, $"CREATE ROLE \"{Owner}\" LOGIN PASSWORD '{Password}'");
        TestDatabase.Execute(admin, $"CREATE ROLE \"{EntraAdmin}\" LOGIN CREATEROLE PASSWORD '{Password}'");
        TestDatabase.Execute(admin, $"GRANT \"{Owner}\" TO \"{EntraAdmin}\" WITH ADMIN TRUE, INHERIT FALSE, SET FALSE");

        _scheduling = new TestDatabase("pr_scheduling", Owner);
        _fitness = new TestDatabase("pr_fitness", Owner);
    }

    private string Owner => $"owner_{_suffix}";

    private string EntraAdmin => $"admin_{_suffix}";

    private string Reader => $"reader_{_suffix}";

    [PostgresFact]
    public async Task The_preview_reader_reads_every_fitness_table_and_changes_none()
    {
        var migrated = await RunServerAsync(
            "migrate",
            $"--ConnectionStrings:Scheduling={_scheduling!.ConnectionStringFor(Owner, Password)}",
            $"--ConnectionStrings:Fitness={_fitness!.ConnectionStringFor(Owner, Password)}");
        Assert.Equal(0, migrated);

        // Twice, because the setup says it is safe to run again.
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Sql", "preview-reader.sql"));
        var asAdmin = _fitness.ConnectionStringFor(EntraAdmin, Password);
        for (var run = 0; run < 2; run++)
        {
            TestDatabase.Execute(asAdmin,
                $"SET abera.reader_role = '{Reader}'; SET abera.owner_role = '{Owner}'; {script}");
        }

        // The administrator keeps no way into the owner's rights.
        Assert.False(Scalar<bool>(asAdmin, $"SELECT pg_has_role(current_user, '{Owner}', 'USAGE')"));
        Assert.False(Scalar<bool>(asAdmin, $"SELECT pg_has_role(current_user, '{Owner}', 'SET')"));

        var tables = Tables(_fitness.ConnectionStringFor(Owner, Password));
        Assert.NotEmpty(tables);

        // pg_dump --role: the session takes the reader's rights and nothing else.
        foreach (var table in tables)
        {
            TestDatabase.Execute(asAdmin, $"SET ROLE \"{Reader}\"; SELECT count(*) FROM \"{table}\"");
        }

        TestDatabase.Execute(asAdmin, $"SET ROLE \"{Reader}\"; SELECT * FROM pg_sequences");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; INSERT INTO \"Settings\" DEFAULT VALUES");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; UPDATE \"Settings\" SET \"Id\" = \"Id\"");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; DELETE FROM \"Settings\"");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; TRUNCATE \"Settings\"");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; CREATE TABLE intruder (id int)");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; DROP TABLE \"Settings\"");

        // A table a later migration creates is readable too, through the
        // owner's default privileges.
        TestDatabase.Execute(_fitness.ConnectionStringFor(Owner, Password), "CREATE TABLE \"Later\" (id int)");
        TestDatabase.Execute(asAdmin, $"SET ROLE \"{Reader}\"; SELECT count(*) FROM \"Later\"");
        AssertDenied(asAdmin, $"SET ROLE \"{Reader}\"; INSERT INTO \"Later\" VALUES (1)");
    }

    [PostgresFact]
    public void The_script_refuses_the_scheduling_database()
    {
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Sql", "preview-reader.sql"));
        var scheduling = new NpgsqlConnectionStringBuilder(_scheduling!.ConnectionStringFor(EntraAdmin, Password))
        {
            Database = "scheduling"
        };

        // The guard reads the database's name, so it is proved on a database
        // of that name only when the server has one. The compose server does.
        if (!DatabaseExists("scheduling")) return;
        var failure = Assert.Throws<PostgresException>(() => TestDatabase.Execute(
            scheduling.ConnectionString,
            $"SET abera.reader_role = '{Reader}'; SET abera.owner_role = '{Owner}'; {script}"));
        Assert.Contains("fitness only", failure.MessageText);
    }

    private static bool DatabaseExists(string name) =>
        Scalar<bool>(TestPostgres.AdminConnectionString!,
            $"SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = '{name}')");

    private static List<string> Tables(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            "SELECT tablename FROM pg_tables WHERE schemaname = 'public' ORDER BY tablename", connection);
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read()) names.Add(reader.GetString(0));
        return names;
    }

    private static T Scalar<T>(string connectionString, string sql)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(sql, connection);
        return (T)command.ExecuteScalar()!;
    }

    private static void AssertDenied(string connectionString, string sql)
    {
        var failure = Assert.Throws<PostgresException>(() => TestDatabase.Execute(connectionString, sql));

        // insufficient_privilege, or for DROP, must_be_owner, which Postgres
        // reports with the same code.
        Assert.Equal("42501", failure.SqlState);
    }

    /// <summary>The server's own entry point, as the image would run it.</summary>
    private static async Task<int> RunServerAsync(params string[] args)
    {
        var run = Task.Run(() =>
        {
            var result = typeof(Program).Assembly.EntryPoint!.Invoke(null, [args]);
            return result as int? ?? Environment.ExitCode;
        });

        var finished = await Task.WhenAny(run, Task.Delay(TimeSpan.FromMinutes(2)));
        Assert.True(finished == run, "The migrate command did not exit.");
        return await run;
    }

    public void Dispose()
    {
        _scheduling?.Dispose();
        _fitness?.Dispose();

        if (TestPostgres.AdminConnectionString is { } admin)
        {
            // The reader holds grants in the dropped database only, and the
            // owner's default privileges for it went with that database.
            TestDatabase.Execute(admin, $"DROP ROLE IF EXISTS \"{Reader}\"");
            TestDatabase.Execute(admin, $"DROP ROLE IF EXISTS \"{EntraAdmin}\"");
            TestDatabase.Execute(admin, $"DROP ROLE IF EXISTS \"{Owner}\"");
        }
    }
}
