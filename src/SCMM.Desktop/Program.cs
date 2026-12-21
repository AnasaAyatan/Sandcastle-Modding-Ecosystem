namespace Sandcastle.Mods.Desktop;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args is ["--ui-test", var run] && Guid.TryParseExact(run, "N", out var id) && id != Guid.Empty)
            return DesktopUiHarness.Run(id);
        using var window = new ManagerWindow();
        if (args.SequenceEqual(new[] { "--self-test" }))
            return window.VerifyInitialState() ? 0 : 2;
        if (args.Length != 0) return 2;
        Application.Run(window);
        return 0;
    }
}
