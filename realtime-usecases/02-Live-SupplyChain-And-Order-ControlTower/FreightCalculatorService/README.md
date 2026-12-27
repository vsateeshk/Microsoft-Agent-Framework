# FreightCalculatorService

## Role

An isolated microservice for arithmetic that must be reproducible, using the OpenAI Responses API's Code Interpreter tool. The MAF 1.3 package family intentionally mirrors the reference section 6 Code Interpreter project. Keeping this separate avoids mixing its native Responses tool path with the MAF 1.5 `IChatClient` workflow stack.

## Key MAF and OpenAI APIs

- `AzureOpenAIClient`, `AzureCliCredential`, and `GetChatClient(...)` create the model client in [FreightInterpreterAgent.cs](FreightInterpreterAgent.cs#L44).
- `ResponseTool.CreateCodeInterpreterTool(...)`, `CodeInterpreterToolContainer`, and automatic container configuration create the Python sandbox in [FreightInterpreterAgent.cs](FreightInterpreterAgent.cs#L39). The reference marks this native tool creation with `OPENAI001`; this project scopes the suppression to that call.
- `.AsAIAgent(name, instructions, tools: tools)` registers the Code Interpreter-enabled data analyst in [FreightInterpreterAgent.cs](FreightInterpreterAgent.cs#L46).
- `AIAgent.RunAsync(prompt, cancellationToken: ...)` executes the required Python calculation in [FreightInterpreterAgent.cs](FreightInterpreterAgent.cs#L88).
- ASP.NET Core maps `POST /api/freight/calculate` in [Program.cs](Program.cs#L16); the request and response contracts are in [FreightInterpreterAgent.cs](FreightInterpreterAgent.cs#L12).

## Step-by-step execution flow

1. Aspire provides Azure OpenAI endpoint and deployment settings; the process uses `AzureCliCredential` locally.
2. ControlTower.Api sends a JSON request with order units, ETAs, order value, quote, dwell allowance, penalty, container count, and compensation percentage.
3. The service validates numeric ranges and builds a prompt requiring Python execution with explicit formulas.
4. MAF calls the native Responses Code Interpreter tool. Python computes ETA delta, reroute freight, dwell penalty, credit, and total recovery cost.
5. The response text is returned to the API, recorded as a `calculation` trace, and shared with the group-chat agents as evidence.

## Configuration and run

Recommended: start via SupplyChain.AppHost so service discovery and the same Azure secrets are configured. Direct run requires `AZURE_OPENAI_ENDPOINT`, optional `AZURE_OPENAI_DEPLOYMENT_NAME`, and `az login`. The selected deployment/endpoint must explicitly support the Responses API and Code Interpreter; a deployment that only accepts chat completions will not run the sandbox.

## Copy/paste calculation payload

Post to `POST /api/freight/calculate` using [FreightCalculatorService.http](FreightCalculatorService.http):

```json
{
  "orderId": "ORD-78421",
  "units": 24,
  "delayHours": 18,
  "originalEta": "2026-12-28T14:00:00Z",
  "revisedEta": "2026-12-29T08:00:00Z",
  "orderValueUsd": 240.00,
  "incrementalFreightPerUnitUsd": 4.50,
  "freeDwellHours": 4,
  "penaltyPerContainerHourUsd": 85.00,
  "containerCount": 1,
  "proposedCustomerCreditPercent": 5.0
}
```

For a second branch, change `units` to `30`, delay to `8`, incremental freight to `11.25`, order value to `1299.99`, free dwell to `2`, penalty to `142.50`, container count to `3`, and customer credit to `7.5`. The Python interpreter must calculate from changed values and output each component. These are example estimates; the result is not a carrier contract calculation until verified.
