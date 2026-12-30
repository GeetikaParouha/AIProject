using ServiceDesk.Application.Common.Interfaces;

namespace ServiceDesk.Infrastructure.Common;

public sealed class SystemClock : IClock
{
    public DateTime UtcNow
    {
        get
        {
            var now = DateTime.UtcNow;
            // SQL datetime2(7) has 100 ns precision; truncate so in-memory and persisted values match.
            return new DateTime(now.Ticks - (now.Ticks % 10), DateTimeKind.Utc);
        }
    }
}
