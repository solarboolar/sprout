// Sprout's optional local MCP server. It speaks MCP over stdio and offers three read-only
// tools over the status file that the Sprout app writes when local sharing is on.
// It never acts on the PC, never uses the network and reads nothing but that one file.
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using Sprout.Core.Time;
using Sprout.Mcp;

// An empty builder: no appsettings.json, no file watchers, no extra log providers.
var builder = Host.CreateEmptyApplicationBuilder(settings: null);

// stdout carries the protocol, so anything we log must go to stderr.
builder.Logging.AddConsole(options => options.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Logging.SetMinimumLevel(LogLevel.Warning);

builder.Services.AddSingleton(new StatusReader(StatusReader.ResolvePath(), SystemClock.Instance));
builder.Services
    .AddMcpServer(options =>
    {
        options.ServerInfo = new Implementation
        {
            Name = "sprout",
            Title = "Sprout",
            Version = typeof(StatusReader).Assembly.GetName().Version?.ToString(3) ?? "0.0.0",
        };
        options.ServerInstructions =
            "Sprout is a small plant that lives in the Windows system tray of this PC and reflects its health: " +
            "memory, heat/CPU, battery and disk space. These tools read the status Sprout shares, so you can " +
            "explain why the PC feels slow and which app is responsible. They are read-only: you cannot quit " +
            "apps or change anything through them. If something needs fixing, tell the user what you found; " +
            "Sprout offers the fix in its own window and always asks them first.";
    })
    .WithStdioServerTransport()
    .WithTools<SproutTools>();

await builder.Build().RunAsync();
