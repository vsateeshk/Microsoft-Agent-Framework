# CarrierComplianceService

## Role

An independently deployable carrier-compliance agent that partner systems can call using the A2A HTTP+JSON protocol. It reviews a carrier/lane/delay evidence bundle, summarizes possible SLA exposure, and identifies missing evidence. It is advisory and receives no authoritative contract data in the demo.

## Key MAF/A2A APIs

- `AzureOpenAIClient`, `AzureCliCredential`, `.AsIChatClient()`, and `.UseOpenTelemetry(...)` construct a model client without enabling sensitive prompt capture in [Program.cs](Program.cs#L13).
- `builder.AddAIAgent(name, instructions)` registers the `CarrierComplianceAgent` in [Program.cs](Program.cs#L23).
- `AddA2AServer()` enables the agent's A2A service registration in [Program.cs](Program.cs#L27), and `MapA2AHttpJson(agent, path: "/a2a/carrier-compliance")` exposes the protocol endpoint in [Program.cs](Program.cs#L41).
- `AddServiceDefaults()`, `AddOpenApi()`, and Development-only `MapOpenApi()` configure service defaults and discovery docs in [Program.cs](Program.cs#L8).

## Step-by-step execution flow

1. AppHost supplies the Azure endpoint and deployment; Azure CLI supplies local identity.
2. The service creates an `IChatClient`, registers the `AIAgent`, and calls `AddA2AServer()`.
3. `MapA2AHttpJson` handles agent discovery and A2A message routes under `/a2a/carrier-compliance`.
4. The ControlTower API posts an A2A `message:stream` envelope with `messageId`, `contextId` (order ID), and text evidence.
5. The response is summarized into an API trace and passed as context to the group chat.

## Configuration and run

Run through SupplyChain.AppHost for the recommended setup. Direct run needs `AZURE_OPENAI_ENDPOINT`, `AZURE_OPENAI_DEPLOYMENT_NAME`, Azure CLI login, and .NET 10. If launched standalone, adjust the HTTP address in the `.http` file. The A2A route is independent of the dashboard and can be called by an external compatible partner agent.

## Copy/paste A2A request

The complete payload is in [CarrierComplianceService.http](CarrierComplianceService.http). Send it to `POST /a2a/carrier-compliance/message:stream`:

```json
{
  "message": {
    "kind": "message",
    "role": 1,
    "parts": [{
      "kind": "text",
      "text": "Assess carrier BLUEWAVE on lane PORT-LAX to PHOENIX-AZ. Order ORD-78421 has an 18-hour delay caused by a berth closure. State evidence, SLA breach and escalation implications.",
      "metadata": {}
    }],
    "messageId": "msg-ord-78421-compliance",
    "contextId": "ORD-78421"
  }
}
```

Branch prompts: “Evaluate an 18-hour berth closure and list missing contractual facts”; “Evaluate a 2-hour lane delay and state whether the supplied terms establish a breach”; “Carrier NORTHSTAR reports a missed ETA but supplies no timestamps—what evidence is needed?”. The agent is instructed to disclose assumptions and not claim ticket or contract changes.
