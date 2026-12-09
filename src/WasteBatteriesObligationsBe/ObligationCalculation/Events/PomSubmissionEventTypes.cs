namespace WasteBatteriesObligationsBe.ObligationCalculation.Events;

// The event types the submit service publishes for one scheme and compliance year.
internal static class PomSubmissionEventTypes
{
    public const string Created = "PomSubmissionCreated";

    public const string Amended = "PomSubmissionAmended";

    public const string Saved = "PomSubmissionSaved";

    public static readonly string[] All = [Created, Amended, Saved];
}
