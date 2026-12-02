using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Hosts.Windows")]
public sealed class EngineWatchTests
{
    // dockyard-host's hold on the engine as the watch sees it: attaching opens the pipes only while the engine answers.
    sealed class FakeLink : IEngineLink
    {
        public EngineWatch? Watch;
        public bool Open = true;
        public bool EngineAnswers = true;
        public bool Distro = true;
        public int Releases;
        public int Attaches;

        public bool Attached => Open;

        public bool Answers() => Open && EngineAnswers;

        public Task<bool> DistroRuns() => Task.FromResult(Distro);

        public Task<bool> Attach()
        {
            Attaches++;
            if (!Distro || !EngineAnswers) return Task.FromResult(false);
            Open = true;
            Watch!.Attached();
            return Task.FromResult(true);
        }

        public void Release()
        {
            Releases++;
            Open = false;
        }
    }

    sealed class Clock
    {
        public DateTime Now = new(2026, 12, 2, 8, 11, 24, DateTimeKind.Utc);
    }

    static (EngineWatch Watch, FakeLink Link, Clock Clock, List<string> Log) Attached()
    {
        var link = new FakeLink();
        var clock = new Clock();
        var log = new List<string>();
        var watch = new EngineWatch(link, () => clock.Now, log.Add);
        link.Watch = watch;
        watch.Attached();
        return (watch, link, clock, log);
    }

    // One probe for each tick of dockyard-host's watch: a lost engine is attached again once it answers.
    static async Task Tick(EngineWatch watch)
    {
        if (!await watch.Check()) await watch.Recover();
    }

    [Fact]
    public async Task An_engine_that_misses_one_probe_while_its_distro_runs_keeps_its_pipes()
    {
        var (watch, link, _, log) = Attached();
        link.EngineAnswers = false;

        Assert.True(await watch.Check());

        Assert.True(link.Open);
        Assert.Equal(0, link.Releases);
        Assert.Equal(["The Linux engine does not answer; its pipes stay open while its distro runs"], log);
    }

    [Fact]
    public async Task An_engine_that_answers_again_within_the_minute_never_loses_its_pipes()
    {
        var (watch, link, clock, log) = Attached();
        link.EngineAnswers = false;
        for (var i = 0; i < 11; i++)
        {
            await Tick(watch);
            clock.Now += EngineWatch.Every;
        }
        link.EngineAnswers = true;

        Assert.True(await watch.Check());

        Assert.Equal(0, link.Releases);
        Assert.Equal("The Linux engine answers again", log[^1]);
    }

    [Fact]
    public async Task An_engine_whose_distro_stopped_loses_its_pipes_at_once()
    {
        var (watch, link, _, log) = Attached();
        link.EngineAnswers = false;
        link.Distro = false;

        Assert.False(await watch.Check());

        Assert.False(link.Open);
        Assert.Equal(1, link.Releases);
        Assert.Equal(["The Linux engine stopped (its distro is not running): its pipes are closed until it answers again"], log);
    }

    [Fact]
    public async Task An_engine_silent_for_a_minute_while_its_distro_runs_loses_its_pipes()
    {
        var (watch, link, clock, log) = Attached();
        link.EngineAnswers = false;
        while (await watch.Check()) clock.Now += EngineWatch.Every;

        Assert.Equal(EngineWatch.SilentFor, clock.Now - new Clock().Now);
        Assert.Equal(1, link.Releases);
        Assert.StartsWith("The Linux engine stopped (silent for 60 seconds)", log[^1]);
    }

    [Fact]
    public async Task A_clock_that_jumps_over_standby_is_not_a_minute_of_probes()
    {
        var (watch, link, clock, _) = Attached();
        link.EngineAnswers = false;

        Assert.True(await watch.Check());
        clock.Now += TimeSpan.FromHours(1);
        Assert.True(await watch.Check());
        Assert.False(await watch.Check());

        Assert.Equal(1, link.Releases);
    }

    [Fact]
    public async Task A_lost_engine_gets_its_pipes_back_as_soon_as_it_answers_without_being_asked()
    {
        var (watch, link, _, log) = Attached();
        link.EngineAnswers = false;
        link.Distro = false;
        await Tick(watch);
        await Tick(watch);
        Assert.False(link.Open);

        link.Distro = true;
        await Tick(watch);
        Assert.False(link.Open);
        link.EngineAnswers = true;
        await Tick(watch);

        Assert.True(link.Open);
        Assert.True(await watch.Check());
        Assert.Equal(1, link.Releases);
    }

    [Fact]
    public async Task An_engine_asked_to_stop_is_not_attached_again_by_the_watch()
    {
        var (watch, link, _, _) = Attached();
        watch.Stopped();
        link.Release();

        await Tick(watch);

        Assert.Equal(0, link.Attaches);
        Assert.False(link.Open);
    }

    [Fact]
    public async Task An_engine_started_after_a_stop_is_watched_again()
    {
        var (watch, link, _, _) = Attached();
        watch.Stopped();
        link.Release();
        Assert.True(await link.Attach());

        link.EngineAnswers = false;
        link.Distro = false;
        await Tick(watch);
        link.EngineAnswers = true;
        link.Distro = true;
        await Tick(watch);

        Assert.True(link.Open);
    }
}
