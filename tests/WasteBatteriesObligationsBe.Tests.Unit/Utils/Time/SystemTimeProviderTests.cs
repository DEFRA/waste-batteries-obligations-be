using WasteBatteriesObligationsBe.Tests.Common;
using WasteBatteriesObligationsBe.Utils.Time;

namespace WasteBatteriesObligationsBe.Tests.Unit.Utils.Time;

public class SystemTimeProviderTests
{
    [Fact]
    public void UtcNow_WhenCalled_ReturnsAUtcTime()
    {
        var now = new SystemTimeProvider().UtcNow;

        Assert.Equal(DateTimeKind.Utc, now.Kind);
        Assert.Equal(0, now.Ticks % TimeSpan.TicksPerMillisecond);
        Assert.InRange(now, DateTime.UtcNow.AddMinutes(-1), DateTime.UtcNow.AddMinutes(1));
    }

    [Fact]
    public void AsUtc_WhenInstantIsUnspecified_LabelsItUtcWithoutShifting()
    {
        ITimeProvider time = new FixedTime(new DateTime(2026, 10, 21, 9, 0, 0, DateTimeKind.Utc));
        var unspecified = new DateTime(2026, 7, 31, 23, 0, 0, DateTimeKind.Unspecified);

        var labelled = time.AsUtc(unspecified);

        Assert.NotNull(labelled);
        Assert.Equal(DateTimeKind.Utc, labelled.Value.Kind);
        Assert.Equal(unspecified.Ticks, labelled.Value.Ticks);
    }

    [Fact]
    public void AsUtc_WhenInstantIsUtc_ReturnsSameInstant()
    {
        ITimeProvider time = new FixedTime(new DateTime(2026, 10, 21, 9, 0, 0, DateTimeKind.Utc));
        var utc = new DateTime(2026, 7, 31, 23, 0, 0, DateTimeKind.Utc);

        Assert.Equal(utc, time.AsUtc(utc));
    }

    [Fact]
    public void AsUtc_WhenValueIsNull_ReturnsNull()
    {
        ITimeProvider time = new FixedTime(new DateTime(2026, 10, 21, 9, 0, 0, DateTimeKind.Utc));

        Assert.Null(time.AsUtc(null));
    }
}
