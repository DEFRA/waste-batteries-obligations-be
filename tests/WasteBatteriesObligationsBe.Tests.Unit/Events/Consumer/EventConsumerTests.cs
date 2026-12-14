using Microsoft.AspNetCore.HeaderPropagation;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.Events.Consumer;
using WasteBatteriesObligationsBe.ObligationCalculation.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Services;
using WasteBatteriesObligationsBe.Tests.Common;

namespace WasteBatteriesObligationsBe.Tests.Unit.Events.Consumer;

public class EventConsumerTests
{
    private const string QueueUrl = "http://localhost:4566/000000000000/waste_batteries_obligations_pom_submission_evts_queue";

    [Fact]
    public async Task ReceiveOnce_WhenTheSameEventIdIsDeliveredTwice_HandlesItAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handlerLog = new CapturingLogger<PomSubmissionEventHandler>();
        var handler = LoggingHandler(handlerLog);
        var queue = new ScriptedQueue();
        var body = Envelope("event-1", PomSubmissionEventTypes.Created);
        queue.Enqueue(Message("m1", body));
        queue.Enqueue(Message("m2", body, receiveCount: 2));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [handler]);

        var first = await consumer.ReceiveOnceAsync(cancellationToken);
        var second = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(1, 0, 0), first);
        Assert.Equal(new EventConsumerCounts(1, 0, 0), second);
        Assert.Equal(["receipt-m1", "receipt-m2"], queue.Acknowledged);
        Assert.Equal(2, handlerLog.Entries.Count(entry => entry.Message.Contains("Read event event-1", StringComparison.Ordinal)));
        Assert.Equal(2, logger.Entries.Count(entry => entry.Message.Contains("Processed event event-1", StringComparison.Ordinal)));
        Assert.Equal(2, logger.Entries.Count(entry => entry.Message.Contains("processed 1, skipped 0, failed 0", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheEventTypeIsNotHandled_AcknowledgesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new SpyHandler(PomSubmissionEventTypes.Created);
        var queue = new ScriptedQueue();
        queue.Enqueue(Message("m1", Envelope("event-x", "RegistrationChanged")));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [handler]);

        var counts = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(0, 1, 0), counts);
        Assert.Empty(handler.Handled);
        Assert.Equal(["receipt-m1"], queue.Acknowledged);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("does not handle this event type", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheHandlerThrows_DeadLettersItAndStillHandlesTheOtherMessage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var order = new List<string>();
        var poison = new SpyHandler(PomSubmissionEventTypes.Created, order, throws: true);
        var good = new SpyHandler(PomSubmissionEventTypes.Amended, order);
        var queue = new RedrivingQueue();
        var poisonBody = Envelope("event-poison", PomSubmissionEventTypes.Created);
        var goodBody = Envelope("event-good", PomSubmissionEventTypes.Amended);
        queue.Send("m-poison", poisonBody);
        queue.Send("m-good", goodBody);
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [poison, good]);

        var first = await consumer.ReceiveOnceAsync(cancellationToken);
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await consumer.ReceiveOnceAsync(cancellationToken);
        }

        Assert.Equal(new EventConsumerCounts(1, 0, 1), first);
        Assert.Equal([PomSubmissionEventTypes.Created, PomSubmissionEventTypes.Amended], order.Take(2));
        Assert.Equal(3, poison.Handled.Count);
        Assert.Equal(["event-good"], good.Handled);
        Assert.Equal(["receipt-m-good"], queue.Acknowledged);
        var dead = Assert.Single(queue.DeadLetter);
        Assert.Equal(poisonBody, dead.Body);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Error
                && entry.Message.Contains("event-poison", StringComparison.Ordinal)
                && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheBodyHasAnExtraField_HandlesTheEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new SpyHandler(PomSubmissionEventTypes.Saved);
        var queue = new ScriptedQueue();
        queue.Enqueue(Message("m1", Envelope("event-1", PomSubmissionEventTypes.Saved, "\"futureNote\": \"added\"")));
        var consumer = Create(queue, new CapturingLogger<EventConsumer>(), [handler]);

        var counts = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(1, 0, 0), counts);
        Assert.Equal(["event-1"], handler.Handled);
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheBodyIsNotAnEnvelope_LeavesTheMessage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var queue = new ScriptedQueue();
        queue.Enqueue(
            Message("m1", "not-json", receiveCount: 2),
            Message("m2", """{"eventType":"PomSubmissionCreated"}"""));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [new SpyHandler(PomSubmissionEventTypes.Created)]);

        var counts = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(0, 0, 2), counts);
        Assert.Empty(queue.Acknowledged);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("not an envelope", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("missing eventId", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("processed 0, skipped 0, failed 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheDeleteFails_HandlesTheNextDeliveryAgain()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new SpyHandler(PomSubmissionEventTypes.Created);
        var queue = new ScriptedQueue { AcknowledgeFailures = 1 };
        var body = Envelope("event-1", PomSubmissionEventTypes.Created);
        queue.Enqueue(Message("m1", body));
        queue.Enqueue(Message("m2", body));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [handler]);

        var first = await consumer.ReceiveOnceAsync(cancellationToken);
        var second = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(0, 0, 1), first);
        Assert.Equal(new EventConsumerCounts(1, 0, 0), second);
        Assert.Equal(["event-1", "event-1"], handler.Handled);
        Assert.Equal(["receipt-m2"], queue.Acknowledged);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Message.Contains("event-1", StringComparison.Ordinal));
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("Processed event event-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReceiveOnce_WhenAFailedDeliveryComesBack_AcknowledgesItAfterTheHandlerSucceeds()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var handler = new SpyHandler(PomSubmissionEventTypes.Created, failures: 1);
        var queue = new ScriptedQueue();
        var body = Envelope("event-1", PomSubmissionEventTypes.Created);
        queue.Enqueue(Message("m1", body, receiveCount: 2));
        queue.Enqueue(Message("m2", body, receiveCount: 1));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [handler]);

        var failed = await consumer.ReceiveOnceAsync(cancellationToken);
        var processed = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(0, 0, 1), failed);
        Assert.Equal(new EventConsumerCounts(1, 0, 0), processed);
        Assert.Equal(["event-1", "event-1"], handler.Handled);
        Assert.Equal(["receipt-m2"], queue.Acknowledged);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("Processed event event-1", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ReceiveOnce_WhenHandlingIsCancelled_LeavesTheMessage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var handler = new CancellingHandler(stopped, throwCancelled: true);
        var queue = new ScriptedQueue();
        queue.Enqueue(Message("m1", Envelope("event-1", PomSubmissionEventTypes.Created)));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [handler]);

        await Assert.ThrowsAsync<OperationCanceledException>(() => consumer.ReceiveOnceAsync(stopped.Token));

        Assert.Equal(["event-1"], handler.Handled);
        Assert.Empty(queue.Acknowledged);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheBatchIsCancelled_StopsBeforeTheNextMessage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var handler = new CancellingHandler(stopped);
        var queue = new ScriptedQueue();
        queue.Enqueue(
            Message("m1", Envelope("event-1", PomSubmissionEventTypes.Created)),
            Message("m2", Envelope("event-2", PomSubmissionEventTypes.Created)));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [handler]);

        await Assert.ThrowsAsync<OperationCanceledException>(() => consumer.ReceiveOnceAsync(stopped.Token));

        Assert.Equal(["event-1"], handler.Handled);
        Assert.Equal(["receipt-m1"], queue.Acknowledged);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheAcknowledgeIsCancelled_LeavesTheMessage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var queue = new ScriptedQueue { CancelOnAcknowledge = stopped };
        queue.Enqueue(Message("m1", Envelope("event-1", "RegistrationChanged")));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [new SpyHandler(PomSubmissionEventTypes.Created)]);

        await Assert.ThrowsAsync<OperationCanceledException>(() => consumer.ReceiveOnceAsync(stopped.Token));

        Assert.Empty(queue.Acknowledged);
        Assert.DoesNotContain(logger.Entries, entry => entry.Level == LogLevel.Error);
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheConsumerIsOff_Throws()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var consumer = Create(null, new CapturingLogger<EventConsumer>(), [], enabled: false);

        var exception = await Assert.ThrowsAsync<InvalidOperationException>(() => consumer.ReceiveOnceAsync(cancellationToken));

        Assert.Contains("off", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReceiveOnce_WhenTheQueueIsRead_PassesTheQueueSettings()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var queue = new ScriptedQueue();
        queue.Enqueue();
        var consumer = Create(queue, new CapturingLogger<EventConsumer>(), []);

        var counts = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(0, 0, 0), counts);
        Assert.Equal([(10, 20, 60, QueueUrl)], queue.Receives);
    }

    [Fact]
    public async Task RunAsync_WhenTheConsumerIsOff_DoesNotReceive()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var queue = new ScriptedQueue();
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [], enabled: false);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stopped.Cancel();

        await consumer.RunAsync(stopped.Token);

        Assert.Empty(queue.Receives);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("event consumer is off", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenTheReceiveFails_ReadsTheQueueAgainAfterTheDelay()
    {
        var queue = new ScriptedQueue { ReceiveError = new InvalidOperationException("sqs down") };
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [], errorDelaySeconds: 0);
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = consumer.RunAsync(stopped.Token);

        await WaitForReceivesAsync(queue, 2, cancellationToken);
        await stopped.CancelAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        Assert.Equal(2, queue.Receives.Count);
        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Exception is InvalidOperationException);
    }

    [Fact]
    public async Task ReceiveOnce_WhenASkippedMessageCannotBeDeleted_CountsItFailed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var queue = new ScriptedQueue { AcknowledgeFailures = 1 };
        queue.Enqueue(Message("m1", Envelope("event-1", "RegistrationChanged"), receiveCount: 2));
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [new SpyHandler(PomSubmissionEventTypes.Created)]);

        var counts = await consumer.ReceiveOnceAsync(cancellationToken);

        Assert.Equal(new EventConsumerCounts(0, 0, 1), counts);
        Assert.Empty(queue.Acknowledged);
        Assert.Contains(
            logger.Entries,
            entry => entry.Level == LogLevel.Error && entry.Message.Contains("on receive 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenTheReceiveFails_LogsAndWaitsForTheNextReceive()
    {
        var queue = new ScriptedQueue { ReceiveError = new InvalidOperationException("sqs down") };
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [], errorDelaySeconds: 60);
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = consumer.RunAsync(stopped.Token);

        await WaitForLogAsync(logger, LogLevel.Error, cancellationToken);
        await stopped.CancelAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        Assert.Contains(logger.Entries, entry => entry.Level == LogLevel.Error && entry.Exception is InvalidOperationException);
        Assert.Contains(logger.Entries, entry => entry.Message.Contains("is reading", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RunAsync_WhenTheReceiveIsCancelled_StopsWithoutLoggingAFailedReceive()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var queue = new ScriptedQueue { ReceiveStarted = started };
        var logger = new CapturingLogger<EventConsumer>();
        var consumer = Create(queue, logger, [], errorDelaySeconds: 60);
        var cancellationToken = TestContext.Current.CancellationToken;
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var running = consumer.RunAsync(stopped.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await stopped.CancelAsync();
        await running.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);

        Assert.DoesNotContain(logger.Entries, entry => entry.Message.Contains("receive failed", StringComparison.Ordinal));
    }

    private static EventConsumer Create(
        IEventQueue? queue,
        CapturingLogger<EventConsumer> logger,
        IReadOnlyCollection<IEventHandler> handlers,
        bool enabled = true,
        int errorDelaySeconds = 60) =>
        new(
            PomSubmissionEventConsumer.SectionName,
            Options.Create(new EventConsumerOptions
            {
                Enabled = enabled,
                QueueUrl = QueueUrl,
                WaitTimeSeconds = 20,
                MaxMessages = 10,
                VisibilityTimeoutSeconds = 60,
                ReceiveErrorDelaySeconds = errorDelaySeconds
            }),
            new EventDispatcher(handlers),
            logger,
            enabled ? queue : null);

    private static async Task WaitForReceivesAsync(
        ScriptedQueue queue,
        int count,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (queue.Receives.Count < count)
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task WaitForLogAsync(
        CapturingLogger<EventConsumer> logger,
        LogLevel level,
        CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        while (!logger.Entries.Any(entry => entry.Level == level))
        {
            await Task.Delay(10, timeout.Token);
        }
    }

    private static PomSubmissionEventHandler LoggingHandler(CapturingLogger<PomSubmissionEventHandler> logger)
    {
        var calculations = Substitute.For<IObligationCalculationService>();
        calculations
            .CalculateForSchemeAndSubmissionYearAsync(Arg.Any<SchemeSubmissionYear>(), Arg.Any<CancellationToken>())
            .Returns([]);
        var services = new ServiceCollection();
        services.AddSingleton(calculations);
        services.AddSingleton(new HeaderPropagationValues());
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
        var provider = services.BuildServiceProvider();
        return new PomSubmissionEventHandler(
            provider.GetRequiredService<IServiceScopeFactory>(),
            provider.GetRequiredService<IConfiguration>(),
            logger);
    }

    private static string Envelope(string eventId, string eventType, string extra = "")
    {
        var suffix = extra.Length == 0 ? "" : "," + extra;
        return $$"""
            {
              "eventId": "{{eventId}}",
              "eventType": "{{eventType}}",
              "schemaVersion": 1,
              "subjectId": "scheme-1:2026",
              "version": 1792573200000,
              "partitionKey": "scheme-1",
              "occurredAt": "2026-10-21T09:00:00.000Z",
              "actorId": "actor-1",
              "correlationId": "corr-1",
              "schemeOrgId": "scheme-1",
              "compliancePeriodYear": 2026{{suffix}}
            }
            """;
    }

    private static EventMessage Message(string messageId, string body, int receiveCount = 1) =>
        new(messageId, "receipt-" + messageId, body, receiveCount);

    private sealed class CancellingHandler(CancellationTokenSource cancellation, bool throwCancelled = false) : IEventHandler
    {
        public List<string> Handled { get; } = [];

        public IReadOnlyCollection<string> EventTypes { get; } = [PomSubmissionEventTypes.Created];

        public Task HandleAsync(EventEnvelope envelope, string body, CancellationToken cancellationToken)
        {
            Handled.Add(envelope.EventId);
            cancellation.Cancel();
            if (throwCancelled)
            {
                throw new OperationCanceledException(cancellationToken);
            }

            return Task.CompletedTask;
        }
    }

    private sealed class SpyHandler(string eventType, List<string>? order = null, bool throws = false, int failures = 0) : IEventHandler
    {
        private int _failures = failures;

        public List<string> Handled { get; } = [];

        public IReadOnlyCollection<string> EventTypes { get; } = [eventType];

        public Task HandleAsync(EventEnvelope envelope, string body, CancellationToken cancellationToken)
        {
            order?.Add(eventType);
            Handled.Add(envelope.EventId);
            if (throws || _failures > 0)
            {
                if (_failures > 0)
                {
                    _failures--;
                }

                throw new InvalidOperationException("handler failed");
            }

            return Task.CompletedTask;
        }
    }

    private sealed class ScriptedQueue : IEventQueue
    {
        private readonly Queue<IReadOnlyList<EventMessage>> _batches = new();

        public List<string> Acknowledged { get; } = [];

        public List<(int Max, int Wait, int Visibility, string QueueUrl)> Receives { get; } = [];

        public Exception? ReceiveError { get; set; }

        public int AcknowledgeFailures { get; set; }

        public CancellationTokenSource? CancelOnAcknowledge { get; set; }

        public TaskCompletionSource? ReceiveStarted { get; set; }

        public void Enqueue(params EventMessage[] messages) => _batches.Enqueue(messages);

        public async Task<IReadOnlyList<EventMessage>> ReceiveAsync(
            string queueUrl,
            int maxMessages,
            int waitTimeSeconds,
            int visibilityTimeoutSeconds,
            CancellationToken cancellationToken)
        {
            Receives.Add((maxMessages, waitTimeSeconds, visibilityTimeoutSeconds, queueUrl));
            ReceiveStarted?.TrySetResult();
            if (ReceiveError is not null)
            {
                var error = ReceiveError;
                ReceiveError = null;
                throw error;
            }

            cancellationToken.ThrowIfCancellationRequested();
            if (_batches.Count == 0)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return _batches.Dequeue();
        }

        public Task AcknowledgeAsync(string queueUrl, string receiptHandle, CancellationToken cancellationToken)
        {
            if (CancelOnAcknowledge is not null)
            {
                CancelOnAcknowledge.Cancel();
                throw new OperationCanceledException(cancellationToken);
            }

            if (AcknowledgeFailures > 0)
            {
                AcknowledgeFailures--;
                throw new InvalidOperationException("delete failed");
            }

            Acknowledged.Add(receiptHandle);
            return Task.CompletedTask;
        }
    }

    // Stands in for the queue. This service never calls the dead-letter queue.
    // A message that is not acknowledged comes back, and after MaxReceives it is moved aside.
    private sealed class RedrivingQueue : IEventQueue
    {
        private readonly List<Item> _available = [];

        private readonly List<Item> _inflight = [];

        public List<string> Acknowledged { get; } = [];

        public List<Item> DeadLetter { get; } = [];

        public int MaxReceives { get; init; } = 3;

        public void Send(string messageId, string body) =>
            _available.Add(new Item(messageId, "receipt-" + messageId, body));

        public Task<IReadOnlyList<EventMessage>> ReceiveAsync(
            string queueUrl,
            int maxMessages,
            int waitTimeSeconds,
            int visibilityTimeoutSeconds,
            CancellationToken cancellationToken)
        {
            foreach (var waiting in _inflight.ToList())
            {
                _inflight.Remove(waiting);
                if (waiting.ReceiveCount >= MaxReceives)
                {
                    DeadLetter.Add(waiting);
                }
                else
                {
                    _available.Add(waiting);
                }
            }

            var batch = _available.Take(maxMessages).ToList();
            foreach (var message in batch)
            {
                _available.Remove(message);
                message.ReceiveCount++;
                _inflight.Add(message);
            }

            IReadOnlyList<EventMessage> messages =
            [
                .. batch.Select(message => new EventMessage(
                    message.MessageId,
                    message.ReceiptHandle,
                    message.Body,
                    message.ReceiveCount))
            ];
            return Task.FromResult(messages);
        }

        public Task AcknowledgeAsync(string queueUrl, string receiptHandle, CancellationToken cancellationToken)
        {
            var message = _inflight.Single(item => item.ReceiptHandle == receiptHandle);
            _inflight.Remove(message);
            Acknowledged.Add(receiptHandle);
            return Task.CompletedTask;
        }

        public sealed class Item(string messageId, string receiptHandle, string body)
        {
            public string MessageId { get; } = messageId;

            public string ReceiptHandle { get; } = receiptHandle;

            public string Body { get; } = body;

            public int ReceiveCount { get; set; }
        }
    }
}
