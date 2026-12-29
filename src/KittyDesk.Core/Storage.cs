using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace KittyDesk.Core;

public static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) }
    };
}

/// <summary>一个 JSON 文件。先写临时文件再替换；读坏了先备份再用默认值。</summary>
public sealed class JsonFile<T>(string path) where T : class
{
    public string Path { get; } = path;
    public bool Exists => File.Exists(Path);
    /// <summary>为真时只改内存，用于“模拟次日”。</summary>
    public bool Suspended { get; set; }

    public T? Read()
    {
        if (!File.Exists(Path)) return null;
        // 占用等 IO 错误要抛出去：若当成“没有数据”，随后一次保存就会抹掉她的内容。
        var text = File.ReadAllText(Path);
        try { return JsonSerializer.Deserialize<T>(text, Json.Options); }
        catch (JsonException)
        {
            File.Copy(Path, Path + $".bad-{DateTime.Now:yyyyMMddHHmmss}", true);
            return null;
        }
    }

    public void Write(T value)
    {
        if (Suspended) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var tmp = Path + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write))
        {
            JsonSerializer.Serialize(fs, value, Json.Options);
            fs.Flush(true);
        }
        File.Move(tmp, Path, true);
    }
}

/// <summary>当前用户的全部本地数据。</summary>
public sealed class DataStore
{
    public string Root { get; }
    public JsonFile<Profile> ProfileFile { get; }
    public JsonFile<ReminderState> ReminderFile { get; }
    public JsonFile<NoteState> NoteFile { get; }
    public JsonFile<LetterState> LetterFile { get; }
    public string GlossaryPath => Path.Combine(Root, "glossary.csv");
    public string PetsDir => Path.Combine(Root, "pets");
    public bool IsFirstRun { get; }

    public DataStore(string root, string? defaultsDir)
    {
        Root = root;
        Directory.CreateDirectory(root);
        ProfileFile = new(Path.Combine(root, "profile.json"));
        ReminderFile = new(Path.Combine(root, "reminder-state.json"));
        NoteFile = new(Path.Combine(root, "notes.json"));
        LetterFile = new(Path.Combine(root, "letter-state.json"));
        IsFirstRun = !ProfileFile.Exists;

        if (IsFirstRun)
        {
            Profile? p = null;
            // profile.json 是送礼人改过的版本，优先；没有就用仓库里的模板。
            foreach (var name in defaultsDir is null ? [] : new[] { "profile.json", "profile.example.json" })
                p ??= new JsonFile<Profile>(Path.Combine(defaultsDir!, name)).ReadOnlyOrNull();
            ProfileFile.Write((p ?? Profile.BuiltIn()).Normalize());
        }
        if (!File.Exists(GlossaryPath))
        {
            var src = defaultsDir is null ? null : Path.Combine(defaultsDir, "glossary.csv");
            if (src is not null && File.Exists(src)) File.Copy(src, GlossaryPath);
            else File.WriteAllText(GlossaryPath, Glossary.BuiltInCsv, new System.Text.UTF8Encoding(true));
        }
    }

    public Profile LoadProfile() => (ProfileFile.Read() ?? Profile.BuiltIn()).Normalize();

    public void SuspendState(bool on) => ReminderFile.Suspended = NoteFile.Suspended = LetterFile.Suspended = on;

    /// <summary>只删本程序自己创建的文件，不递归整个目录，避免 --data-dir 指错时误删。</summary>
    public void WipePersonalData()
    {
        foreach (var name in new[] { "profile.json", "reminder-state.json", "notes.json", "letter-state.json", "glossary.csv" })
            foreach (var f in Directory.GetFiles(Root, name + "*")) File.Delete(f);
        foreach (var dir in new[] { PetsDir, Path.Combine(Root, "logs") })
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
    }
}

public static class JsonFileExtensions
{
    /// <summary>读取随程序附带的只读默认值，坏了就忽略，不在程序目录里写备份。</summary>
    public static T? ReadOnlyOrNull<T>(this JsonFile<T> f) where T : class
    {
        try { return f.Exists ? JsonSerializer.Deserialize<T>(File.ReadAllText(f.Path), Json.Options) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}
