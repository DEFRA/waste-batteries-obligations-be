namespace WasteBatteriesObligationsBe.Events;

internal sealed class EventDispatcher
{
    private readonly Dictionary<string, IEventHandler> _handlers;

    public EventDispatcher(IEnumerable<IEventHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        _handlers = new Dictionary<string, IEventHandler>(StringComparer.Ordinal);
        foreach (var handler in handlers)
        {
            if (handler.EventTypes.Count == 0)
            {
                throw new InvalidOperationException($"{handler.GetType().Name} does not handle an event type.");
            }

            foreach (var eventType in handler.EventTypes)
            {
                if (string.IsNullOrWhiteSpace(eventType))
                {
                    throw new InvalidOperationException($"{handler.GetType().Name} has a blank event type.");
                }

                if (!_handlers.TryAdd(eventType, handler))
                {
                    throw new InvalidOperationException($"Event type {eventType} is already handled.");
                }
            }
        }
    }

    public IEventHandler? Find(string eventType) =>
        _handlers.TryGetValue(eventType, out var handler) ? handler : null;
}
