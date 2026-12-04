using Xunit;

namespace Grob.Core.Tests;

/// <summary>
/// <see cref="TryExitRange"/> and <see cref="TryRegion.HasExited"/> (R-114, D-472): an
/// instruction ending in <c>(Start, End]</c>, the VM's post-fetch position, lies in the range.
/// </summary>
public class TryExitRangeTests {
    [Theory]
    [InlineData(10, false)] // the instruction before the exit's copy ends at Start
    [InlineData(11, true)]  // the copy's first instruction ends after Start
    [InlineData(20, true)]  // the copy's last instruction ends at End
    [InlineData(21, false)] // the transfer instruction ends past End
    public void Contains_PostFetchPosition_IsInsideStartExclusiveEndInclusive(int ip, bool expected) =>
        Assert.Equal(expected, new TryExitRange(10, 20).Contains(ip));

    [Fact]
    public void ExitRanges_NotSet_IsEmptyAndHasExitedIsFalse() {
        TryRegion region = new(StartOffset: 0, EndOffset: 30, Handlers: [], FinallyOffset: -1, BaseSlot: 0,
            TryEndOffset: 31);

        Assert.Empty(region.ExitRanges);
        Assert.False(region.HasExited(15));
    }

    [Theory]
    [InlineData(5, true)]
    [InlineData(8, false)]
    [InlineData(25, true)]
    public void HasExited_TwoRanges_IsTrueInEitherAndFalseBetween(int ip, bool expected) {
        TryRegion region = new(StartOffset: 0, EndOffset: 30, Handlers: [], FinallyOffset: -1, BaseSlot: 0,
            TryEndOffset: 31) {
            ExitRanges = [new TryExitRange(2, 6), new TryExitRange(20, 26)],
        };

        Assert.Equal(expected, region.HasExited(ip));
    }
}
