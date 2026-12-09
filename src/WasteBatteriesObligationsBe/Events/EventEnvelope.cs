namespace WasteBatteriesObligationsBe.Events;

// The fields every event has. A feature adds its own properties on a subclass.
// A property the publisher adds later is ignored. eventId and eventType are the only fields the consumer requires.
internal class EventEnvelope
{
    public string EventId { get; init; } = "";

    public string EventType { get; init; } = "";

    public int? SchemaVersion { get; init; }

    public string? SubjectId { get; init; }

    public long? Version { get; init; }

    public string? PartitionKey { get; init; }

    public DateTime? OccurredAt { get; init; }

    public string? ActorId { get; init; }

    public string? CorrelationId { get; init; }
}
