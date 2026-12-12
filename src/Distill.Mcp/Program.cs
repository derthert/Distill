using Distill.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

if (args.Contains("-h") || args.Contains("--help"))
{
    Console.Error.WriteLine("""
        distill-mcp: an MCP server (stdio) that reads documents as clean Markdown.

        Usage: distill-mcp [--root <folder>]...

          --root <folder>   Only allow files inside this folder. Repeat for more folders.
                            Without it, any file the current user can read is allowed.
        """);
    return;
}

Library.Roots = Arguments.Roots(args);

var builder = Host.CreateApplicationBuilder(args);
// stdout carries the protocol, so logs go to stderr
builder.Logging.AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace);
builder.Services
    .AddMcpServer()
    .WithStdioServerTransport()
    .WithToolsFromAssembly();

await builder.Build().RunAsync();
