using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Data;
using aberaTech.Server.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// The rules the send path leans on, held by Postgres itself: one claim per
/// occurrence however many replicas ask at once, and mute, skip and the
/// settings that survive a restart because they are rows.
/// </summary>
public sealed class DatabaseAlertStoreTests : IDisposable
{
    private static readonly Instant Now = Instant.FromUtc(2026, 10, 28, 12, 0);
    private static readonly Instant Start = Instant.FromUtc(2026, 10, 28, 13, 0);

    private readonly TestDatabase? _database;

    public DatabaseAlertStoreTests()
    {
        if (TestPostgres.AdminConnectionString is null && !TestPostgres.Required) return;

        _database = new TestDatabase("alerts");
        using var context = Context();
        context.Database.Migrate();
    }

    private SchedulingDbContext Context() =>
        new(new DbContextOptionsBuilder<SchedulingDbContext>()
            .UseNpgsql(_database!.ConnectionString, npgsql => npgsql.UseNodaTime())
            .Options);

    private static AlertRoutine Routine(string label, int hour = 6, int minute = 30, int[]? days = null, Guid? id = null) =>
        new(id ?? Guid.NewGuid(), label, hour, minute, days ?? [1, 2, 3, 4, 5], true, 9, Now);

    [PostgresFact]
    public async Task Type_rules_read_back_in_order_and_a_save_replaces_them_all()
    {
        AlertTypeRule[] first =
        [
            new("organizer", "army.mil", "alarm"),
            new("location", "", "notification"),
            new("title", "lunch", "none"),
        ];
        await using (var context = Context())
        {
            await new DatabaseAlertStore(context).SaveTypeRulesAsync(first, Now, CancellationToken.None);
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Equal(first, await store.TypeRulesAsync(CancellationToken.None));
            await store.SaveTypeRulesAsync([new("title", "drill", "alarm")], Now, CancellationToken.None);
        }

        await using (var context = Context())
        {
            Assert.Equal([new AlertTypeRule("title", "drill", "alarm")],
                await new DatabaseAlertStore(context).TypeRulesAsync(CancellationToken.None));
        }
    }

    [PostgresFact]
    public async Task Two_rule_saves_at_once_leave_one_of_the_lists_whole()
    {
        AlertTypeRule[] page = [new("title", "a", "alarm"), new("title", "b", "alarm")];
        AlertTypeRule[] phone = [new("location", "", "none")];
        await using var one = Context();
        await using var two = Context();

        await Task.WhenAll(
            new DatabaseAlertStore(one).SaveTypeRulesAsync(page, Now, CancellationToken.None),
            new DatabaseAlertStore(two).SaveTypeRulesAsync(phone, Now, CancellationToken.None));

        await using var check = Context();
        var saved = await new DatabaseAlertStore(check).TypeRulesAsync(CancellationToken.None);
        Assert.True(saved.SequenceEqual(page) || saved.SequenceEqual(phone), string.Join(", ", saved));
    }

    [PostgresFact]
    public async Task A_routine_is_a_row_a_new_process_reads_back_whole_updates_in_place_and_deletes()
    {
        var id = Guid.NewGuid();
        await using (var context = Context())
        {
            Assert.True(await new DatabaseAlertStore(context).AddRoutineAsync(
                Routine("Wake up", days: [1, 3, 5], id: id), CancellationToken.None));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = Assert.Single(await store.RoutinesAsync(CancellationToken.None));
            Assert.Equal(id, read.Id);
            Assert.Equal("Wake up", read.Label);
            Assert.Equal(6, read.Hour);
            Assert.Equal(30, read.Minute);
            Assert.Equal([1, 3, 5], read.Days);
            Assert.True(read.Enabled);
            Assert.Equal(9, read.SnoozeMinutes);
            Assert.Equal(Now, read.UpdatedAt);

            var later = Now + Duration.FromMinutes(5);
            Assert.True(await store.UpdateRoutineAsync(
                new AlertRoutine(id, "Gym", 5, 0, [], false, 30, later), CancellationToken.None));
            Assert.False(await store.UpdateRoutineAsync(Routine("Nobody"), CancellationToken.None));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = Assert.Single(await store.RoutinesAsync(CancellationToken.None));
            Assert.Equal(
                (id, "Gym", 5, 0, false, 30, Now + Duration.FromMinutes(5)),
                (read.Id, read.Label, read.Hour, read.Minute, read.Enabled, read.SnoozeMinutes, read.UpdatedAt));
            Assert.Empty(read.Days);
            var row = await context.AlertRoutines.AsNoTracking().SingleAsync();
            Assert.Equal(Now, row.CreatedAt);

            Assert.True(await store.DeleteRoutineAsync(id, Now, CancellationToken.None));
            Assert.False(await store.DeleteRoutineAsync(id, Now, CancellationToken.None));
            Assert.Empty(await store.RoutinesAsync(CancellationToken.None));

            // Undo within the window brings it back under its own id.
            Assert.Equal(RoutineRestore.NotFound, await store.RestoreRoutineAsync(id, Now + Duration.FromSeconds(1), CancellationToken.None));
            Assert.Equal(RoutineRestore.Restored, await store.RestoreRoutineAsync(id, Now, CancellationToken.None));
            Assert.Equal(id, Assert.Single(await store.RoutinesAsync(CancellationToken.None)).Id);
            Assert.Equal(RoutineRestore.NotFound, await store.RestoreRoutineAsync(id, Now, CancellationToken.None));
        }
    }

