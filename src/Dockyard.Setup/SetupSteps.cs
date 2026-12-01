using Dockyard.Core;

namespace Dockyard.Setup;

// The numbered steps of a setup run as it reports them: the host's phases first, then the run's own.
sealed class SetupSteps
{
    readonly List<string> plan;
    readonly int phases;
    readonly IProgress<SetupProgress> progress;
    readonly Action<string> log;
    int step = 1;

    public SetupSteps(List<string> plan, int phases, IProgress<SetupProgress> progress, Action<string> log)
    {
        (this.plan, this.phases, this.progress, this.log) = (plan, phases, progress, log);
        progress.Report(new SetupProgress(plan[0], Step: step, Steps: plan.Count) { Plan = plan });
    }

    // A host's phase marker moves the steps on; one it did not plan, or one it entered already, is only a line.
    public void InstallLog(string line)
    {
        if (InstallPhases.ReadWarning(line) is { } warning) progress.Report(new SetupProgress(warning, SetupProgressKind.Warning));
        else if (InstallPhases.Read(line) is not { } phase) log(line);
        else if (plan.IndexOf(phase, step - 1) is var at and >= 0 && at < phases)
        {
            if (at + 1 == step) return;
            step = at + 1;
            progress.Report(new SetupProgress(phase, Step: step, Steps: plan.Count));
        }
        else log(phase);
    }

    public void PhasesDone() => step = phases;

    public void Next(string line) => progress.Report(new SetupProgress(line, Step: ++step, Steps: plan.Count));
}
