using Avalonia.Headless;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;
using Dockyard.Shared;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Setup")]
[Trait("Component", "Shell")]
public sealed class SetupRunWithoutPlanTests
{
    // A run that names only some steps lists those, in their order, and no row without a name.
    [Fact]
    public void Without_a_plan_only_named_steps_are_listed()
    {
        var run = new SetupRun("Updating");
        run.Report(new SetupProgress("Adding Helm", Step: 3, Steps: 4));
        Assert.Equal(["Adding Helm"], run.Checklist.Select(s => s.Title));
        run.Report(new SetupProgress("Setting up kubectl", Step: 4, Steps: 4));
        Assert.Equal(["Adding Helm", "Setting up kubectl"], run.Checklist.Select(s => s.Title));
        Assert.Equal([SetupStepState.Done, SetupStepState.Running], run.Checklist.Select(s => s.State));
        Assert.DoesNotContain(run.Checklist, s => s.Title.Length == 0);
    }

    [Fact]
    public Task Every_section_id_opens_its_section_whatever_its_title() => HeadlessUnitTestSession.GetOrStartForAssembly(typeof(PolishTests).Assembly).Dispatch(() =>
    {
        var shell = TestShell.New();
        foreach (var id in Enum.GetValues<SectionId>().Except([SectionId.Setup]))
        {
            shell.ShowSection(id);
            Assert.Equal(id is SectionId.Tools or SectionId.Registries ? SectionId.Settings : id, shell.CurrentSection.Id);
        }
        Assert.Equal(shell.Sections.Select(s => s.Id).Append(shell.Settings.Id).Order(), shell.Sections.Select(s => s.Id).Append(shell.Settings.Id).Distinct().Order());
    }, TestContext.Current.CancellationToken);
}
