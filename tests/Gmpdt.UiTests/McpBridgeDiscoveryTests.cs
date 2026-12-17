using Xunit;

namespace Gmpdt.UiTests;

public sealed class McpBridgeDiscoveryTests : IDisposable
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("gmpdt-bridge-discovery-");

    [Theory]
    [InlineData("linux-x64")]
    [InlineData("win-x64")]
    public void Prefers_matching_rid_and_configuration(string rid)
    {
        var output = Directory.CreateDirectory(Path.Combine(root.FullName, "Test", "bin", "Debug", "net10.0", rid));
        CreateBridge("Debug");
        CreateBridge("Release", rid);
        string expected = CreateBridge("Debug", rid);

        McpBridgeLaunch launch = Find(output, out _);

        Assert.Equal(new McpBridgeLaunch(expected, UseDotNetHost: true), launch);
    }

    [Fact]
    public void Ignores_orphan_apphost_and_incomplete_assembly()
    {
        var output = Directory.CreateDirectory(Path.Combine(root.FullName, "Test", "bin", "Release", "net10.0"));
        File.WriteAllText(Path.Combine(output.FullName, "GMPDT.Mcp"), "");
        File.WriteAllText(Path.Combine(output.FullName, "GMPDT.Mcp.exe"), "");
        File.WriteAllText(Path.Combine(output.FullName, "GMPDT.Mcp.dll"), "");

        Assert.Null(Find(output, out var searched));
        Assert.Contains(Path.Combine(output.FullName, "GMPDT.Mcp.runtimeconfig.json"), searched);

        string expected = CreateBridge("Release");
        Assert.Equal(new McpBridgeLaunch(expected, UseDotNetHost: true), Find(output, out _));
    }

    [Fact]
    public void Finds_bridge_under_sdk_artifacts_output()
    {
        string bin = Path.Combine(root.FullName, "artifacts", "bin");
        var output = Directory.CreateDirectory(Path.Combine(bin, "Gmpdt.UiTests", "release_linux-x64"));
        string expected = CreatePayload(Path.Combine(bin, "PaintClone.Mcp", "release_linux-x64"));

        Assert.Equal(new McpBridgeLaunch(expected, UseDotNetHost: true), Find(output, out _));
    }

    [Fact]
    public async Task Starts_the_discovered_bridge_and_lists_tools_without_an_editor()
    {
        McpBridgeLaunch launch = McpBridgeTestFixture.LocateBridge(out string diagnostic);
        Assert.True(launch != null, diagnostic);

        await using var bridge = await McpBridgeTestFixture.StartAsync(launch,
            editorProcessId: int.MaxValue, createEditorWindow: false);
        var response = await bridge.RequestAsync("tools/list", timeout: TimeSpan.FromSeconds(5));

        Assert.Contains(response.GetProperty("result").GetProperty("tools").EnumerateArray(),
            tool => tool.GetProperty("name").GetString() == "get_state");
    }

    public void Dispose() => root.Delete(recursive: true);

    private McpBridgeLaunch Find(DirectoryInfo output, out List<string> searched) =>
        McpBridgeTestFixture.FindBuiltBridge(output, new[] { root.FullName }, out searched);

    private string CreateBridge(string config, string rid = null)
    {
        string directory = Path.Combine(root.FullName, "Mcp", "bin", config, "net10.0");
        return CreatePayload(rid == null ? directory : Path.Combine(directory, rid));
    }

    private static string CreatePayload(string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "GMPDT.Mcp.runtimeconfig.json"), "{}");
        string assembly = Path.Combine(directory, "GMPDT.Mcp.dll");
        File.WriteAllText(assembly, "");
        return assembly;
    }
}