    [PostgresFact]
    public async Task A_routines_repeat_reads_back_whole_an_update_replaces_it_and_a_row_without_it_reads_the_defaults()
    {
        var id = Guid.NewGuid();
        var plain = Guid.NewGuid();
        var interval = Routine("Meds", days: [], id: id) with
        {
            Repeat = RoutineRepeats.Interval,
            Every = 97,
            Unit = RoutineRepeats.Minutes,
            StartsOn = new LocalDate(2026, 11, 25),
        };
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.True(await store.AddRoutineAsync(interval, CancellationToken.None));
            // The release before these columns inserts none of them.
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertRoutines" ("Id", "Label", "Hour", "Minute", "Days", "Enabled", "SnoozeMinutes", "CreatedAt", "UpdatedAt")
                 VALUES ({plain}, 'Old', 7, 0, ARRAY[1,2]::smallint[], true, 9, {Now}, {Now})
                 """);
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = (await store.RoutinesAsync(CancellationToken.None)).ToDictionary(routine => routine.Id);
            Assert.Equal(
                (RoutineRepeats.Interval, 97, RoutineRepeats.Minutes, (LocalDate?)new LocalDate(2026, 11, 25)),
                (read[id].Repeat, read[id].Every, read[id].Unit, read[id].StartsOn));
            Assert.Empty(read[id].Days);
            Assert.Equal(
                (RoutineRepeats.Weekdays, 1, RoutineRepeats.Weeks, (LocalDate?)null),
                (read[plain].Repeat, read[plain].Every, read[plain].Unit, read[plain].StartsOn));

            Assert.True(await store.UpdateRoutineAsync(
                Routine("Gym", days: [1, 3], id: id) with { Every = 2, StartsOn = new LocalDate(2026, 12, 2) }, CancellationToken.None));
            Assert.True(await store.UpdateRoutineAsync(Routine("Old", days: [], id: plain), CancellationToken.None));
        }

        await using (var context = Context())
        {
            var read = (await new DatabaseAlertStore(context).RoutinesAsync(CancellationToken.None)).ToDictionary(routine => routine.Id);
            Assert.Equal(
                (RoutineRepeats.Weekdays, 2, RoutineRepeats.Weeks, (LocalDate?)new LocalDate(2026, 12, 2)),
                (read[id].Repeat, read[id].Every, read[id].Unit, read[id].StartsOn));
            Assert.Equal([1, 3], read[id].Days);
            Assert.Null(read[plain].StartsOn);
            var row = await context.AlertRoutines.AsNoTracking().SingleAsync(row => row.Id == id);
            Assert.Equal(new LocalDate(2026, 12, 2), row.StartsOn);
        }
    }

    [PostgresFact]
    public async Task A_routines_steps_read_back_in_order_an_update_replaces_them_and_a_delete_takes_them()
    {
        var id = Guid.NewGuid();
        var meds = Guid.NewGuid();
        var floss = Guid.NewGuid();
        var routine = Routine("Wake up", id: id) with
        {
            Steps =
            [
                new AlertRoutineStep(meds, "Take medication", 5, Now),
                new AlertRoutineStep(floss, "Floss", 1440, Now) { EveryDays = 2, StartsOn = new LocalDate(2026, 11, 27) },
            ],
        };
        await using (var context = Context())
        {
            Assert.True(await new DatabaseAlertStore(context).AddRoutineAsync(routine, CancellationToken.None));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = Assert.Single(await store.RoutinesAsync(CancellationToken.None));
            Assert.Equal(routine.Steps, read.Steps);
            Assert.Equal(Now, read.CreatedAt);

            var later = Now + Duration.FromHours(1);
            Assert.True(await store.UpdateRoutineAsync(
                routine with { UpdatedAt = later, Steps = [new AlertRoutineStep(floss, "Floss", 2, Now), new AlertRoutineStep(meds, "Meds", 3, later)] },
                CancellationToken.None));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Equal(
                [(floss, "Floss", 2, Now), (meds, "Meds", 3, Now + Duration.FromHours(1))],
                Assert.Single(await store.RoutinesAsync(CancellationToken.None)).Steps.Select(step => (step.Id, step.Label, step.OffsetMinutes, step.CreatedAt)));
            // A deleted routine keeps its steps for Undo. Retention takes them with it.
            Assert.True(await store.DeleteRoutineAsync(id, Now, CancellationToken.None));
            Assert.NotEmpty(await context.AlertRoutineSteps.AsNoTracking().ToListAsync());
            await store.PruneAsync(Now + Duration.FromSeconds(1), CancellationToken.None);
            Assert.Empty(await context.AlertRoutineSteps.AsNoTracking().ToListAsync());
            Assert.Empty(await context.AlertRoutines.IgnoreQueryFilters().AsNoTracking().ToListAsync());
        }
    }

    [PostgresFact]
    public async Task A_routines_exceptions_read_back_sorted_are_replaced_on_update_and_go_with_the_routine()
    {
        var id = Guid.NewGuid();
        var early = new RoutineException(Guid.NewGuid(), new LocalDate(2026, 12, 16), new LocalDate(2026, 12, 18), 5, 30) { Days = [3, 6] };
        var off = new RoutineException(Guid.NewGuid(), new LocalDate(2026, 12, 24), new LocalDate(2026, 12, 26), null, null);
        await using (var context = Context())
        {
            Assert.True(await new DatabaseAlertStore(context).AddRoutineAsync(
                Routine("Wake up", id: id) with { Exceptions = [early, off] }, CancellationToken.None));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Equal([early, off], Assert.Single(await store.RoutinesAsync(CancellationToken.None)).Exceptions);
            Assert.True(await store.UpdateRoutineAsync(Routine("Wake up", id: id) with { Exceptions = [off] }, CancellationToken.None));
            Assert.Equal([off], Assert.Single(await store.RoutinesAsync(CancellationToken.None)).Exceptions);
            Assert.True(await store.DeleteRoutineAsync(id, Now, CancellationToken.None));
            Assert.NotEmpty(await context.AlertRoutineExceptions.AsNoTracking().ToListAsync());
            await store.PruneAsync(Now + Duration.FromSeconds(1), CancellationToken.None);
            Assert.Empty(await context.AlertRoutineExceptions.AsNoTracking().ToListAsync());
        }
    }

    [PostgresFact]
    public async Task A_step_change_until_a_time_with_its_span_reads_back_whole()
    {
        var id = Guid.NewGuid();
        var step = Guid.NewGuid();
        var moved = new RoutineException(Guid.NewGuid(), new LocalDate(2026, 12, 17), new LocalDate(2026, 12, 19), null, null)
        {
            StepId = step,
            OffsetMinutes = 20,
            UntilTime = new LocalTime(7, 0),
            Span = new RoutineExceptionSpan(3, RoutineSpans.Days),
        };
        var off = new RoutineException(Guid.NewGuid(), new LocalDate(2026, 12, 24), new LocalDate(2026, 12, 24), null, null) { StepId = step };
        var whole = new RoutineException(Guid.NewGuid(), new LocalDate(2026, 12, 17), new LocalDate(2026, 12, 18), 5, 30)
        {
            Span = new RoutineExceptionSpan(2, RoutineSpans.Rings),
        };
        await using (var context = Context())
        {
            Assert.True(await new DatabaseAlertStore(context).AddRoutineAsync(
                Routine("Wake up", id: id) with
                {
                    Steps = [new AlertRoutineStep(step, "Take medication", 5, Now)],
                    Exceptions = [moved, whole, off],
                },
                CancellationToken.None));
        }

        await using var restarted = Context();
        var read = Assert.Single(await new DatabaseAlertStore(restarted).RoutinesAsync(CancellationToken.None)).Exceptions;
        Assert.Equal([moved, whole, off], read);
        Assert.True(read[2].Off);
        Assert.False(read[0].Off);
    }

    [PostgresFact]
    public async Task Several_leads_are_one_row_per_key_and_a_release_before_them_reads_the_earliest()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SetEventLeadsAsync("dentist@army.mil", [15, 60], Now, CancellationToken.None);
            await store.SetEventLeadsAsync("dentist@army.mil", [15, 60, 1440], Now, CancellationToken.None);
            await store.SetEventLeadAsync("standup@army.mil", 10, Now, CancellationToken.None);
        }

        await using var restarted = Context();
        var store2 = new DatabaseAlertStore(restarted);
        var lists = await store2.EventLeadListsAsync(CancellationToken.None);
        Assert.Equal([1440, 60, 15], lists["dentist@army.mil"]);
        Assert.Equal([10], lists["standup@army.mil"]);
        Assert.Equal(1440, (await store2.EventLeadsAsync(CancellationToken.None))["dentist@army.mil"]);

        // A single lead saved later replaces the list.
        await store2.SetEventLeadAsync("dentist@army.mil", 30, Now, CancellationToken.None);
        Assert.Equal([30], (await store2.EventLeadListsAsync(CancellationToken.None))["dentist@army.mil"]);
    }

    [PostgresFact]
    public async Task A_notification_delay_is_one_row_per_key_moved_again_in_place_and_pruned_with_its_occurrence()
    {
        var key = "dentist@army.mil|20261028T130000Z#15";
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SetNotificationDelayAsync(key, Start, Start - Duration.FromMinutes(5), Now, CancellationToken.None);
            await store.SetNotificationDelayAsync(key, Start, Start, Now, CancellationToken.None);
            await store.SetNotificationDelayAsync("old@army.mil|20261001T130000Z#15", Now - Duration.FromDays(20), Now, Now, CancellationToken.None);
            await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
        }

        await using var restarted = Context();
        var delays = await new DatabaseAlertStore(restarted).NotificationDelaysAsync(CancellationToken.None);
        Assert.Equal(key, Assert.Single(delays).Key);
        Assert.Equal(Start, delays[key]);
    }

    [PostgresFact]
    public async Task An_events_choices_are_one_row_kept_field_by_field_and_forgotten_like_a_type()
    {
        var longAgo = Now - Duration.FromDays(61);
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SetEventChoiceAsync("dentist@army.mil", new AlertEventChoiceChange(LeaveBy: true), longAgo, CancellationToken.None);
            await store.SetEventChoiceAsync(
                "dentist@army.mil", new AlertEventChoiceChange(ModeGiven: true, Mode: EventModes.Virtual, RemindersSet: true), longAgo, CancellationToken.None);
            // A later change of the mode alone keeps the time to leave, and reminders once set stay set.
            await store.SetEventChoiceAsync("dentist@army.mil", new AlertEventChoiceChange(ModeGiven: true, Mode: null), longAgo, CancellationToken.None);
            await store.SetEventChoiceAsync("gone@army.mil", new AlertEventChoiceChange(LeaveBy: false), longAgo, CancellationToken.None);
            await store.SeenEventsAsync(["dentist@army.mil"], Now, Now - Duration.FromDays(60), CancellationToken.None);
        }

        await using var restarted = Context();
        var choices = await new DatabaseAlertStore(restarted).EventChoicesAsync(CancellationToken.None);
        Assert.Equal(["dentist@army.mil"], choices.Keys);
        Assert.Equal(new AlertEventChoice(true, null, true), choices["dentist@army.mil"]);
    }

    [PostgresFact]
    public async Task The_arrival_buffer_and_get_ready_read_back_and_default_to_15_and_30()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SaveSettingsAsync(new AlertSettings(45, 20, "", 15, 3, 24, true, "", []), Now, CancellationToken.None);
            var saved = (await store.SettingsAsync(CancellationToken.None))!;
            Assert.Equal((15, 30), (saved.ArrivalBufferMinutes, saved.GetReadyMinutes));
            await store.SaveSettingsAsync(saved with { ArrivalBufferMinutes = 20, GetReadyMinutes = 45 }, Now, CancellationToken.None);
        }

        await using var restarted = Context();
        var read = (await new DatabaseAlertStore(restarted).SettingsAsync(CancellationToken.None))!;
        Assert.Equal((20, 45), (read.ArrivalBufferMinutes, read.GetReadyMinutes));
    }

    [PostgresFact]
    public async Task A_notification_key_longer_than_an_occurrence_key_is_skipped_claimed_and_acknowledged()
    {
        var key = new string('k', AlertPlanner.MaxKeyLength) + "#-40320";
        Assert.Equal(AlertNotifications.MaxKeyLength, key.Length);
        await using var context = Context();
        var store = new DatabaseAlertStore(context);

        await store.SkipAsync(key, Start, Now, CancellationToken.None);
        Assert.True(await store.TryClaimAsync(key, Start, Now, CancellationToken.None));
        Assert.True(await store.AcknowledgeAsync(key, Start, "phone", Now, CancellationToken.None));

        Assert.True(await store.IsSkippedAsync(key, CancellationToken.None));
        Assert.True(await store.IsAcknowledgedAsync(key, CancellationToken.None));
    }

    [PostgresFact]
    public async Task An_edit_with_several_leads_reads_back_its_leads()
    {
        var edit = new AlertEventChange(
            Guid.NewGuid(), "daily@google.com", Series: true, Start, Deleted: false, "Daily", LocationSet: false, null,
            Start, Start + Duration.FromMinutes(30), null, null, null, Now, AlertAt: Start - Duration.FromMinutes(60), Reminder: true)
        {
            Leads = [60, 15],
            PickedLeads = [60, 15],
        };
        await using (var context = Context())
        {
            await new DatabaseAlertStore(context).AddEventChangeAsync(edit, CancellationToken.None);
        }

        await using var check = Context();
        var read = Assert.Single(await new DatabaseAlertStore(check).EventChangesAsync(CancellationToken.None));
        Assert.Equal([60, 15], read.Leads);
        Assert.Equal([60, 15], read.PickedLeads);
    }

    [PostgresFact]
    public async Task The_travel_settings_read_back_and_a_row_from_before_them_reads_the_defaults()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SaveSettingsAsync(new AlertSettings(45, 20, "", 15, 3, 24, true, "", []), Now, CancellationToken.None);
            var plain = (await store.SettingsAsync(CancellationToken.None))!;
            Assert.Equal((10, "driving", (string?)null), (plain.LeaveBufferMinutes, plain.TravelMode, plain.HomeAddress));

            await store.SaveSettingsAsync(plain with { LeaveBufferMinutes = 25, TravelMode = "transit", HomeAddress = "1 Main St" }, Now, CancellationToken.None);
        }

        await using (var context = Context())
        {
            var read = (await new DatabaseAlertStore(context).SettingsAsync(CancellationToken.None))!;
            Assert.Equal((25, "transit", "1 Main St"), (read.LeaveBufferMinutes, read.TravelMode, read.HomeAddress));
        }
    }

    [PostgresFact]
    public async Task Moving_a_routines_time_renames_its_records_cycles_and_a_date_keeps_one_record()
    {
        var id = Guid.NewGuid();
        var meds = Guid.NewGuid();
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.True(await store.AddRoutineAsync(Routine("Wake up", 7, 0, [1, 2, 3, 4, 5, 6, 7], id), CancellationToken.None));
            await store.SaveCompletionAsync(Completion(id, meds, "2026-10-27T07:00", Now, "old day"), null, false, CancellationToken.None);
            await store.SaveCompletionAsync(Completion(id, meds, "2026-10-28T07:00", Now, "under 07:00"), null, false, CancellationToken.None);
            await store.SaveCompletionAsync(Completion(id, meds, "2026-10-28T06:45", Now, "under 06:45"), null, false, CancellationToken.None);
            await store.SaveOutcomeAsync(new RoutineOutcome(id, "2026-10-28T07:00", RoutineOutcomes.SkippedStatus, "Wake up", Now, Now, null), CancellationToken.None);
            await store.SaveOutcomeAsync(new RoutineOutcome(id, "2026-10-29T07:00", RoutineOutcomes.DoneStatus, "Wake up", Now, Now, null), CancellationToken.None);
            await store.SaveDelayAsync(new RoutineDelay(id, "2026-10-29T07:00", 20, Now, Now), CancellationToken.None);

            Assert.True(await store.UpdateRoutineAsync(Routine("Wake up", 6, 45, [1, 2, 3, 4, 5, 6, 7], id), CancellationToken.None));

            var completions = await store.CompletionsAsync(Instant.MinValue, CancellationToken.None);
            Assert.Equal(
                [("2026-10-27T06:45", "old day"), ("2026-10-28T06:45", "under 06:45")],
                completions.Select(completion => (completion.Cycle, completion.Note)).OrderBy(pair => pair.Cycle));
            Assert.Equal(
                ["2026-10-28T06:45", "2026-10-29T06:45"],
                (await store.OutcomesAsync(Instant.MinValue, CancellationToken.None)).Select(outcome => outcome.Cycle).Order());
            Assert.Equal(["2026-10-29T06:45"], (await store.DelaysAsync(Instant.MinValue, CancellationToken.None)).Select(delay => delay.Cycle));
        }
    }

    /// <summary>
    /// A stop keeps up with its ring when the alarm moves, so "Heard at" finds
    /// it: Neb's 24 Dec stop stayed keyed 06:00 after his wake up moved to
    /// 08:00. The first stop of a ring stands, and one under the current time
    /// stays.
    /// </summary>
    [PostgresFact]
    public async Task Moving_a_routines_time_renames_its_stops_and_a_ring_keeps_one_stop()
    {
        var id = Guid.NewGuid();
        var other = Guid.NewGuid();
        var step = Guid.NewGuid();
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        Assert.True(await store.AddRoutineAsync(Routine("Wake up", 7, 0, [1, 2, 3, 4, 5, 6, 7], id), CancellationToken.None));
        Assert.True(await store.AddRoutineAsync(Routine("Gym", 7, 0, [1, 2, 3, 4, 5, 6, 7], other), CancellationToken.None));
        string Key(Guid routine, string cycle) => $"routine:{routine:D}:{cycle}";
        Assert.True(await store.AcknowledgeAsync(Key(id, "2026-10-27T07:00"), Now, "phone", Now, CancellationToken.None));
        Assert.True(await store.AcknowledgeAsync(
            Key(id, "2026-10-27T07:00") + $":step:{step:D}", Now, "phone", Now + Duration.FromMinutes(5), CancellationToken.None));
        Assert.True(await store.AcknowledgeAsync(Key(id, "2026-10-28T07:00"), Now, "phone", Now, CancellationToken.None));
        Assert.True(await store.AcknowledgeAsync(Key(id, "2026-10-28T06:45"), Now, "browser", Now, CancellationToken.None));
        Assert.True(await store.AcknowledgeAsync(Key(other, "2026-10-27T07:00"), Now, "phone", Now, CancellationToken.None));

        Assert.True(await store.UpdateRoutineAsync(Routine("Wake up", 6, 45, [1, 2, 3, 4, 5, 6, 7], id), CancellationToken.None));

        var stops = await store.AcknowledgementsAsync(CancellationToken.None);
        // The ids are random, so the expected keys are sorted as the read ones are.
        Assert.Equal(
            new[]
            {
                Key(id, "2026-10-27T06:45"),
                Key(id, "2026-10-27T06:45") + $":step:{step:D}",
                Key(id, "2026-10-28T06:45"),
                Key(other, "2026-10-27T07:00")
            }.Order(StringComparer.Ordinal),
            stops.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("browser", stops[Key(id, "2026-10-28T06:45")].Via);
        Assert.Equal(Now + Duration.FromMinutes(5), stops[Key(id, "2026-10-27T06:45") + $":step:{step:D}"].At);
    }

    [PostgresFact]
    public async Task A_deleted_routines_delay_stays_out_of_reads_and_comes_back_with_Undo()
    {
        var id = Guid.NewGuid();
        var meds = Guid.NewGuid();
        var tomorrow = Now + Duration.FromDays(1);
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        Assert.True(await store.AddRoutineAsync(Routine("Wake up", 7, 0, [1, 2, 3, 4, 5, 6, 7], id), CancellationToken.None));
        await store.SaveCompletionAsync(Completion(id, meds, "2026-10-29T07:00", tomorrow), null, false, CancellationToken.None);
        await store.SaveDelayAsync(new RoutineDelay(id, "2026-10-29T07:00", 30, tomorrow, Now), CancellationToken.None);

        // Deleted: no ring of it is left, so its delay is in no read. History
        // keeps its check-off by the labels it kept.
        Assert.True(await store.DeleteRoutineAsync(id, Now, CancellationToken.None));
        Assert.Empty(await store.DelaysAsync(Instant.MinValue, CancellationToken.None));
        Assert.Single(await store.CompletionsAsync(Instant.MinValue, CancellationToken.None));

        // Undo: the delay comes back with it.
        Assert.Equal(RoutineRestore.Restored, await store.RestoreRoutineAsync(id, Now, CancellationToken.None));
        Assert.Equal(30, Assert.Single(await store.DelaysAsync(Instant.MinValue, CancellationToken.None)).Minutes);
    }

    private static RoutineCompletion Completion(Guid routine, Guid step, string cycle, Instant cycleAt, string? note = null) =>
        new(Guid.NewGuid(), routine, step, cycle, "Wake up", "Take medication", cycleAt, cycleAt + Duration.FromMinutes(5), cycleAt, note, false);

    [PostgresFact]
    public async Task A_completion_upserts_on_its_step_and_cycle_keeps_or_drops_its_photo_and_deletes()
    {
        var routine = Guid.NewGuid();
        var step = Guid.NewGuid();
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3];
        var first = Completion(routine, step, "2026-10-28T06:30", Now, "first");
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SaveCompletionAsync(first, jpeg, keepPhoto: false, CancellationToken.None);
            // The same step and cycle from another device: one row, the first id, the photo kept.
            await store.SaveCompletionAsync(Completion(routine, step, "2026-10-28T06:30", Now, "second"), null, keepPhoto: true, CancellationToken.None);
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = Assert.Single(await store.CompletionsAsync(Instant.MinValue, CancellationToken.None));
            Assert.Equal((first.Id, "second", true), (read.Id, read.Note, read.HasPhoto));
            Assert.Equal(first with { Note = "second", HasPhoto = true }, read);
            Assert.Equal(jpeg, await store.CompletionPhotoAsync(first.Id, CancellationToken.None));

            await store.SaveCompletionAsync(first with { Note = null }, null, keepPhoto: false, CancellationToken.None);
            read = Assert.Single(await store.CompletionsAsync(Instant.MinValue, CancellationToken.None));
            Assert.False(read.HasPhoto);
            Assert.Null(read.Note);
            Assert.Null(await store.CompletionPhotoAsync(first.Id, CancellationToken.None));

            Assert.Empty(await store.CompletionsAsync(Now + Duration.FromSeconds(1), CancellationToken.None));
            Assert.False(await store.DeleteCompletionAsync(routine, step, "2026-10-29T06:30", CancellationToken.None));
            Assert.True(await store.DeleteCompletionAsync(routine, step, "2026-10-28T06:30", CancellationToken.None));
            Assert.Empty(await store.CompletionsAsync(Instant.MinValue, CancellationToken.None));
        }
    }

    [PostgresFact]
    public async Task Pruning_deletes_completions_and_photos_whose_cycle_rang_more_than_14_days_ago()
    {
        var routine = Guid.NewGuid();
        var step = Guid.NewGuid();
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        var old = Now - Duration.FromDays(14) - Duration.FromMinutes(1);
        var kept = Now - Duration.FromDays(14) + Duration.FromMinutes(1);
        await store.SaveCompletionAsync(Completion(routine, step, "old", old), [0xFF, 0xD8, 0xFF], false, CancellationToken.None);
        await store.SaveCompletionAsync(Completion(routine, step, "kept", kept), null, false, CancellationToken.None);

        await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);

        Assert.Equal(["kept"], (await store.CompletionsAsync(Instant.MinValue, CancellationToken.None)).Select(row => row.Cycle));
        Assert.Equal(1, await context.AlertRoutineCompletions.CountAsync());
    }

    [PostgresFact]
    public async Task An_outcome_upserts_on_its_routine_and_cycle_deletes_and_is_pruned_after_14_days()
    {
        var routine = Guid.NewGuid();
        var old = Now - Duration.FromDays(14) - Duration.FromMinutes(1);
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        await store.SaveOutcomeAsync(new RoutineOutcome(routine, "2026-10-28T06:30", "done", "Wake up", Now, Now, "first"), CancellationToken.None);
        // The same cycle from another device: one row, the later wins.
        var later = new RoutineOutcome(routine, "2026-10-28T06:30", "skipped", "Wake up", Now, Now + Duration.FromMinutes(1), null);
        await store.SaveOutcomeAsync(later, CancellationToken.None);
        await store.SaveOutcomeAsync(new RoutineOutcome(routine, "2026-10-14T06:30", "done", "Wake up", old, old, null), CancellationToken.None);

        Assert.Equal(later, (await store.OutcomesAsync(Now, CancellationToken.None)).Single());
        Assert.Equal(2, (await store.OutcomesAsync(Instant.MinValue, CancellationToken.None)).Count);

        await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
        Assert.Equal([later], await store.OutcomesAsync(Instant.MinValue, CancellationToken.None));

        Assert.False(await store.DeleteOutcomeAsync(routine, "2026-10-29T06:30", CancellationToken.None));
        Assert.True(await store.DeleteOutcomeAsync(routine, "2026-10-28T06:30", CancellationToken.None));
        Assert.Empty(await context.AlertRoutineOutcomes.AsNoTracking().ToListAsync());
    }

    [PostgresFact]
    public async Task A_delay_upserts_on_its_routine_and_cycle_deletes_and_is_pruned_after_14_days()
    {
        var routine = Guid.NewGuid();
        var old = Now - Duration.FromDays(14) - Duration.FromMinutes(1);
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        await store.SaveDelayAsync(new RoutineDelay(routine, "2026-10-28T06:30", 30, Now, Now), CancellationToken.None);
        // The same cycle again: one row, the later wins.
        var later = new RoutineDelay(routine, "2026-10-28T06:30", 90, Now, Now + Duration.FromMinutes(1));
        await store.SaveDelayAsync(later, CancellationToken.None);
        await store.SaveDelayAsync(new RoutineDelay(routine, "2026-10-14T06:30", 10, old, old), CancellationToken.None);

        Assert.Equal(later, (await store.DelaysAsync(Now, CancellationToken.None)).Single());
        Assert.Equal(2, (await store.DelaysAsync(Instant.MinValue, CancellationToken.None)).Count);

        await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
        Assert.Equal([later], await store.DelaysAsync(Instant.MinValue, CancellationToken.None));

        Assert.False(await store.DeleteDelayAsync(routine, "2026-10-29T06:30", CancellationToken.None));
        Assert.True(await store.DeleteDelayAsync(routine, "2026-10-28T06:30", CancellationToken.None));
        Assert.Empty(await context.AlertRoutineDelays.AsNoTracking().ToListAsync());
    }

    [PostgresFact]
    public async Task Releasing_rings_forgets_their_acknowledgment_and_claim_and_nothing_else()
    {
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        foreach (var key in new[] { "routine:a", "routine:b" })
        {
            await store.TryClaimAsync(key, Start, Now, CancellationToken.None);
            await store.AcknowledgeAsync(key, Start, "phone", Now, CancellationToken.None);
        }

        await store.ReleaseRingsAsync(["routine:a"], CancellationToken.None);
        await store.ReleaseRingsAsync([], CancellationToken.None);

        Assert.False(await store.IsAcknowledgedAsync("routine:a", CancellationToken.None));
        Assert.Null(await store.DeliveryAsync("routine:a", CancellationToken.None));
        Assert.True(await store.TryClaimAsync("routine:a", Start, Now, CancellationToken.None));
        Assert.True(await store.IsAcknowledgedAsync("routine:b", CancellationToken.None));
        Assert.NotNull(await store.DeliveryAsync("routine:b", CancellationToken.None));
    }

    [PostgresFact]
    public async Task Routines_read_back_by_hour_minute_then_label()
    {
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        foreach (var routine in new[] { Routine("b", 7, 0), Routine("late", 22, 5), Routine("a", 7, 0), Routine("early", 6, 45) })
        {
            await store.AddRoutineAsync(routine, CancellationToken.None);
        }

        Assert.Equal(["early", "a", "b", "late"], (await store.RoutinesAsync(CancellationToken.None)).Select(routine => routine.Label));
    }

    [PostgresFact]
    public async Task The_51st_routine_is_refused()
    {
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        for (var n = 0; n < AlertRoutines.MaxRoutines; n++)
        {
            Assert.True(await store.AddRoutineAsync(Routine($"R{n}"), CancellationToken.None));
        }

        Assert.False(await store.AddRoutineAsync(Routine("One more"), CancellationToken.None));
        Assert.Equal(AlertRoutines.MaxRoutines, await context.AlertRoutines.CountAsync());
    }

    [PostgresFact]
    public async Task Twenty_creates_at_once_on_45_kept_make_50_and_no_more()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            for (var n = 0; n < 45; n++) await store.AddRoutineAsync(Routine($"Kept {n}"), CancellationToken.None);
        }

        var contexts = Enumerable.Range(0, 20).Select(_ => Context()).ToList();
        try
        {
            var made = await Task.WhenAll(contexts.Select((context, n) =>
                new DatabaseAlertStore(context).AddRoutineAsync(Routine($"Race {n}"), CancellationToken.None)));

            Assert.Equal(AlertRoutines.MaxRoutines - 45, made.Count(taken => taken));
        }
        finally
        {
            foreach (var context in contexts) await context.DisposeAsync();
        }

        await using var check = Context();
        Assert.Equal(AlertRoutines.MaxRoutines, await check.AlertRoutines.CountAsync());
    }

    private static AlertCountdown Countdown(string label, Instant? target = null, string zone = "Asia/Amman", Guid? id = null) =>
        new(id ?? Guid.NewGuid(), label, target ?? Instant.FromUtc(2027, 3, 1, 6, 0), zone, Now);

    [PostgresFact]
    public async Task A_countdown_is_a_row_a_new_process_reads_back_whole_updates_in_place_and_deletes()
    {
        var id = Guid.NewGuid();
        await using (var context = Context())
        {
            Assert.True(await new DatabaseAlertStore(context).AddCountdownAsync(
                Countdown("Home", id: id) with { Alarm = true, CalendarEventId = "home@google.com", Repeat = CountdownRepeats.Yearly }, CancellationToken.None));
        }

        var later = Now + Duration.FromMinutes(5);
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = Assert.Single(await store.CountdownsAsync(CancellationToken.None));
            Assert.Equal(
                (id, "Home", Instant.FromUtc(2027, 3, 1, 6, 0), "Asia/Amman", Now, true, "home@google.com", "yearly"),
                (read.Id, read.Label, read.TargetAt, read.TimeZone, read.UpdatedAt, read.Alarm, read.CalendarEventId, read.Repeat));

            Assert.True(await store.UpdateCountdownAsync(
                new AlertCountdown(id, "Leave", Instant.FromUtc(2027, 1, 10, 13, 0), "America/New_York", later, false, "leave@google.com"),
                CancellationToken.None));
            Assert.False(await store.UpdateCountdownAsync(Countdown("Nobody"), CancellationToken.None));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = Assert.Single(await store.CountdownsAsync(CancellationToken.None));
            Assert.Equal(
                (id, "Leave", Instant.FromUtc(2027, 1, 10, 13, 0), "America/New_York", later, false, "leave@google.com", "none"),
                (read.Id, read.Label, read.TargetAt, read.TimeZone, read.UpdatedAt, read.Alarm, read.CalendarEventId, read.Repeat));
            Assert.Equal(Now, (await context.AlertCountdowns.AsNoTracking().SingleAsync()).CreatedAt);

            Assert.True(await store.DeleteCountdownAsync(id, Now, CancellationToken.None));
            Assert.False(await store.DeleteCountdownAsync(id, Now, CancellationToken.None));
            Assert.Empty(await store.CountdownsAsync(CancellationToken.None));
        }
    }

    /// <summary>
    /// A deleted countdown is kept, out of every read, so Undo brings it back
    /// under its own id within the window (abera-alarms #131). Retention
    /// removes it once the window has passed.
    /// </summary>
    [PostgresFact]
    public async Task A_deleted_countdown_comes_back_by_id_within_the_window_and_retention_removes_it_after()
    {
        var kept = Countdown("Leave");
        var old = Countdown("Old");
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.True(await store.AddCountdownAsync(kept, CancellationToken.None));
            Assert.True(await store.AddCountdownAsync(old, CancellationToken.None));
            Assert.True(await store.DeleteCountdownAsync(kept.Id, Now, CancellationToken.None));
            Assert.True(await store.DeleteCountdownAsync(old.Id, Now - Duration.FromDays(30), CancellationToken.None));
            Assert.Empty(await store.CountdownsAsync(CancellationToken.None));

            Assert.Equal(
                CountdownRestore.NotFound,
                (await store.RestoreCountdownAsync(kept.Id, Now + Duration.FromSeconds(1), CancellationToken.None)).Outcome);
            var (outcome, restored) = await store.RestoreCountdownAsync(kept.Id, Now - Duration.FromDays(1), CancellationToken.None);
            Assert.Equal(CountdownRestore.Restored, outcome);
            Assert.Equal(kept.Id, restored!.Id);
            Assert.Equal(kept.Id, Assert.Single(await store.CountdownsAsync(CancellationToken.None)).Id);
        }

        await using (var context = Context())
        {
            await new DatabaseAlertStore(context).PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
            Assert.Equal(kept.Id, (await context.AlertCountdowns.IgnoreQueryFilters().SingleAsync()).Id);
        }
    }

    [PostgresFact]
    public async Task Countdowns_read_back_by_target_then_label()
    {
        await using var context = Context();
        var store = new DatabaseAlertStore(context);
        var march = Instant.FromUtc(2027, 3, 1, 6, 0);
        foreach (var countdown in new[]
                 {
                     Countdown("b", march), Countdown("late", march + Duration.FromDays(30)),
                     Countdown("a", march), Countdown("early", march - Duration.FromDays(30))
                 })
        {
            await store.AddCountdownAsync(countdown, CancellationToken.None);
        }

        Assert.Equal(["early", "a", "b", "late"], (await store.CountdownsAsync(CancellationToken.None)).Select(countdown => countdown.Label));
    }

    [PostgresFact]
    public async Task Twenty_countdown_creates_at_once_on_45_kept_make_50_and_no_more()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            for (var n = 0; n < 45; n++) await store.AddCountdownAsync(Countdown($"Kept {n}"), CancellationToken.None);
        }

        var contexts = Enumerable.Range(0, 20).Select(_ => Context()).ToList();
        try
        {
            var made = await Task.WhenAll(contexts.Select((context, n) =>
                new DatabaseAlertStore(context).AddCountdownAsync(Countdown($"Race {n}"), CancellationToken.None)));

            Assert.Equal(AlertCountdowns.MaxCountdowns - 45, made.Count(taken => taken));
        }
        finally
        {
            foreach (var context in contexts) await context.DisposeAsync();
        }

        await using var check = Context();
        Assert.Equal(AlertCountdowns.MaxCountdowns, await check.AlertCountdowns.CountAsync());
    }

    [PostgresFact]
    public async Task An_occurrence_is_claimed_once_however_many_replicas_ask_at_the_same_moment()
    {
        var contexts = Enumerable.Range(0, 8).Select(_ => Context()).ToList();
        try
        {
            var claims = await Task.WhenAll(contexts.Select(context =>
                new DatabaseAlertStore(context).TryClaimAsync("standup|20261028T130000Z", Start, Now, CancellationToken.None)));

            Assert.Equal(1, claims.Count(claimed => claimed));

            await using var later = Context();
            Assert.False(await new DatabaseAlertStore(later).TryClaimAsync("standup|20261028T130000Z", Start, Now, CancellationToken.None));
            Assert.True(await new DatabaseAlertStore(later).TryClaimAsync("standup|20261029T130000Z", Start, Now, CancellationToken.None));
        }
        finally
        {
            foreach (var context in contexts) await context.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task The_outcome_is_recorded_against_the_claim()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.TryClaimAsync("k", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("k", "failed: HTTP 400", Now, CancellationToken.None);
        }

        await using var check = Context();
        var row = await check.AlertDeliveries.SingleAsync();
        Assert.Equal("failed: HTTP 400", row.Outcome);
        Assert.Equal(Now, row.ClaimedAt);
    }

    [PostgresFact]
    public async Task Mute_is_one_row_that_a_new_process_reads_back()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Null(await store.MutedUntilAsync(CancellationToken.None));
            await store.SetMutedUntilAsync(Now + Duration.FromHours(1), Now, CancellationToken.None);
            await store.SetMutedUntilAsync(Now + Duration.FromHours(2), Now, CancellationToken.None);
        }

        await using (var restarted = Context())
        {
            var store = new DatabaseAlertStore(restarted);
            Assert.Equal(Now + Duration.FromHours(2), await store.MutedUntilAsync(CancellationToken.None));
            await store.SetMutedUntilAsync(null, Now, CancellationToken.None);
        }

        await using var cleared = Context();
        Assert.Null(await new DatabaseAlertStore(cleared).MutedUntilAsync(CancellationToken.None));
        Assert.Equal(1, await cleared.AlertMutes.CountAsync());
    }

    [PostgresFact]
    public async Task Settings_are_one_row_that_a_new_process_reads_back_whole()
    {
        var first = new AlertSettings(45, 20, "", 15, 3, 24, true, "", []);
        var second = new AlertSettings(
            120, 30, "siren", 5, 1, 72, false, "Asia/Amman", ["neb@work.example", "neb@home.example"], 1, "bike", "notification", 240,
            "beacon", 30);

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Null(await store.SettingsAsync(CancellationToken.None));
            await store.SaveSettingsAsync(first, Now, CancellationToken.None);
            await store.SaveSettingsAsync(second, Now + Duration.FromMinutes(1), CancellationToken.None);
        }

        await using var restarted = Context();
        var read = await new DatabaseAlertStore(restarted).SettingsAsync(CancellationToken.None);
        Assert.NotNull(read);
        Assert.Equal(second with { OwnerEmails = read.OwnerEmails }, read);
        Assert.Equal(["neb@work.example", "neb@home.example"], read.OwnerEmails);
        Assert.Equal(1, await restarted.AlertSettings.CountAsync());
        Assert.Equal(Now + Duration.FromMinutes(1), (await restarted.AlertSettings.SingleAsync()).UpdatedAt);
    }

    [PostgresFact]
    public async Task Skip_and_undo_are_rows_and_skipping_twice_is_one_row()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SkipAsync("a", Start, Now, CancellationToken.None);
            await store.SkipAsync("a", Start, Now, CancellationToken.None);
            await store.SkipAsync("b", Start, Now, CancellationToken.None);
            await store.UnskipAsync("b", CancellationToken.None);
            await store.UnskipAsync("never-skipped", CancellationToken.None);
        }

        await using var restarted = Context();
        var again = new DatabaseAlertStore(restarted);
        Assert.True(await again.IsSkippedAsync("a", CancellationToken.None));
        Assert.False(await again.IsSkippedAsync("b", CancellationToken.None));
        Assert.Equal(["a"], (await again.SkippedAsync(CancellationToken.None)).Order());
    }

    [PostgresFact]
    public async Task Pruning_removes_what_is_long_past_and_keeps_the_rest()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.TryClaimAsync("old", Start - Duration.FromDays(30), Now - Duration.FromDays(30), CancellationToken.None);
            await store.TryClaimAsync("new", Start, Now, CancellationToken.None);
            await store.SkipAsync("old", Start - Duration.FromDays(30), Now - Duration.FromDays(30), CancellationToken.None);
            await store.SkipAsync("new", Start, Now, CancellationToken.None);

            await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
        }

        await using var check = Context();
        Assert.Equal(["new"], await check.AlertDeliveries.Select(row => row.OccurrenceKey).ToListAsync());
        Assert.Equal(["new"], await check.AlertSkips.Select(row => row.OccurrenceKey).ToListAsync());
    }

    [PostgresFact]
    public async Task A_row_saved_before_the_notification_columns_existed_reads_back_sending_nothing_for_unmarked_events()
    {
        // What the previous release writes, and what the row held before the
        // migration: none of the three new columns.
        await using (var context = Context())
        {
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertSettings" ("Id", "RepeatSeconds", "StopAfterMinutes", "Sound",
                     "DefaultLeadMinutes", "PollMinutes", "LookaheadHours", "IncludeAllDay", "TimeZone", "OwnerEmails", "UpdatedAt")
                 VALUES (1, 30, 20, 'persistent', 15, 5, 48, false, '', {Array.Empty<string>()}, {Now})
                 """);
        }

        await using var check = Context();
        var read = await new DatabaseAlertStore(check).SettingsAsync(CancellationToken.None);

        Assert.NotNull(read);
        Assert.Equal((30, 20, "persistent"), (read.RepeatSeconds, read.StopAfterMinutes, read.Sound));
        Assert.Equal(0, read.NotificationPriority);
        Assert.Equal("", read.NotificationSound);
        Assert.Equal(AlertTypes.None, read.DefaultType);
    }

    [PostgresFact]
    public async Task An_events_type_is_one_row_per_uid_replaced_in_place_and_removed_by_default()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Null(await store.EventTypeAsync("standup@google.com", CancellationToken.None));
            await store.SetEventTypeAsync("standup@google.com", AlertTypes.Alarm, Now, CancellationToken.None);
            await store.SetEventTypeAsync("standup@google.com", AlertTypes.Notification, Now, CancellationToken.None);
            await store.SetEventTypeAsync("review@google.com", AlertTypes.None, Now, CancellationToken.None);
            await store.SetEventTypeAsync("drill@google.com", AlertTypes.Alarm, Now, CancellationToken.None);
            await store.SetEventTypeAsync("drill@google.com", null, Now, CancellationToken.None);
            await store.SetEventTypeAsync("never-set@google.com", null, Now, CancellationToken.None);
        }

        await using var restarted = Context();
        var again = new DatabaseAlertStore(restarted);
        Assert.Equal(AlertTypes.Notification, await again.EventTypeAsync("standup@google.com", CancellationToken.None));
        Assert.Null(await again.EventTypeAsync("drill@google.com", CancellationToken.None));
        var all = await again.EventTypesAsync(CancellationToken.None);
        Assert.Equal(["review@google.com", "standup@google.com"], all.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(AlertTypes.None, all["review@google.com"]);
    }

    [PostgresFact]
    public async Task A_kept_lead_is_one_row_per_key_replaced_in_place_and_forgotten_like_a_type()
    {
        var longAgo = Now - Duration.FromDays(61);
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.Empty(await store.EventLeadsAsync(CancellationToken.None));
            await store.SetEventLeadAsync("farewell@army.mil", 10, longAgo, CancellationToken.None);
            await store.SetEventLeadAsync("farewell@army.mil", 30, longAgo, CancellationToken.None);
            await store.SetEventLeadAsync("daily@army.mil|20261028T140000Z", 45, longAgo, CancellationToken.None);
            await store.SetEventLeadAsync("gone@army.mil", 5, longAgo, CancellationToken.None);
            await store.SeenEventsAsync(["farewell@army.mil"], Now, Now - Duration.FromDays(60), CancellationToken.None);
        }

        await using var restarted = Context();
        var leads = await new DatabaseAlertStore(restarted).EventLeadsAsync(CancellationToken.None);
        Assert.Equal(["farewell@army.mil"], leads.Keys);
        Assert.Equal(30, leads["farewell@army.mil"]);
    }

    [PostgresFact]
    public async Task A_choice_for_an_event_still_in_the_feed_is_kept_and_one_gone_for_sixty_days_is_forgotten()
    {
        var longAgo = Now - Duration.FromDays(61);
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.SetEventTypeAsync("still-there@google.com", AlertTypes.Alarm, longAgo, CancellationToken.None);
            await store.SetEventTypeAsync("deleted@google.com", AlertTypes.Alarm, longAgo, CancellationToken.None);
            await store.SetEventTypeAsync("recent@google.com", AlertTypes.Alarm, Now - Duration.FromDays(3), CancellationToken.None);

            await store.SeenEventsAsync(["still-there@google.com", "unchosen@google.com"], Now, Now - Duration.FromDays(60), CancellationToken.None);
        }

        await using var check = Context();
        var rows = await check.AlertEventTypes.OrderBy(row => row.EventId).ToListAsync();
        Assert.Equal(["recent@google.com", "still-there@google.com"], rows.Select(row => row.EventId));
        Assert.Equal(Now, rows[1].LastSeenAt);
        Assert.Equal(longAgo, rows[1].UpdatedAt);
    }

    [PostgresFact]
    public async Task An_acknowledgement_is_one_row_per_occurrence_and_the_first_one_stands()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            Assert.False(await store.IsAcknowledgedAsync("k", CancellationToken.None));
            Assert.True(await store.AcknowledgeAsync("k", Start, "phone", Now, CancellationToken.None));
            Assert.False(await store.AcknowledgeAsync("k", Start, "browser", Now + Duration.FromMinutes(1), CancellationToken.None));
        }

        await using var restarted = Context();
        var again = new DatabaseAlertStore(restarted);
        Assert.True(await again.IsAcknowledgedAsync("k", CancellationToken.None));
        Assert.Equal(new AlertAcknowledgement(Now, "phone"), (await again.AcknowledgementsAsync(CancellationToken.None))["k"]);
        Assert.Equal(1, await restarted.AlertAcknowledgements.CountAsync());
    }

    [PostgresFact]
    public async Task Two_acknowledgements_at_the_same_moment_store_one_and_only_one_is_first()
    {
        var contexts = Enumerable.Range(0, 6).Select(_ => Context()).ToList();
        try
        {
            var firsts = await Task.WhenAll(contexts.Select(context =>
                new DatabaseAlertStore(context).AcknowledgeAsync("k", Start, "phone", Now, CancellationToken.None)));
            Assert.Equal(1, firsts.Count(first => first));
        }
        finally
        {
            foreach (var context in contexts) await context.DisposeAsync();
        }
    }

    [PostgresFact]
    public async Task The_receipt_is_kept_with_the_outcome_and_one_that_is_not_letters_and_digits_is_dropped()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.TryClaimAsync("a", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("a", "sent", Now, CancellationToken.None, "abcdefghij0123456789abcdefghij");
            await store.TryClaimAsync("b", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("b", "sent", Now, CancellationToken.None, "../../x");
        }

        await using var check = Context();
        var store2 = new DatabaseAlertStore(check);
        Assert.Equal(new AlertDelivery(Start, "sent", "abcdefghij0123456789abcdefghij"), await store2.DeliveryAsync("a", CancellationToken.None));
        Assert.Null((await store2.DeliveryAsync("b", CancellationToken.None))!.Receipt);
        Assert.Null(await store2.DeliveryAsync("never", CancellationToken.None));
    }

    [PostgresFact]
    public async Task A_receipt_finds_the_occurrence_it_was_sent_for()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.TryClaimAsync("a", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("a", "sent", Now, CancellationToken.None, "abcdefghij0123456789abcdefghij");
            await store.TryClaimAsync("b", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("b", "sent", Now, CancellationToken.None);
        }

        await using var check = Context();
        var store2 = new DatabaseAlertStore(check);
        Assert.Equal(
            new ReceiptDelivery("a", Start),
            await store2.DeliveryByReceiptAsync("abcdefghij0123456789abcdefghij", CancellationToken.None));
        Assert.Null(await store2.DeliveryByReceiptAsync("zzzzzzzzzz0123456789abcdefghij", CancellationToken.None));
    }

    /// <summary>
    /// Pushover's callback names the receipt alone, so one delivery holds it.
    /// On 2026-10-09 two deliveries held "development1", one per app start,
    /// and the callback found the older, acknowledged one.
    /// </summary>
    [PostgresFact]
    public async Task A_receipt_recorded_again_belongs_to_the_newest_delivery()
    {
        const string receipt = "abcdefghij0123456789abcdefghij";
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.TryClaimAsync("a", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("a", "sent", Now, CancellationToken.None, receipt);
            await store.TryClaimAsync("b", Start, Now, CancellationToken.None);
            await store.RecordOutcomeAsync("b", "sent", Now, CancellationToken.None, receipt);
        }

        await using var check = Context();
        var store2 = new DatabaseAlertStore(check);
        Assert.Equal(new ReceiptDelivery("b", Start), await store2.DeliveryByReceiptAsync(receipt, CancellationToken.None));
        Assert.Null((await store2.DeliveryAsync("a", CancellationToken.None))!.Receipt);
        Assert.Equal(1, await check.AlertDeliveries.CountAsync(delivery => delivery.Receipt == receipt));
    }

    [PostgresFact]
    public async Task A_held_ring_is_a_row_held_once_forgotten_with_its_routine_and_pruned_with_the_claims()
    {
        var routine = Guid.NewGuid();
        var other = Guid.NewGuid();
        var first = new RoutineRing("routine:a:2026-10-28T12:00", routine, "Meds", Now, Now + Duration.FromHours(3));
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.HoldRingsAsync([first], CancellationToken.None);
            // Held again with another label: the first stays.
            await store.HoldRingsAsync([first with { Label = "Gym" }], CancellationToken.None);
            await store.HoldRingsAsync(
                [new RoutineRing("routine:b:2026-10-28T12:00", other, "Old", Now - Duration.FromDays(30), Now - Duration.FromDays(30))],
                CancellationToken.None);
        }

        await using (var check = Context())
        {
            var store = new DatabaseAlertStore(check);
            Assert.Equal(first, (await store.HeldRingsAsync(CancellationToken.None)).Single(ring => ring.RoutineId == routine));

            await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
            Assert.Equal([first], await store.HeldRingsAsync(CancellationToken.None));

            await store.ForgetHeldRingsAsync(routine, CancellationToken.None);
            Assert.Empty(await store.HeldRingsAsync(CancellationToken.None));
        }
    }

    [PostgresFact]
    public async Task Pruning_forgets_old_acknowledgements_with_the_claims_and_skips()
    {
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.AcknowledgeAsync("old", Start - Duration.FromDays(30), "phone", Now - Duration.FromDays(30), CancellationToken.None);
            await store.AcknowledgeAsync("new", Start, "browser", Now, CancellationToken.None);

            await store.PruneAsync(Now - Duration.FromDays(14), CancellationToken.None);
        }

        await using var check = Context();
        Assert.Equal(["new"], await check.AlertAcknowledgements.Select(row => row.OccurrenceKey).ToListAsync());
    }

    [PostgresFact]
    public async Task A_row_saved_before_the_backup_delay_existed_reads_back_with_no_delay()
    {
        await using (var context = Context())
        {
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertSettings" ("Id", "RepeatSeconds", "StopAfterMinutes", "Sound",
                     "DefaultLeadMinutes", "PollMinutes", "LookaheadHours", "IncludeAllDay", "TimeZone", "OwnerEmails",
                     "NotificationPriority", "NotificationSound", "DefaultType", "UpdatedAt")
                 VALUES (1, 30, 20, 'persistent', 15, 5, 48, false, '', {Array.Empty<string>()}, 0, '', 'none', {Now})
                 """);
        }

        await using var check = Context();
        Assert.Equal(0, (await new DatabaseAlertStore(check).SettingsAsync(CancellationToken.None))!.BackupDelaySeconds);
    }

    [PostgresFact]
    public async Task A_created_event_is_kept_once_read_back_soonest_first_by_a_new_process_and_forgotten_by_uid()
    {
        var later = new CreatedAlertEvent("later@google.com", "Later", null, Start + Duration.FromHours(2), Start + Duration.FromHours(3), 0, false);
        var dentist = new CreatedAlertEvent("dentist@google.com", "Dentist", "Main St", Start, Start + Duration.FromMinutes(30), 20, true);
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.AddCreatedEventAsync(later, Now, CancellationToken.None);
            await store.AddCreatedEventAsync(dentist, Now, CancellationToken.None);
            // A retry of the same create, on this replica or another, keeps one row.
            await store.AddCreatedEventAsync(dentist with { Title = "Changed" }, Now, CancellationToken.None);
        }

        await using (var check = Context())
        {
            var store = new DatabaseAlertStore(check);
            Assert.Equal([dentist, later], await store.CreatedEventsAsync(CancellationToken.None));
            await store.ForgetCreatedEventsAsync(["dentist@google.com", "unknown@google.com"], CancellationToken.None);
        }

        await using var after = Context();
        Assert.Equal([later], await new DatabaseAlertStore(after).CreatedEventsAsync(CancellationToken.None));
    }

    [PostgresFact]
    public async Task An_edit_and_a_deletion_are_rows_every_replica_reads_back_whole_and_forgets_by_id()
    {
        var edit = new AlertEventChange(
            Guid.NewGuid(), "daily@google.com", Series: true, Start, Deleted: false, "Daily sync", LocationSet: true, null,
            Start + Duration.FromMinutes(90), Start + Duration.FromMinutes(120), 30, 20, "America/New_York", Now,
            AlertAt: Start + Duration.FromMinutes(70), Reminder: true, Critical: true, Recurring: true, PickedLocation: "Room 2");
        var deletion = new AlertEventChange(
            Guid.NewGuid(), "standup@google.com", Series: false, Start, Deleted: true, null, false, null, null, null, null, null, null,
            Now + Duration.FromSeconds(1));

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.AddEventChangeAsync(deletion, CancellationToken.None);
            await store.AddEventChangeAsync(edit, CancellationToken.None);
        }

        await using (var check = Context())
        {
            var store = new DatabaseAlertStore(check);
            // Oldest first, every field as written.
            Assert.Equal([edit, deletion], await store.EventChangesAsync(CancellationToken.None));
            await store.ForgetEventChangesAsync([edit.Id, Guid.NewGuid()], CancellationToken.None);
        }

        await using var after = Context();
        Assert.Equal([deletion], await new DatabaseAlertStore(after).EventChangesAsync(CancellationToken.None));
    }

    [PostgresFact]
    public async Task An_edit_of_a_kept_created_event_rewrites_its_row_and_a_gone_row_stays_gone()
    {
        var dentist = new CreatedAlertEvent("dentist@google.com", "Dentist", "Main St", Start, Start + Duration.FromMinutes(30), 20, true);
        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            await store.AddCreatedEventAsync(dentist, Now, CancellationToken.None);
            await store.UpdateCreatedEventAsync(
                dentist with { Title = "Dentist moved", Location = null, StartsAt = Start + Duration.FromHours(1), EndsAt = Start + Duration.FromHours(2), LeadMinutes = 5 },
                CancellationToken.None);
            await store.UpdateCreatedEventAsync(dentist with { EventId = "gone@google.com" }, CancellationToken.None);
        }

        await using var check = Context();
        var row = Assert.Single(await new DatabaseAlertStore(check).CreatedEventsAsync(CancellationToken.None));
        Assert.Equal(
            dentist with { Title = "Dentist moved", Location = null, StartsAt = Start + Duration.FromHours(1), EndsAt = Start + Duration.FromHours(2), LeadMinutes = 5 },
            row);
    }

    [PostgresFact]
    public async Task A_row_saved_at_priority_0_before_the_migration_reads_back_as_an_alarm_that_repeats()
    {
        using var database = new TestDatabase("alertsmigrate");
        SchedulingDbContext Fresh() =>
            new(new DbContextOptionsBuilder<SchedulingDbContext>()
                .UseNpgsql(database.ConnectionString, npgsql => npgsql.UseNodaTime())
                .Options);

        await using (var context = Fresh())
        {
            // The schema the previous release ran on, and a row it saved with
            // the alarm set to ring once.
            await context.GetService<IMigrator>().MigrateAsync("20260928220345_AlertDevices");
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertSettings" ("Id", "Priority", "RepeatSeconds", "StopAfterMinutes", "Sound",
                     "DefaultLeadMinutes", "PollMinutes", "LookaheadHours", "IncludeAllDay", "TimeZone", "OwnerEmails",
                     "NotificationPriority", "NotificationSound", "DefaultType", "BackupDelaySeconds", "UpdatedAt")
                 VALUES (1, 0, 45, 20, 'bike', 15, 5, 48, false, '', {Array.Empty<string>()}, 1, '', 'none', 0, {Now})
                 """);
        }

        await using (var context = Fresh())
        {
            await context.Database.MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }

        await using var check = Fresh();
        var read = (await new DatabaseAlertStore(check).SettingsAsync(CancellationToken.None))!;
        Assert.Equal(new PushoverDelivery(2, 45, 1200, "bike"), read.AlarmDelivery);
        Assert.Equal(1, read.NotificationPriority);
        var columns = await check.Database
            .SqlQuery<string>($"""SELECT column_name AS "Value" FROM information_schema.columns WHERE table_name = 'AlertSettings'""")
            .ToListAsync();
        Assert.DoesNotContain("Priority", columns);
        Assert.Contains("NotificationPriority", columns);
    }

    [PostgresFact]
    public async Task The_saved_row_gets_the_phones_default_sound_and_snooze_from_the_migration_and_keeps_the_rest()
    {
        using var database = new TestDatabase("alertsphone");
        SchedulingDbContext Fresh() =>
            new(new DbContextOptionsBuilder<SchedulingDbContext>()
                .UseNpgsql(database.ConnectionString, npgsql => npgsql.UseNodaTime())
                .Options);

        await using (var context = Fresh())
        {
            // The schema the previous release ran on, and a row it saved.
            await context.GetService<IMigrator>().MigrateAsync("20260930181237_AlertEventChanges");
            await context.Database.ExecuteSqlAsync(
                $"""
                 INSERT INTO "AlertSettings" ("Id", "RepeatSeconds", "StopAfterMinutes", "Sound",
                     "DefaultLeadMinutes", "PollMinutes", "LookaheadHours", "IncludeAllDay", "TimeZone", "OwnerEmails",
                     "NotificationPriority", "NotificationSound", "DefaultType", "BackupDelaySeconds", "UpdatedAt")
                 VALUES (1, 45, 20, 'bike', 15, 5, 48, true, 'Asia/Amman', {new[] { "neb@work.example" }}, 1, 'siren', 'notification', 120, {Now})
                 """);
        }

        await using (var context = Fresh())
        {
            await context.Database.MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }

        await using var check = Fresh();
        var read = (await new DatabaseAlertStore(check).SettingsAsync(CancellationToken.None))!;
        Assert.Equal(
            new AlertSettings(45, 20, "bike", 15, 5, 48, true, "Asia/Amman", read.OwnerEmails, 1, "siren", "notification", 120, "default", 9),
            read);
        Assert.Equal(["neb@work.example"], read.OwnerEmails);
    }

    [PostgresFact]
    public async Task Receipts_held_twice_before_the_migration_stay_with_the_newest_delivery()
    {
        using var database = new TestDatabase("alertsreceipts");
        SchedulingDbContext Fresh() =>
            new(new DbContextOptionsBuilder<SchedulingDbContext>()
                .UseNpgsql(database.ConnectionString, npgsql => npgsql.UseNodaTime())
                .Options);

        await using (var context = Fresh())
        {
            // The schema before the index was unique, and the pairs a
            // development database holds from two app starts.
            await context.GetService<IMigrator>().MigrateAsync("20261003065623_RoutineRingsAndPushoverAck");
            foreach (var (key, minutes, receipt) in new[]
                     {
                         ("drill-1-first", 0, "development1"), ("drill-1-second", 5, "development1"),
                         ("drill-2-first", 0, "development2"), ("drill-2-second", 5, "development2"),
                         ("drill-2-third", 10, "development2"), ("alone", 0, "development3")
                     })
            {
                var claimed = Now + Duration.FromMinutes(minutes);
                await context.Database.ExecuteSqlAsync(
                    $"""
                     INSERT INTO "AlertDeliveries" ("OccurrenceKey", "StartsAt", "ClaimedAt", "Outcome", "Receipt")
                     VALUES ({key}, {Start}, {claimed}, 'sent', {receipt})
                     """);
            }
        }

        await using (var context = Fresh())
        {
            await context.Database.MigrateAsync();
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }

        await using var check = Fresh();
        var store = new DatabaseAlertStore(check);
        Assert.Equal(new ReceiptDelivery("drill-1-second", Start), await store.DeliveryByReceiptAsync("development1", CancellationToken.None));
        Assert.Equal(new ReceiptDelivery("drill-2-third", Start), await store.DeliveryByReceiptAsync("development2", CancellationToken.None));
        Assert.Equal(new ReceiptDelivery("alone", Start), await store.DeliveryByReceiptAsync("development3", CancellationToken.None));
        Assert.Equal(3, await check.AlertDeliveries.CountAsync(delivery => delivery.Receipt != null));
    }

    [PostgresFact]
    public async Task The_previous_releases_save_still_runs_on_the_new_schema_and_leaves_the_phone_fields_alone()
    {
        // The previous release's upsert names neither phone column.
        FormattableString PreviousSave(int repeat) =>
            $"""
             INSERT INTO "AlertSettings" ("Id", "RepeatSeconds", "StopAfterMinutes", "Sound",
                 "DefaultLeadMinutes", "PollMinutes", "LookaheadHours", "IncludeAllDay", "TimeZone", "OwnerEmails",
                 "NotificationPriority", "NotificationSound", "DefaultType", "BackupDelaySeconds", "UpdatedAt")
             VALUES (1, {repeat}, 20, '', 15, 5, 48, false, '', {Array.Empty<string>()}, 0, '', 'none', 0, {Now})
             ON CONFLICT ("Id") DO UPDATE SET "RepeatSeconds" = EXCLUDED."RepeatSeconds", "UpdatedAt" = EXCLUDED."UpdatedAt"
             """;

        await using (var context = Context())
        {
            await context.Database.ExecuteSqlAsync(PreviousSave(45));
        }

        await using (var context = Context())
        {
            var store = new DatabaseAlertStore(context);
            var read = (await store.SettingsAsync(CancellationToken.None))!;
            Assert.Equal(("default", 9), (read.PhoneSound, read.PhoneSnoozeMinutes));
            await store.SaveSettingsAsync(read with { PhoneSound = "pulse", PhoneSnoozeMinutes = 3 }, Now, CancellationToken.None);
            await context.Database.ExecuteSqlAsync(PreviousSave(90));
        }

        await using var check = Context();
        var after = (await new DatabaseAlertStore(check).SettingsAsync(CancellationToken.None))!;
        Assert.Equal((90, "pulse", 3), (after.RepeatSeconds, after.PhoneSound, after.PhoneSnoozeMinutes));
    }

    public void Dispose() => _database?.Dispose();
}
