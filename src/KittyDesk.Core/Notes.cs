namespace KittyDesk.Core;

public sealed class Note
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = "";
    public DateTime CreatedAt { get; set; }
    public DateOnly Day { get; set; }
    public bool Done { get; set; }
}

public sealed class NoteState
{
    public List<Note> Notes { get; set; } = [];
    public DateOnly? LastPromptDay { get; set; }
}

/// <summary>晚安便签。一天从凌晨 4 点算起：过零点才写的便签，也是睡醒后再递给她。</summary>
public sealed class NoteBook(JsonFile<NoteState> file)
{
    public static readonly TimeSpan DayStart = TimeSpan.FromHours(4);
    private NoteState _state = file.Read() ?? new();

    public static DateOnly DayOf(DateTime local) => DateOnly.FromDateTime(local - DayStart);
    public IReadOnlyList<Note> All => _state.Notes;
    public void Reload() => _state = file.Read() ?? new();

    public Note? Add(string text, DateTime now)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var n = new Note { Text = text.Trim(), CreatedAt = now, Day = DayOf(now) };
        _state.Notes.Add(n); file.Write(_state);
        return n;
    }

    /// <summary>早于今天、还没完成的便签。</summary>
    public IReadOnlyList<Note> Pending(DateTime now) =>
        _state.Notes.Where(n => !n.Done && n.Day < DayOf(now)).OrderBy(n => n.CreatedAt).ToList();

    public bool ShouldPrompt(DateTime now, bool canShow) =>
        canShow && _state.LastPromptDay is var last && (last is null || last < DayOf(now)) && Pending(now).Count > 0;

    public void MarkPrompted(DateTime now) { _state.LastPromptDay = DayOf(now); file.Write(_state); }

    public void SetDone(string id, bool done)
    {
        if (_state.Notes.Find(n => n.Id == id) is { } n) { n.Done = done; file.Write(_state); }
    }

    public void Delete(string id) { if (_state.Notes.RemoveAll(n => n.Id == id) > 0) file.Write(_state); }
}

public sealed class LetterState { public List<string> Opened { get; set; } = []; }

/// <summary>每封信都拆过一遍之前不重复。只记哈希，不额外存一份正文。</summary>
public sealed class LetterBox(JsonFile<LetterState> file, Random? rng = null)
{
    private readonly Random _rng = rng ?? Random.Shared;
    private string? _last;

    public string? Draw(Profile p)
    {
        var all = p.UsableLetters;
        if (all.Count == 0) return null;
        var state = file.Read() ?? new();
        var fresh = all.Where(l => !state.Opened.Contains(Hash(l))).ToList();
        if (fresh.Count == 0)
        {
            state.Opened.Clear();
            fresh = all.Where(l => all.Count == 1 || l != _last).ToList();
            if (fresh.Count == 0) fresh = all.ToList();
        }
        var pick = fresh[_rng.Next(fresh.Count)];
        state.Opened.Add(Hash(pick)); _last = pick;
        file.Write(state);
        return pick;
    }

    private static string Hash(string s) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)))[..16];
}
