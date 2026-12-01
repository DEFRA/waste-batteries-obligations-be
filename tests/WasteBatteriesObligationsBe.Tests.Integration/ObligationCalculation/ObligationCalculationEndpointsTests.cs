using MongoDB.Bson;
using MongoDB.Bson.IO;
using MongoDB.Driver;
using NSubstitute.ClearExtensions;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace WasteBatteriesObligationsBe.Tests.Integration.ObligationCalculation;

public partial class ObligationCalculationEndpointsTests(ObligationCalculationApiFixture fixture)
    : IClassFixture<ObligationCalculationApiFixture>, IAsyncLifetime
{
    private const int CompliancePeriodYear = 2026;

    // The clock restarts at the fixed instant, so a save lands on the same timestamp in every test.
    public ValueTask InitializeAsync()
    {
        fixture.Clock.Reset();
        fixture.Logger.Entries.Clear();
        fixture.Submissions.ClearSubstitute();
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        GC.SuppressFinalize(this);
        return ValueTask.CompletedTask;
    }

    private async Task<List<BsonDocument>> Stored(string schemeOrgId, CancellationToken cancellationToken)
    {
        var filter = Builders<BsonDocument>.Filter.Eq("schemeOrgId", ObjectId.Parse(schemeOrgId));
        return await fixture.Calculations
            .Find(filter)
            .Sort(Builders<BsonDocument>.Sort.Ascending("version"))
            .ToListAsync(cancellationToken);
    }

    // The API body, with each generated calculation id pinned so the file stays stable.
    private static string ResponseJson(string json, params string[] ids)
    {
        var calculations = JsonNode.Parse(json)!.AsArray();
        if (calculations.Count != ids.Length)
        {
            throw new ArgumentException($"Expected {ids.Length} calculations, received {calculations.Count}.");
        }

        for (var index = 0; index < calculations.Count; index++)
        {
            calculations[index]!.AsObject()["id"] = ids[index];
        }

        return Readable(calculations);
    }

    // One stored calculation, with its generated id pinned. Figures and source submission ids stay as stored.
    private static string StoredJson(BsonDocument document, string id) =>
        Pin(document, id).ToJson(CanonicalJson);

    // Stored calculations in compliance-year order, each with its generated id pinned.
    private static string StoredJson(IReadOnlyList<BsonDocument> documents, params string[] ids)
    {
        var ordered = documents.OrderBy(document => document["compliancePeriodYear"].AsInt32).ToList();
        if (ordered.Count != ids.Length)
        {
            throw new ArgumentException($"Expected {ids.Length} stored calculations, found {ordered.Count}.");
        }

        var pinned = new BsonArray();
        for (var index = 0; index < ordered.Count; index++)
        {
            pinned.Add(Pin(ordered[index], ids[index]));
        }

        return pinned.ToJson(CanonicalJson);
    }

    private static BsonDocument Pin(BsonDocument document, string id)
    {
        var pinned = document.DeepClone().AsBsonDocument;
        pinned["_id"] = ObjectId.Parse(id);
        return pinned;
    }

    private static string Readable(JsonNode node) => node.ToJsonString(IndentedJson) + "\n";

    private static JsonWriterSettings CanonicalJson { get; } = new()
    {
        OutputMode = JsonOutputMode.CanonicalExtendedJson,
        Indent = true,
        NewLineChars = "\n"
    };

    private static JsonSerializerOptions IndentedJson { get; } = new()
    {
        WriteIndented = true,
        NewLine = "\n"
    };
}
