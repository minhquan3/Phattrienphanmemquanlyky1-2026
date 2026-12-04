using System.Security.Cryptography;
using System.Text;

namespace DemoMVC.Services;

public sealed class ConfirmationEmailResendLimiter
{
    private static readonly TimeSpan MinimumInterval = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private const int MaximumSendsPerWindow = 5;
    private const int MaximumTrackedAddresses = 10000;

    private readonly TimeProvider _timeProvider;
    private readonly Dictionary<string, List<DateTimeOffset>> _sendTimes = [];
    private readonly Lock _sync = new();

    public ConfirmationEmailResendLimiter(TimeProvider timeProvider)
    {
        _timeProvider = timeProvider;
    }

    public bool TryAcquire(string email)
    {
        var key = CreateKey(email);
        var now = _timeProvider.GetUtcNow();
        lock (_sync)
        {
            if (!_sendTimes.TryGetValue(key, out var sendTimes))
            {
                RemoveExpiredAddresses(now);
                if (_sendTimes.Count >= MaximumTrackedAddresses)
                {
                    return false;
                }

                sendTimes = [];
                _sendTimes.Add(key, sendTimes);
            }

            sendTimes.RemoveAll(sentAt => now - sentAt >= Window);

            if (sendTimes.Count >= MaximumSendsPerWindow ||
                sendTimes.Count > 0 &&
                now - sendTimes[^1] < MinimumInterval)
            {
                return false;
            }

            sendTimes.Add(now);
            return true;
        }
    }

    private void RemoveExpiredAddresses(DateTimeOffset now)
    {
        var expiredKeys = _sendTimes
            .Where(pair => pair.Value.Count == 0 ||
                now - pair.Value[^1] >= Window)
            .Select(pair => pair.Key)
            .ToArray();

        foreach (var expiredKey in expiredKeys)
        {
            _sendTimes.Remove(expiredKey);
        }
    }

    private static string CreateKey(string email)
    {
        var normalizedEmail = email.Trim().ToUpperInvariant();
        return Convert.ToHexString(
            SHA256.HashData(Encoding.UTF8.GetBytes(normalizedEmail)));
    }
}
