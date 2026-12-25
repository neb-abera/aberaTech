using aberaTech.Scheduling.Alerts;
using NodaTime;
using Xunit;

namespace aberaTech.Server.Tests.Alerts;

/// <summary>
/// A step's check-off is Done or Skipped. Skipped keeps the step from
/// ringing for that cycle as Done does, takes a note and never a photo, and
/// history lists it apart from Done and from missed. Neb chose this for
/// Abera Alarms on 2026-12-22 (option 1A).
/// </summary>
public sealed class RoutineStepSkipTests
{
    private static readonly Instant Now = Instant.FromUtc(2026, 12, 22, 12, 0);
    private static readonly Guid Id = Guid.Parse("0D8C6F1E-3F6E-4A53-9D53-8F1B2A7C4D31");
    private static readonly Guid Wash = Guid.Parse("5a1e0000-0000-4000-8000-000000000031");
    private static readonly Guid Meds = Guid.Parse("5a1e0000-0000-4000-8000-000000000032");
    private static readonly Guid Stretch = Guid.Parse("5a1e0000-0000-4000-8000-000000000033");
    private static readonly Instant LongAgo = Instant.FromUtc(2026, 1, 1, 0, 0);
    private const string Cycle = "2026-12-22T07:00";

    /// <summary>The smallest bytes that pass the sniff: FF D8 FF and a little more.</summary>
    private static readonly string Jpeg = Convert.ToBase64String([0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10, 0x4A, 0x46, 0x49, 0x46, 0x00, 0xFF, 0xD9]);

    // ------------------------------------------------------------------ the body

    [Fact]
    public void A_body_with_no_status_is_done_so_the_phone_of_today_keeps_working()
    {
        var (errors, valid) = CompletionFields.Validate(new CompletionRequest("Took them", null, null), Now);

        Assert.Empty(errors);
        Assert.Equal(RoutineOutcomes.DoneStatus, valid!.Status);
    }

    [Fact]
    public void No_body_is_done()
    {
        var (_, valid) = CompletionFields.Validate(null, Now);

        Assert.Equal("done", valid!.Status);
    }

    [Theory]
    [InlineData("done")]
    [InlineData("skipped")]
    public void Each_status_is_taken_as_sent(string status)
    {
        var (errors, valid) = CompletionFields.Validate(new CompletionRequest(null, null, null, status), Now);

        Assert.Empty(errors);
        Assert.Equal(status, valid!.Status);
    }

    [Theory]
    [InlineData("Skipped")]
    [InlineData("DONE")]
    [InlineData("missed")]
    [InlineData("")]
    [InlineData(" skipped")]
    public void Any_other_status_is_refused_under_status(string status)
    {
        var (errors, valid) = CompletionFields.Validate(new CompletionRequest(null, null, null, status), Now);

        Assert.Null(valid);
        Assert.Equal(["status"], errors.Keys);
        Assert.Equal(["\"done\" or \"skipped\"."], errors["status"]);
    }

    [Fact]
    public void A_skipped_step_with_a_photo_is_refused_under_photo()
    {
        var (errors, valid) = CompletionFields.Validate(new CompletionRequest(null, Jpeg, null, "skipped"), Now);

        Assert.Null(valid);
        Assert.Equal(["photo"], errors.Keys);
        Assert.Equal(["A skipped step takes no photo."], errors["photo"]);
    }

    [Fact]
    public void A_skipped_step_keeps_its_note_and_drops_any_stored_photo()
    {
        foreach (var photo in new string?[] { null, "" })
        {
            var (errors, valid) = CompletionFields.Validate(new CompletionRequest("  Out of time  ", photo, null, "skipped"), Now);

            Assert.Empty(errors);
            Assert.Equal("Out of time", valid!.Note);
            Assert.Null(valid.Photo);
            Assert.False(valid.KeepPhoto);
        }
    }

    [Fact]
    public void A_done_step_still_takes_a_photo()
    {
        var (errors, valid) = CompletionFields.Validate(new CompletionRequest(null, Jpeg, null, "done"), Now);

        Assert.Empty(errors);
        Assert.NotNull(valid!.Photo);
    }

    // ------------------------------------------------------------------ history

    private static Instant Local(int hour, int minute) => Instant.FromUtc(2026, 12, 22, hour, minute);

    private static AlertRoutine Morning() =>
        new(Id, "Morning", 7, 0, [1, 2, 3, 4, 5, 6, 7], true, 9, LongAgo)
        {
            CreatedAt = LongAgo,
            Steps =
            [
                new AlertRoutineStep(Wash, "Wash face", 5, LongAgo),
                new AlertRoutineStep(Meds, "Take medication", 5, LongAgo),
                new AlertRoutineStep(Stretch, "Stretch", 5, LongAgo),
            ],
        };

    private static RoutineCompletion CheckOff(Guid step, string label, int minute, string status, string? note = null) =>
        new(Guid.NewGuid(), Id, step, Cycle, "Morning", label, Local(7, 0), Local(7, minute), Local(7, minute + 1), note, false, status);

    [Fact]
    public void History_lists_a_skipped_step_apart_from_a_done_one_and_a_missed_one()
    {
        var history = RoutineCompletions.History(
            [Morning()],
            [CheckOff(Wash, "Wash face", 5, "done"), CheckOff(Meds, "Take medication", 10, "skipped", "Out of pills")],
            new Dictionary<string, AlertAcknowledgement>(),
            DateTimeZone.Utc,
            Now);

        var today = Assert.Single(history.Cycles, cycle => cycle.Cycle == Cycle);
        Assert.Equal([Wash, Meds, Stretch], today.Steps.Select(step => step.StepId));
        Assert.Equal("done", today.Steps[0].Completion!.Status);
        Assert.Equal("skipped", today.Steps[1].Completion!.Status);
        Assert.Equal("Out of pills", today.Steps[1].Completion!.Note);
        Assert.False(today.Steps[1].Completion!.HasPhoto);
        // Stretch was missed: no completion at all.
        Assert.Null(today.Steps[2].Completion);
    }

    [Fact]
    public void History_keeps_the_status_of_a_skipped_step_since_deleted()
    {
        var routine = Morning() with { Steps = [new AlertRoutineStep(Wash, "Wash face", 5, LongAgo)] };

        var history = RoutineCompletions.History(
            [routine],
            [CheckOff(Meds, "Take medication", 10, "skipped")],
            new Dictionary<string, AlertAcknowledgement>(),
            DateTimeZone.Utc,
            Now);

        var today = Assert.Single(history.Cycles, cycle => cycle.Cycle == Cycle);
        var gone = Assert.Single(today.Steps, step => step.StepId == Meds);
        Assert.Equal("skipped", gone.Completion!.Status);
    }

    [Fact]
    public void A_completion_built_without_a_status_is_done()
    {
        var completion = new RoutineCompletion(
            Guid.NewGuid(), Id, Wash, Cycle, "Morning", "Wash face", Local(7, 0), Local(7, 5), Local(7, 6), null, false);

        Assert.Equal("done", completion.Status);
        Assert.False(completion.Skipped);
    }
}
