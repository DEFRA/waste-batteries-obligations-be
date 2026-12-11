using Microsoft.Extensions.Options;

namespace WasteBatteriesObligationsBe.Events.Consumer;

// Checked when the host starts. A consumer that is on with a placeholder queue would retry forever.
internal sealed class EventConsumerOptionsValidator(
    IConfiguration configuration,
    string sectionName,
    string? queueName) : IValidateOptions<EventConsumerOptions>
{
    public ValidateOptionsResult Validate(string? name, EventConsumerOptions options)
    {
        if (!string.Equals(name, sectionName, StringComparison.Ordinal))
        {
            return ValidateOptionsResult.Skip;
        }

        ArgumentNullException.ThrowIfNull(options);
        var errors = new List<string>();
        RequireRange(errors, options.WaitTimeSeconds, 0, 20, Setting("WaitTimeSeconds"));
        RequireRange(errors, options.MaxMessages, 1, 10, Setting("MaxMessages"));
        RequireRange(errors, options.VisibilityTimeoutSeconds, 1, 43_200, Setting("VisibilityTimeoutSeconds"));
        RequireAtLeast(errors, options.ReceiveErrorDelaySeconds, 1, Setting("ReceiveErrorDelaySeconds"));

        if (options.Enabled)
        {
            AddEnabledErrors(errors, options);
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private void AddEnabledErrors(List<string> errors, EventConsumerOptions options)
    {
        if (!IsHttpUrl(options.QueueUrl))
        {
            errors.Add($"{Setting("QueueUrl")} must be an absolute http or https URL when the consumer is on.");
            return;
        }

        if (queueName is not null
            && !options.QueueUrl.EndsWith("/" + queueName, StringComparison.Ordinal))
        {
            errors.Add($"{Setting("QueueUrl")} must be the {queueName} queue URL when the consumer is on.");
        }

        if (!string.IsNullOrWhiteSpace(options.ServiceUrl) && !IsHttpUrl(options.ServiceUrl))
        {
            errors.Add($"{Setting("ServiceUrl")} must be an absolute http or https URL when it is set.");
        }
    }

    // A key set on the consumer names that section. Otherwise it names the shared defaults.
    private string Setting(string key)
    {
        if (Has(sectionName, key))
        {
            return $"{sectionName}:{key}";
        }

        if (Has(EventConsumerDefaults.SectionName, key) || !IsConsumerSetting(key))
        {
            return $"{EventConsumerDefaults.SectionName}:{key}";
        }

        return $"{sectionName}:{key}";
    }

    private bool Has(string section, string key)
    {
        var bound = configuration.GetSection(section);
        return bound[key] is not null || bound.GetSection(key).Exists();
    }

    private static bool IsConsumerSetting(string key) =>
        key is "Enabled" or "QueueUrl" or "ServiceUrl";

    private static void RequireRange(List<string> errors, int value, int minimum, int maximum, string name)
    {
        if (value < minimum || value > maximum)
        {
            errors.Add($"{name} must be from {minimum} to {maximum}.");
        }
    }

    private static void RequireAtLeast(List<string> errors, int value, int minimum, string name)
    {
        if (value < minimum)
        {
            errors.Add($"{name} must be at least {minimum}.");
        }
    }

    private static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}
