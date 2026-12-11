namespace WasteBatteriesObligationsBe.Utils.Logging;

internal static partial class LoggerExtensions
{
    [LoggerMessage(
        EventId = 1,
        Level = LogLevel.Error,
        Message = "Unhandled exception")]
    public static partial void UnhandledException(
        this ILogger logger,
        Exception exception);

    [LoggerMessage(
        EventId = 2,
        Level = LogLevel.Information,
        Message = "Ensuring index is created if it does not exist for collection {CollectionName} in DB {DatabaseName}")]
    public static partial void EnsuringIndexes(
        this ILogger logger,
        string collectionName,
        string databaseName);

    [LoggerMessage(
        EventId = 3,
        Level = LogLevel.Information,
        Message = "Request validation failed: {ValidationErrors}")]
    public static partial void RequestValidationFailed(
        this ILogger logger,
        string validationErrors);

    [LoggerMessage(
        EventId = 4,
        Level = LogLevel.Information,
        Message = "Stored obligation calculation {CalculationId} version {Version} for scheme {SchemeOrgId} compliance year {CompliancePeriodYear}")]
    public static partial void StoredObligationCalculation(
        this ILogger logger,
        string calculationId,
        int version,
        string schemeOrgId,
        int compliancePeriodYear);

    [LoggerMessage(
        EventId = 5,
        Level = LogLevel.Information,
        Message = "Stored obligation calculation {CalculationId} version {Version} superseding {SupersededCalculationId} for scheme {SchemeOrgId} compliance year {CompliancePeriodYear}")]
    public static partial void StoredObligationCalculationVersion(
        this ILogger logger,
        string calculationId,
        int version,
        string supersededCalculationId,
        string schemeOrgId,
        int compliancePeriodYear);

    [LoggerMessage(
        EventId = 6,
        Level = LogLevel.Error,
        Message = "Failed to save obligation calculation")]
    public static partial void FailedToSaveObligationCalculation(
        this ILogger logger,
        Exception exception);

    [LoggerMessage(
        EventId = 7,
        Level = LogLevel.Error,
        Message = "Obligation calculation is invalid: {ValidationErrors}")]
    public static partial void ObligationCalculationInvalid(
        this ILogger logger,
        string validationErrors);

    [LoggerMessage(
        EventId = 8,
        Level = LogLevel.Error,
        Message = "Obligation calculation input is invalid: {ValidationErrors}")]
    public static partial void ObligationCalculationInputInvalid(
        this ILogger logger,
        string validationErrors);

    [LoggerMessage(
        EventId = 9,
        Level = LogLevel.Warning,
        Message = "Submissions API returned {StatusCode} for {Path}")]
    public static partial void SubmissionsApiCallFailed(
        this ILogger logger,
        int statusCode,
        string path);

    [LoggerMessage(
        EventId = 10,
        Level = LogLevel.Error,
        Message = "No current submissions in the window for scheme {SchemeOrgId} compliance year {CompliancePeriodYear}, so no calculation was stored")]
    public static partial void ObligationCalculationSkipped(
        this ILogger logger,
        string schemeOrgId,
        int compliancePeriodYear);

    [LoggerMessage(
        EventId = 11,
        Level = LogLevel.Information,
        Message = "No submissions for scheme {SchemeOrgId} compliance year {CompliancePeriodYear}, so no calculation was stored")]
    public static partial void ObligationCalculationYearWithoutSubmissions(
        this ILogger logger,
        string schemeOrgId,
        int compliancePeriodYear);

