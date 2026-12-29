namespace KittyDesk.Tests;

public class ReminderTests : TempDir
{
    // 2026-03-02 是周一
    private ReminderEngine Engine(out Profile p) { var s = Store(); p = s.LoadProfile(); return new(s.ReminderFile); }

    [Fact] public void 场景3_推迟后重启_2240只提示一次()
    {
        var e = Engine(out var p);
        Assert.Null(e.Tick(At("2026-03-02 22:29"), p, true));
        var d = e.Tick(At("2026-03-02 22:30"), p, true);
        Assert.Equal("goodnight", d!.Reminder.Id);
        Assert.Null(e.Tick(At("2026-03-02 22:31"), p, true));
        e.Snooze(d.Occurrence, At("2026-03-02 22:30:09"), 10);
        e = Engine(out p); // 重启
        Assert.Null(e.Tick(At("2026-03-02 22:39"), p, true));
        Assert.Equal("goodnight", e.Tick(At("2026-03-02 22:40"), p, true)!.Reminder.Id);
        e = Engine(out p);
        Assert.Null(e.Tick(At("2026-03-02 22:41"), p, true));
    }

    [Fact] public void 场景3_锁屏跨过午饭和下午_晚间恢复不连弹()
    {
        var e = Engine(out var p);
        Assert.Null(e.Tick(At("2026-03-02 12:00"), p, false));
        Assert.Null(e.Tick(At("2026-03-02 15:30"), p, false));
        Assert.Equal("dinner", e.Tick(At("2026-03-02 18:10"), p, true)!.Reminder.Id);
        Assert.Null(e.Tick(At("2026-03-02 18:11"), p, true));
        Assert.All(e.History.Where(o => o.ReminderId != "dinner"), o => Assert.Equal(OccurrenceStatus.Missed, o.Status));
    }

    [Fact] public void 错过太久就略过_未确认不算完成()
    {
        var e = Engine(out var p);
        Assert.Null(e.Tick(At("2026-03-02 12:31"), p, true));
        e.Tick(At("2026-03-02 15:30"), p, true);
        Assert.Equal(OccurrenceStatus.Shown, e.History.Single(o => o.ReminderId == "break").Status);
        Assert.DoesNotContain(e.History, o => o.Status == OccurrenceStatus.Completed);
    }

    [Fact] public void 同时到期只提示最近一条()
    {
        var e = Engine(out var p);
        p.Reminders.Find(r => r.Id == "break")!.Time = "12:10";
        Assert.Equal("break", e.Tick(At("2026-03-02 12:12"), p, true)!.Reminder.Id);
        Assert.Null(e.Tick(At("2026-03-02 12:13"), p, true));
    }

    [Fact] public void 推迟跨过零点仍会提示且只一次()
    {
        var e = Engine(out var p);
        var r = p.Reminders.Find(x => x.Id == "goodnight")!; r.Time = "23:55";
        var d = e.Tick(At("2026-03-02 23:55"), p, true)!;
        e.Snooze(d.Occurrence, At("2026-03-02 23:55"), 10);
        Assert.NotNull(e.Tick(At("2026-03-03 00:05"), p, true));
        Assert.Null(e.Tick(At("2026-03-03 00:06"), p, true));
        Assert.NotNull(e.Tick(At("2026-03-03 23:55"), p, true));
    }

    [Fact] public void 时钟回拨不重复() { var e = Engine(out var p); Assert.NotNull(e.Tick(At("2026-03-02 12:00"), p, true)); Assert.Null(e.Tick(At("2026-03-02 11:58"), p, true)); Assert.Null(e.Tick(At("2026-03-02 12:00"), p, true)); }

    [Theory, InlineData("2026-03-02", 1), InlineData("2026-03-08", 7)]
    public void 星期一到日是1到7(string d, int n)
    {
        Assert.Equal(n, ReminderEngine.IsoDay(DateOnly.Parse(d)));
        var e = Engine(out var p);
        p.Reminders.Find(r => r.Id == "lunch")!.Days = [n];
        Assert.NotNull(e.Tick(At(d + " 12:00"), p, true));
        p.Reminders.Find(r => r.Id == "lunch")!.Days = [n % 7 + 1];
        Assert.Null(e.Tick(At(d + " 12:00").AddDays(14), p, true));
    }

    [Fact] public void 补品项默认关闭_不触发也不记录()
    {
        var e = Engine(out var p);
        var r = p.Reminders.Find(x => x.Id == "personal")!;
        Assert.False(r.Enabled); Assert.Null(r.ParsedTime);
        r.Enabled = true; // 开了但没填时间
        for (var t = At("2026-03-02 00:00"); t < At("2026-03-03 00:00"); t = t.AddMinutes(1)) Assert.NotEqual("personal", e.Tick(t, p, true)?.Reminder.Id);
        Assert.DoesNotContain(e.History, o => o.ReminderId == "personal");
    }

    [Fact] public void 今天跳过后改时间当天也不响_次日恢复()
    {
        var e = Engine(out var p); var d = e.Tick(At("2026-03-02 12:00"), p, true)!; e.SkipToday(d.Occurrence);
        p.Reminders.Find(r => r.Id == "lunch")!.Time = "13:00";
        Assert.Null(e.Tick(At("2026-03-02 13:00"), p, true));
        Assert.NotNull(e.Tick(At("2026-03-03 13:00"), p, true));
    }

    [Fact] public void 保存已过去的时间不会立刻弹()
    {
        var e = Engine(out var before); var after = before.Clone();
        after.Reminders.Find(r => r.Id == "lunch")!.Time = "11:50";
        e.OnRemindersEdited(At("2026-03-02 11:55"), before, after);
        Assert.Null(e.Tick(At("2026-03-02 11:56"), after, true));
        Assert.NotNull(e.Tick(At("2026-03-03 11:50"), after, true));
    }

    [Fact] public void 组会时等待_宽限内结束只提示一次()
    {
        var e = Engine(out var p); var s = new SurfaceState { Meeting = true };
        Assert.Null(e.Tick(At("2026-03-02 12:05"), p, s.CanNotify)); s.Meeting = false;
        Assert.NotNull(e.Tick(At("2026-03-02 12:20"), p, s.CanNotify));
        Assert.Null(e.Tick(At("2026-03-02 12:21"), p, s.CanNotify));
    }
}
