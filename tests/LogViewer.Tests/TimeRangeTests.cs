using LogViewer.Services;

namespace LogViewer.Tests;

public class TimeRangeTests
{
    private static readonly DateTime Now = new(2026, 12, 17, 14, 30, 0);

    [Fact]
    public void Presets_resolve_relative_to_now()
    {
        Assert.Equal((null, null), TimeRange.All.Resolve(Now));
        Assert.Equal((Now.AddHours(-1), null), TimeRange.Presets.Single(p => p.Label == "Letzte Stunde").Resolve(Now));
        Assert.Equal((Now.Date, null), TimeRange.Presets.Single(p => p.Label == "Heute").Resolve(Now));
        var (from, to) = TimeRange.Presets.Single(p => p.Label == "Gestern").Resolve(Now);
        Assert.Equal(new DateTime(2026, 12, 16), from);
        Assert.Equal(new DateTime(2026, 12, 16, 23, 59, 59).AddTicks(9_999_999), to);
    }

    [Fact]
    public void Custom_range_is_fixed_and_labelled()
    {
        var from = new DateTime(DateTime.Now.Year, 12, 17, 8, 0, 0);
        var range = TimeRange.Custom(from, from.AddHours(4).AddMinutes(30));

        Assert.True(range.IsCustom);
        Assert.Equal((from, from.AddHours(4).AddMinutes(30)), range.Resolve(DateTime.MaxValue));
        Assert.Equal("17.12. 08:00 – 12:30", range.Label);
        Assert.Equal("ab 17.12. 08:00", TimeRange.Custom(from, null).Label);
        Assert.StartsWith("17.12. 08:00 – 18.12.", TimeRange.Custom(from, from.AddDays(1)).Label);
        // „bis 12:30“ wird inklusive gespeichert (12:30:59.9999999), aber als 12:30 angezeigt.
        Assert.Equal("17.12. 08:00 – 12:30", TimeRange.Custom(from, from.AddHours(4).AddMinutes(31).AddTicks(-1)).Label);
        Assert.Equal("17.12. 08:00 – 12:30:15", TimeRange.Custom(from, from.AddHours(4).AddMinutes(30).AddSeconds(16).AddTicks(-1)).Label);
    }

    [Theory]
    [InlineData("8", 8, 0, 0)]
    [InlineData("08:30", 8, 30, 0)]
    [InlineData("8:30:15", 8, 30, 15)]
    [InlineData("0830", 8, 30, 0)]
    [InlineData(" 23:59 ", 23, 59, 0)]
    public void Time_input_is_tolerant(string text, int h, int m, int s)
    {
        Assert.True(TimeRange.TryParseTime(text, out var time));
        Assert.Equal(new TimeSpan(h, m, s), time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("25:00")]
    [InlineData("abc")]
    [InlineData("12:61")]
    public void Invalid_time_is_rejected(string text) => Assert.False(TimeRange.TryParseTime(text, out _));
}
