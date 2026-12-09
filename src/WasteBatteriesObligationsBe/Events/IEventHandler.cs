namespace WasteBatteriesObligationsBe.Events;

// One handler owns one or more event types. The consumer acknowledges a type nobody owns.
internal interface IEventHandler
{
    IReadOnlyCollection<string> EventTypes { get; }

    // body is the queue message. A feature reads its own subclass from it.
    Task HandleAsync(EventEnvelope envelope, string body, CancellationToken cancellationToken);
}
