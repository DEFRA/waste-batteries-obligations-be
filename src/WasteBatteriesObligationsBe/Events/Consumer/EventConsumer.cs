using Microsoft.Extensions.Options;
using WasteBatteriesObligationsBe.Utils.Logging;

namespace WasteBatteriesObligationsBe.Events.Consumer;

internal readonly record struct EventConsumerCounts(int Processed, int Skipped, int Failed);

// Every handler runs through this loop. A message is acknowledged when it was handled or when
// nobody handles its type. A throw leaves it on the queue. SQS delivers it again, and the handler
// runs again. After the maximum receive count SQS moves it to the dead-letter queue. The rest of
// the batch still runs.
internal sealed class EventConsumer(
    string sectionName,
    IOptions<EventConsumerOptions> options,
    EventDispatcher dispatcher,
    ILogger<EventConsumer> logger,
    IEventQueue? eventQueue) : BackgroundService
{
    private const string NotHandled = "the service does not handle this event type";

    internal Task RunAsync(CancellationToken stoppingToken) => ExecuteAsync(stoppingToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            logger.EventConsumerOff(sectionName);
            try
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                // The host stops a disabled consumer by cancelling this wait.
            }

            return;
        }

        logger.EventConsumerReading(sectionName, options.Value.QueueUrl);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ReceiveOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.EventConsumerReceiveFailed(exception, sectionName);
                if (!await DelayAfterFailureAsync(stoppingToken))
                {
                    break;
                }
            }
        }
    }

    internal async Task<EventConsumerCounts> ReceiveOnceAsync(CancellationToken cancellationToken = default)
    {
        if (eventQueue is null)
        {
            throw new InvalidOperationException("The event consumer is off.");
        }

        var consumerOptions = options.Value;
        var messages = await eventQueue.ReceiveAsync(
            consumerOptions.QueueUrl,
            consumerOptions.MaxMessages,
            consumerOptions.WaitTimeSeconds,
            consumerOptions.VisibilityTimeoutSeconds,
            cancellationToken);

        var processed = 0;
        var skipped = 0;
        var failed = 0;
        foreach (var message in messages)
        {
            cancellationToken.ThrowIfCancellationRequested();
            switch (await ProcessMessageAsync(message, cancellationToken))
            {
                case MessageOutcome.Processed:
                    processed++;
                    break;
                case MessageOutcome.Skipped:
                    skipped++;
                    break;
                case MessageOutcome.Failed:
                    failed++;
                    break;
            }
        }

        if (processed > 0 || skipped > 0 || failed > 0)
        {
            logger.EventConsumerBatch(sectionName, processed, skipped, failed);
        }

        return new EventConsumerCounts(processed, skipped, failed);
    }

    private async Task<bool> DelayAfterFailureAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(options.Value.ReceiveErrorDelaySeconds), stoppingToken);
            return true;
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task<MessageOutcome> ProcessMessageAsync(EventMessage message, CancellationToken cancellationToken)
    {
        var read = EventEnvelopeReader.Read(message.Body);
        if (read.Envelope is null)
        {
            logger.EventMessageRejected(message.MessageId, message.ReceiveCount, read.Error ?? "Event message was rejected.");
            return MessageOutcome.Failed;
        }

        var handler = dispatcher.Find(read.Envelope.EventType);
        if (handler is null)
        {
            return await SkipAsync(message, read.Envelope, NotHandled, cancellationToken);
        }

        return await HandleAsync(message, read.Envelope, handler, cancellationToken);
    }

    private async Task<MessageOutcome> HandleAsync(
        EventMessage message,
        EventEnvelope envelope,
        IEventHandler handler,
        CancellationToken cancellationToken)
    {
        try
        {
            await handler.HandleAsync(envelope, message.Body, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.EventFailed(
                exception,
                envelope.EventId,
                envelope.EventType,
                message.ReceiveCount,
                envelope.CorrelationId ?? "");
            return MessageOutcome.Failed;
        }

        if (!await TryAcknowledgeAsync(message, envelope, cancellationToken))
        {
            return MessageOutcome.Failed;
        }

        logger.EventProcessed(envelope.EventId, envelope.EventType, envelope.CorrelationId ?? "");
        return MessageOutcome.Processed;
    }

    private async Task<MessageOutcome> SkipAsync(
        EventMessage message,
        EventEnvelope envelope,
        string reason,
        CancellationToken cancellationToken)
    {
        if (!await TryAcknowledgeAsync(message, envelope, cancellationToken))
        {
            return MessageOutcome.Failed;
        }

        logger.EventSkipped(envelope.EventId, envelope.EventType, envelope.CorrelationId ?? "", reason);
        return MessageOutcome.Skipped;
    }

    private async Task<bool> TryAcknowledgeAsync(
        EventMessage message,
        EventEnvelope envelope,
        CancellationToken cancellationToken)
    {
        try
        {
            await eventQueue!.AcknowledgeAsync(options.Value.QueueUrl, message.ReceiptHandle, cancellationToken);
            return true;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            logger.EventFailed(
                exception,
                envelope.EventId,
                envelope.EventType,
                message.ReceiveCount,
                envelope.CorrelationId ?? "");
            return false;
        }
    }

    private enum MessageOutcome
    {
        Processed,
        Skipped,
        Failed
    }
}
