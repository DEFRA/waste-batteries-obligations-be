using MongoDB.Bson.Serialization;
using MongoDB.Driver;
using WasteBatteriesObligationsBe.ObligationCalculation.Models;
using WasteBatteriesObligationsBe.ObligationCalculation.Models.Filters;
using WasteBatteriesObligationsBe.ObligationCalculation.Repositories;
using WasteBatteriesObligationsBe.Utils.Mongo;

namespace WasteBatteriesObligationsBe.Tests.Unit.ObligationCalculation.Repositories;

public class ObligationCalculationRepositoryFilterTests
{
    private const string SchemeOrgId = "674a1b2c3d4e5f6789012481";

    public ObligationCalculationRepositoryFilterTests()
    {
        MongoConventions.Register();
    }

    [Fact]
    public void ListOrder_WhenRendered_SortsSchemeThenLatestVersion()
    {
        // Act
        var order = ObligationCalculationRepository.ListOrder();

        // Assert
        Assert.Equal(
            "{ \"schemeOrgId\" : 1, \"version\" : -1, \"calculatedAtUtc\" : -1, \"_id\" : 1 }",
            Render(order));
    }

    [Fact]
    public void Filter_WhenOnlyTheYearIsSet_MatchesThatYear()
    {
        // Arrange
        var calculationFilter = new ObligationCalculationFilter { CompliancePeriodYear = 2011 };

        // Act
        var filter = ObligationCalculationRepository.Filter(calculationFilter);

        // Assert
        Assert.Equal("{ \"compliancePeriodYear\" : 2011 }", Render(filter));
    }

    [Fact]
    public void Filter_WhenTheSchemeAndYearAreSet_MatchesThatSchemeAndYear()
    {
        // Arrange
        var calculationFilter = new ObligationCalculationFilter
        {
            SchemeOrgId = SchemeOrgId,
            CompliancePeriodYear = 2011
        };

        // Act
        var filter = ObligationCalculationRepository.Filter(calculationFilter);

        // Assert
        Assert.Equal(
            "{ \"compliancePeriodYear\" : 2011, \"schemeOrgId\" : { \"$oid\" : \"" + SchemeOrgId + "\" } }",
            Render(filter));
        Assert.DoesNotContain("isCurrent", Render(filter), StringComparison.Ordinal);
    }

    [Fact]
    public void Filter_WhenTheYearIsNotACalendarYear_Throws()
    {
        // Arrange
        var calculationFilter = new ObligationCalculationFilter { CompliancePeriodYear = 0 };

        // Act
        FilterDefinition<ObligationCalculationModel> Act() => ObligationCalculationRepository.Filter(calculationFilter);

        // Assert
        var exception = Assert.Throws<ArgumentException>(Act);
        Assert.Equal("filter", exception.ParamName);
    }

    [Fact]
    public void Filter_WhenTheFilterIsMissing_Throws()
    {
        // Act
        static FilterDefinition<ObligationCalculationModel> Act() => ObligationCalculationRepository.Filter(null!);

        // Assert
        var exception = Assert.Throws<ArgumentNullException>(Act);
        Assert.Equal("filter", exception.ParamName);
    }

    private static string Render(FilterDefinition<ObligationCalculationModel> filter) =>
        filter.Render(RenderArgs()).ToString();

    private static string Render(SortDefinition<ObligationCalculationModel> sort) =>
        sort.Render(RenderArgs()).ToString();

    private static RenderArgs<ObligationCalculationModel> RenderArgs()
    {
        var registry = BsonSerializer.SerializerRegistry;
        return new RenderArgs<ObligationCalculationModel>(
            registry.GetSerializer<ObligationCalculationModel>(),
            registry,
            default,
            false,
            false,
            false,
            null);
    }
}
