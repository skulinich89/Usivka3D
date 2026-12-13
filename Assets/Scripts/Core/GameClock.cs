using System;

namespace Sloboda.Core
{
    /// <summary>A game day is 45 real minutes; a season is 7 real hours. Starts in summer at 08:24.</summary>
    public sealed class GameClock
    {
        public const float DaySeconds = 45 * 60, SeasonSeconds = 7 * 3600;
        /// <summary>Game seconds per real second.</summary>
        public const float GameRate = 86400f / DaySeconds;

        static readonly string[] names = { "Весна", "Літо", "Осінь", "Зима" };
        public static string NameOf(Season s) => names[(int)s];

        public Season Season { get; private set; } = Season.Summer;
        public float DayTimer { get; private set; } = DaySeconds * .35f;
        public float SeasonTimer { get; private set; }
        public event Action<Season> SeasonChanged = delegate { };

        public float Hour => DayTimer / DaySeconds * 24;
        public bool IsNight => Hour >= 20 || Hour < 5.5f;
        public bool IsFairOpen => Hour >= 6 && Hour <= 19.5f;

        public void Update(float dt)
        {
            DayTimer = (DayTimer + dt) % DaySeconds;
            SeasonTimer += dt;
            if (SeasonTimer < SeasonSeconds) return;
            SeasonTimer -= SeasonSeconds;
            AdvanceSeason();
        }

        /// <summary>Move the hands of the clock without passing any time.</summary>
        public void SetHour(float hour) => DayTimer = hour / 24 * DaySeconds;
        public void AdvanceHours(float hours) => Update(hours / 24 * DaySeconds);

        public void AdvanceSeason()
        {
            Season = (Season)(((int)Season + 1) % 4);
            SeasonChanged(Season);
        }
    }
}
