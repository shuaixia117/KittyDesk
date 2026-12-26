namespace KittyDesk.Tests;

public class NoteLetterStoreTests : TempDir
{
    [Fact] public void 便签次日提示一次_重启不重复_原文仍在()
    {
        var s = Store(); var b = new NoteBook(s.NoteFile);
        b.Add("明天先把图 3 的单位改好", At("2026-03-02 22:35"));
        Assert.False(b.ShouldPrompt(At("2026-03-02 23:59"), true));
        Assert.False(b.ShouldPrompt(At("2026-03-03 00:10"), true)); // 还没睡
        b = new(Store().NoteFile);
        Assert.False(b.ShouldPrompt(At("2026-03-03 09:00"), false)); // 组会中延后
        Assert.True(b.ShouldPrompt(At("2026-03-03 10:00"), true));
        b.MarkPrompted(At("2026-03-03 10:00"));
        b = new(Store().NoteFile);
        Assert.False(b.ShouldPrompt(At("2026-03-03 10:01"), true));
        Assert.Equal("明天先把图 3 的单位改好", b.All.Single().Text);
        Assert.True(b.ShouldPrompt(At("2026-03-04 09:00"), true)); // 继续保留
        b.SetDone(b.All[0].Id, true);
        Assert.False(b.ShouldPrompt(At("2026-03-05 09:00"), true));
        b.Delete(b.All[0].Id); Assert.Empty(new NoteBook(Store().NoteFile).All);
    }
    [Fact] public void 零点后写的便签睡醒再递() { var b = new NoteBook(Store().NoteFile); b.Add("x", At("2026-03-03 00:40")); Assert.True(b.ShouldPrompt(At("2026-03-03 09:00"), true)); }
    [Fact] public void 空便签不保存() { var b = new NoteBook(Store().NoteFile); Assert.Null(b.Add("  ", DateTime.Now)); Assert.Empty(b.All); }

    [Fact] public void 模拟次日不写盘()
    {
        var s = Store(); var b = new NoteBook(s.NoteFile); b.Add("a", At("2026-03-02 22:00"));
        s.SuspendState(true); b.MarkPrompted(At("2026-03-03 09:00")); b.Add("b", At("2026-03-03 09:00"));
        s.SuspendState(false); b.Reload();
        Assert.Single(b.All); Assert.True(b.ShouldPrompt(At("2026-03-03 09:00"), true));
    }

    [Fact] public void 示例信绝不当真信()
    {
        var s = Store(); var p = s.LoadProfile(); var box = new LetterBox(s.LetterFile);
        Assert.NotEmpty(p.LetterExamples); Assert.Null(box.Draw(p));
        p.LettersEnabled = true; Assert.Null(box.Draw(p));       // 开了但没写
        p.Letters = ["真的一封", " "]; Assert.Equal("真的一封", box.Draw(p));
        p.LettersEnabled = false; Assert.Null(box.Draw(p));
    }
    [Fact] public void 信拆完一轮前不重复_状态里没有正文()
    {
        var s = Store(); var p = s.LoadProfile(); p.LettersEnabled = true; p.Letters = ["甲", "乙", "丙"];
        var box = new LetterBox(s.LetterFile);
        Assert.Equal(3, Enumerable.Range(0, 3).Select(_ => box.Draw(p)).Distinct().Count());
        Assert.DoesNotContain("甲", File.ReadAllText(s.LetterFile.Path));
    }

    [Fact] public void 首次读config_升级不覆盖()
    {
        var s = Store(); Assert.True(s.IsFirstRun);
        var p = s.LoadProfile(); Assert.Equal(5, p.Reminders.Count); Assert.Equal("22:30", p.Reminders[3].Time);
        p.CatName = "年糕"; s.ProfileFile.Write(p);
        File.AppendAllText(s.GlossaryPath, "foo,我的译法,,\n");
        var s2 = Store(); Assert.False(s2.IsFirstRun); Assert.Equal("年糕", s2.LoadProfile().CatName);
        Assert.Equal("我的译法", Glossary.Load(s2.GlossaryPath).Exact("foo")[0].Chinese);
    }
    [Fact] public void 没有config用内置示例() { var s = Store(false); Assert.Equal(5, s.LoadProfile().Reminders.Count); Assert.NotEmpty(Glossary.Load(s.GlossaryPath).Exact("residual")); }
    [Fact] public void 坏文件先备份()
    {
        var s = Store(); File.WriteAllText(s.ProfileFile.Path, "{ 坏的");
        Assert.Equal(5, s.LoadProfile().Reminders.Count); Assert.Single(Directory.GetFiles(Dir, "profile.json.bad-*"));
    }
    [Fact] public void 清空只删自己的文件()
    {
        var s = Store(); new NoteBook(s.NoteFile).Add("x", DateTime.Now); var other = Path.Combine(Dir, "论文.txt"); File.WriteAllText(other, "");
        s.WipePersonalData(); Assert.Equal([other], Directory.GetFiles(Dir));
    }
    [Fact] public void 空值与越界被修正()
    {
        File.WriteAllText(Path.Combine(Dir, "profile.json"), """{"catName":null,"pet":{"heightDip":9999},"letters":null,"reminders":[null,{"id":"a","messages":null,"days":[0,9,3,3]},{"id":"a"}],"future":1}""");
        var s = Store(); var p = s.LoadProfile();
        Assert.Equal("小猫", p.CatName); Assert.Equal(PetSettings.MaxHeight, p.Pet.HeightDip); Assert.Equal([3], p.Reminders[0].Days!);
        Assert.NotEqual(p.Reminders[0].Id, p.Reminders[1].Id); Assert.True(p.Clone().Extra!.ContainsKey("future"));
    }
}
