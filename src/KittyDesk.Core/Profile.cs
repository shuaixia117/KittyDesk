using System.Text.Json;
using System.Text.Json.Serialization;

namespace KittyDesk.Core;

/// <summary>与 config/profile.example.json 同构，再加上程序自己的设置。未知字段会原样保留。</summary>
public sealed class Profile
{
    public int Version { get; set; } = 1;
    public string AppName { get; set; } = "小猫来接班";
    public string CatName { get; set; } = "小猫";
    public string Nickname { get; set; } = "";
    public string Signature { get; set; } = "";
    public string FirstMeeting { get; set; } = "你好呀，今天轮到我来陪你。摸摸我的头试试？";
    public PetSettings Pet { get; set; } = new();
    public ShortcutSettings Shortcuts { get; set; } = new();
    public ReminderDefaults ReminderDefaults { get; set; } = new();
    public List<Reminder> Reminders { get; set; } = [];
    public string MorningNote { get; set; } = "早呀，昨天交给我的小纸条还在。";
    public bool LettersEnabled { get; set; }
    public List<string> LetterExamples { get; set; } = [];
    public List<string> Letters { get; set; } = [];
    public TranslationSettings Translation { get; set; } = new();
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>真正写过的信。示例永远不算。</summary>
    [JsonIgnore] public IReadOnlyList<string> UsableLetters =>
        LettersEnabled ? Letters.Where(l => !string.IsNullOrWhiteSpace(l)).ToList() : [];

    /// <summary>没有 config 目录时的内置示例。</summary>
    public static Profile BuiltIn() => new()
    {
        Reminders =
        [
            new() { Id = "lunch", Label = "午饭", Time = "12:00", Enabled = true, Action = "stretch", Messages = ["到饭点啦。今天中午想吃什么？", "我去看看我的碗，你也去找点好吃的吧。"] },
            new() { Id = "break", Label = "下午歇一歇", Time = "15:30", Enabled = true, Action = "paw", Messages = ["我刚睡醒。陪我一起伸个懒腰吧。", "要不要接杯水？回来再摸摸我。"] },
            new() { Id = "dinner", Label = "晚饭", Time = "18:00", Enabled = true, Action = "lookUp", Messages = ["晚饭时间到。给自己挑点喜欢的吧。", "今天也辛苦啦，先去吃口热乎的。"] },
            new() { Id = "goodnight", Label = "回宿舍休息", Time = "22:30", Enabled = true, Action = Reminder.GoodnightAction, Messages = ["今天先到这里？明天从哪儿接着做，我帮你记。"] },
            new() { Id = "personal", Label = "自定义补品提醒", Time = null, Enabled = false, Action = "lookUp" },
        ]
    };

    /// <summary>修正手工编辑 JSON 时常见的空值和越界，保证界面与提醒引擎拿到的都是可用数据。</summary>
    public Profile Normalize()
    {
        CatName = string.IsNullOrWhiteSpace(CatName) ? "小猫" : CatName.Trim();
        Nickname ??= ""; Signature ??= ""; FirstMeeting ??= ""; MorningNote ??= "";
        Pet ??= new(); Shortcuts ??= new(); ReminderDefaults ??= new(); Translation ??= new();
        Reminders ??= []; Letters ??= []; LetterExamples ??= [];
        Pet.HeightDip = double.IsFinite(Pet.HeightDip) ? Math.Clamp(Pet.HeightDip, PetSettings.MinHeight, PetSettings.MaxHeight) : 140;
        ReminderDefaults.SnoozeMinutes = Math.Clamp(ReminderDefaults.SnoozeMinutes, 1, 120);
        ReminderDefaults.SkipAfterMinutes = Math.Clamp(ReminderDefaults.SkipAfterMinutes, 1, 240);
        ReminderDefaults.Days ??= [1, 2, 3, 4, 5, 6, 7];
        var seen = new HashSet<string>();
        Reminders.RemoveAll(r => r is null);
        foreach (var r in Reminders)
        {
            if (string.IsNullOrWhiteSpace(r.Id) || !seen.Add(r.Id)) { r.Id = Guid.NewGuid().ToString("N"); seen.Add(r.Id); }
            r.Label ??= ""; r.Messages ??= []; r.Action ??= "lookUp";
            if (r.Days is { } d) r.Days = d.Where(x => x is >= 1 and <= 7).Distinct().Order().ToList();
        }
        Translation.KeepAliveMinutes = Math.Clamp(Translation.KeepAliveMinutes, 0, 30);
        Translation.TimeoutSeconds = Math.Clamp(Translation.TimeoutSeconds, 10, 600);
        return this;
    }

    public Profile Clone() => JsonSerializer.Deserialize<Profile>(JsonSerializer.Serialize(this, Json.Options), Json.Options)!.Normalize();
}

public sealed class PetSettings
{
    public const double MinHeight = 90, MaxHeight = 280;
    public double HeightDip { get; set; } = 140;
    public bool SoundEnabled { get; set; }
    /// <summary>本地呼噜录音（WAV）。只有她选了文件并打开声音才会播放。</summary>
    public string? PurrSoundPath { get; set; }
    /// <summary>system / on / off</summary>
    public string ReducedMotion { get; set; } = "system";
    public bool StartWithWindows { get; set; }
    /// <summary>导入的素材目录名；空 = 占位猫。</summary>
    public string? SkinId { get; set; }
    /// <summary>多视角素材上次选的方向；空 = 素材的默认方向。</summary>
    public string? View { get; set; }
    /// <summary>自己起身、转身和走动。素材没有这些动作时不起作用。</summary>
    public bool Roam { get; set; } = true;
    public bool Hidden { get; set; }
    public PetPlacement? Placement { get; set; }
}

public sealed class ShortcutSettings
{
    public string Capture { get; set; } = "Ctrl+Alt+S";
    public string Translate { get; set; } = "Ctrl+Alt+T";
    public string Meeting { get; set; } = "Ctrl+Alt+H";
}

public sealed class ReminderDefaults
{
    public string TimeZone { get; set; } = "system";
    public int SnoozeMinutes { get; set; } = 10;
    public int SkipAfterMinutes { get; set; } = 30;
    public List<int> Days { get; set; } = [1, 2, 3, 4, 5, 6, 7];
}

public sealed class Reminder
{
    public const string GoodnightAction = "goodnightNote";
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Label { get; set; } = "";
    public string? Time { get; set; }
    public bool Enabled { get; set; }
    public string Action { get; set; } = "lookUp";
    public List<int>? Days { get; set; }
    public List<string> Messages { get; set; } = [];

    [JsonIgnore] public TimeOnly? ParsedTime =>
        TimeOnly.TryParseExact(Time?.Trim(), ["HH:mm", "H:mm"], null, System.Globalization.DateTimeStyles.None, out var t) ? t : null;
}

public sealed class TranslationSettings
{
    public string DefaultMode { get; set; } = "paper";
    public bool LookupGlossaryFirst { get; set; } = true;
    public bool LocalModelEnabled { get; set; }
    public string? LocalModel { get; set; }
    /// <summary>预留字段。本版本没有任何云端实现，打开也不会联网。</summary>
    public bool CloudEnabled { get; set; }
    public int OllamaPort { get; set; } = 11434;
    /// <summary>翻译完让模型在显存里多留几分钟。0 = 立即释放，不和仿真抢显存。</summary>
    public int KeepAliveMinutes { get; set; }
    public int TimeoutSeconds { get; set; } = 120;
}
