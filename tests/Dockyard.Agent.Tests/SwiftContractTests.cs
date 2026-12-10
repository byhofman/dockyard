using System.Text;
using System.Text.Json;
using Dockyard.Engine;
using Dockyard.Shared;

namespace Dockyard.Agent.Tests;

// The Mac's dockyard-host is Swift and cannot use these definitions, so its copy of them is generated from them, and this
// fails while the two differ. DOCKYARD_WRITE_SWIFT_CONTRACT=1 writes the file instead.
[Trait("Kind", "Architecture")]
[Trait("Component", "Agent.SwiftContract")]
public sealed class SwiftContractTests
{
    const string ContractFile = "macos/DockyardVM/Sources/DockyardVMCore/AgentContract.swift";

    [Fact]
    public void The_Swift_contract_is_the_one_generated_from_the_agents_definitions()
    {
        var path = Path.Combine(RepositoryRoot(), ContractFile);
        var expected = Generate().ReplaceLineEndings("\n");
        if (Environment.GetEnvironmentVariable("DOCKYARD_WRITE_SWIFT_CONTRACT") == "1") File.WriteAllText(path, expected);
        Assert.True(File.Exists(path), $"{ContractFile} is missing: run this test with DOCKYARD_WRITE_SWIFT_CONTRACT=1");
        Assert.Equal(expected, File.ReadAllText(path).ReplaceLineEndings("\n"));
    }

    [Fact]
    public void The_Swift_sources_hold_no_copy_of_what_the_contract_defines()
    {
        var sources = Directory.GetFiles(Path.Combine(RepositoryRoot(), "macos", "DockyardVM", "Sources"), "*.swift", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith("AgentContract.swift", StringComparison.Ordinal))
            .ToDictionary(f => f, File.ReadAllText);
        string[] copies =
        [
            "2375", "2376", "2377", "2378", "2379", "2382", "2383", "2384", "15353", "65535", NetworkRules.MacLoopbackNat, GuestAddresses.HostLoopbackAddress,
            "\"FreeMemoryAfterMinutes\"", "\"StopEngineAfterMinutes\"", "\"agent.sock\"", "\"/agent.sock\"",
            $"\"{ControlTypes.Ports}\"", $"\"{ControlTypes.Memory}\"", $"\"{ControlTypes.Clock}\"", $"\"{ControlTypes.Saver}\"",
            $"\"{RequestHead.UserAgent}\"",
            $"\"{VmControl.Status}\"", $"\"{VmControl.Start}\"", $"\"{VmControl.Stop}\"", $"\"{VmControl.Recovery}\"", $"\"{VmControl.StopToRestart}\"", $"\"{VmControl.RecoveryGaveUp}\"", $"\"{VmControl.RecoveryRestarted}\"", $"\"{VmControl.RecoveryUnhealthy}\"",
            $"\"{VmControl.Starting}\\n", $"\"{VmControl.Stopping}\\n", $"\"{VmControl.Unknown}",
        ];
        var found = sources.SelectMany(s => copies.Where(c => s.Value.Contains(c, StringComparison.Ordinal)).Select(c => $"{Path.GetFileName(s.Key)}: {c}")).ToList();
        Assert.True(found.Count == 0, string.Join("; ", found));
    }

    [Fact]
    public void The_Mac_refuses_what_the_agent_refuses_and_its_own_dns_relay()
    {
        Assert.Subset(new HashSet<int>(GuestAddresses.RefusedOnMac), new HashSet<int>(GuestAddresses.RefusedOnHost));
        Assert.Equal([.. GuestAddresses.RefusedOnHost.Append(GuestAddresses.MacDomainDnsPort).Order()], GuestAddresses.RefusedOnMac.Order());
        Assert.Contains(GuestAddresses.ExplainPort, GuestAddresses.RefusedOnMac);
    }

