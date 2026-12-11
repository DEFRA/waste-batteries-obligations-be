using Microsoft.Extensions.DependencyInjection;
using MongoDB.Bson;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.Tests.Common;

namespace WasteBatteriesObligationsBe.Tests.Integration.ObligationCalculation;

public partial class ObligationCalculationEndpointsTests
{
    private const string EventSchemeOrgId = "674a1b2c3d4e5f6789012476";

    private const string RepeatedEventSchemeOrgId = "674a1b2c3d4e5f6789012477";

    [Fact]
    public async Task PomSubmissionEvent_WhenItArrives_StoresACalculationPointingAtThatEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        ReturnSubmissions(EventSchemeOrgId);
        var handler = fixture.Services.GetRequiredService<IEventHandler>();
        var body = EventBody(EventSchemeOrgId, "event-1", "corr-1");

        await handler.HandleAsync(EventEnvelopeReader.Read(body).Envelope!, body, cancellationToken);

        var stored = await Stored(EventSchemeOrgId, cancellationToken);
        var document = Assert.Single(stored);
        var trigger = document["trigger"].AsBsonDocument;
        Assert.Equal("event", trigger["type"].AsString);
        Assert.Equal("event-1", trigger["eventId"].AsString);
        Assert.Equal("corr-1", trigger["correlationId"].AsString);
        Assert.False(trigger.Contains("actor"));
        Assert.False(trigger.Contains("reason"));
        Assert.Equal(1, document["version"].AsInt32);
        Assert.True(document["isCurrent"].AsBoolean);
        Snapshot.Match(StoredJson(document, PinnedFirstCalculationId));
    }

    [Fact]
    public async Task PomSubmissionEvent_WhenTheSameSchemeAndYearArrivesAgain_StoresTheNextVersionForTheNewEvent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        ReturnSubmissions(RepeatedEventSchemeOrgId);
        var handler = fixture.Services.GetRequiredService<IEventHandler>();

        await handler.HandleAsync(
            EventEnvelopeReader.Read(EventBody(RepeatedEventSchemeOrgId, "event-1", "corr-1")).Envelope!,
            EventBody(RepeatedEventSchemeOrgId, "event-1", "corr-1"),
            cancellationToken);
        await handler.HandleAsync(
            EventEnvelopeReader.Read(EventBody(RepeatedEventSchemeOrgId, "event-2", "corr-2")).Envelope!,
            EventBody(RepeatedEventSchemeOrgId, "event-2", "corr-2"),
            cancellationToken);

        var stored = await Stored(RepeatedEventSchemeOrgId, cancellationToken);
        Assert.Equal(2, stored.Count);
        Assert.Equal(1, stored[0]["version"].AsInt32);
        Assert.False(stored[0]["isCurrent"].AsBoolean);
        Assert.Equal("event-1", stored[0]["trigger"]["eventId"].AsString);
        Assert.Equal("corr-1", stored[0]["trigger"]["correlationId"].AsString);
        Assert.Equal(2, stored[1]["version"].AsInt32);
        Assert.True(stored[1]["isCurrent"].AsBoolean);
        Assert.Equal(stored[0]["_id"], stored[1]["supersedesCalculationId"]);
        Assert.Equal("event-2", stored[1]["trigger"]["eventId"].AsString);
        Assert.Equal("corr-2", stored[1]["trigger"]["correlationId"].AsString);
    }

    private static string EventBody(string schemeOrgId, string eventId, string correlationId) =>
        $$"""
        {
          "eventId": "{{eventId}}",
          "eventType": "PomSubmissionCreated",
          "subjectId": "{{schemeOrgId}}:2026",
          "schemeOrgId": "{{schemeOrgId}}",
          "compliancePeriodYear": 2026,
          "correlationId": "{{correlationId}}"
        }
        """;
}
