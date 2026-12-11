using Amazon.SQS;
using Amazon.SQS.Model;
using NSubstitute;
using WasteBatteriesObligationsBe.Events.Consumer;

namespace WasteBatteriesObligationsBe.Tests.Unit.Events.Consumer;

public class SqsEventQueueTests
{
    private const string QueueUrl = "http://localhost:4566/000000000000/waste_batteries_obligations_pom_submission_evts_queue";

    [Fact]
    public async Task ReceiveAsync_WhenAMessageIsWaiting_MapsTheBodyAndReceiveCount()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sqs = Substitute.For<IAmazonSQS>();
        sqs.ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReceiveMessageResponse
            {
                Messages =
                [
                    new Message
                    {
                        MessageId = "m1",
                        ReceiptHandle = "r1",
                        Body = "{\"eventId\":\"event-1\"}",
                        Attributes = new Dictionary<string, string>
                        {
                            [MessageSystemAttributeName.ApproximateReceiveCount] = "2"
                        }
                    }
                ]
            });
        var queue = new SqsEventQueue(sqs);

        var messages = await queue.ReceiveAsync(QueueUrl, 10, 20, 60, cancellationToken);

        var message = Assert.Single(messages);
        Assert.Equal("m1", message.MessageId);
        Assert.Equal("r1", message.ReceiptHandle);
        Assert.Equal("{\"eventId\":\"event-1\"}", message.Body);
        Assert.Equal(2, message.ReceiveCount);
        await sqs.Received(1).ReceiveMessageAsync(
            Arg.Is<ReceiveMessageRequest>(request =>
                request.QueueUrl == QueueUrl
                && request.MaxNumberOfMessages == 10
                && request.WaitTimeSeconds == 20
                && request.VisibilityTimeout == 60
                && request.MessageAttributeNames.Contains("All")
                && request.MessageSystemAttributeNames.Contains(MessageSystemAttributeName.ApproximateReceiveCount)),
            cancellationToken);
    }

    [Fact]
    public async Task ReceiveAsync_WhenTheReceiveCountIsMissing_UsesZero()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sqs = Substitute.For<IAmazonSQS>();
        sqs.ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReceiveMessageResponse
            {
                Messages = [new Message { MessageId = "m1", ReceiptHandle = "r1", Body = "{}" }]
            });
        var queue = new SqsEventQueue(sqs);

        var messages = await queue.ReceiveAsync(QueueUrl, 1, 0, 60, cancellationToken);

        Assert.Equal(0, Assert.Single(messages).ReceiveCount);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReceiveAsync_WhenNothingIsWaiting_ReturnsNoMessages(bool nullMessages)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sqs = Substitute.For<IAmazonSQS>();
        sqs.ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReceiveMessageResponse
            {
                Messages = nullMessages ? null : []
            });
        var queue = new SqsEventQueue(sqs);

        var messages = await queue.ReceiveAsync(QueueUrl, 10, 20, 60, cancellationToken);

        Assert.Empty(messages);
    }

    [Fact]
    public async Task ReceiveAsync_WhenTheMessageFieldsAreMissing_UsesEmptyValues()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sqs = Substitute.For<IAmazonSQS>();
        sqs.ReceiveMessageAsync(Arg.Any<ReceiveMessageRequest>(), Arg.Any<CancellationToken>())
            .Returns(new ReceiveMessageResponse
            {
                Messages =
                [
                    new Message
                    {
                        Attributes = new Dictionary<string, string>
                        {
                            [MessageSystemAttributeName.ApproximateReceiveCount] = "nope"
                        }
                    }
                ]
            });
        var queue = new SqsEventQueue(sqs);

        var message = Assert.Single(await queue.ReceiveAsync(QueueUrl, 1, 0, 30, cancellationToken));

        Assert.Equal("", message.MessageId);
        Assert.Equal("", message.ReceiptHandle);
        Assert.Equal("", message.Body);
        Assert.Equal(0, message.ReceiveCount);
    }

    [Theory]
    [InlineData("", "receipt")]
    [InlineData("   ", "receipt")]
    [InlineData(QueueUrl, "")]
    [InlineData(QueueUrl, " ")]
    public async Task AcknowledgeAsync_WhenTheQueueOrReceiptIsBlank_Throws(string queueUrl, string receiptHandle)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var queue = new SqsEventQueue(Substitute.For<IAmazonSQS>());

        await Assert.ThrowsAsync<ArgumentException>(() => queue.AcknowledgeAsync(queueUrl, receiptHandle, cancellationToken));
    }

    [Fact]
    public async Task AcknowledgeAsync_WhenTheMessageWasHandled_DeletesIt()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var sqs = Substitute.For<IAmazonSQS>();
        var queue = new SqsEventQueue(sqs);

        await queue.AcknowledgeAsync(QueueUrl, "r1", cancellationToken);

        await sqs.Received(1).DeleteMessageAsync(
            Arg.Is<DeleteMessageRequest>(request => request.QueueUrl == QueueUrl && request.ReceiptHandle == "r1"),
            cancellationToken);
    }
}
