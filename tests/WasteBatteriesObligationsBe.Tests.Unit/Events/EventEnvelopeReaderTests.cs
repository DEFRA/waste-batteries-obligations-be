using System.Text.Json;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.ObligationCalculation.Events;
using WasteBatteriesObligationsBe.Tests.Common;

namespace WasteBatteriesObligationsBe.Tests.Unit.Events;

public class EventEnvelopeReaderTests
{
    private static readonly JsonSerializerOptions s_json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        NewLine = "\n"
    };

    [Fact]
    public void Read_WhenTheBodyIsAnEnvelope_ReadsTheKnownFieldsAndIgnoresTheRest()
    {
        var body = """
            {
              "eventId": "3f1a6c0e-4b2d-4e7a-9c11-8d5e2a7b6c40",
              "eventType": "PomSubmissionCreated",
              "schemaVersion": 1,
              "subjectId": "scheme-1:2026",
              "version": 1792573200000,
              "partitionKey": "scheme-1",
              "occurredAt": "2026-10-21T09:00:00.000Z",
              "actorId": "actor-1",
              "correlationId": "corr-1",
              "schemeOrgId": "scheme-1",
              "compliancePeriodYear": 2026,
              "futureNote": "added later"
            }
            """;

        var read = EventEnvelopeReader.Read(body);

        Assert.Null(read.Error);
        Snapshot.Match(Json(read.Envelope));
    }

    [Fact]
    public void Read_WhenTheBodyIsAPomSubmission_ReadsTheSchemeAndYear()
    {
        var body = """
            {
              "eventId": "event-1",
              "eventType": "PomSubmissionCreated",
              "subjectId": "scheme-1:2026",
              "version": 1792573200000,
              "partitionKey": "scheme-1",
              "occurredAt": "2026-10-21T09:00:00.000Z",
              "actorId": "actor-1",
              "correlationId": "corr-1",
              "schemeOrgId": "scheme-1",
              "compliancePeriodYear": 2026
            }
            """;

        var submission = EventEnvelopeReader.Read<PomSubmissionEvent>(body).Envelope as PomSubmissionEvent;

        Assert.NotNull(submission);
        Snapshot.Match(Json(submission));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Read_WhenTheBodyIsEmpty_RejectsIt(string? body)
    {
        var read = EventEnvelopeReader.Read(body);

        Assert.Null(read.Envelope);
        Assert.Equal("Event message body is empty.", read.Error);
    }

    [Fact]
    public void Read_WhenTheBodyIsNotJson_RejectsIt()
    {
        var read = EventEnvelopeReader.Read("not-json");

        Assert.Null(read.Envelope);
        Assert.Equal("Event message body is not an envelope.", read.Error);
    }

    [Fact]
    public void Read_WhenEventIdIsMissing_RejectsIt()
    {
        var read = EventEnvelopeReader.Read("""{"eventType":"PomSubmissionCreated"}""");

        Assert.Null(read.Envelope);
        Assert.Equal("Event message is missing eventId.", read.Error);
    }

    [Fact]
    public void Read_WhenEventTypeIsMissing_RejectsIt()
    {
        var read = EventEnvelopeReader.Read("""{"eventId":"event-1"}""");

        Assert.Null(read.Envelope);
        Assert.Equal("Event message is missing eventType.", read.Error);
    }

    [Fact]
    public void Read_WhenEventIdIsBlank_RejectsIt()
    {
        var read = EventEnvelopeReader.Read("""{"eventId":"  ","eventType":"PomSubmissionCreated"}""");

        Assert.Null(read.Envelope);
        Assert.Equal("Event message is missing eventId.", read.Error);
    }

    [Fact]
    public void Read_WhenEventTypeIsBlank_RejectsIt()
    {
        var read = EventEnvelopeReader.Read("""{"eventId":"event-1","eventType":" "}""");

        Assert.Null(read.Envelope);
        Assert.Equal("Event message is missing eventType.", read.Error);
    }

    [Fact]
    public void Read_WhenTheBodyIsJsonNull_RejectsIt()
    {
        var read = EventEnvelopeReader.Read("null");

        Assert.Null(read.Envelope);
        Assert.Equal("Event message is missing eventId.", read.Error);
    }

    private static string Json(object? value) =>
        JsonSerializer.Serialize(value, s_json) + "\n";
}
