namespace WasteBatteriesObligationsBe.ObligationCalculation.Events;

// The consumer section for the queue subscribed to the submit service's topic.
// Another event family adds its own section and its own handler.
public static class PomSubmissionEventConsumer
{
    public const string SectionName = "PomSubmissionEventConsumer";

    public const string QueueName = "waste_batteries_obligations_pom_submission_evts_queue";
}
