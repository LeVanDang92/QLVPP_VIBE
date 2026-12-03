export const cycleTimeZone = 'Asia/Ho_Chi_Minh';

const parts = new Intl.DateTimeFormat('en-GB', {
  timeZone: cycleTimeZone,
  year: 'numeric',
  month: '2-digit',
  day: '2-digit',
  hour: '2-digit',
  minute: '2-digit',
  second: '2-digit',
  hourCycle: 'h23',
});

export function toVietnamFields(instant: string): { date: string; time: string } {
  const fields = Object.fromEntries(
    parts.formatToParts(new Date(instant)).map((part) => [part.type, part.value]),
  );
  const fraction = /\.(\d{1,7})(?:Z|[+-]\d\d:\d\d)$/.exec(instant)?.[1];
  return {
    date: `${fields['year'].padStart(4, '0')}-${fields['month']}-${fields['day']}`,
    time: `${fields['hour']}:${fields['minute']}:${fields['second']}${fraction ? '.' + fraction : ''}`,
  };
}

export function fromVietnamFields(date: string, time: string): string | null {
  const day = /^(\d{4})-(\d{2})-(\d{2})$/.exec(date);
  const clock = /^(\d{2}):(\d{2})(?::(\d{2})(?:\.(\d{1,7}))?)?$/.exec(time);
  if (!day || !clock || day[1] === '0000') return null;

  const desired = `${date}T${clock[1]}:${clock[2]}:${clock[3] ?? '00'}`;
  const naive = new Date(desired + 'Z');
  if (!Number.isFinite(naive.valueOf()) || !naive.toISOString().startsWith(desired)) return null;

  let utc = naive.valueOf();
  for (let attempt = 0; attempt < 3; attempt++) {
    const instant = new Date(utc).toISOString();
    const local = toVietnamFields(instant);
    const localText = `${local.date}T${local.time.slice(0, 8)}`;
    if (localText === desired) {
      return instant.slice(0, 19) + (clock[4] ? `.${clock[4]}` : '') + 'Z';
    }
    const actual = Date.parse(localText + 'Z');
    if (!Number.isFinite(actual)) return null;
    utc += naive.valueOf() - actual;
    if (utc < -62135596800000 || utc > 253402300799000) return null;
  }

  return null;
}

export function formatVietnamDeadline(instant: string): string {
  const { date, time } = toVietnamFields(instant);
  return `${date.slice(8)}/${date.slice(5, 7)}/${date.slice(0, 4)} ${time}`;
}
