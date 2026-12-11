using System.Text.Json;

namespace WasteBatteriesObligationsBe.Events;

internal readonly record struct EventReadResult(EventEnvelope? Envelope, string? Error);

// Raw delivery puts the publisher's JSON on the queue. Extra properties are ignored.
// A body that is not an envelope is left on the queue so SQS can dead-letter it.
internal static class EventEnvelopeReader
{
    private static readonly JsonSerializerOptions s_options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static EventReadResult Read(string? body) => Read<EventEnvelope>(body);

    // TEnvelope is the feature's subclass. The consumer reads EventEnvelope. The feature reads its own type.
    public static EventReadResult Read<TEnvelope>(string? body)
        where TEnvelope : EventEnvelope
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return new EventReadResult(null, "Event message body is empty.");
        }

        EventEnvelope? envelope;
        try
        {
            envelope = JsonSerializer.Deserialize<TEnvelope>(body, s_options);
        }
        catch (JsonException)
        {
            return new EventReadResult(null, "Event message body is not an envelope.");
        }

        if (envelope is null || string.IsNullOrWhiteSpace(envelope.EventId))
        {
            return new EventReadResult(null, "Event message is missing eventId.");
        }

        if (string.IsNullOrWhiteSpace(envelope.EventType))
        {
            return new EventReadResult(null, "Event message is missing eventType.");
        }

        return new EventReadResult(envelope, null);
    }
}
