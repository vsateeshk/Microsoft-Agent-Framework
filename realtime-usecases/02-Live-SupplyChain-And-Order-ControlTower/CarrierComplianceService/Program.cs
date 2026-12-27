using A2A.AspNetCore;
using Azure.AI.OpenAI;
using Azure.Identity;
using Microsoft.Agents.AI;
using Microsoft.Agents.AI.Hosting;
using Microsoft.Agents.AI.Hosting.A2A;
using Microsoft.Extensions.AI;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddOpenApi();

var endpoint = Environment.GetEnvironmentVariable("AZURE_OPENAI_ENDPOINT")
    ?? throw new InvalidOperationException("Set AZURE_OPENAI_ENDPOINT in AppHost User Secrets.");
var deploymentName = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME") ?? "gpt-5-mini";
IChatClient chatClient = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential())
    .GetChatClient(deploymentName)
    .AsIChatClient()
    .AsBuilder()
    .UseOpenTelemetry(configure: options => options.EnableSensitiveData = false)
    .Build();
builder.Services.AddSingleton(chatClient);

var carrierComplianceAgent = builder.AddAIAgent(
    name: "CarrierComplianceAgent",
    instructions: "You are a carrier compliance specialist. Evaluate the supplied carrier, lane, delay evidence, and SLA terms. Distinguish contractual facts from recommendations, cite the SLA details provided by the caller, and never claim to create an external ticket or alter a contract.");
carrierComplianceAgent.AddA2AServer();

var app = builder.Build();
app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapGet("/", () => Results.Ok(new
{
    service = "Carrier Compliance A2A Agent",
    protocol = "A2A HTTP+JSON",
    endpoint = "/a2a/carrier-compliance",
    discovery = "/.well-known/agent-card.json"
}));
app.MapA2AHttpJson(carrierComplianceAgent, path: "/a2a/carrier-compliance");
app.Run();
