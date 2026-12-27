using Azure.AI.Projects;
using Azure.Identity;
using DotNetEnv;
using Microsoft.Agents.AI.Foundry;
using Microsoft.Agents.AI.Foundry.Hosting;

// Optional local .env loading; Foundry injects FOUNDRY_PROJECT_ENDPOINT at deployment time.
Env.NoClobber().TraversePath().Load();

var projectEndpoint = new Uri(Environment.GetEnvironmentVariable("FOUNDRY_PROJECT_ENDPOINT")
    ?? throw new InvalidOperationException("FOUNDRY_PROJECT_ENDPOINT is not set."));
var model = FirstNonBlank(
    Environment.GetEnvironmentVariable("FOUNDRY_MODEL"),
    Environment.GetEnvironmentVariable("AZURE_AI_MODEL_DEPLOYMENT_NAME"),
    "gpt-4o");
var agentName = FirstNonBlank(Environment.GetEnvironmentVariable("AGENT_NAME"), "healthcare-prior-auth-reviewer");

// Foundry's project client delegates model access, identity and policy to the managed project.
// This host intentionally wraps a Foundry project-backed agent rather than the self-hosted API agent.
var projectClient = new AIProjectClient(projectEndpoint, new DefaultAzureCredential());
var healthcareAgent = projectClient.AsAIAgent(
    model: model,
    instructions: "You are a healthcare operations assistant hosted through Microsoft Foundry. Provide administrative triage and prior-authorization workflow support using only the data supplied in the request. Do not diagnose, prescribe, or substitute for a licensed clinician. Always require clinician sign-off before presenting a final care or authorization disposition.",
    name: agentName,
    description: "Foundry-hosted healthcare triage and prior-authorization workflow agent");

var builder = WebApplication.CreateBuilder(args);
builder.AddFoundryResponses(healthcareAgent);

var app = builder.Build();
app.MapFoundryResponses();
app.Run();

static string FirstNonBlank(params string?[] candidates) =>
    Array.Find(candidates, candidate => !string.IsNullOrWhiteSpace(candidate))!;
