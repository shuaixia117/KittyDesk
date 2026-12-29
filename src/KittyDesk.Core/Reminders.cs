namespace KittyDesk.Core;

public enum OccurrenceStatus { Shown, Snoozed, Completed, Skipped, Missed }

/// <summary>某条提醒在某一天某个时刻的处理记录。Shown 只表示“提示过”，不等于她做了。</summary>
public sealed class Occurrence
{
    public string ReminderId { get; set; } = "";
    public DateOnly Date { get; set; }
    public string Time { get; set; } = "";
    public OccurrenceStatus Status { get; set; }
    public DateTime? SnoozeUntil { get; set; }
}

public sealed class ReminderState
{
    public List<Occurrence> Occurrences { get; set; } = [];
}

public sealed record DueReminder(Reminder Reminder, Occurrence Occurrence, string Message);

/// <summary>按本地墙钟时间计算。状态先落盘再显示，所以重启、休眠、时钟回拨都不会重复提示。</summary>
public sealed class ReminderEngine(JsonFile<ReminderState> file)
{
    private ReminderState _state = file.Read() ?? new();
    public IReadOnlyList<Occurrence> History => _state.Occurrences;

    public void Reload() => _state = file.Read() ?? new();

    /// <param name="canShow">锁屏、组会模式时为 false：只等待，不补弹。</param>
    /// <returns>至多一条。多条同时到期只提示最近的一条，其余记为错过。</returns>
    public DueReminder? Tick(DateTime now, Profile p, bool canShow)
    {
        if (!canShow) return null;
        var grace = TimeSpan.FromMinutes(p.ReminderDefaults.SkipAfterMinutes);
        var due = new List<(Reminder r, Occurrence o, DateTime at)>();
        var changed = false;

        foreach (var r in p.Reminders)
        {
            if (!r.Enabled || r.ParsedTime is not { } time) continue;
            // 也看昨天：23:50 的提醒，或推迟后跨过零点的提醒。
            foreach (var date in new[] { DateOnly.FromDateTime(now).AddDays(-1), DateOnly.FromDateTime(now) })
            {
                if (!DaysOf(r, p).Contains(IsoDay(date))) continue;
                var key = time.ToString("HH:mm");
                var occ = _state.Occurrences.Find(o => o.ReminderId == r.Id && o.Date == date && o.Time == key);
                DateTime at;
                if (occ is null) at = date.ToDateTime(time);
                else if (occ is { Status: OccurrenceStatus.Snoozed, SnoozeUntil: { } until }) at = until;
                else continue;
                if (now < at) continue;
                if (_state.Occurrences.Exists(o => o.ReminderId == r.Id && o.Date == date && o.Status == OccurrenceStatus.Skipped)) continue;
                if (occ is null)
                {
                    // 昨天早就过去的、且没有记录的，不必留档。
                    if (date < DateOnly.FromDateTime(now) && now - at > grace) continue;
                    occ = new() { ReminderId = r.Id, Date = date, Time = key, Status = OccurrenceStatus.Missed };
                    _state.Occurrences.Add(occ);
                }
                changed = true;
                occ.Status = OccurrenceStatus.Missed; occ.SnoozeUntil = null;
                if (now - at <= grace) due.Add((r, occ, at));
            }
        }

        DueReminder? result = null;
        if (due.Count > 0)
        {
            var (r, o, _) = due.MaxBy(d => d.at);
            o.Status = OccurrenceStatus.Shown;
            result = new(r, o, Pick(r, o.Date));
        }
        if (changed) Save(now);
        return result;
    }

    public void Complete(Occurrence o) => Set(o, OccurrenceStatus.Completed, null);
    public void SkipToday(Occurrence o) => Set(o, OccurrenceStatus.Skipped, null);
    public void Snooze(Occurrence o, DateTime now, int minutes) => 
        Set(o, OccurrenceStatus.Snoozed, now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute)).AddMinutes(minutes)); // 时钟按整分检查，22:30:09 推迟 10 分钟就是 22:40

    private void Set(Occurrence o, OccurrenceStatus s, DateTime? until)
    {
        var target = _state.Occurrences.Find(x => x.ReminderId == o.ReminderId && x.Date == o.Date && x.Time == o.Time);
        if (target is null) _state.Occurrences.Add(target = o);
        target.Status = s; target.SnoozeUntil = until;
        file.Write(_state);
    }

    /// <summary>她刚改过的提醒，如果今天的点已经过了，就从下一次开始，不要保存完马上弹。</summary>
    public void OnRemindersEdited(DateTime now, Profile before, Profile after)
    {
        var today = DateOnly.FromDateTime(now);
        var changed = false;
        foreach (var r in after.Reminders)
        {
            if (!r.Enabled || r.ParsedTime is not { } t || today.ToDateTime(t) > now) continue;
            var old = before.Reminders.Find(x => x.Id == r.Id);
            if (old is { Enabled: true } && old.ParsedTime == t && DaysOf(old, before).SequenceEqual(DaysOf(r, after))) continue;
            var key = t.ToString("HH:mm");
            if (_state.Occurrences.Exists(o => o.ReminderId == r.Id && o.Date == today && o.Time == key)) continue;
            _state.Occurrences.Add(new() { ReminderId = r.Id, Date = today, Time = key, Status = OccurrenceStatus.Missed });
            changed = true;
        }
        if (changed) Save(now);
    }

    private void Save(DateTime now)
    {
        var cutoff = DateOnly.FromDateTime(now).AddDays(-14);
        _state.Occurrences.RemoveAll(o => o.Date < cutoff);
        file.Write(_state);
    }

    private static List<int> DaysOf(Reminder r, Profile p) => r.Days ?? p.ReminderDefaults.Days;
    public static int IsoDay(DateOnly d) => d.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)d.DayOfWeek;

    private static string Pick(Reminder r, DateOnly d)
    {
        var m = r.Messages.Where(x => !string.IsNullOrWhiteSpace(x)).ToList();
        return m.Count == 0 ? r.Label : m[d.DayNumber % m.Count];
    }
}
