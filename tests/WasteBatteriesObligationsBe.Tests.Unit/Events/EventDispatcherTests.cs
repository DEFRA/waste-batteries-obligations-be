using WasteBatteriesObligationsBe.Events;

namespace WasteBatteriesObligationsBe.Tests.Unit.Events;

public class EventDispatcherTests
{
    [Fact]
    public void Find_WhenTheTypeIsHandled_ReturnsThatHandler()
    {
        var created = new Handler("PomSubmissionCreated");
        var dispatcher = new EventDispatcher([created, new Handler("PomSubmissionAmended", "PomSubmissionSaved")]);

        Assert.Same(created, dispatcher.Find("PomSubmissionCreated"));
        Assert.Null(dispatcher.Find("RegistrationChanged"));
    }

    [Fact]
    public void Constructor_WhenTwoHandlersOwnTheSameType_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            new EventDispatcher([new Handler("PomSubmissionCreated"), new Handler("PomSubmissionCreated")]));

        Assert.Contains("PomSubmissionCreated", exception.Message, StringComparison.Ordinal);
        Assert.Contains("already handled", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_WhenAHandlerHasNoType_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new EventDispatcher([new Handler()]));

        Assert.Contains("does not handle an event type", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Constructor_WhenTheHandlersAreMissing_Throws()
    {
        var exception = Assert.Throws<ArgumentNullException>(() => new EventDispatcher(null!));

        Assert.Equal("handlers", exception.ParamName);
    }

    [Fact]
    public void Constructor_WhenATypeIsBlank_Throws()
    {
        var exception = Assert.Throws<InvalidOperationException>(() => new EventDispatcher([new Handler(" ")]));

        Assert.Contains("blank event type", exception.Message, StringComparison.Ordinal);
    }

    private sealed class Handler(params string[] eventTypes) : IEventHandler
    {
        public IReadOnlyCollection<string> EventTypes { get; } = eventTypes;

        public Task HandleAsync(EventEnvelope envelope, string body, CancellationToken cancellationToken) =>
            Task.CompletedTask;
    }
}
