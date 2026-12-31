const minuteMs = 60_000;
const hourMs = 60 * minuteMs;
const dayMs = 24 * hourMs;
const units = [
  { unit: "year", ms: 365 * dayMs },
  { unit: "month", ms: 30 * dayMs },
  { unit: "day", ms: dayMs },
  { unit: "hour", ms: hourMs },
  { unit: "minute", ms: minuteMs },
] as const;

export const formatTimeUntil = (
  format: Intl.RelativeTimeFormat,
  difference: number,
): string => {
  const distance = Math.abs(difference);
  const { unit, ms } = units.find((unit) => distance >= unit.ms) ?? {
    unit: "second",
    ms: 1_000,
  };
  const count = Math.floor(distance / ms);
  return format.format(difference > 0 ? Math.max(1, count) : -count, unit);
};