    static string Generate()
    {
        var text = new StringBuilder();
        text.Append("""
            // Generated from the C# definitions by SwiftContractTests in tests/Dockyard.Agent.Tests; do not edit. Change the C#,
            // then run those tests with DOCKYARD_WRITE_SWIFT_CONTRACT=1.
            import Foundation

            /// vsock ports between dockyard-host and the agent in the VM.
            public enum VsockPort {

            """);
        Line($"docker: UInt32 = {VsockPorts.Docker}");
        Line($"forward: UInt32 = {VsockPorts.Forward}");
        Line($"control: UInt32 = {VsockPorts.Control}");
        Line($"hostDial: UInt32 = {VsockPorts.HostDial}");
        Line($"api: UInt32 = {VsockPorts.Api}");
        text.Append("}\n\n/// What a ControlMessage is.\npublic enum ControlType {\n");
        Line($"ports = {Quote(ControlTypes.Ports)}");
        Line($"memory = {Quote(ControlTypes.Memory)}");
        Line($"clock = {Quote(ControlTypes.Clock)}");
        Line($"saver = {Quote(ControlTypes.Saver)}");
        Line($"stop = {Quote(ControlTypes.Stop)}");
        text.Append("}\n\n/// The lines on run/vm.sock: a command from setup and the helper's reply.\npublic enum VmControl {\n");
        Line($"status = {Quote(VmControl.Status)}");
        Line($"start = {Quote(VmControl.Start)}");
        Line($"stop = {Quote(VmControl.Stop)}");
        Line($"starting = {Quote(VmControl.Starting)}");
        Line($"stopping = {Quote(VmControl.Stopping)}");
        Line($"unknown = {Quote(VmControl.Unknown)}");
        Line($"stopToRestart = {Quote(VmControl.StopToRestart)}");
        Line($"recovery = {Quote(VmControl.Recovery)}");
        Line($"noRecovery = {Quote(VmControl.NoRecovery)}");
        Line($"recoveryUnhealthy = {Quote(VmControl.RecoveryUnhealthy)}");
        Line($"recoveryStarting = {Quote(VmControl.RecoveryStarting)}");
        Line($"recoveryRestarted = {Quote(VmControl.RecoveryRestarted)}");
        Line($"recoveryGaveUp = {Quote(VmControl.RecoveryGaveUp)}");
        text.Append("}\n\n/// The JSON keys the agent reads and writes.\npublic enum ControlKeys {\n");
        Line($"message: Set<String> = {Keys(typeof(ControlMessage))}");
        Line($"publishedPort: Set<String> = {Keys(typeof(PublishedPort))}");
        text.Append("}\n\npublic enum AgentContract {\n");
        Line($"userAgent = {Quote(RequestHead.UserAgent)}");
        Line($"macLoopbackNat = {Quote(NetworkRules.MacLoopbackNat)}");
        Line($"domainRelayAddress = {Quote(GuestAddresses.HostLoopbackAddress)}");
        Line($"domainRelayPorts: [(host: Int, guest: Int)] = [{string.Join(", ", GuestAddresses.HostLoopbackRelays.Select(r => $"({r.Port}, {r.Target})"))}]");
        Line($"domainDnsPort = {GuestAddresses.MacDomainDnsPort}");
        Line($"portRange: ClosedRange<Int> = 1...{PortNumber.Max}");
        Line($"refusedOnMac: Set<Int> = [{string.Join(", ", GuestAddresses.RefusedOnMac.Order())}]");
        Line($"runDirectory = {Quote(EngineEndpoints.MacRunDirectory)}");
        Line($"agentSocketName = {Quote(EngineEndpoints.MacAgentSocketName)}");
        Line($"engineSocketName = {Quote(EngineEndpoints.MacEngineSocketName)}");
        Line($"freeMemoryAfterMinutesKey = {Quote(IdleSettings.FreeKey)}");
        Line($"stopEngineAfterMinutesKey = {Quote(IdleSettings.StopKey)}");
        Line($"defaultFreeMinutes: Int64 = {IdleSettings.DefaultFreeMinutes}");
        Line($"defaultStopMinutes: Int64 = {IdleSettings.DefaultStopMinutes}");
        Line($"forwardHeaderOfTcp80 = {Quote(new ForwardHeader(ForwardProtocol.Tcp, 80) + "\\n")}");
        Line($"udpFrameOfAbc: [UInt8] = [{string.Join(", ", UdpFrame.Encode("abc"u8))}]");
        text.Append("}\n");
        return text.ToString();

        void Line(string declaration) => text.Append("    public static let ").Append(declaration).Append('\n');
    }

    static string Quote(string value) => $"\"{value}\"";

    static string Keys(Type type) =>
        "[" + string.Join(", ", type.GetProperties().Select(p => Quote(JsonNamingPolicy.CamelCase.ConvertName(p.Name))).Order(StringComparer.Ordinal)) + "]";

    static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Dockyard.slnx"))) return dir.FullName;
        throw new DirectoryNotFoundException("Dockyard.slnx not found above " + AppContext.BaseDirectory);
    }
}
