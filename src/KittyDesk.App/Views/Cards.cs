using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using KittyDesk.App.Platform;
using KittyDesk.Core;

namespace KittyDesk.App.Views;

internal sealed record BubbleButton(string Text, Action Click, bool Primary = false);

/// <summary>猫头顶唯一的气泡，新内容会替换旧内容。</summary>
internal sealed class Bubble
{
    private readonly PetWindow _pet; private readonly DispatcherTimer _t = new(); private Window? _w; private Action? _closed;
    public Bubble(PetWindow pet) { _pet = pet; _t.Tick += (_, _) => Close(); }
    public bool Open => _w is not null;
    public event Action<Window>? Shown;

    public void Show(string text, double seconds, Action? closed, params BubbleButton[] buttons)
    {
        Close(); _closed = closed;
        var col = Ui.Col(Ui.Text(text, 14));
        if (buttons.Length > 0)
        {
            var row = Ui.Wrap(buttons.Select(b => (UIElement)Ui.Button(b.Text, () => { Close(); b.Click(); }, b.Primary ? "Primary" : null)).ToArray()); row.Margin = new(0, 11, -8, -6);
            col.Children.Add(row);
        }
        var w = _w = Ui.CardShell(col, buttons.Length > 3 ? 412 : buttons.Length > 2 ? 330 : 270, true);
        if (buttons.Length == 0) w.MouseLeftButtonUp += (_, _) => Close();
        w.Show(); Follow(); Shown?.Invoke(w);
        if (seconds > 0) { _t.Interval = TimeSpan.FromSeconds(seconds); _t.Start(); }
    }

    public void Follow()
    {
        if (_w is null) return;
        Ui.PlaceWindow(_w, Native.Rect(_pet), (a, w, h, area, s) => ScreenMath.PlaceAbove(a, w, h, area, (int)(-(_pet.HeadRoom + 4) * s)));
    }

    public void Close()
    {
        _t.Stop(); if (_w is null) return;
        var w = _w; var c = _closed; _w = null; _closed = null; w.Close(); c?.Invoke();
    }
}

internal static class NoteViews
{
    public static Window Write(NoteBook book, Func<DateTime> now, string catName, Action saved)
    {
        var box = new TextBox { Style = Ui.Style("Area"), MinHeight = 74, MaxHeight = 180, MaxLength = 1000, FontSize = 14 };
        Window w = null!;
        void Save() { if (book.Add(box.Text, now()) is null) { w.Close(); return; } w.Close(); saved(); }
        var title = Ui.Text($"留给明天的一句", 15); title.FontWeight = FontWeights.SemiBold;
        var row = Ui.Row(Ui.Button($"交给{catName}", Save, "Primary"), Ui.Button("算了", () => w.Close(), "Ghost")); row.Margin = new(0, 10, 0, 0);
        w = Ui.CardShell(Ui.Col(title, Ui.Text("明天从哪儿接着做？", style: "Dim", m: new(0, 2, 0, 9)), box, row), 320, false);
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); else if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { e.Handled = true; Save(); } };
        w.Loaded += (_, _) => box.Focus(); w.Activated += (_, _) => { if (!box.IsKeyboardFocused) box.Focus(); };
        Ui.DragBy(w, title);
        return w;
    }

    /// <param name="onlyPending">早上由猫递来的那几张；否则显示全部便签。</param>
    public static Window Read(NoteBook book, DateTime now, bool onlyPending)
    {
        var list = new StackPanel(); Window w = null!;
        var ids = (onlyPending ? book.Pending(now) : book.All.OrderByDescending(n => n.CreatedAt).ToList()).Select(n => n.Id).ToList();
        void Fill()
        {
            list.Children.Clear();
            var notes = ids.Select(i => book.All.FirstOrDefault(n => n.Id == i)).OfType<Note>().ToList();
            if (notes.Count == 0) { list.Children.Add(Ui.Text(onlyPending ? "都收好了。" : "还没有便签。", style: "Dim")); return; }
            foreach (var n in notes)
            {
                var t = new TextBox { Text = n.Text, Style = Ui.Style("ReadText") }; if (n.Done) { t.TextDecorations = TextDecorations.Strikethrough; t.Opacity = .6; }
                var row = Ui.Row(Ui.Button(n.Done ? "还没做完" : "已完成", () => { book.SetDone(n.Id, !n.Done); Fill(); }, n.Done ? null : "Primary"));
                if (onlyPending && !n.Done) row.Children.Add(Ui.Button("继续保留", () => { ids.Remove(n.Id); if (ids.Count == 0) w.Close(); else Fill(); }));
                row.Children.Add(Ui.Button("删除", () => { book.Delete(n.Id); Fill(); }, "Ghost")); row.Margin = new(0, 9, 0, 0);
                var b = new Border { CornerRadius = new(10), Padding = new(12, 10, 12, 10), Margin = new(0, 0, 0, 9), Child = Ui.Col(Ui.Text($"{n.CreatedAt:M 月 d 日 HH:mm}", style: "Dim", m: new(0, 0, 0, 4)), t, row) };
                b.SetResourceReference(Border.BackgroundProperty, "Soft"); list.Children.Add(b);
            }
        }
        Fill();
        var head = new DockPanel { Margin = new(0, 0, 0, 10), Background = Brushes.Transparent }; var close = Ui.Button("关闭", () => w.Close(), "Ghost", new(0)); DockPanel.SetDock(close, Dock.Right); head.Children.Add(close);
        var title = Ui.Text(onlyPending ? "之前留的便签" : "全部便签", 15); title.FontWeight = FontWeights.SemiBold; title.VerticalAlignment = VerticalAlignment.Center; head.Children.Add(title);
        w = Ui.CardShell(Ui.Col(head, new ScrollViewer { MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list }), 340, false);
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        Ui.DragBy(w, title);
        return w;
    }
}

