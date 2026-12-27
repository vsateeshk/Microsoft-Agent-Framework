# Fraud.ServiceDefaults

## Role

Shared Aspire conventions consumed by Fraud.Api and Fraud.Web. It provides health checks, service discovery, long-running HTTP resilience defaults, and OpenTelemetry logs/traces/metrics/exporter setup. The project targets `net10.0` and references the framework plus the pinned 10.5.x / 1.15.x packages in [Fraud.ServiceDefaults.csproj](Fraud.ServiceDefaults.csproj#L1).

## Key APIs

- `AddServiceDefaults<TBuilder>(...)` centralizes dependency registration in [Extensions.cs](Extensions.cs#L18-L59).
- `AddStandardResilienceHandler(...)` uses five-minute total timeout, three-minute attempt timeout, a six-minute circuit-breaker sampling window, and two retries in [Extensions.cs](Extensions.cs#L25-L33). In production, retries must be reviewed per operation; never blindly retry a non-idempotent payment call.
- `AddOpenTelemetry()`, `WithMetrics(...)`, and `WithTracing(...)` configure ASP.NET Core, HttpClient, runtime and MAF/AI activity sources in [Extensions.cs](Extensions.cs#L38).
- `MapDefaultEndpoints()` exposes `/health` and `/alive` only in Development in [Extensions.cs](Extensions.cs#L61).

## Execution flow

1. Each web host calls `builder.AddServiceDefaults()` before building its app.
2. HTTP clients inherit service discovery and the long-timeout resilience handler.
3. Traces include the host's own activity source and wildcard MAF/AI activity sources; OTLP export is enabled when `OTEL_EXPORTER_OTLP_ENDPOINT` is configured.
4. Each host calls `app.MapDefaultEndpoints()` to expose development readiness/liveness probes.

No direct prompt contents are enabled as sensitive telemetry in this service. Do not add raw customer data, PANs, credentials, or tool arguments as trace attributes.

## Local tests

Start the Aspire host from the use-case folder. In the Aspire Dashboard, inspect API and dashboard health, outgoing HTTP spans, and runtime metrics. If running outside Aspire, set an OTLP endpoint explicitly to export traces; otherwise the instrumentation remains local to the process.

## Sample live scenarios

This project has no agents or business input routes. It provides cross-cutting behavior for the other projects while they process: a `$725.50` high-value case, a `$250` consumer-card case, a corporate card freeze, and policy-retrieval/chat interactions. Confirm traces are correlated across dashboard → API and health endpoints respond during the run.
