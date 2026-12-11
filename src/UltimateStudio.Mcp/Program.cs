using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace UltimateStudio.Mcp;

public static class Program
{
    public static async Task<int> Main(string[] args)
    {
        string? customDataDir = null;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i].Equals("--data-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                customDataDir = args[++i];
            }
        }

        using var runtime = await McpStudioRuntime.CreateAndInitializeAsync(customDataDir);
        runtime.Logger.Info($"UltimateStudio.Mcp đang khởi động STDIO transport (DataRoot: {runtime.DataRoot}).");

        var builder = Host.CreateApplicationBuilder(args);

        // Tuyệt đối giữ stdout sạch cho MCP JSON-RPC 2.0 frames; mọi log chuyển sang stderr.
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole(options =>
        {
            options.LogToStandardErrorThreshold = LogLevel.Trace;
        });

        builder.Services.AddSingleton(runtime);
        builder.Services
            .AddMcpServer(options =>
            {
                options.ServerInfo = new()
                {
                    Name = "ultimate_studio",
                    Version = "0.2.5-p0"
                };
            })
            .WithStdioServerTransport()
            .WithToolsFromAssembly();

        using var host = builder.Build();
        await host.RunAsync();
        return 0;
    }
}
