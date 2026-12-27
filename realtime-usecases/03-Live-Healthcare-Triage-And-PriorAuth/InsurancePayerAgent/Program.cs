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
var deployment = Environment.GetEnvironmentVariable("AZURE_OPENAI_DEPLOYMENT_NAME") ?? "gpt-5-mini";
IChatClient chatClient = new AzureOpenAIClient(new Uri(endpoint), new AzureCliCredential())
    .GetChatClient(deployment)
    .AsIChatClient()
    .AsBuilder()
    .UseOpenTelemetry(configure: options => options.EnableSensitiveData = false)
    .Build();
builder.Services.AddSingleton(chatClient);

var payerAgent = builder.AddAIAgent(
    name: "InsurancePayerAgent",
    instructions: "You are an external insurance prior-authorization review agent for a synthetic demonstration plan. Evaluate the supplied service, reason, and synthetic plan criteria. Return an administrative coverage checklist and a provisional status (criteria met, more information needed, or criteria not met). Cite only the criteria included in the request. State clearly that this is a mock policy decision, not a coverage guarantee or actual payer response. Never diagnose, recommend treatment, or make clinical decisions.");
payerAgent.AddA2AServer();

var app = builder.Build();
app.MapDefaultEndpoints();
if (app.Environment.IsDevelopment())
    app.MapOpenApi();

app.MapGet("/", () => TypedResults.Ok(new
{
    service = "InsurancePayerAgent",
    protocol = "A2A HTTP+JSON",
    endpoint = "/a2a/insurance-prior-auth"
}));
app.MapA2AHttpJson(payerAgent, path: "/a2a/insurance-prior-auth");
app.Run();
