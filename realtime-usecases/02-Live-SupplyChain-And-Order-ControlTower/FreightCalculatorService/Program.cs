using FreightCalculatorService;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.Services.AddSingleton<FreightInterpreterAgent>();

var app = builder.Build();
app.MapDefaultEndpoints();

app.MapGet("/", () => TypedResults.Ok(new
{
    service = "Freight and ETA Code Interpreter",
    endpoint = "/api/freight/calculate"
}));

app.MapPost("/api/freight/calculate", async (
    FreightCalculationRequest request,
    FreightInterpreterAgent interpreter,
    CancellationToken cancellationToken) =>
{
    var calculation = await interpreter.CalculateAsync(request, cancellationToken);
    return TypedResults.Ok(new FreightCalculationResponse(calculation));
})
    .WithName("CalculateFreightImpact")
    .WithSummary("Run Python Code Interpreter calculations for port dwell, ETA, freight, and customer compensation.");

app.Run();
