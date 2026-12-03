using System.Runtime.Versioning;
using DotCharter.McpBridge;

[assembly: SupportedOSPlatform("windows")]

return await McpBridgeRunner.RunAsync(Console.OpenStandardInput(), Console.OpenStandardOutput(), Console.Error,
    McpPipeName.Resolve(), TimeSpan.FromSeconds(2));
