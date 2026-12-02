using Avalonia.Headless;
using Dockyard.Dashboard.Features.Setup;
using Dockyard.Dashboard.Shell;
using Dockyard.Setup;

namespace Dockyard.Dashboard.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Settings")]
[Trait("Component", "Domains")]
public sealed class DomainsTests
{
    static Task Ui(Action test) =>
        HeadlessUnitTestSession.GetOrStartForAssembly(typeof(DomainsTests).Assembly).Dispatch(test, TestContext.Current.CancellationToken);

    [Fact]
    public Task A_domain_nobody_has_is_declared_at_once_and_listed() => Ui(() =>
    {
        var setup = new RecordingSetup();
        var shell = TestShell.New(setup);
        var page = new DomainsViewModel(setup, shell.Notices);
        page.Load();
        Assert.True(page.IsEmpty);

        page.DeclareCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;
        dialog.Field("Domain").Text = "example";
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        dialog.Field("Domain").Text = "dev.example.com";
        _ = dialog.Confirm();

        Assert.Equal(["check dev.example.com", "declare dev.example.com"], setup.Calls);
        Assert.True(dialog.IsClosed);
        Assert.Equal("dev.example.com", Assert.Single(page.Items).Domain);
        Assert.Contains("dockyard-dev.example.com", page.Items[0].Detail);
    });

    [Fact]
    public Task A_domain_that_exists_publicly_is_declared_only_when_confirmed_again() => Ui(() =>
    {
        var setup = new RecordingSetup { Public = new PublicDomainCheck(true, "example.com exists in public DNS.") };
        var shell = TestShell.New(setup);
        var page = new DomainsViewModel(setup, shell.Notices);
        var dialog = page.AskDeclare();
        dialog.Field("Domain").Text = "example.com";

        _ = dialog.Confirm();
        Assert.Equal(["check example.com"], setup.Calls);
        Assert.Equal("example.com exists in public DNS.", dialog.Error);
        Assert.Equal("Add anyway", dialog.ConfirmText);
        Assert.True(dialog.IsDanger);

        _ = dialog.Confirm();
        Assert.Equal(["check example.com", "declare example.com"], setup.Calls);
        Assert.True(dialog.IsClosed);
    });

    [Fact]
    public Task Another_name_after_the_warning_is_checked_again() => Ui(() =>
    {
        var setup = new RecordingSetup { Public = new PublicDomainCheck(true, "exists") };
        var shell = TestShell.New(setup);
        var dialog = new DomainsViewModel(setup, shell.Notices).AskDeclare();
        dialog.Field("Domain").Text = "example.com";
        _ = dialog.Confirm();

        dialog.Field("Domain").Text = "example.org";
        Assert.Equal("Add", dialog.ConfirmText);
        _ = dialog.Confirm();

        Assert.Equal(["check example.com", "check example.org"], setup.Calls);
    });

    [Fact]
    public Task Removing_asks_first_and_takes_it_off_the_list() => Ui(() =>
    {
        var setup = new RecordingSetup();
        setup.Domains.Add("dev.example.com");
        var shell = TestShell.New(setup);
        var page = new DomainsViewModel(setup, shell.Notices);
        page.Load();

        page.Items[0].RemoveCommand.Execute(null);
        var dialog = shell.Notices.Dialog!;
        Assert.True(dialog.IsDanger);
        _ = dialog.Confirm();

        Assert.Equal(["remove-domain dev.example.com"], setup.Calls);
        Assert.True(page.IsEmpty);
    });
}
