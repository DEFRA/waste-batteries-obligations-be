namespace WasteBatteriesObligationsBe.Events.Consumer;

// Receive hides a message for the visibility timeout. Acknowledge deletes it.
// A message that is not acknowledged is delivered again, then dead-lettered by the queue.
internal interface IEventQueue
{
    Task<IReadOnlyList<EventMessage>> ReceiveAsync(
        string queueUrl,
        int maxMessages,
        int waitTimeSeconds,
        int visibilityTimeoutSeconds,
        CancellationToken cancellationToken);

    Task AcknowledgeAsync(string queueUrl, string receiptHandle, CancellationToken cancellationToken);
}
