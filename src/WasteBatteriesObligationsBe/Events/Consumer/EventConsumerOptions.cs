namespace WasteBatteriesObligationsBe.Events.Consumer;

// Timings shared by every consumer. A consumer section can set the same property again to replace it.
public class EventConsumerDefaults
{
    public const string SectionName = "EventConsumerDefault";

    public int WaitTimeSeconds { get; init; } = 20;

    public int MaxMessages { get; init; } = 10;

    public int VisibilityTimeoutSeconds { get; init; } = 60;

    public int ReceiveErrorDelaySeconds { get; init; } = 5;
}

// One queue. Enabled, the queue URL and the endpoint belong to that consumer.
// Anything else is taken from EventConsumerDefault unless this consumer sets it.
public sealed class EventConsumerOptions : EventConsumerDefaults
{
    public bool Enabled { get; init; } = true;

    public string QueueUrl { get; init; } = "";

    // Empty in CDP, so the SDK uses the regional endpoint and the task role. Set for floci.
    public string ServiceUrl { get; init; } = "";
}
