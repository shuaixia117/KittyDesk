using Interop.UIAutomationClient;

namespace KittyDesk.App.Platform;

public enum SelectionStatus { Ok, Empty, Password, TimedOut }
public sealed record SelectionResult(SelectionStatus Status, string Text);

/// <summary>只在按下快捷键的一刻读取前台程序的选区。不碰剪贴板，不模拟 Ctrl+C。</summary>
internal static class SelectionReader
{
    private const int TextPatternId = 10014;

    public static async Task<SelectionResult> ReadAsync()
    {
        // 对方程序可能正忙着计算而不响应，放到独立线程并限时。
        var tcs = new TaskCompletionSource<SelectionResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var th = new Thread(() => { try { tcs.TrySetResult(Read()); } catch (Exception e) { Services.Log.Error("selection", e); tcs.TrySetResult(new(SelectionStatus.Empty, "")); } }) { IsBackground = true };
        th.SetApartmentState(ApartmentState.MTA); th.Start();
        return await Task.WhenAny(tcs.Task, Task.Delay(1800)) == tcs.Task ? await tcs.Task : new(SelectionStatus.TimedOut, "");
    }

    private static SelectionResult Read()
    {
        var uia = new CUIAutomation8();
        try { uia.ConnectionTimeout = 800; uia.TransactionTimeout = 800; } catch (Exception e) when (e is NotImplementedException or System.Runtime.InteropServices.COMException) { } // 外层另有总时限
        var el = uia.GetFocusedElement();
        if (el is null) return new(SelectionStatus.Empty, "");
        if (el.CurrentIsPassword != 0) return new(SelectionStatus.Password, "");
        // PDF 和浏览器里焦点常在内层元素上，文字范围由上层文档提供。
        var walker = uia.RawViewWalker;
        for (var depth = 0; el is not null && depth < 12; depth++, el = walker.GetParentElement(el))
        {
            if (el.CurrentIsPassword != 0) return new(SelectionStatus.Password, "");
            if (el.GetCurrentPattern(TextPatternId) is not IUIAutomationTextPattern tp) continue;
            var ranges = tp.GetSelection();
            var parts = new List<string>();
            for (var i = 0; ranges is not null && i < ranges.Length; i++) parts.Add(ranges.GetElement(i).GetText(Core.Prompts.MaxChars + 1));
            var text = string.Join("\n", parts).Replace("\uFFFC", "").Trim();
            if (text.Length > 0) return new(SelectionStatus.Ok, text);
        }
        return new(SelectionStatus.Empty, "");
    }
}
