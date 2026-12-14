using Amazon;
using Amazon.SQS;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using WasteBatteriesObligationsBe.Events;
using WasteBatteriesObligationsBe.Events.Consumer;
using WasteBatteriesObligationsBe.ObligationCalculation.Events;

namespace WasteBatteriesObligationsBe.Tests.Unit.Events.Consumer;

public class EventConsumerServiceCollectionTests
{
    private const string SectionName = "SampleEventConsumer";

    [Fact]
    public void AddEventConsumer_WhenTheConsumerIsOff_DoesNotRegisterTheSqsClient()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = Config(($"{SectionName}:Enabled", "false"));

        services.AddEventConsumer(configuration, SectionName);
        using var provider = services.BuildServiceProvider();

        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IAmazonSQS));
        Assert.False(provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName).Enabled);
    }

    [Fact]
    public void AddEventConsumer_WhenTheConsumerIsOn_RegistersTheSqsClientForFloci()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = Config(
            ($"{SectionName}:Enabled", "true"),
            ($"{SectionName}:QueueUrl", "http://localhost:4566/000000000000/sample-queue"),
            ($"{SectionName}:ServiceUrl", "http://floci:4566"));

        services.AddEventConsumer(configuration, SectionName, "sample-queue");
        using var provider = services.BuildServiceProvider();

        Assert.Contains(provider.GetServices<IHostedService>(), service => service is EventConsumer);
        var client = Assert.IsType<AmazonSQSClient>(provider.GetRequiredService<IAmazonSQS>());
        Assert.Equal("http://floci:4566/", client.Config.ServiceURL);
        Assert.Equal(RegionEndpoint.EUWest2.SystemName, client.Config.AuthenticationRegion);
    }

    [Fact]
    public void AddEventConsumer_WhenServiceUrlIsEmpty_UsesTheEuWest2Endpoint()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = Config(
            ($"{SectionName}:Enabled", "true"),
            ($"{SectionName}:QueueUrl", $"https://sqs.eu-west-2.amazonaws.com/332499610595/{PomSubmissionEventConsumer.QueueName}"));

        services.AddEventConsumer(configuration, SectionName, PomSubmissionEventConsumer.QueueName);
        using var provider = services.BuildServiceProvider();

        var client = Assert.IsType<AmazonSQSClient>(provider.GetRequiredService<IAmazonSQS>());
        Assert.Equal(RegionEndpoint.EUWest2, client.Config.RegionEndpoint);
        Assert.True(string.IsNullOrEmpty(client.Config.ServiceURL));
    }

    [Fact]
    public void Validate_WhenTheOptionsBelongToAnotherConsumer_SkipsThem()
    {
        var configuration = Config(($"{SectionName}:Enabled", "false"));
        var validator = new EventConsumerOptionsValidator(configuration, SectionName, "sample-queue");

        var result = validator.Validate("Other", new EventConsumerOptions());

        Assert.True(result.Skipped);
    }

    [Fact]
    public void Validate_WhenTheQueueUrlIsMissing_NamesTheConsumerSection()
    {
        var configuration = Config(($"{SectionName}:Enabled", "true"));
        var validator = new EventConsumerOptionsValidator(configuration, SectionName, "sample-queue");

        var result = validator.Validate(SectionName, new EventConsumerOptions { Enabled = true });

        Assert.True(result.Failed);
        Assert.Contains($"{SectionName}:QueueUrl", result.FailureMessage, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenTheQueueUrlIsNotAUrl_RejectsTheOptions()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{SectionName}:Enabled", "true"),
            ($"{SectionName}:QueueUrl", "set-automatically-when-deployed"));

        services.AddEventConsumer(configuration, SectionName, PomSubmissionEventConsumer.QueueName);
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName));

        Assert.Contains($"{SectionName}:QueueUrl", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenTheQueueUrlNamesAnotherQueue_RejectsTheOptions()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{SectionName}:Enabled", "true"),
            ($"{SectionName}:QueueUrl", "http://localhost:4566/000000000000/other-queue"));

        services.AddEventConsumer(configuration, SectionName, "sample-queue");
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName));

        Assert.Contains("sample-queue", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenServiceUrlIsNotAUrl_RejectsTheOptions()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{SectionName}:Enabled", "true"),
            ($"{SectionName}:QueueUrl", "http://localhost:4566/000000000000/sample-queue"),
            ($"{SectionName}:ServiceUrl", "floci"));

        services.AddEventConsumer(configuration, SectionName, "sample-queue");
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName));

        Assert.Contains($"{SectionName}:ServiceUrl", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenTheConsumerSetsADefault_UsesTheConsumerValue()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{EventConsumerDefaults.SectionName}:WaitTimeSeconds", "5"),
            ($"{SectionName}:Enabled", "false"),
            ($"{SectionName}:WaitTimeSeconds", "12"));

        services.AddEventConsumer(configuration, SectionName);
        using var provider = services.BuildServiceProvider();

        var options = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName);

        Assert.Equal(12, options.WaitTimeSeconds);
        Assert.False(options.Enabled);
    }

    [Fact]
    public void AddEventConsumer_WhenOnlyTheDefaultIsInvalid_NamesTheDefaultSection()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{EventConsumerDefaults.SectionName}:WaitTimeSeconds", "21"),
            ($"{SectionName}:Enabled", "false"));

        services.AddEventConsumer(configuration, SectionName);
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName));

        Assert.Contains($"{EventConsumerDefaults.SectionName}:WaitTimeSeconds", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenTheTimingsAreBelowTheMinimum_NamesEachSetting()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{SectionName}:Enabled", "false"),
            ($"{SectionName}:WaitTimeSeconds", "-1"),
            ($"{SectionName}:VisibilityTimeoutSeconds", "0"),
            ($"{SectionName}:ReceiveErrorDelaySeconds", "0"));

        services.AddEventConsumer(configuration, SectionName);
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName));

        Assert.Contains($"{SectionName}:WaitTimeSeconds", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"{SectionName}:VisibilityTimeoutSeconds", exception.Message, StringComparison.Ordinal);
        Assert.Contains($"{SectionName}:ReceiveErrorDelaySeconds", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenTheConsumerValueIsInvalid_NamesTheConsumerSection()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ($"{SectionName}:Enabled", "false"),
            ($"{SectionName}:MaxMessages", "11"));

        services.AddEventConsumer(configuration, SectionName);
        using var provider = services.BuildServiceProvider();

        var exception = Assert.Throws<OptionsValidationException>(() =>
            _ = provider.GetRequiredService<IOptionsMonitor<EventConsumerOptions>>().Get(SectionName));

        Assert.Contains($"{SectionName}:MaxMessages", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenTwoConsumersUseDifferentEndpoints_Throws()
    {
        var services = new ServiceCollection();
        var configuration = Config(
            ("One:Enabled", "true"),
            ("One:QueueUrl", "http://localhost:4566/000000000000/one"),
            ("One:ServiceUrl", "http://localhost:4566"),
            ("Two:Enabled", "true"),
            ("Two:QueueUrl", "http://localhost:4567/000000000000/two"),
            ("Two:ServiceUrl", "http://localhost:4567"));

        services.AddEventConsumer(configuration, "One", "one");

        var exception = Assert.Throws<InvalidOperationException>(() =>
            services.AddEventConsumer(configuration, "Two", "two"));

        Assert.Contains("share one SQS endpoint", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AddEventConsumer_WhenThePomSubmissionConsumerIsOff_HandlesTheThreeSubmissionTypes()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var configuration = Config(($"{PomSubmissionEventConsumer.SectionName}:Enabled", "false"));
        services.AddSingleton<IConfiguration>(configuration);

        services.AddEventHandler<PomSubmissionEventHandler>();
        services.AddEventConsumer(configuration, PomSubmissionEventConsumer.SectionName, PomSubmissionEventConsumer.QueueName);
        using var provider = services.BuildServiceProvider();
        var dispatcher = provider.GetRequiredService<EventDispatcher>();

        Assert.NotNull(dispatcher.Find(PomSubmissionEventTypes.Created));
        Assert.NotNull(dispatcher.Find(PomSubmissionEventTypes.Amended));
        Assert.NotNull(dispatcher.Find(PomSubmissionEventTypes.Saved));
        Assert.Null(dispatcher.Find("RegistrationChanged"));
        Assert.DoesNotContain(services, descriptor => descriptor.ServiceType == typeof(IAmazonSQS));
    }

    private static IConfiguration Config(params (string Key, string Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.ToDictionary(pair => pair.Key, pair => (string?)pair.Value))
            .Build();
}
