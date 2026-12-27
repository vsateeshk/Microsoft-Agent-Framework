# Supply chain MCP development notes

- The local warehouse server uses the official .NET MCP SDK `ModelContextProtocol` package. Keep stdio protocol messages on stdout; emit all diagnostics to stderr.
- Preserve tool descriptions and input constraints because the MAF agent discovers MCP tool schemas at runtime.
- Never put credentials in MCP tool arguments, appsettings files, logs, or prompt transcripts. Hosted issue-tracker MCP should use an approved HTTPS endpoint, narrow tool allowlist, and managed authentication.
- Reference documentation: [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk), [official MCP C# server guide](https://modelcontextprotocol.io/docs/develop/build-server), [MCP specification](https://modelcontextprotocol.io/specification/).
