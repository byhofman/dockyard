using System.IO.Pipelines;
using System.Text;
using Dockyard.Core;
using Dockyard.Engine;
using Dockyard.Hosts;
using Dockyard.Shared;

namespace Dockyard.Setup.Tests;

/// <summary>The resource saver's settings, as dockyard-host reads them, and what a connection gets while the engine is
/// stopped for being idle.</summary>
[Trait("Kind", "Unit")]
[Trait("Component", "ResourceSaver")]
public sealed class ResourceSaverTests : IDisposable
{
    readonly TempSettings settings = new();
    readonly ProgressLines progress = new();
    static readonly EngineInfo Linux = new(EngineId.Linux, "Linux", "Linux containers", "", "ctx", "unix:///x");

    public void Dispose() => settings.Dispose();

    [Fact]
    public void Without_a_settings_file_memory_is_freed_after_five_minutes_and_the_engine_never_stops()
    {
        var read = IdleSettings.Read(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "settings.json"));

        Assert.Equal(new IdleSettings(TimeSpan.FromMinutes(5), null), read);
        Assert.False(read.StopDue(TimeSpan.FromDays(7)));
    }

    [Fact]
    public async Task What_the_settings_say_is_what_dockyard_host_reads()
    {
        Assert.SkipWhen(OperatingSystem.IsLinux(), "A Linux host's engine has no VM to give memory back from, so it has no such settings");
        var setup = Facade.For(new FakeHost { Installed = true }, settings);

        await setup.SetSetting(SettingDefinitions.FreeMemoryWhenIdle, "15", progress);
        await setup.SetSetting(SettingDefinitions.StopEngineWhenIdle, "60", progress);
        var read = IdleSettings.Read(settings.File);

        Assert.Equal(new IdleSettings(TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)), read);
        Assert.False(read.StopDue(null));
        Assert.False(read.StopDue(TimeSpan.FromMinutes(59)));
        Assert.True(read.StopDue(TimeSpan.FromMinutes(60)));

        await setup.SetSetting(SettingDefinitions.FreeMemoryWhenIdle, SettingDefinitions.Off, progress);
        await setup.SetSetting(SettingDefinitions.StopEngineWhenIdle, SettingDefinitions.Off, progress);
        Assert.Equal(new IdleSettings(null, null), IdleSettings.Read(settings.File));
        Assert.Equal(SettingDefinitions.Off, setup.GetSetting(SettingDefinitions.StopEngineWhenIdle));
    }

    [Fact]
    public async Task A_value_that_is_not_one_of_the_choices_is_refused()
    {
        var setup = Facade.For(new FakeHost { Installed = true }, settings);

        await Assert.ThrowsAsync<ArgumentException>(() => setup.SetSetting(SettingDefinitions.StopEngineWhenIdle, "7", progress));
    }

    [Fact]
    public void The_settings_are_there_only_where_a_VM_runs_the_Linux_engine()
    {
        string[] keys = [SettingDefinitions.FreeMemoryWhenIdle, SettingDefinitions.StopEngineWhenIdle];

        Assert.Equal(keys, SettingDefinitions.For([Linux], vm: true).Select(d => d.Key).Where(keys.Contains));
        Assert.DoesNotContain(SettingDefinitions.For([Linux], vm: false).Select(d => d.Key), keys.Contains);
        Assert.DoesNotContain(SettingDefinitions.For([], vm: true).Select(d => d.Key), keys.Contains);
        var stop = SettingDefinitions.For([Linux], vm: true).Single(d => d.Key == SettingDefinitions.StopEngineWhenIdle);
        Assert.Equal(SettingKind.Choice, stop.Kind);
        Assert.Equal(SettingDefinitions.Off, stop.Choices![0]);
    }

    static (Stream Client, Stream Wake, Task<byte[]> Answer) Pair(string request)
    {
        var toWake = new Pipe();
        var toClient = new Pipe();
        var wakeSide = new Duplex(toWake.Reader.AsStream(), toClient.Writer.AsStream());
        var clientSide = new Duplex(toClient.Reader.AsStream(), toWake.Writer.AsStream());
        clientSide.Write(Encoding.ASCII.GetBytes(request));
        clientSide.Flush();
        return (clientSide, wakeSide, ReadAll(toClient.Reader.AsStream()));

        static async Task<byte[]> ReadAll(Stream s)
        {
            var all = new MemoryStream();
            await s.CopyToAsync(all);
            return all.ToArray();
        }
    }

    sealed class Duplex(Stream read, Stream write) : Stream
    {
        public override bool CanRead => true;
        public override bool CanWrite => true;
        public override bool CanSeek => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => read.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => read.ReadAsync(buffer, ct);
        public override void Write(byte[] buffer, int offset, int count) => write.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) => write.WriteAsync(buffer, ct);
        public override void Flush() => write.Flush();
        public override Task FlushAsync(CancellationToken ct) => write.FlushAsync(ct);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) write.Dispose();
            base.Dispose(disposing);
        }
    }

    const string DockerRequest = "HEAD /_ping HTTP/1.1\r\nHost: api.moby.localhost\r\nUser-Agent: Docker-Client/28.5.1 (windows)\r\n\r\n";

    [Fact]
    public async Task A_docker_command_starts_the_engine_and_its_request_goes_on_to_it_whole()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, wakeSide, _) = Pair(DockerRequest + "body that follows");
        var started = 0;

        var first = await EngineWake.Admit(wakeSide, _ => { started++; return Task.FromResult<string?>(null); }, ct);

        Assert.Equal(1, started);
        Assert.Equal(DockerRequest, Encoding.ASCII.GetString(first!));
        var rest = new byte[64];
        Assert.Equal("body that follows", Encoding.ASCII.GetString(rest, 0, await wakeSide.ReadAsync(rest, ct)));
    }

    [Fact]
    public async Task Dockyards_own_apps_are_told_the_engine_is_stopped_and_do_not_start_it()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, wakeSide, answer) = Pair("GET /v1.47/containers/json HTTP/1.1\r\nHost: docker\r\nUser-Agent: Dockyard\r\n\r\n");
        var started = 0;

        var first = await EngineWake.Admit(wakeSide, _ => { started++; return Task.FromResult<string?>(null); }, ct);
        wakeSide.Dispose();

        Assert.Null(first);
        Assert.Equal(0, started);
        var reply = Encoding.UTF8.GetString(await answer);
        Assert.StartsWith("HTTP/1.1 503 ", reply);
        Assert.Contains("stopped after being idle", reply);
    }

    [Fact]
    public async Task A_docker_command_hears_why_the_engine_did_not_start()
    {
        var ct = TestContext.Current.CancellationToken;
        var (_, wakeSide, answer) = Pair(DockerRequest);

        var first = await EngineWake.Admit(wakeSide, _ => Task.FromResult<string?>("the \"dockyard\" distro\nstopped in C:\\x"), ct);
        wakeSide.Dispose();

        Assert.Null(first);
        var body = Encoding.UTF8.GetString(await answer).Split("\r\n\r\n")[1];
        Assert.Equal("the \"dockyard\" distro\nstopped in C:\\x", System.Text.Json.Nodes.JsonNode.Parse(body)!["message"]!.GetValue<string>());
    }

    [Fact]
    public async Task A_head_longer_than_allowed_is_cut_and_not_complete()
    {
        var head = await RequestHead.Read(new MemoryStream(Encoding.ASCII.GetBytes("GET / HTTP/1.1\r\nX: " + new string('x', 100) + "\r\n\r\n")), TestContext.Current.CancellationToken, max: 32);
        Assert.Equal(32, head.Length);
        Assert.False(RequestHead.IsComplete(head));
    }
}
