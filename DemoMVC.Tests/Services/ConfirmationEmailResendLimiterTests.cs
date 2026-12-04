using DemoMVC.Services;
using Xunit;

namespace DemoMVC.Tests.Services;

public sealed class ConfirmationEmailResendLimiterTests
{
    [Fact]
    public void EnforcesCooldownPerNormalizedAddress()
    {
        var clock = new AdjustableTimeProvider();
        var limiter = new ConfirmationEmailResendLimiter(clock);

        Assert.True(limiter.TryAcquire(" Person@example.test "));
        Assert.False(limiter.TryAcquire("person@example.test"));

        clock.Advance(TimeSpan.FromMinutes(2));
        Assert.True(limiter.TryAcquire("PERSON@example.test"));
    }

    [Fact]
    public void EnforcesHourlyCapAndAllowsRequestsAfterWindowExpires()
    {
        var clock = new AdjustableTimeProvider();
        var limiter = new ConfirmationEmailResendLimiter(clock);

        for (var attempt = 0; attempt < 5; attempt++)
        {
            Assert.True(limiter.TryAcquire("person@example.test"));
            clock.Advance(TimeSpan.FromMinutes(2));
        }

        Assert.False(limiter.TryAcquire("person@example.test"));

        clock.Advance(TimeSpan.FromHours(1));
        Assert.True(limiter.TryAcquire("person@example.test"));
    }

    private sealed class AdjustableTimeProvider : TimeProvider
    {
        private DateTimeOffset _now =
            new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => _now;

        public void Advance(TimeSpan amount)
        {
            _now += amount;
        }
    }
}
