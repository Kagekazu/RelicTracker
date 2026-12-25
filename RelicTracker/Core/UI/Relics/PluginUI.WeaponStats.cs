using RelicTracker.Runner;

namespace RelicTracker;

public sealed partial class PluginUI
{
    private const long StatWindowMs = 500;
    private const int StatWindowTries = 20;

    // The stat window opens in the middle of the hand-in, whichever plugin or trade is doing that.
    private StepAction PickingStats(StepAction handIn, uint weapon)
    {
        if (!GameStatWindow.HasChoice(weapon))
        {
            return handIn;
        }

        var next = 0L;
        var tries = 0;
        var open = false;
        return handIn with
        {
            IsBusy = () =>
            {
                var now = Environment.TickCount64;
                if (now >= next)
                {
                    next = now + StatWindowMs;
                    open = tries < StatWindowTries && GameStatWindow.Handle(config.RelicStats, IsAddonText);
                    tries += open ? 1 : 0;
                }

                return open || handIn.IsBusy();
            },
        };
    }

    private static bool IsAddonText(uint row, string shown) =>
        Svc.Data.GetExcelSheet<Lumina.Excel.Sheets.Addon>().GetRowOrDefault(row)?.Text is { } text && TextMatches(text, shown);
}
