using System;

namespace FFTodo
{
    /// <summary>
    /// 에오르제아 시간(ET). 유닉스 시각에 3600/175 (≈20.57) 를 곱한 값.
    /// ET 1시간 = 현실 175초, ET 1일 = 현실 70분.
    /// </summary>
    public static class EorzeaTime
    {
        public const double Ratio = 3600.0 / 175.0;
        public const long DayMs = 24L * 3600 * 1000;
        private static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>현실 시각 → ET 누적 밀리초</summary>
        public static long ToEtMs(DateTime real)
        {
            double unixMs = (real.ToUniversalTime() - Epoch).TotalMilliseconds;
            return (long)Math.Floor(unixMs * Ratio);
        }

        /// <summary>ET 누적 밀리초 → 현실 시각(로컬)</summary>
        public static DateTime FromEtMs(long etMs)
        {
            double unixMs = Math.Ceiling(etMs / Ratio);
            return Epoch.AddMilliseconds(unixMs).ToLocalTime();
        }

        /// <summary>현재 ET 의 하루 중 시각</summary>
        public static TimeSpan TimeOfDay(DateTime real)
        {
            long ms = ToEtMs(real) % DayMs;
            return TimeSpan.FromMilliseconds(ms);
        }

        public static string Format(DateTime real)
        {
            var t = TimeOfDay(real);
            return string.Format("{0:00}:{1:00}", t.Hours, t.Minutes);
        }

        /// <summary>ET 기간 → 현실 기간</summary>
        public static TimeSpan RealFromEt(TimeSpan et) => TimeSpan.FromTicks((long)(et.Ticks / Ratio));

        /// <summary>현실 기간 → ET 기간</summary>
        public static TimeSpan EtFromReal(TimeSpan real) => TimeSpan.FromTicks((long)(real.Ticks * Ratio));
    }
}
