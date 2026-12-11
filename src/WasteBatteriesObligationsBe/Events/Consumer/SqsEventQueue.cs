using Amazon.SQS;
using Amazon.SQS.Model;
using System.Globalization;

namespace WasteBatteriesObligationsBe.Events.Consumer;

internal sealed class SqsEventQueue(IAmazonSQS sqs) : IEventQueue
{
    public async Task<IReadOnlyList<EventMessage>> ReceiveAsync(
        string queueUrl,
        int maxMessages,
        int waitTimeSeconds,
        int visibilityTimeoutSeconds,
        CancellationToken cancellationToken)
    {
        var response = await sqs.ReceiveMessageAsync(
            new ReceiveMessageRequest
            {
                QueueUrl = queueUrl,
                MaxNumberOfMessages = maxMessages,
                WaitTimeSeconds = waitTimeSeconds,
                VisibilityTimeout = visibilityTimeoutSeconds,
                MessageAttributeNames = ["All"],
                MessageSystemAttributeNames = [MessageSystemAttributeName.ApproximateReceiveCount]
            },
            cancellationToken);

        if (response.Messages is null || response.Messages.Count == 0)
        {
            return [];
        }

        return [.. response.Messages.Select(ToEventMessage)];
    }

    public Task AcknowledgeAsync(string queueUrl, string receiptHandle, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(queueUrl);
        ArgumentException.ThrowIfNullOrWhiteSpace(receiptHandle);
        return sqs.DeleteMessageAsync(
            new DeleteMessageRequest
            {
                QueueUrl = queueUrl,
                ReceiptHandle = receiptHandle
            },
            cancellationToken);
    }

    private static EventMessage ToEventMessage(Message message)
    {
        var receiveCount = 0;
        if (message.Attributes is not null
            && message.Attributes.TryGetValue(MessageSystemAttributeName.ApproximateReceiveCount, out var count)
            && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed))
        {
            receiveCount = parsed;
        }

        return new EventMessage(
            message.MessageId ?? "",
            message.ReceiptHandle ?? "",
            message.Body ?? "",
            receiveCount);
    }
}
