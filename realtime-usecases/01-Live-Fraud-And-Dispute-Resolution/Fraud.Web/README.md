# Fraud.Web

## Role

An interactive server-rendered Blazor dashboard that simulates a live payment-risk command center. It sends synthetic transaction alerts, displays API workflow SSE traces as they arrive, offers analyst approval/rejection controls, and streams follow-up chat through the AG-UI protocol.

## Key APIs and implementation points

- ASP.NET Core Blazor registration uses `AddRazorComponents().AddInteractiveServerComponents()` and `MapRazorComponents<App>().AddInteractiveServerRenderMode()` in [Program.cs](Program.cs#L4-L17).
- `FraudApiClient.AnalyzeStreamingAsync(...)` posts the transaction with `ResponseHeadersRead`, parses `trace`/`result`/`error` SSE events, and invokes the component callback in [FraudApiClient.cs](Services/FraudApiClient.cs#L24).
- `AGUIChatClient`, `AsAIAgent(...)`, and `RunStreamingAsync(...)` consume the API's AG-UI endpoint in [FraudApiClient.cs](Services/FraudApiClient.cs#L93). Each streamed text update is sent to a UI callback.
- Approval decisions POST an `ApprovalDecision` to the API through `DecideApprovalAsync(...)` in [FraudApiClient.cs](Services/FraudApiClient.cs#L81-L89).
- The UI fields, workflow trace timeline, approval controls, and streamed chat are in [Home.razor](Components/Pages/Home.razor#L1); its transaction form defaults to a `$725.50` high-value sandbox case.

## Step-by-step execution flow

1. `Program.cs` configures interactive server-side Blazor and registers a typed `HttpClient` for `FraudApiClient`.
2. On **Run fraud triage**, the component creates a `TransactionAlert` from form values and sends it to `/api/transactions/analyze/stream`.
3. The API streams each agent trace; the UI appends each event into the case timeline and renders immediately. The final `result` populates the case card and action panel.
4. For pending actions, the analyst selects Approve or Reject. The client posts the decision and displays the returned tool outcome as a timeline event.
5. In the chat panel, `AGUIChatClient` connects to `/agui/fraud`; each MAF `AgentRunResponseUpdate` text chunk is appended to the response in real time.

## Configuration and run

`appsettings.json` defaults the standalone API base to `http://localhost:5280`. Aspire overrides it with `http://fraud-api` and service discovery. Run the AppHost for the recommended setup; see [the use-case README](../README.md#run). No Azure credentials belong in this project or its appsettings.

## Copy/paste live prompts and branches

- In the dashboard chat, try “What evidence is needed for a high-value card dispute?” (chargeback retrieval).
- Try “When does a corporate-card freeze require an analyst?” (containment and approval policy retrieval).
- For a transaction tool call and high-value approval, use the prefilled `TX-1001`, `CUST-2048`, merchant `Harbor & Pine Electronics`, and amount `725.50`, then approve or reject.
- For a corporate-card gate, tick **Corporate card**, set `$250.00`, then approve or reject the freeze proposal.
- For the ungated branch, set `$250.00` and clear **Corporate card**.
- Toggle **Use sequential review pipeline** to compare workflow topology with handoff routing.

The dashboard and approval endpoint are demonstrative, not an authenticated banking workstation. Do not use the UI as a model for production analyst identity, payment authorization, or handling real cardholder data.
