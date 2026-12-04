using CaptMate.Core.S57;

namespace CaptMate.Core.Tests.S57;

public sealed class EncCellFileSequenceValidatorTests
{
    [Fact]
    public void ValidateAndOrder_ReturnsOneCellInSequentialUpdateOrder()
    {
        var files = EncCellFileSequenceValidator.ValidateAndOrder([
            "CELL.002", "CELL.000", "CELL.001"
        ]);

        Assert.Equal(new[] { "CELL.000", "CELL.001", "CELL.002" }, files);
    }

    [Fact]
    public void ValidateAndOrder_RejectsMissingBaseCell()
    {
        Assert.Throws<InvalidDataException>(() =>
            EncCellFileSequenceValidator.ValidateAndOrder(["CELL.001"]));
    }

    [Fact]
    public void ValidateAndOrder_RejectsUpdatesFromAnotherCell()
    {
        Assert.Throws<InvalidDataException>(() =>
            EncCellFileSequenceValidator.ValidateAndOrder(["CELL.000", "OTHER.001"]));
    }

    [Fact]
    public void ValidateAndOrder_RejectsSkippedUpdateNumbers()
    {
        Assert.Throws<InvalidDataException>(() =>
            EncCellFileSequenceValidator.ValidateAndOrder(["CELL.000", "CELL.002"]));
    }
}
