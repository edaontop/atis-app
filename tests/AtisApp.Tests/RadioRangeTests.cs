using AtisApp.Core;

namespace AtisApp.Tests;

public class RadioRangeTests
{
    [Theory]
    [InlineData(1, 0, 1)]          // on the ground at the airport
    [InlineData(100, 0, 0)]        // on the ground at another airport
    [InlineData(130, 38000, 1)]    // still clear
    [InlineData(151, 38000, 0)]    // beyond the limit
    public void Signal_depends_on_distance_and_height(double nm, double feet, double expected)
        => Assert.Equal(expected, RadioRange.Signal(nm, feet));

    [Fact]
    public void Signal_is_weak_just_before_the_limit()
        => Assert.InRange(RadioRange.Signal(145, 38000), 0.01, 0.5);

    [Fact]
    public void Limit_follows_height_and_is_capped()
    {
        Assert.Equal(76, RadioRange.LimitNm(3000), 0.6);
        Assert.Equal(RadioRange.MaxNm, RadioRange.LimitNm(38000));
    }

    [Fact]
    public void Distance_Prague_to_Heathrow()
        => Assert.InRange(RadioRange.DistanceNm(50.1008, 14.26, 51.4706, -0.4619), 557, 573);
}
