# SupplyChain.ServiceDefaults

## Role

Shared .NET Aspire defaults used by ControlTower.Api, CarrierComplianceService, FreightCalculatorService, and OrderControlTower.Web. It provides health/liveness endpoints, service discovery, long-running HTTP resilience, OpenTelemetry metrics/tracing/log export, and a common application configuration surface. Package pins follow the inspected .NET 10.5/OTel 1.15 reference set in [SupplyChain.ServiceDefaults.csproj](SupplyChain.ServiceDefaults.csproj#L1).

## Key APIs

- `AddServiceDefaults<TBuilder>(...)` is called by each web host; see [Extensions.cs](Extensions.cs#L17).
- `AddStandardResilienceHandler(...)` sets long AI-oriented request timeouts, a circuit breaker and bounded retries in [Extensions.cs](Extensions.cs#L24). Retry semantics must be adjusted before adding mutations.
- `AddOpenTelemetry()`, `.WithMetrics(...)`, `.WithTracing(...)`, `AddSource("*Microsoft.Extensions.Agents*")`, and optional `UseOtlpExporter()` configure telemetry in [Extensions.cs](Extensions.cs#L41).
- `MapDefaultEndpoints()` maps `/health` and `/alive` in Development in [Extensions.cs](Extensions.cs#L59).

## Execution flow

1. Each ASP.NET Core project invokes `builder.AddServiceDefaults()` before adding its own services.
2. Resilient, discovered `HttpClient`s resolve service names such as `carrier-compliance` and `freight-calculator` from Aspire configuration.
3. Request, HTTP dependency, MAF and runtime telemetry is emitted; OTLP export is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is present.
4. Development health probes stay out of normal request tracing to reduce noise.

## Test data / live paths

This library does not accept order payloads. To exercise its cross-cutting defaults, run the simulator with the default payload `ORD-78421` / `BLUEWAVE` / `SKU-CH-42`, then change the order to `ORD-88901`, `NORTHSTAR`, `SKU-CO-17`, 30 units, and an 8-hour delay. Inspect correlated trace spans for the API-to-freight HTTP call and API-to-A2A carrier call. For the hosted issue tool branch, set `HOSTED_ISSUE_MCP_URL`; the local-only scenario leaves it unset.

## Operational cautions

Telemetry must not contain real customer addresses, order PII, hosted MCP credentials, full prompts, or raw tool arguments. Keep retries restricted to safe/idempotent reads; a future shipment mutation or customer credit endpoint needs operation-specific idempotency and no blind retries.
