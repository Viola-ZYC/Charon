using Charon.Core.Models;
using Charon.Core.Services;
using Xunit;

namespace Charon.Tests;

public class TextUtilityAndUndoTests
{
    [Fact]
    public void ToPlainText_StripsZeroWidthAndNormalizesSpaces()
    {
        string raw = "\uFEFFHello\u200B\u00A0World\r\nLine2\u200D";
        string clean = TextUtility.ToPlainText(raw);

        Assert.Equal("Hello World\nLine2", clean);
    }

    [Fact]
    public void RemoveExtraBlankLinesAndTrim_CleansEmptyLinesAndWhitespace()
    {
        string raw = "   \n  First line  \r\n\r\n   \n\tSecond line\t\n\n";
        string cleaned = TextUtility.RemoveExtraBlankLinesAndTrim(raw);

        Assert.Equal($"First line{Environment.NewLine}Second line", cleaned);
    }

    [Fact]
    public void DeriveTitle_PicksFirstNonEmptyLineAndTruncates()
    {
        Assert.Equal("新建文本", TextUtility.DeriveTitle("   \n  "));
        Assert.Equal("First Real Line", TextUtility.DeriveTitle("\n  First Real Line \nSecond"));
        Assert.EndsWith("…", TextUtility.DeriveTitle(new string('A', 60), maxLength: 10));
    }

    [Fact]
    public void FormatByteSize_FormatsReadableUnits()
    {
        Assert.Equal("512 B", TextUtility.FormatByteSize(512));
        Assert.Equal("1.5 KB", TextUtility.FormatByteSize(1536));
        Assert.Equal("2 MB", TextUtility.FormatByteSize(2 * 1024 * 1024));
    }

    [Fact]
    public void UndoDeletionManager_RestoresOnUndo_AndFlushesPreviousBatchOnNewDeletion()
    {
        var manager = new UndoDeletionManager();
        var item1 = new TransferItem { Title = "A" };
        var item2 = new TransferItem { Title = "B" };

        var prev1 = manager.StageDeletion([item1]);
        Assert.Empty(prev1);
        Assert.True(manager.HasPending);

        // Undo restores item1
        var restored = manager.Undo();
        Assert.Single(restored);
        Assert.Equal("A", restored[0].Title);
        Assert.False(manager.HasPending);

        // Stage item1 then stage item2 -> item1 returned for physical commit
        manager.StageDeletion([item1]);
        var committed = manager.StageDeletion([item2]);
        Assert.Single(committed);
        Assert.Equal("A", committed[0].Title);

        // Final flush commits item2
        var finalFlush = manager.FlushForPhysicalCleanup();
        Assert.Single(finalFlush);
        Assert.Equal("B", finalFlush[0].Title);
        Assert.False(manager.HasPending);
    }
}
