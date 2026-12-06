using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Sprout.Mcp;

namespace Sprout.Core.Tests.Mcp;

/// <summary>
/// Starts the real server process and talks to it the way an MCP client does: one JSON-RPC
/// message per line on stdin, answers on stdout. No SDK client in between, so these tests
/// prove what actually goes over the wire.
/// </summary>
public sealed class StdioServerTests : IDisposable
{
    private readonly SampleStatusFiles _files = new();

    public void Dispose() => _files.Dispose();

    [Fact]
    public async Task Server_answers_tools_list_over_stdio()
    {
        await using var server = await ServerProcess.StartAsync(_files.StatusFile);

        var tools = (await server.RequestAsync("tools/list", new { })).GetProperty("tools").EnumerateArray().ToList();

        Assert.Equal(
            ["get_mood_history", "get_status", "get_top_apps"],
            tools.Select(tool => tool.GetProperty("name").GetString()).Order());
        Assert.All(tools, tool =>
        {
            Assert.False(string.IsNullOrWhiteSpace(tool.GetProperty("description").GetString()));
            Assert.Equal("object", tool.GetProperty("inputSchema").GetProperty("type").GetString());
            Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean());
        });
    }

    [Fact]
    public async Task Server_introduces_itself_as_sprout()
    {
        await using var server = await ServerProcess.StartAsync(_files.StatusFile);

        Assert.Equal("sprout", server.Initialized.GetProperty("serverInfo").GetProperty("name").GetString());
        Assert.True(server.Initialized.GetProperty("capabilities").TryGetProperty("tools", out _));
        Assert.Contains("read-only", server.Initialized.GetProperty("instructions").GetString());
    }

    [Fact]
    public async Task Tools_read_the_file_named_by_the_environment_variable()
    {
        _files.WriteFresh(SampleStatusFiles.Wilted, DateTimeOffset.UtcNow);
        await using var server = await ServerProcess.StartAsync(_files.StatusFile);

        var status = JsonDocument.Parse(await server.CallToolAsync("get_status")).RootElement;
        Assert.Equal("wilted", status.GetProperty("mood").GetString());
        Assert.Equal("Pixel Studio", status.GetProperty("culprit").GetProperty("name").GetString());

        var apps = JsonDocument.Parse(await server.CallToolAsync("get_top_apps", new { limit = 2, sortBy = "cpu" })).RootElement;
        Assert.Equal(
            ["Web Browser", "Pixel Studio"],
            apps.GetProperty("apps").EnumerateArray().Select(app => app.GetProperty("name").GetString()));

        var history = JsonDocument.Parse(await server.CallToolAsync("get_mood_history", new { hours = 1 })).RootElement;
        Assert.Equal(2, history.GetProperty("spans").GetArrayLength());
    }

    [Fact]
    public async Task Missing_file_gets_a_polite_answer_not_an_error()
    {
        await using var server = await ServerProcess.StartAsync(_files.StatusFile);

        foreach (var tool in new[] { "get_status", "get_top_apps", "get_mood_history" })
        {
            Assert.StartsWith("Sprout isn't running or sharing is off.", await server.CallToolAsync(tool));
        }
    }

    [Fact]
    public async Task Server_notices_the_file_appearing_and_going_stale_while_it_runs()
    {
        await using var server = await ServerProcess.StartAsync(_files.StatusFile);
        Assert.StartsWith(StatusReader.NotRunningMessage, await server.CallToolAsync("get_status"));

        _files.WriteFresh(SampleStatusFiles.Thriving, DateTimeOffset.UtcNow);
        Assert.Contains("\"mood\": \"thriving\"", await server.CallToolAsync("get_status"));

        _files.WriteFresh(SampleStatusFiles.Thriving, DateTimeOffset.UtcNow - TimeSpan.FromHours(2));
        var stale = await server.CallToolAsync("get_status");
        Assert.StartsWith(StatusReader.NotRunningMessage, stale);
        Assert.Contains("2 hours ago", stale);
    }

    [Fact]
    public async Task Server_also_answers_clients_that_skip_the_initialize_handshake()
    {
        // MCP revision 2026-07-28 (which Claude Code asks stdio servers for by default) has no
        // "initialize": the client discovers the server, then describes itself on every request.
        _files.WriteFresh(SampleStatusFiles.Wilted, DateTimeOffset.UtcNow);
        await using var server = await ServerProcess.StartAsync(_files.StatusFile, initialize: false);
        var meta = new Dictionary<string, object>
        {
            ["io.modelcontextprotocol/protocolVersion"] = "2026-07-28",
            ["io.modelcontextprotocol/clientCapabilities"] = new { },
            ["io.modelcontextprotocol/clientInfo"] = new { name = "sprout-tests", version = "1.0" },
        };

        var discovered = await server.RequestAsync("server/discover", new { _meta = meta });
        Assert.Contains(
            "2026-07-28",
            discovered.GetProperty("supportedVersions").EnumerateArray().Select(version => version.GetString()));

        var tools = await server.RequestAsync("tools/list", new { _meta = meta });
        Assert.Equal(
            ["get_mood_history", "get_status", "get_top_apps"],
            tools.GetProperty("tools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString()).Order());

        var called = await server.RequestAsync(
            "tools/call", new { name = "get_status", arguments = new { }, _meta = meta });
        Assert.Contains("\"mood\": \"wilted\"", called.GetProperty("content")[0].GetProperty("text").GetString());
    }

    [Fact]
    public async Task Server_has_no_tool_that_acts()
    {
        await using var server = await ServerProcess.StartAsync(_files.StatusFile);

        var error = await Assert.ThrowsAsync<ServerProcess.RpcException>(
            () => server.RequestAsync("tools/call", new { name = "quit_app", arguments = new { name = "Pixel Studio" } }));

        Assert.Contains("quit_app", error.Message);
    }

    [Fact]
    public async Task Server_exits_when_the_client_closes_its_input()
    {
        var server = await ServerProcess.StartAsync(_files.StatusFile);
        await using (server)
        {
            Assert.True(await server.CloseInputAndWaitForExitAsync(), "the server should stop when stdin closes");
        }
    }

    /// <summary>The server process plus the few lines of JSON-RPC needed to drive it.</summary>
    private sealed class ServerProcess : IAsyncDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);

        private readonly Process _process;
        private readonly StringBuilder _stderr = new();
        private int _lastId;

        private ServerProcess(Process process) => _process = process;

        /// <summary>The server's answer to "initialize".</summary>
        public JsonElement Initialized { get; private set; }

        /// <param name="initialize">Do the classic initialize handshake before returning.</param>
        public static async Task<ServerProcess> StartAsync(string statusFile, bool initialize = true)
        {
            var serverDll = FindServerDll();
            var start = new ProcessStartInfo
            {
                FileName = FindDotnet(),
                WorkingDirectory = Path.GetDirectoryName(serverDll)!,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            start.ArgumentList.Add(serverDll);
            start.Environment[StatusReader.PathEnvironmentVariable] = statusFile;

            var server = new ServerProcess(Process.Start(start)!);
            server._process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    lock (server._stderr)
                    {
                        server._stderr.AppendLine(e.Data);
                    }
                }
            };
            server._process.BeginErrorReadLine();
            if (!initialize)
            {
                return server;
            }

            try
            {
                server.Initialized = await server.RequestAsync("initialize", new
                {
                    protocolVersion = "2025-11-25",
                    capabilities = new { },
                    clientInfo = new { name = "sprout-tests", version = "1.0" },
                });
                await server.SendAsync(new { jsonrpc = "2.0", method = "notifications/initialized" });
                return server;
            }
            catch
            {
                await server.DisposeAsync();
                throw;
            }
        }

        /// <summary>Calls a tool and returns the text it answered with.</summary>
        public async Task<string> CallToolAsync(string name, object? arguments = null)
        {
            var result = await RequestAsync("tools/call", new { name, arguments = arguments ?? new { } });

            Assert.False(
                result.TryGetProperty("isError", out var isError) && isError.GetBoolean(),
                $"{name} reported an error: {result}");
            var content = Assert.Single(result.GetProperty("content").EnumerateArray());
            Assert.Equal("text", content.GetProperty("type").GetString());
            return content.GetProperty("text").GetString()!;
        }

        /// <summary>Sends a request and returns the "result" of the matching response.</summary>
        public async Task<JsonElement> RequestAsync(string method, object parameters)
        {
            var id = ++_lastId;
            await SendAsync(new { jsonrpc = "2.0", id, method, @params = parameters });

            using var timeout = new CancellationTokenSource(Timeout);
            while (true)
            {
                string? line;
                try
                {
                    line = await _process.StandardOutput.ReadLineAsync(timeout.Token);
                }
                catch (OperationCanceledException)
                {
                    throw new TimeoutException($"No answer to {method} within {Timeout.TotalSeconds:0} s. {Stderr()}");
                }

                if (line is null)
                {
                    throw new InvalidOperationException($"The server stopped before answering {method}. {Stderr()}");
                }

                // Everything on stdout must be protocol: a stray log line here would fail to parse.
                using var message = JsonDocument.Parse(line);
                var root = message.RootElement;
                Assert.Equal("2.0", root.GetProperty("jsonrpc").GetString());

                if (!root.TryGetProperty("id", out var answeredId) ||
                    answeredId.ValueKind != JsonValueKind.Number ||
                    answeredId.GetInt32() != id)
                {
                    continue; // a notification from the server, not our answer
                }

                if (root.TryGetProperty("error", out var error))
                {
                    throw new RpcException(error.GetProperty("message").GetString() ?? error.ToString());
                }

                return root.GetProperty("result").Clone();
            }
        }

        public async Task<bool> CloseInputAndWaitForExitAsync()
        {
            _process.StandardInput.Close();
            using var timeout = new CancellationTokenSource(Timeout);
            try
            {
                await _process.WaitForExitAsync(timeout.Token);
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                if (!_process.HasExited)
                {
                    _process.Kill(entireProcessTree: true);
                    await _process.WaitForExitAsync();
                }
            }
            catch (InvalidOperationException)
            {
                // Already gone.
            }

            _process.Dispose();
        }

        private async Task SendAsync(object message)
        {
            // Raw bytes: a text writer could add a byte-order mark the server won't expect.
            var line = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(message) + "\n");
            var stdin = _process.StandardInput.BaseStream;
            await stdin.WriteAsync(line);
            await stdin.FlushAsync();
        }

        private string Stderr()
        {
            lock (_stderr)
            {
                return _stderr.Length == 0 ? "Nothing on stderr." : $"stderr: {_stderr}";
            }
        }

        /// <summary>
        /// Sprout.Mcp.dll is copied next to the tests (with its runtimeconfig) because the test
        /// project references it; fall back to the server project's own build output.
        /// </summary>
        private static string FindServerDll()
        {
            var beside = typeof(StatusReader).Assembly.Location;
            if (File.Exists(Path.ChangeExtension(beside, ".runtimeconfig.json")))
            {
                return beside;
            }

            // .../tests/Sprout.Core.Tests/bin/<Configuration>/<TargetFramework>/
            var output = new DirectoryInfo(
                AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            for (var folder = output.Parent; folder is not null; folder = folder.Parent)
            {
                var candidate = Path.Combine(
                    folder.FullName, "src", "Sprout.Mcp", "bin", output.Parent!.Name, output.Name, "Sprout.Mcp.dll");
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }

            throw new FileNotFoundException("Couldn't find a runnable Sprout.Mcp.dll. Build the solution first.");
        }

        /// <summary>The dotnet host running these tests, so the server uses the same runtime.</summary>
        private static string FindDotnet()
        {
            var current = Environment.ProcessPath;
            if (current is not null &&
                Path.GetFileNameWithoutExtension(current).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            {
                return current;
            }

            var fromSdk = Environment.GetEnvironmentVariable("DOTNET_HOST_PATH");
            return !string.IsNullOrEmpty(fromSdk) && File.Exists(fromSdk) ? fromSdk : "dotnet";
        }

        public sealed class RpcException(string message) : Exception(message);
    }
}
