using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using aberaTech.Scheduling.Data;
using aberaTech.Server.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using NodaTime;
using Npgsql;
using Xunit;

namespace aberaTech.Server.Tests.Security;

/// <summary>
/// The identity that answers anonymous traffic should not own the schema. The
/// owner role applies migrations as a separate step; the app then serves as a
/// runtime role that can read and write rows and nothing else.
/// </summary>
public sealed class DatabaseLeastPrivilegeTests : IDisposable
{
    private const string Password = "test-only";
    private const string DigestKey = "0123456789abcdef0123456789abcdef-test";

    private readonly string _suffix = Guid.NewGuid().ToString("N")[..12];
    private readonly TestDatabase? _scheduling;
    private readonly TestDatabase? _fitness;

    public DatabaseLeastPrivilegeTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;

        var admin = TestPostgres.AdminConnectionString!;
        TestDatabase.Execute(admin, $"CREATE ROLE \"{Owner}\" LOGIN PASSWORD '{Password}'");
        TestDatabase.Execute(admin, $"CREATE ROLE \"{Runtime}\" LOGIN PASSWORD '{Password}'");

        _scheduling = new TestDatabase("lp_scheduling", Owner);
        _fitness = new TestDatabase("lp_fitness", Owner);
    }

    private string Owner => $"owner_{_suffix}";

    private string Runtime => $"runtime_{_suffix}";

    [PostgresFact]
    public async Task The_app_serves_as_a_runtime_role_that_cannot_change_the_schema()
    {
        // 1. The owner applies migrations as its own step, through the same
        //    entry point the image has: `dotnet aberaTech.Server.dll migrate`.
        var migrated = await RunServerAsync(
            "migrate",
            $"--ConnectionStrings:Scheduling={_scheduling!.ConnectionStringFor(Owner, Password)}",
            $"--ConnectionStrings:Fitness={_fitness!.ConnectionStringFor(Owner, Password)}");
        Assert.Equal(0, migrated);

        // 2. The owner hands the runtime role its grants, from the checked-in
        //    script, once per database.
        var script = await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Sql", "least-privilege.sql"));
        foreach (var database in new[] { _scheduling, _fitness })
        {
            await using var connection = new NpgsqlConnection(database.ConnectionStringFor(Owner, Password));
            await connection.OpenAsync();
            await using var command = new NpgsqlCommand(
                $"SET abera.runtime_role = '{Runtime}'; SET abera.owner_role = '{Owner}'; {script}",
                connection);
            await command.ExecuteNonQueryAsync();
        }

        // 3. The app, as deployed, with the runtime role and migrate-on-start
        //    off. It has to boot, be ready, and do real reads and writes.
        using var app = new TestApp(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Scheduling"] = _scheduling.ConnectionStringFor(Runtime, Password),
            ["ConnectionStrings:Fitness"] = _fitness.ConnectionStringFor(Runtime, Password),
            ["Database:MigrateOnStart"] = "false",
            ["Admin:GoogleClientId"] = "test-client",
            ["Admin:GoogleClientSecret"] = "test-secret",
            ["Admin:AllowedEmails:0"] = "owner@example.test",
            ["Fitness:AllowedEmails:0"] = "owner@example.test",
            ["Fitness:DigestKey"] = DigestKey
        });
        using var client = app.CreateClient();

        var ready = await client.GetAsync("/readyz");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        var checks = (await ready.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("checks");
        Assert.All(checks.EnumerateArray(), check => Assert.True(check.GetProperty("configured").GetBoolean()));

        using (var scope = app.Factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<SchedulingDbContext>();
            var now = SystemClock.Instance.GetCurrentInstant();
            database.QueueSessions.Add(new QueueSession
            {
                Id = Guid.NewGuid(),
                Name = "Least privilege",
                OpensAt = now,
                ClosesAt = now + Duration.FromHours(4),
                Open = true
            });
            await database.SaveChangesAsync();

            // Pairing a phone takes an advisory lock in a transaction, and an
            // acknowledgment is an upsert: both as the runtime role.
            var devices = new aberaTech.Scheduling.Alerts.DatabaseAlertDeviceStore(database);
            var phone = Guid.NewGuid();
            Assert.NotNull(await devices.CreateAsync(
                phone, "Least privilege", aberaTech.Scheduling.Alerts.AlertDeviceTokens.Hash("aat_x"), now, CancellationToken.None));
            await devices.TouchAsync(phone, now, now, CancellationToken.None);

            // Phone pushes: the token, the plan version and the claim, as the runtime role.
            var pushToken = new string('a', 64);
            await devices.SetPushAsync(phone, pushToken, "production", CancellationToken.None);
            Assert.True(await devices.BumpPlanAsync(new byte[32], force: true, now, CancellationToken.None));
            Assert.True(await devices.TryClaimPushAsync(
                phone, await devices.PlanVersionAsync(CancellationToken.None), now, now, CancellationToken.None));
            await devices.ClearPushIfAsync(phone, pushToken, CancellationToken.None);
            Assert.True(await devices.RevokeAsync(phone, CancellationToken.None));
            Assert.True(await new aberaTech.Scheduling.Alerts.DatabaseAlertStore(database)
                .AcknowledgeAsync("k", now, "phone", now, CancellationToken.None));

            // An event created on /alerts is kept, read and forgotten as the runtime role.
            var alerts = new aberaTech.Scheduling.Alerts.DatabaseAlertStore(database);
            await alerts.AddCreatedEventAsync(
                new aberaTech.Scheduling.Alerts.CreatedAlertEvent("lp@google.com", "Least privilege", null, now, now, 10, false),
                now,
                CancellationToken.None);
            Assert.Single(await alerts.CreatedEventsAsync(CancellationToken.None));
            await alerts.ForgetCreatedEventsAsync(["lp@google.com"], CancellationToken.None);

            // A routine alarm: created under the advisory lock, read, updated and deleted as the runtime role.
            var routine = new aberaTech.Scheduling.Alerts.AlertRoutine(Guid.NewGuid(), "Least privilege", 6, 30, [1, 3, 5], true, 9, now);
            Assert.True(await alerts.AddRoutineAsync(routine, CancellationToken.None));
            Assert.Single(await alerts.RoutinesAsync(CancellationToken.None));
            Assert.True(await alerts.UpdateRoutineAsync(routine with { Enabled = false }, CancellationToken.None));
            Assert.True(await alerts.DeleteRoutineAsync(routine.Id, now, CancellationToken.None));
            Assert.Equal(
                aberaTech.Scheduling.Alerts.RoutineRestore.Restored,
                await alerts.RestoreRoutineAsync(routine.Id, now, CancellationToken.None));
            Assert.True(await alerts.DeleteRoutineAsync(routine.Id, now, CancellationToken.None));

            // A countdown: created under the advisory lock, read, updated and deleted as the runtime role.
            var countdown = new aberaTech.Scheduling.Alerts.AlertCountdown(Guid.NewGuid(), "Least privilege", now, "Asia/Amman", now);
            Assert.True(await alerts.AddCountdownAsync(countdown, CancellationToken.None));
            Assert.Single(await alerts.CountdownsAsync(CancellationToken.None));
            Assert.True(await alerts.UpdateCountdownAsync(countdown with { Label = "Changed" }, CancellationToken.None));
            Assert.True(await alerts.DeleteCountdownAsync(countdown.Id, now, CancellationToken.None));
            Assert.Equal(
                aberaTech.Scheduling.Alerts.CountdownRestore.Restored,
                (await alerts.RestoreCountdownAsync(countdown.Id, now, CancellationToken.None)).Outcome);
            Assert.True(await alerts.DeleteCountdownAsync(countdown.Id, now, CancellationToken.None));
        }

        var joined = await client.PostAsJsonAsync("/api/scheduling/queue", new { name = "Private Snuffy" });
        Assert.Equal(HttpStatusCode.OK, joined.StatusCode);

        var id = (await joined.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/scheduling/queue/{id}")).StatusCode);

        using var digest = new HttpRequestMessage(HttpMethod.Get, "/api/fitness/digest.txt");
        digest.Headers.Authorization = new("Bearer", DigestKey);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(digest)).StatusCode);

        // 4. And the point of the exercise: no DDL, in either database.
        foreach (var database in new[] { _scheduling, _fitness })
        {
            var asRuntime = database.ConnectionStringFor(Runtime, Password);

            AssertDenied(asRuntime, "CREATE TABLE intruder (id int)");
            AssertDenied(asRuntime, "CREATE SCHEMA intruder");
            AssertDenied(asRuntime, "CREATE TEMP TABLE intruder (id int)");
            AssertDenied(asRuntime, "INSERT INTO \"__EFMigrationsHistory\" VALUES ('x', 'y')");
        }

        AssertDenied(_scheduling.ConnectionStringFor(Runtime, Password), "ALTER TABLE \"QueueEntries\" ADD COLUMN intruder int");
        AssertDenied(_scheduling.ConnectionStringFor(Runtime, Password), "DROP TABLE \"QueueEntries\"");
        AssertDenied(_scheduling.ConnectionStringFor(Runtime, Password), "TRUNCATE \"QueueEntries\"");
        AssertDenied(_fitness.ConnectionStringFor(Runtime, Password), "ALTER TABLE \"Settings\" ADD COLUMN intruder int");
        AssertDenied(_fitness.ConnectionStringFor(Runtime, Password), "DROP TABLE \"Settings\"");
    }

    [PostgresFact]
    public async Task Listing_pending_migrations_changes_nothing()
    {
        // `migrate list` is the dry run the deploy workflow can run as the
        // migrator: it reads the history and writes nothing, not even the
        // history table a first migration would create.
        var scheduling = $"--ConnectionStrings:Scheduling={_scheduling!.ConnectionStringFor(Owner, Password)}";
        var fitness = $"--ConnectionStrings:Fitness={_fitness!.ConnectionStringFor(Owner, Password)}";

        Assert.Equal(0, await RunServerAsync("migrate", "list", scheduling, fitness));
        foreach (var database in new[] { _scheduling, _fitness })
        {
            Assert.Equal(0, TablesIn(database.ConnectionStringFor(Owner, Password)));
        }

        Assert.Equal(0, await RunServerAsync("migrate", scheduling, fitness));
        var migrated = TablesIn(_scheduling.ConnectionStringFor(Owner, Password));
        Assert.True(migrated > 0);

        Assert.Equal(0, await RunServerAsync("migrate", "list", scheduling, fitness));
        Assert.Equal(migrated, TablesIn(_scheduling.ConnectionStringFor(Owner, Password)));
    }

    private static long TablesIn(string connectionString)
    {
        using var connection = new NpgsqlConnection(connectionString);
        connection.Open();
        using var command = new NpgsqlCommand(
            "SELECT count(*) FROM pg_tables WHERE schemaname = 'public'", connection);
        return (long)command.ExecuteScalar()!;
    }

    [PostgresFact]
    public void With_migrate_on_start_off_the_app_refuses_to_serve_a_schema_it_does_not_match()
    {
        // An unmigrated database and a runtime that may not migrate it: the
        // honest outcome is a revision that fails to start, which leaves the
        // previous one serving, rather than one that boots and answers 500.
        using var app = new TestApp(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Scheduling"] = _scheduling!.ConnectionStringFor(Owner, Password),
            ["Database:MigrateOnStart"] = "false"
        });

        var failure = Assert.ThrowsAny<Exception>(() => app.CreateClient());
        Assert.Contains("migrate", failure.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    private static void AssertDenied(string connectionString, string sql)
    {
        var failure = Assert.Throws<PostgresException>(() => TestDatabase.Execute(connectionString, sql));

        // insufficient_privilege. Anything else means the statement failed for
        // a reason that proves nothing about the role.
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

        // A command that never returns is a web server that started instead.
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
            TestDatabase.Execute(admin, $"DROP ROLE IF EXISTS \"{Runtime}\"");
            TestDatabase.Execute(admin, $"DROP ROLE IF EXISTS \"{Owner}\"");
        }
    }
}
