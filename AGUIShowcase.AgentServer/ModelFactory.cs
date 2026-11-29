using System.ClientModel;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Extensions.AI;
using OpenAI;

namespace AGUIShowcase.AgentServer;

/// <summary>
/// Picks the model from configuration. With nothing configured the agent uses
/// <see cref="ScriptedTripChatClient"/>, an offline model that follows the demo script.
/// </summary>
internal static class ModelFactory
{
    public static IChatClient Create(IConfiguration configuration, ILoggerFactory loggerFactory)
    {
        var logger = loggerFactory.CreateLogger("AGUIShowcase.Model");

        if (configuration["AzureOpenAI:Endpoint"] is { Length: > 0 } azureEndpoint)
        {
            var deployment = configuration["AzureOpenAI:Deployment"] ?? "gpt-4o";
            var client = configuration["AzureOpenAI:ApiKey"] is { Length: > 0 } azureKey
                ? new AzureOpenAIClient(new Uri(azureEndpoint), new ApiKeyCredential(azureKey))
                : new AzureOpenAIClient(new Uri(azureEndpoint), new DefaultAzureCredential());
            logger.LogInformation("Using Azure OpenAI deployment {Deployment} at {Endpoint}", deployment, azureEndpoint);
            return client.GetChatClient(deployment).AsIChatClient();
        }

        if (configuration["OpenAI:ApiKey"] is { Length: > 0 } apiKey)
        {
            var model = configuration["OpenAI:Model"] ?? "gpt-4o";
            var options = new OpenAIClientOptions();
            if (configuration["OpenAI:Endpoint"] is { Length: > 0 } endpoint)
            {
                // Trailing slash matters: without it the SDK drops the last path segment, so a
                // Foundry endpoint like https://<resource>.services.ai.azure.com/openai/v1 loses "/v1".
                options.Endpoint = new Uri($"{endpoint.TrimEnd('/')}/");
            }

            var openAI = new OpenAIClient(new ApiKeyCredential(apiKey), options);

            // Responses API by default: reasoning models (e.g. gpt-6-astra on Azure AI Foundry) only
            // allow function tools with reasoning there, and it streams reasoning summaries that the
            // AG-UI adapter turns into REASONING_* events. Set OpenAI:Api=chat to use Chat Completions.
            if (string.Equals(configuration["OpenAI:Api"], "chat", StringComparison.OrdinalIgnoreCase))
            {
                logger.LogInformation("Using OpenAI model {Model} via Chat Completions", model);
                return openAI.GetChatClient(model).AsIChatClient();
            }

            logger.LogInformation("Using OpenAI model {Model} via the Responses API", model);
#pragma warning disable OPENAI001 // The Responses client is marked for evaluation in the OpenAI SDK.
            return openAI.GetResponsesClient().AsIChatClient(model);
#pragma warning restore OPENAI001
        }

        logger.LogInformation("No model configured: using the offline scripted model.");
        return new ScriptedTripChatClient();
    }
}
