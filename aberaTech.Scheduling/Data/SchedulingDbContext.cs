using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using aberaTech.Scheduling.Alerts;
using aberaTech.Scheduling.Asks;
using aberaTech.Scheduling.Outbox;

namespace aberaTech.Scheduling.Data;

public class SchedulingDbContext(DbContextOptions<SchedulingDbContext> options)
    : DbContext(options), IDataProtectionKeyContext
{
    /// <summary>
    /// Data protection keys, kept in the database rather than on the container's
    /// filesystem.
    /// </summary>
    /// <remarks>
    /// A container app revision has no durable disk, so the default key ring is
    /// regenerated on every restart — and anything encrypted with the old keys,
    /// which here means the host's Google refresh token, becomes permanently
    /// unreadable. Persisting the keys alongside the data they protect is what
    /// makes "connect your calendar once" true rather than "reconnect after
    /// every deploy".
    /// </remarks>
    public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();

    public DbSet<AvailabilityRuleRecord> AvailabilityRules => Set<AvailabilityRuleRecord>();

    public DbSet<Appointment> Appointments => Set<Appointment>();

    public DbSet<BookingLink> BookingLinks => Set<BookingLink>();

    public DbSet<QueueSession> QueueSessions => Set<QueueSession>();

    public DbSet<QueueEntryRecord> QueueEntries => Set<QueueEntryRecord>();

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    public DbSet<HostCalendarCredential> HostCalendarCredentials => Set<HostCalendarCredential>();

    public DbSet<SmsOptOut> SmsOptOuts => Set<SmsOptOut>();

    public DbSet<AdminSessionVersion> AdminSessions => Set<AdminSessionVersion>();

    /// <summary>What Claude sessions need the owner to do. Asks/NebAsks.cs.</summary>
    public DbSet<NebAskRecord> NebAsks => Set<NebAskRecord>();

    /// <summary>The calendar alerts' mute switch, skips, send claims and settings. Alerts/AlertRecords.cs.</summary>
    public DbSet<AlertMuteRecord> AlertMutes => Set<AlertMuteRecord>();

    public DbSet<AlertSkipRecord> AlertSkips => Set<AlertSkipRecord>();

    public DbSet<AlertDeliveryRecord> AlertDeliveries => Set<AlertDeliveryRecord>();

    public DbSet<AlertSettingsRecord> AlertSettings => Set<AlertSettingsRecord>();

    public DbSet<AlertEventTypeRecord> AlertEventTypes => Set<AlertEventTypeRecord>();

    public DbSet<AlertTypeRuleRecord> AlertTypeRules => Set<AlertTypeRuleRecord>();

    /// <summary>The leads kept here for events someone else organized.</summary>
    public DbSet<AlertEventLeadRecord> AlertEventLeads => Set<AlertEventLeadRecord>();

    /// <summary>Notifications of event occurrences moved later by Delay, by notification key.</summary>
    public DbSet<AlertNotificationDelayRecord> AlertNotificationDelays => Set<AlertNotificationDelayRecord>();

    /// <summary>Each event's time to leave, mode, and whether its reminders are its own, by event id.</summary>
    public DbSet<AlertEventChoiceRecord> AlertEventChoices => Set<AlertEventChoiceRecord>();

    /// <summary>The phones paired on /alerts, by the hash of their tokens.</summary>
    public DbSet<AlertDeviceRecord> AlertDevices => Set<AlertDeviceRecord>();

    public DbSet<AlertAcknowledgementRecord> AlertAcknowledgements => Set<AlertAcknowledgementRecord>();

    public DbSet<AlertPushStateRecord> AlertPushStates => Set<AlertPushStateRecord>();

    /// <summary>Events created on /alerts, until Google's iCal feed carries them.</summary>
    public DbSet<AlertCreatedEventRecord> AlertCreatedEvents => Set<AlertCreatedEventRecord>();

    /// <summary>Edits and deletions made on /alerts that the feed may not show yet.</summary>
    public DbSet<AlertEventChangeRecord> AlertEventChanges => Set<AlertEventChangeRecord>();

    /// <summary>Routine alarms, rung by the paired phone. At most <see cref="Alerts.AlertRoutines.MaxRoutines"/>.</summary>
    public DbSet<AlertRoutineRecord> AlertRoutines => Set<AlertRoutineRecord>();

    /// <summary>The steps of the routine alarms. At most <see cref="Alerts.AlertRoutines.MaxSteps"/> each.</summary>
    public DbSet<AlertRoutineStepRecord> AlertRoutineSteps => Set<AlertRoutineStepRecord>();

    /// <summary>Date ranges a routine alarm rings at another time, or not at all. At most <see cref="Alerts.AlertRoutines.MaxExceptions"/> each.</summary>
    public DbSet<AlertRoutineExceptionRecord> AlertRoutineExceptions => Set<AlertRoutineExceptionRecord>();

    /// <summary>Steps checked off, with notes and photos. Kept 14 days.</summary>
    public DbSet<AlertRoutineCompletionRecord> AlertRoutineCompletions => Set<AlertRoutineCompletionRecord>();

    public DbSet<AlertRoutineOutcomeRecord> AlertRoutineOutcomes => Set<AlertRoutineOutcomeRecord>();

    public DbSet<AlertRoutineDelayRecord> AlertRoutineDelays => Set<AlertRoutineDelayRecord>();

    public DbSet<CloudRoutineFireRecord> CloudRoutineFires => Set<CloudRoutineFireRecord>();

    /// <summary>Rings of routine alarms that were ringing when the routine was edited. Kept until they stop.</summary>
    public DbSet<AlertHeldRingRecord> AlertHeldRings => Set<AlertHeldRingRecord>();

    /// <summary>Countdowns, shown on /dates and the paired phone. At most <see cref="Alerts.AlertCountdowns.MaxCountdowns"/>.</summary>
    public DbSet<AlertCountdownRecord> AlertCountdowns => Set<AlertCountdownRecord>();

    /// <summary>One-time codes from Google sign-ins the aberaTech app started. Live 2 minutes.</summary>
    public DbSet<AppAccess.AppSignInCodeRecord> AppSignInCodes => Set<AppAccess.AppSignInCodeRecord>();

    /// <summary>Signed-in aberaTech apps, one per phone and person.</summary>
    public DbSet<AppAccess.AppSessionRecord> AppSessions => Set<AppAccess.AppSessionRecord>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        builder.Entity<AppAccess.AppSignInCodeRecord>(entity =>
        {
            entity.HasKey(code => code.Id);
            entity.Property(code => code.Id).ValueGeneratedNever();
            entity.Property(code => code.CodeHash).IsRequired();
            // The exchange looks a code up by its hash.
            entity.HasIndex(code => code.CodeHash).IsUnique();
            entity.Property(code => code.Challenge).HasMaxLength(64).IsRequired();
            entity.Property(code => code.Person).HasMaxLength(40).IsRequired();
            // Expired codes are swept by date.
            entity.HasIndex(code => code.ExpiresAt);
        });

        builder.Entity<AppAccess.AppSessionRecord>(entity =>
        {
            entity.HasKey(session => session.Id);
            entity.Property(session => session.Id).ValueGeneratedNever();
            entity.Property(session => session.TokenHash).IsRequired();
            // Every request with a token looks it up by its hash.
            entity.HasIndex(session => session.TokenHash).IsUnique();
            entity.Property(session => session.Person).HasMaxLength(40).IsRequired();
            entity.Property(session => session.Device).HasMaxLength(60).IsRequired();
        });

        builder.HasPostgresExtension("btree_gist");

        builder.Entity<AvailabilityRuleRecord>(entity =>
        {
            entity.HasKey(rule => rule.Id);
            entity.Property(rule => rule.ZoneId).HasMaxLength(64).IsRequired();
        });

        builder.Entity<Appointment>(entity =>
        {
            entity.HasKey(appointment => appointment.Id);
            entity.Property(appointment => appointment.DisplayName).HasMaxLength(120).IsRequired();
            entity.Property(appointment => appointment.PhoneE164).HasMaxLength(16).IsRequired();
            entity.Property(appointment => appointment.BookedZoneId).HasMaxLength(64).IsRequired();
            entity.Property(appointment => appointment.Email).HasMaxLength(254);
            entity.Property(appointment => appointment.GoogleEventId).HasMaxLength(1024);

            // Reading the agenda is always "what is on between these two
            // instants", so the index matches the query rather than the key.
            entity.HasIndex(appointment => new { appointment.StartsAt, appointment.EndsAt });
        });

        builder.Entity<BookingLink>(entity =>
        {
            entity.HasKey(link => link.Id);
            entity.Property(link => link.Name).HasMaxLength(120).IsRequired();
            entity.Property(link => link.KeyHash).HasMaxLength(64);

            // No length cap, as for the calendar token: the ciphertext's size
            // is the protection format's to decide.

            // Every page load with a link looks its key up by hash.
            entity
                .HasIndex(link => link.KeyHash)
                .IsUnique()
                .HasFilter("\"KeyHash\" IS NOT NULL");

            // One default. Two would make which rules plain /schedule shows
            // depend on row order.
            entity
                .HasIndex(link => link.IsDefault)
                .IsUnique()
                .HasFilter("\"IsDefault\"");
        });

        builder.Entity<QueueSession>(entity =>
        {
            entity.HasKey(session => session.Id);
            entity.Property(session => session.Name).HasMaxLength(120).IsRequired();
            entity
                .HasMany(session => session.Entries)
                .WithOne(record => record.Session!)
                .HasForeignKey(record => record.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<QueueEntryRecord>(entity =>
        {
            entity.HasKey(record => record.Id);
            entity.Property(record => record.DisplayName).HasMaxLength(120).IsRequired();
            entity.Property(record => record.PhoneE164).HasMaxLength(16).IsRequired();

            // Two people cannot hold the same place in the same queue. Enforced
            // here rather than by reading the current maximum and adding one,
            // which races the moment two people press join together.
            entity
                .HasIndex(record => new { record.SessionId, record.Position })
                .IsUnique();

            // The dispatcher and the queue view both filter on state within a
            // session, and a busy afternoon reads this far more than it writes.
            entity.HasIndex(record => new { record.SessionId, record.State });
        });

        builder.Entity<SmsOptOut>(entity =>
        {
            entity.HasKey(optOut => optOut.Id);
            entity.Property(optOut => optOut.PhoneE164).HasMaxLength(16).IsRequired();
            entity.Property(optOut => optOut.Reason).HasMaxLength(200).IsRequired();

            // One row per number. Recording the same opt-out twice would make
            // "is this number suppressed" a question about row counts.
            entity.HasIndex(optOut => optOut.PhoneE164).IsUnique();
        });

        builder.Entity<AdminSessionVersion>(entity =>
        {
            // The key is the lookup: one indexed read per signed-in request.
            entity.HasKey(session => session.Email);
            entity.Property(session => session.Email).HasMaxLength(320);
        });

        builder.Entity<HostCalendarCredential>(entity =>
        {
            entity.HasKey(credential => credential.Id);
            entity.Property(credential => credential.CalendarId).HasMaxLength(320).IsRequired();
            entity.Property(credential => credential.ConnectedEmail).HasMaxLength(320).IsRequired();
            entity.Property(credential => credential.GrantedScopes).HasMaxLength(2048).IsRequired();

            // No length cap on the protected token: the ciphertext is longer
            // than the token and grows if the protection payload format ever
            // changes, and a truncating column would corrupt it silently.
            entity.Property(credential => credential.ProtectedRefreshToken).IsRequired();
        });

        builder.Entity<NebAskRecord>(entity =>
        {
            entity.HasKey(ask => ask.Id);
            entity.Property(ask => ask.Id).ValueGeneratedNever();
            entity.Property(ask => ask.Session).HasMaxLength(NebAsk.MaxSession).IsRequired();
            entity.Property(ask => ask.SessionId).HasMaxLength(NebAsk.MaxSessionId);
            entity.Property(ask => ask.Machine).HasMaxLength(NebAsk.MaxMachine).IsRequired();
            entity.Property(ask => ask.Action).HasMaxLength(NebAsk.MaxAction).IsRequired();
            entity.Property(ask => ask.Link).HasMaxLength(NebAsk.MaxLink);
            entity.Property(ask => ask.ClearedBy).HasMaxLength(16);
            entity.Property(ask => ask.Receipt).HasMaxLength(PushoverClient.MaxReceiptLength);
            entity.Property(ask => ask.SkipReason).HasMaxLength(NebAsk.MaxSkipReason);
            // The page and the sessions read the open asks.
            entity.HasIndex(ask => new { ask.ClearedAt, ask.ExpiresAt });
            entity.HasIndex(ask => ask.SessionId);
        });

        builder.Entity<AlertMuteRecord>(entity =>
        {
            entity.HasKey(mute => mute.Id);
            entity.Property(mute => mute.Id).ValueGeneratedNever();
        });

        builder.Entity<AlertSettingsRecord>(entity =>
        {
            entity.HasKey(settings => settings.Id);
            entity.Property(settings => settings.Id).ValueGeneratedNever();
            entity.Property(settings => settings.Sound).HasMaxLength(32).IsRequired();
            entity.Property(settings => settings.TimeZone).HasMaxLength(Alerts.AlertSettings.MaxTimeZoneLength).IsRequired();
            entity.Property(settings => settings.OwnerEmails).IsRequired();
            entity.Property(settings => settings.NotificationSound).HasMaxLength(32).IsRequired();
            // A row saved before the column existed sends nothing for an
            // unmarked event: the migration fills it with "none".
            entity.Property(settings => settings.DefaultType).HasMaxLength(AlertTypes.MaxLength).IsRequired()
                .HasDefaultValue(AlertTypes.None);
            // The same for the phone's two: the saved row reads the app's
            // defaults, and the previous release's insert, which names
            // neither column, gets them too.
            entity.Property(settings => settings.PhoneSound).HasMaxLength(Alerts.AlertSettings.MaxPhoneSoundLength).IsRequired()
                .HasDefaultValue(Alerts.AlertSettings.DefaultPhoneSound);
            entity.Property(settings => settings.PhoneSnoozeMinutes)
                .HasDefaultValue(Alerts.AlertSettings.DefaultPhoneSnoozeMinutes);
        });

        builder.Entity<AlertEventTypeRecord>(entity =>
        {
            entity.HasKey(choice => choice.EventId);
            entity.Property(choice => choice.EventId).HasMaxLength(AlertPlanner.MaxKeyLength);
            entity.Property(choice => choice.Type).HasMaxLength(AlertTypes.MaxLength).IsRequired();
            // The prune deletes by it.
            entity.HasIndex(choice => choice.LastSeenAt);
        });

        builder.Entity<AlertTypeRuleRecord>(entity =>
        {
            // The order is the key: a save replaces the whole list.
            entity.HasKey(rule => rule.Position);
            entity.Property(rule => rule.Position).ValueGeneratedNever();
            entity.Property(rule => rule.Field).HasMaxLength(16).IsRequired();
            entity.Property(rule => rule.Text).HasMaxLength(AlertTypeRuleBounds.MaxTextLength).IsRequired();
            entity.Property(rule => rule.Type).HasMaxLength(AlertTypes.MaxLength).IsRequired();
        });

        builder.Entity<AlertNotificationDelayRecord>(entity =>
        {
            entity.HasKey(delay => delay.NotificationKey);
            entity.Property(delay => delay.NotificationKey).HasMaxLength(AlertNotifications.MaxKeyLength);
            // The prune deletes by it.
            entity.HasIndex(delay => delay.StartsAt);
        });

        builder.Entity<AlertEventChoiceRecord>(entity =>
        {
            entity.HasKey(choice => choice.EventId);
            entity.Property(choice => choice.EventId).HasMaxLength(AlertPlanner.MaxKeyLength);
            entity.Property(choice => choice.Mode).HasMaxLength(EventModes.MaxLength);
            // The prune deletes by it.
            entity.HasIndex(choice => choice.LastSeenAt);
        });

        builder.Entity<AlertEventLeadRecord>(entity =>
        {
            entity.HasKey(lead => lead.Key);
            entity.Property(lead => lead.Key).HasMaxLength(AlertPlanner.MaxKeyLength);
            // The prune deletes by it.
            entity.HasIndex(lead => lead.LastSeenAt);
        });

        builder.Entity<AlertDeviceRecord>(entity =>
        {
            entity.HasKey(device => device.Id);
            entity.Property(device => device.Id).ValueGeneratedNever();
            entity.Property(device => device.Name).HasMaxLength(AlertDeviceTokens.MaxNameLength).IsRequired();
            entity.Property(device => device.TokenHash).IsRequired();
            // Every request with a token looks it up by its hash.
            entity.HasIndex(device => device.TokenHash).IsUnique();
            entity.Property(device => device.ApnsToken).HasMaxLength(ApnsPushTokens.MaxLength);
            entity.Property(device => device.ApnsEnvironment).HasMaxLength(ApnsPushTokens.MaxEnvironmentLength);
            entity.Property(device => device.TimeZone).HasMaxLength(AlertDeviceZones.MaxLength);
        });

        builder.Entity<AlertPushStateRecord>(entity =>
        {
            entity.HasKey(state => state.Id);
            entity.Property(state => state.Id).ValueGeneratedNever();
        });

        builder.Entity<AlertAcknowledgementRecord>(entity =>
        {
            entity.HasKey(acknowledgement => acknowledgement.OccurrenceKey);
            entity.Property(acknowledgement => acknowledgement.OccurrenceKey).HasMaxLength(AlertNotifications.MaxKeyLength);
            entity.Property(acknowledgement => acknowledgement.Via).HasMaxLength(16).IsRequired();
        });

        builder.Entity<AlertCreatedEventRecord>(entity =>
        {
            entity.HasKey(created => created.EventId);
            entity.Property(created => created.EventId).HasMaxLength(AlertPlanner.MaxKeyLength);
            entity.Property(created => created.Title).HasMaxLength(CreatedEvents.MaxTitleLength).IsRequired();
            entity.Property(created => created.Location).HasMaxLength(CreatedEvents.MaxLocationLength);
        });

        builder.Entity<AlertEventChangeRecord>(entity =>
        {
            entity.HasKey(change => change.Id);
            entity.Property(change => change.Id).ValueGeneratedNever();
            entity.Property(change => change.EventId).HasMaxLength(AlertPlanner.MaxKeyLength).IsRequired();
            entity.Property(change => change.Title).HasMaxLength(CreatedEvents.MaxTitleLength);
            entity.Property(change => change.Location).HasMaxLength(CreatedEvents.MaxLocationLength);
            entity.Property(change => change.PickedLocation).HasMaxLength(CreatedEvents.MaxLocationLength);
            entity.Property(change => change.TimeZone).HasMaxLength(Alerts.AlertSettings.MaxTimeZoneLength);
        });

        builder.Entity<AlertRoutineRecord>(entity =>
        {
            entity.HasKey(routine => routine.Id);
            entity.Property(routine => routine.Id).ValueGeneratedNever();
            entity.Property(routine => routine.Label).HasMaxLength(Alerts.AlertRoutines.MaxLabelLength).IsRequired();
            entity.Property(routine => routine.Days).IsRequired();
            // Defaults, so the release before these columns still inserts a routine.
            entity.Property(routine => routine.Repeat).HasMaxLength(RoutineRepeats.MaxLength).HasDefaultValue(RoutineRepeats.Weekdays).IsRequired();
            entity.Property(routine => routine.Every).HasDefaultValue(1);
            entity.Property(routine => routine.Unit).HasMaxLength(RoutineRepeats.MaxLength).HasDefaultValue(RoutineRepeats.Weeks).IsRequired();
            // A deleted routine is kept for Undo, and no query sees it.
            entity.HasQueryFilter(routine => routine.DeletedAt == null);
        });

        builder.Entity<AlertRoutineStepRecord>(entity =>
        {
            entity.HasKey(step => new { step.RoutineId, step.Id });
            entity.Property(step => step.Label).HasMaxLength(Alerts.AlertRoutines.MaxLabelLength).IsRequired();
            entity.HasOne<AlertRoutineRecord>().WithMany().HasForeignKey(step => step.RoutineId).OnDelete(DeleteBehavior.Cascade);
            entity.Property(step => step.EveryDays).HasDefaultValue((short)1);
        });

        builder.Entity<AlertSettingsRecord>(entity =>
        {
            entity.Property(settings => settings.LeaveBufferMinutes).HasDefaultValue(Alerts.AlertSettings.DefaultLeaveBufferMinutes);
            entity.Property(settings => settings.ArrivalBufferMinutes).HasDefaultValue(Alerts.AlertSettings.DefaultArrivalBufferMinutes);
            entity.Property(settings => settings.GetReadyMinutes).HasDefaultValue(Alerts.AlertSettings.DefaultGetReadyMinutes);
            entity.Property(settings => settings.TravelMode).HasMaxLength(Alerts.AlertSettings.MaxTravelModeLength).HasDefaultValue(Alerts.AlertSettings.DefaultTravelMode).IsRequired();
            entity.Property(settings => settings.HomeAddress).HasMaxLength(Alerts.AlertSettings.MaxHomeAddressLength);
        });

        builder.Entity<AlertRoutineExceptionRecord>(entity =>
        {
            entity.HasKey(exception => new { exception.RoutineId, exception.Id });
            entity.Property(exception => exception.SpanUnit).HasMaxLength(Alerts.RoutineSpans.MaxUnitLength);
            entity.HasOne<AlertRoutineRecord>().WithMany().HasForeignKey(exception => exception.RoutineId).OnDelete(DeleteBehavior.Cascade);
        });

        builder.Entity<AlertRoutineCompletionRecord>(entity =>
        {
            entity.HasKey(completion => completion.Id);
            entity.Property(completion => completion.Id).ValueGeneratedNever();
            entity.Property(completion => completion.Cycle).HasMaxLength(16).IsRequired();
            entity.Property(completion => completion.RoutineLabel).HasMaxLength(Alerts.AlertRoutines.MaxLabelLength).IsRequired();
            entity.Property(completion => completion.StepLabel).HasMaxLength(Alerts.AlertRoutines.MaxLabelLength).IsRequired();
            entity.Property(completion => completion.Note).HasMaxLength(RoutineCompletions.MaxNoteLength);
            entity.Property(completion => completion.Status)
                .HasMaxLength(RoutineOutcomes.MaxStatusLength)
                .IsRequired()
                .HasDefaultValue(RoutineOutcomes.DoneStatus);
            entity.HasIndex(completion => new { completion.RoutineId, completion.StepId, completion.Cycle }).IsUnique();
            entity.HasIndex(completion => completion.CycleAt);
        });

        builder.Entity<AlertRoutineOutcomeRecord>(entity =>
        {
            entity.HasKey(outcome => new { outcome.RoutineId, outcome.Cycle });
            entity.Property(outcome => outcome.Cycle).HasMaxLength(16);
            entity.Property(outcome => outcome.Status).HasMaxLength(RoutineOutcomes.MaxStatusLength).IsRequired();
            entity.Property(outcome => outcome.RoutineLabel).HasMaxLength(Alerts.AlertRoutines.MaxLabelLength).IsRequired();
            entity.Property(outcome => outcome.Note).HasMaxLength(RoutineCompletions.MaxNoteLength);
            entity.HasIndex(outcome => outcome.CycleAt);
        });

        builder.Entity<AlertRoutineDelayRecord>(entity =>
        {
            entity.HasKey(delay => new { delay.RoutineId, delay.Cycle });
            entity.Property(delay => delay.Cycle).HasMaxLength(16);
            entity.HasIndex(delay => delay.CycleAt);
        });

        builder.Entity<AlertHeldRingRecord>(entity =>
        {
            entity.HasKey(ring => ring.OccurrenceKey);
            entity.Property(ring => ring.OccurrenceKey).HasMaxLength(AlertPlanner.MaxKeyLength);
            entity.Property(ring => ring.Label).HasMaxLength(Alerts.AlertRoutines.MaxLabelLength).IsRequired();
        });

        builder.Entity<AlertCountdownRecord>(entity =>
        {
            entity.HasKey(countdown => countdown.Id);
            entity.Property(countdown => countdown.Id).ValueGeneratedNever();
            entity.Property(countdown => countdown.Label).HasMaxLength(Alerts.AlertCountdowns.MaxLabelLength).IsRequired();
            entity.Property(countdown => countdown.TimeZone).HasMaxLength(Alerts.AlertCountdowns.MaxTimeZoneLength).IsRequired();
            entity.Property(countdown => countdown.CalendarEventId).HasMaxLength(AlertPlanner.MaxKeyLength);
            entity.Property(countdown => countdown.Repeat).HasMaxLength(CountdownRepeats.MaxLength).HasDefaultValue(CountdownRepeats.None).IsRequired();
            entity.Property(countdown => countdown.RepeatEvery).HasDefaultValue(1);
            // A deleted countdown is kept for Undo, and no query sees it.
            entity.HasQueryFilter(countdown => countdown.DeletedAt == null);
        });

        builder.Entity<AlertSkipRecord>(entity =>
        {
            entity.HasKey(skip => skip.OccurrenceKey);
            entity.Property(skip => skip.OccurrenceKey).HasMaxLength(AlertNotifications.MaxKeyLength);
        });

        builder.Entity<AlertDeliveryRecord>(entity =>
        {
            // The key is the dedupe: one row per occurrence, ever.
            entity.HasKey(delivery => delivery.OccurrenceKey);
            entity.Property(delivery => delivery.OccurrenceKey).HasMaxLength(AlertNotifications.MaxKeyLength);
            entity.Property(delivery => delivery.Outcome).HasMaxLength(64).IsRequired();
            entity.Property(delivery => delivery.Receipt).HasMaxLength(PushoverClient.MaxReceiptLength);
            entity.HasIndex(delivery => delivery.ClaimedAt);
            // Pushover's acknowledgment callback names the receipt alone, so
            // one delivery holds it.
            entity.HasIndex(delivery => delivery.Receipt).IsUnique();
        });

        builder.Entity<CloudRoutineFireRecord>(entity =>
        {
            // The key is the claim: one row per routine and local minute, ever.
            entity.HasKey(fire => fire.Key);
            entity.Property(fire => fire.Key).HasMaxLength(CloudRoutineSchedule.MaxKeyLength);
            entity.Property(fire => fire.Zone).HasMaxLength(AlertDeviceZones.MaxLength).IsRequired();
            entity.Property(fire => fire.Outcome).HasMaxLength(64).IsRequired();
            // The status reads the newest and the clock prunes the oldest.
            entity.HasIndex(fire => fire.ClaimedAt);
        });

        builder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(message => message.Id);
            entity.Property(message => message.ToPhoneE164).HasMaxLength(16).IsRequired();
            entity.Property(message => message.Body).HasMaxLength(1600).IsRequired();
            entity.Property(message => message.IdempotencyKey).HasMaxLength(64).IsRequired();

            // A delivery receipt arrives knowing only the provider's id, so the
            // lookup that matches it back to a row has to be indexed. Unique
            // because two of our messages sharing a provider id would mean we
            // had attributed a receipt to the wrong person.
            entity
                .HasIndex(message => message.ProviderMessageId)
                .IsUnique()
                .HasFilter("\"ProviderMessageId\" IS NOT NULL");

            // The claim query the dispatcher runs on every tick: due messages in
            // a non-terminal state, oldest first. Partial, because delivered and
            // dead-lettered rows accumulate forever and are never claimed.
            entity
                .HasIndex(message => message.NextAttemptAt)
                .HasFilter("\"NextAttemptAt\" IS NOT NULL");

            // Nothing may be sent twice, whatever the retry loop decides.
            entity
                .HasIndex(message => message.IdempotencyKey)
                .IsUnique();
        });
    }
}