internal static class LetterView
{
    /// <summary>进入组会模式时直接收起，会后也不自动弹回来。</summary>
    public const string PrivateTag = "private";
    /// <summary>先递一个合着的信封，她点了才显示正文。</summary>
    public static Window Create(string body, string nickname, string signature)
    {
        Window w = null!; var host = new Border { Background = Brushes.Transparent };
        var env = new Button { Style = Ui.Style("Ghost"), Content = Ui.Col(
            new System.Windows.Shapes.Path { Data = Geometry.Parse("M2 2 L98 2 L98 64 L2 64 Z M2 2 L50 38 L98 2"), Stroke = (Brush)Application.Current.Resources["Accent"], StrokeThickness = 2.5, StrokeLineJoin = PenLineJoin.Round, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 6, 0, 10) },
            new Border { HorizontalAlignment = HorizontalAlignment.Center, Child = Ui.Text("点一下拆开", style: "Dim") }) };
        env.Click += (_, _) =>
        {
            var col = new StackPanel();
            if (nickname.Trim() != "") col.Children.Add(Ui.Text($"给{nickname.Trim()}", 14, m: new(0, 0, 0, 8)));
            col.Children.Add(new ScrollViewer { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = Ui.Text(body, 15) });
            if (signature.Trim() != "") { var s = Ui.Text("—— " + signature.Trim(), 14, m: new(0, 12, 0, 0)); s.HorizontalAlignment = HorizontalAlignment.Right; col.Children.Add(s); }
            var b = Ui.Button("收好", () => w.Close(), null, new(0, 12, 0, 0)); b.HorizontalAlignment = HorizontalAlignment.Left; col.Children.Add(b);
            var old = Native.Rect(w); host.Child = col; w.UpdateLayout(); var r = Native.Rect(w);
            if (ScreenMath.MonitorOf(old, Native.Monitors()) is { } m) { r = ScreenMath.Clamp(r with { Y = old.Bottom - r.H }, m.Work); Native.Move(w, r.X, r.Y); } // 向上展开，不盖住猫
        };
        host.Child = env;
        w = Ui.CardShell(host, 330, false, new(20, 17, 20, 17)); w.Tag = PrivateTag;
        w.PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        Ui.DragBy(w, host);
        return w;
    }
}
