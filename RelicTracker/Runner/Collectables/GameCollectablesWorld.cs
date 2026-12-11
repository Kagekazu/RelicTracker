using ECommons;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Callback = ECommons.Automation.Callback;

namespace RelicTracker.Runner.Collectables;

// Addon "CollectablesShop" (AgentCollectablesShop.ReceiveEvent 0x140F42D00): callback 14 = class tab, 12 = item row
// (the tree item's agent index), 15 = trade a held collectable (0 = the highest collectability), anything else closes.
public sealed unsafe class GameCollectablesWorld(GameTradeWorld talk) : ICollectablesWorld
{
    private const string Addon = "CollectablesShop";
    // The item rows are only reliable in the tree list: the AtkValues are replaced every other frame.
    private const uint HeaderRow = 2;
    private const uint CollectableItemOffset = 500_000;

    public bool ShopOpen => Window() != null;

    public IReadOnlyList<(uint Item, uint AgentIndex)> Rows
    {
        get
        {
            var list = TreeList(Window());
            if (list == null)
            {
                return [];
            }

            List<(uint Item, uint AgentIndex)> rows = [];
            foreach (var pointer in list->Items)
            {
                var item = pointer.Value;
                if (item == null || item->UIntValues.Count < 3 || (item->UIntValues[0] & 0xFFFF) == HeaderRow)
                {
                    continue;
                }

                rows.Add((item->UIntValues[2] % CollectableItemOffset, item->UIntValues[1]));
            }

            return rows;
        }
    }

    public void SelectTab(int tab) => Fire(14, (uint)tab);

    public void SelectRow(uint agentIndex) => Fire(12, agentIndex);

    public void TradeBest() => Fire(15, 0u);

    public string? QuestionText => talk.QuestionText;

    public void AnswerYesNo(bool yes) => talk.AnswerYesNo(yes);

    public void Close()
    {
        if (Window() is var window && window != null)
        {
            Callback.Fire(window, true, -1);
        }
    }

    private void Fire(int action, uint value)
    {
        if (Window() is var window && window != null)
        {
            Callback.Fire(window, true, action, value);
        }
    }

    private static AtkComponentTreeList* TreeList(AtkUnitBase* window)
    {
        if (window == null)
        {
            return null;
        }

        for (var index = 0; index < window->UldManager.NodeListCount; index++)
        {
            var node = window->UldManager.NodeList[index];
            if (node != null && (int)node->Type >= 1000
                && ((AtkComponentNode*)node)->Component is var component && component != null
                && component->GetComponentType() == ComponentType.TreeList)
            {
                return (AtkComponentTreeList*)component;
            }
        }

        return null;
    }

    private static AtkUnitBase* Window() =>
        GenericHelpers.TryGetAddonByName<AtkUnitBase>(Addon, out var window) && GenericHelpers.IsAddonReady(window) ? window : null;
}
