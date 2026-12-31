using aberaTech.Scheduling.Data;
using aberaTech.Scheduling.Outbox;
using Microsoft.EntityFrameworkCore;
using NodaTime;

namespace aberaTech.Scheduling.Sms;

/// <summary>
/// Receives Twilio's delivery receipts and settles the outbox row they refer to.
/// </summary>
public static class SmsReceiptEndpoint
{
    public const string Path = "/api/scheduling/sms-status";

    public static IEndpointRouteBuilder MapSmsReceipts(this IEndpointRouteBuilder routes)
    {
        // Twilio has no session; the request signature below is its whole
        // authorization, so the route is anonymous on purpose.
        routes.MapPost(Path, HandleAsync).AllowAnonymous();
        return routes;
    }

    private static async Task<IResult> HandleAsync(
        HttpContext context,
        SchedulingDbContext database,
        TwilioOptions options,
        IClock clock,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        var logger = loggerFactory.CreateLogger("SmsReceipts");

        if (!context.Request.HasFormContentType)
        {
            return Results.BadRequest();
        }

        IFormCollection form;
        try
        {
            form = await context.Request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            // More fields, or longer ones, than the host's form limits allow —
            // which are set from what Twilio actually sends. Not a receipt.
            return Results.BadRequest();
        }

        var parameters = form.Select(field => new KeyValuePair<string, string>(field.Key, field.Value.ToString()));

        // Verified against the configured public URL, not the one reconstructed
        // from this request's headers, which the caller controls.
        var valid = TwilioSignature.IsValid(
            options.AuthToken,
            options.StatusCallbackUrl,
            parameters,
            context.Request.Headers["X-Twilio-Signature"].ToString());

        if (!valid)
        {
            // 403 and nothing else. An unsigned or wrongly signed receipt is
            // either a misconfiguration or somebody trying to mark a message
            // delivered that never arrived, and neither deserves a hint about
            // which part failed.
            logger.LogWarning("Rejected an SMS receipt with an invalid signature.");
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        var sid = form["MessageSid"].ToString();

        // The signature check above proves the sender holds the auth token,
        // but the value still originates outside this process and ends up in
        // log lines and stored errors, so flatten anything that could forge a
        // log entry (CodeQL cs/log-forging). Real Twilio statuses are single
        // short tokens, which pass through untouched.
        var status = new string(
            form["MessageStatus"].ToString()
                .Where(c => !char.IsControl(c))
                .Take(64)
                .ToArray());

        if (string.IsNullOrEmpty(sid) || string.IsNullOrEmpty(status))
        {
            return Results.BadRequest();
        }

        var message = await database.Outbox
            .FirstOrDefaultAsync(candidate => candidate.ProviderMessageId == sid, cancellationToken);

        if (message is null)
        {
            // Twilio retries receipts, and one for a message we have purged is
            // not an error. 200 stops it retrying something we cannot act on.
            return Results.Ok();
        }

        var now = clock.GetCurrentInstant();

        switch (status)
        {
            case "delivered":
                message.State = DeliveryState.Delivered;
                message.DeliveredAt = now;
                message.NextAttemptAt = null;
                message.LastError = null;
                break;

            case "undelivered":
            case "failed":
                // The case the whole design exists for. A carrier refusing the
                // message is a failure that has to re-enter the retry path
                // rather than sit in Sent looking successful.
                //
                // In this branch the status is one of two known literals, so
                // record that literal rather than the wire value: nothing
                // request-derived reaches the log (CodeQL cs/log-forging).
                var reported = status == "failed" ? "failed" : "undelivered";
                var error = form["ErrorCode"].ToString();
                message.LastError = string.IsNullOrEmpty(error)
                    ? $"Twilio reported {reported}."
                    : $"Twilio reported {reported} with error {error}.";
                message.SentAt = null;

                // The codes that settle it, read as the dispatcher reads them
                // when Twilio refuses at once. A landline stays a landline, and
                // a number that replied STOP is remembered.
                var code = int.TryParse(error, out var parsed) ? parsed : (int?)null;
                var (kind, reason) = TwilioFailure.Classify(code, httpStatus: null);
                var permanent = kind == FailureKind.Permanent;
                if (permanent)
                {
                    message.LastError = reason;
                }

                if (TwilioFailure.IsOptOut(code))
                {
                    await OutboxDispatcher.RecordOptOutAsync(
                        database, message.ToPhoneE164, reason, now, cancellationToken);
                }

                var next = permanent ? null : DeliveryPolicy.NextAttemptAt(message.Attempts, now);
                if (next is null)
                {
                    message.State = DeliveryState.DeadLettered;
                    message.NextAttemptAt = null;
                    logger.LogError(
                        "Message {MessageId} dead lettered after Twilio reported {Status}.",
                        message.Id,
                        reported);
                }
                else
                {
                    message.State = DeliveryState.Failed;
                    message.NextAttemptAt = next;
                }

                break;

            default:
                // queued, sending, sent, accepted: still in flight. Nothing to
                // settle, and the reconciler still owns the timeout.
                return Results.Ok();
        }

        await database.SaveChangesAsync(cancellationToken);
        return Results.Ok();
    }
}
