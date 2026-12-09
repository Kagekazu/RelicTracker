using Lumina.Excel;
using Lumina.Text.ReadOnly;

namespace RelicTracker.Framework;

// From Questionable's Data/QuestDialogueText.cs.
[Sheet("QuestDialogueText")]
public readonly struct ScriptText(ExcelPage page, uint offset, uint row) : IExcelRow<ScriptText>
{
    public uint RowId => row;

    public ReadOnlySeString Key => page.ReadString(offset, offset);

    public ReadOnlySeString Value => page.ReadString(offset + 4, offset);

    ExcelPage IExcelRow<ScriptText>.ExcelPage => page;

    uint IExcelRow<ScriptText>.RowOffset => offset;

    static ScriptText IExcelRow<ScriptText>.Create(ExcelPage page, uint offset, uint row) => new(page, offset, row);
}