    [LoggerMessage(
        EventId = 1000,
        Level = LogLevel.Information,
        Message = "{SectionName} event consumer is off")]
    public static partial void EventConsumerOff(this ILogger logger, string sectionName);

    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "{SectionName} event consumer is reading {QueueUrl}")]
    public static partial void EventConsumerReading(this ILogger logger, string sectionName, string queueUrl);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Error,
        Message = "{SectionName} event consumer receive failed")]
    public static partial void EventConsumerReceiveFailed(this ILogger logger, Exception exception, string sectionName);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Information,
        Message = "{SectionName} event consumer batch: processed {ProcessedCount}, skipped {SkippedCount}, failed {FailedCount}")]
    public static partial void EventConsumerBatch(
        this ILogger logger,
        string sectionName,
        int processedCount,
        int skippedCount,
        int failedCount);

    [LoggerMessage(
        EventId = 1004,
        Level = LogLevel.Information,
        Message = "Processed event {EventId} of type {EventType} correlation {CorrelationId}")]
    public static partial void EventProcessed(
        this ILogger logger,
        string eventId,
        string eventType,
        string correlationId);

    [LoggerMessage(
        EventId = 1005,
        Level = LogLevel.Information,
        Message = "Skipped event {EventId} of type {EventType} correlation {CorrelationId}: {Reason}")]
    public static partial void EventSkipped(
        this ILogger logger,
        string eventId,
        string eventType,
        string correlationId,
        string reason);

    [LoggerMessage(
        EventId = 1006,
        Level = LogLevel.Error,
        Message = "Failed event {EventId} of type {EventType} on receive {ReceiveCount} correlation {CorrelationId}")]
    public static partial void EventFailed(
        this ILogger logger,
        Exception exception,
        string eventId,
        string eventType,
        int receiveCount,
        string correlationId);

    [LoggerMessage(
        EventId = 1007,
        Level = LogLevel.Error,
        Message = "Failed event message {MessageId} on receive {ReceiveCount}: {Reason}")]
    public static partial void EventMessageRejected(
        this ILogger logger,
        string messageId,
        int receiveCount,
        string reason);

    [LoggerMessage(
        EventId = 1008,
        Level = LogLevel.Information,
        Message = "Read event {EventId} of type {EventType} for subject {SubjectId} scheme {SchemeOrgId} compliance year {CompliancePeriodYear} correlation {CorrelationId}")]
    public static partial void ReadPomSubmissionEvent(
        this ILogger logger,
        string eventId,
        string eventType,
        string subjectId,
        string schemeOrgId,
        int? compliancePeriodYear,
        string correlationId);

    private static readonly Action<ILogger, string, string, string, string, int?, string, Exception?> s_pomSubmissionEventFailed =
        LoggerMessage.Define<string, string, string, string, int?, string>(
            LogLevel.Error,
            new EventId(1009),
            "Failed event {EventId} of type {EventType} for subject {SubjectId} scheme {SchemeOrgId} compliance year {CompliancePeriodYear} correlation {CorrelationId}");

    public static void PomSubmissionEventFailed(
        this ILogger logger,
        Exception exception,
        PomSubmissionEventDetails details) =>
        s_pomSubmissionEventFailed(
            logger,
            details.EventId,
            details.EventType,
            details.SubjectId,
            details.SchemeOrgId,
            details.CompliancePeriodYear,
            details.CorrelationId,
            exception);

    [LoggerMessage(
        EventId = 2000,
        Level = LogLevel.Information,
        Message = "Searching for {Name}, found {Found}")]
    public static partial void SearchingForExample(
        this ILogger logger,
        string name,
        bool found);

    [LoggerMessage(
        EventId = 2001,
        Level = LogLevel.Information,
        Message = "Searching for {ExampleId}, found {Found}")]
    public static partial void SearchingForExampleData(
        this ILogger logger,
        string exampleId,
        bool found);

    [LoggerMessage(
        EventId = 2002,
        Level = LogLevel.Debug,
        Message = "Creating proxy http client")]
    public static partial void CreatingProxyHttpClient(
        this ILogger logger);

    [LoggerMessage(
        EventId = 2003,
        Level = LogLevel.Warning,
        Message = "HTTP_PROXY is NOT set, proxy client will be disabled")]
    public static partial void ProxyNotConfigured(
        this ILogger logger);
}

internal sealed record PomSubmissionEventDetails(
    string EventId,
    string EventType,
    string SubjectId,
    string SchemeOrgId,
    int? CompliancePeriodYear,
    string CorrelationId);
