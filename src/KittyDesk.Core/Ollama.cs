using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace KittyDesk.Core;

public enum LocalModelError { NotRunning, ModelMissing, Timeout, OutOfMemory, BadResponse, Refused }

public sealed class LocalModelException(LocalModelError kind, string message) : Exception(message) { public LocalModelError Kind { get; } = kind; }

public sealed record LocalModel(string Name, long SizeBytes);

/// <summary>只连本机回环地址上的 Ollama。不拉取模型，也不使用名字或来源表明是云端的模型。</summary>
public sealed class OllamaClient : IDisposable
{
    private readonly HttpClient _http;

    public OllamaClient(int port, HttpMessageHandler? handler = null)
    {
        // 不走系统代理、不跟随跳转：内容不能因为代理设置或重定向离开这台电脑。
        handler ??= new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(3) };
        _http = new(handler) { BaseAddress = new($"http://127.0.0.1:{port}/"), Timeout = Timeout.InfiniteTimeSpan };
    }

    public async Task<IReadOnlyList<LocalModel>> ListAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromSeconds(6));
        return await Guarded(async () =>
        {
            using var r = await _http.GetAsync("api/tags", cts.Token);
            if (!r.IsSuccessStatusCode) throw new LocalModelException(LocalModelError.BadResponse, $"本机服务返回了 {(int)r.StatusCode}，可能不是 Ollama。");
            using var d = JsonDocument.Parse(await r.Content.ReadAsStringAsync(cts.Token));
            var list = new List<LocalModel>();
            foreach (var m in d.RootElement.GetProperty("models").EnumerateArray())
            {
                var name = m.GetProperty("name").GetString() ?? "";
                if (name == "" || IsCloudName(name) || HasText(m, "remote_host") || HasText(m, "remote_model")) continue;
                list.Add(new(name, m.TryGetProperty("size", out var s) ? s.GetInt64() : 0));
            }
            return (IReadOnlyList<LocalModel>)list;
        }, ct);
    }

    public static bool IsCloudName(string n) => Regex.IsMatch(n, "[:-]cloud$", RegexOptions.IgnoreCase);
    private static bool HasText(JsonElement e, string p) => e.TryGetProperty(p, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() != "";

    public async Task<string> ChatAsync(string model, string system, string user, int keepAliveMinutes, TimeSpan timeout,
        Action<string>? onPartial, CancellationToken ct)
    {
        // 每次翻译前重新核对：模型必须仍在本机列表里，且不是云端转发。
        if (!(await ListAsync(ct)).Any(m => m.Name == model))
            throw new LocalModelException(LocalModelError.ModelMissing, $"本机没有找到模型 {model}，请到设置里重新选择。");
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(timeout);
        return await Guarded(async () =>
        {
            var (ok, text, err) = await SendAsync(false);
            // 个别模型或旧版本不接受 think 参数，去掉再试一次。
            if (!ok && err.Contains("think", StringComparison.OrdinalIgnoreCase)) (ok, text, err) = await SendAsync(null);
            if (!ok) throw Classify(err);
            if (string.IsNullOrWhiteSpace(text)) throw new LocalModelException(LocalModelError.BadResponse, "模型没有返回内容。");
            return text;
        }, ct);

        async Task<(bool, string, string)> SendAsync(bool? think)
        {
            var body = new Dictionary<string, object>
            {
                ["model"] = model, ["stream"] = true,
                ["keep_alive"] = keepAliveMinutes <= 0 ? 0 : $"{keepAliveMinutes}m",
                ["messages"] = new[] { new { role = "system", content = system }, new { role = "user", content = user } },
                ["options"] = new { temperature = 0.1, num_ctx = 8192 },
            };
            if (think is { } t) body["think"] = t;
            using var req = new HttpRequestMessage(HttpMethod.Post, "api/chat")
            { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };
            using var r = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, cts.Token);
            if (!r.IsSuccessStatusCode) return (false, "", ErrorOf(await r.Content.ReadAsStringAsync(cts.Token)) ?? $"HTTP {(int)r.StatusCode}");
            using var rd = new StreamReader(await r.Content.ReadAsStreamAsync(cts.Token));
            var sb = new StringBuilder(); var done = false;
            while (await rd.ReadLineAsync(cts.Token) is { } line)
            {
                if (line.Length == 0) continue;
                using var d = JsonDocument.Parse(line);
                if (ErrorOf(d.RootElement) is { } e) return (false, "", e);
                if (d.RootElement.TryGetProperty("message", out var m) && m.TryGetProperty("content", out var c))
                { sb.Append(c.GetString()); onPartial?.Invoke(StripThinking(sb.ToString())); }
                if (d.RootElement.TryGetProperty("done", out var dn) && dn.GetBoolean()) { done = true; break; }
            }
            // 半截译文看上去可能很完整，不能当成结果。
            if (!done) throw new LocalModelException(LocalModelError.BadResponse, "本地模型中途断开，译文不完整，已丢弃。原文还在。");
            return (true, StripThinking(sb.ToString()), "");
        }
    }

    public static string StripThinking(string s) =>
        Regex.Replace(s, @"<think>.*?(</think>|$)", "", RegexOptions.Singleline).Trim();

    private static async Task<T> Guarded<T>(Func<Task<T>> f, CancellationToken user)
    {
        try { return await f(); }
        catch (OperationCanceledException) when (user.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { throw new LocalModelException(LocalModelError.Timeout, "等待本地模型超时。原文还在，可以重试或交给 ChatGPT。"); }
        catch (Exception e) when (e is HttpRequestException or IOException)
        { throw new LocalModelException(LocalModelError.NotRunning, "没有连上本机的 Ollama。没有改用任何云端服务，原文还在。"); }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        { throw new LocalModelException(LocalModelError.BadResponse, "本机服务的返回内容无法识别，可能不是 Ollama。"); }
    }

    private static LocalModelException Classify(string err) =>
        err.Contains("not found", StringComparison.OrdinalIgnoreCase) ? new(LocalModelError.ModelMissing, "本机没有这个模型，请到设置里重新选择。")
        : err.Contains("memory", StringComparison.OrdinalIgnoreCase) ? new(LocalModelError.OutOfMemory, "内存或显存不够加载这个模型。可以等仿真结束，或换小一点的模型。")
        : new(LocalModelError.Refused, "本地模型拒绝了这次请求。");

    private static string? ErrorOf(string body)
    {
        try { using var d = JsonDocument.Parse(body); return ErrorOf(d.RootElement); } catch (JsonException) { return null; }
    }
    private static string? ErrorOf(JsonElement e) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty("error", out var v) ? v.ToString() : null;

    public void Dispose() => _http.Dispose();
}
