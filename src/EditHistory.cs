using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace WindowMix;

// A session-only journal. Each entry holds one pair of reversible operations.
// User media stays in the Sampler, never in the menu's display strings.
internal sealed class EditHistory
{
    internal const int Limit = 96;
    private const long ExtraAudioLimit = 256L * 1024 * 1024;
    private sealed record Entry(string Label, Action Undo, Action Redo, object? Key, long Sequence, long Time, long Bytes);
    private readonly List<Entry> entries = [];
    private readonly HashSet<object> gestures = [];
    private long sequence;
    private long weight;
    internal Func<bool>? Available { get; set; }
    internal event Action? Changed;
    internal int Count => entries.Count;
    internal int Position { get; private set; }
    internal IReadOnlyList<string> Labels => entries.Select(x => x.Label).ToArray();
    internal bool IsReplaying { get; private set; }
    private bool Ready => !IsReplaying && gestures.Count == 0 && (Available?.Invoke() ?? true);
    internal bool CanUndo => Position > 0 && Ready;
    internal bool CanRedo => Position < Count && Ready;

    internal void BeginGesture(object key)
    {
        if (gestures.Add(key)) sequence++;
    }

    internal void EndGesture(object key)
    {
        if (!gestures.Remove(key)) return;
        ++sequence;
        Notify();
    }

    internal void Watch(Slider slider)
    {
        slider.AddHandler(UIElement.PreviewMouseDownEvent, new MouseButtonEventHandler((_, e) =>
        {
            if (e.ChangedButton == MouseButton.Left) BeginGesture(slider);
        }), true);
        slider.AddHandler(UIElement.PreviewMouseUpEvent, new MouseButtonEventHandler((_, _) => EndGesture(slider)), true);
        slider.AddHandler(UIElement.LostMouseCaptureEvent, new MouseEventHandler((_, _) => EndGesture(slider)), true);
        slider.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
                BeginGesture(slider);
        };
        slider.AddHandler(UIElement.PreviewKeyUpEvent, new KeyEventHandler((_, _) => EndGesture(slider)), true);
        slider.LostKeyboardFocus += (_, _) => EndGesture(slider);
        slider.Unloaded += (_, _) => EndGesture(slider);
    }

    internal void Push(string label, Action undo, Action redo, object? mergeKey = null, long bytes = 0)
    {
        if (IsReplaying) return;
        if (Position < Count)
        {
            for (var index = Position; index < Count; index++) weight -= entries[index].Bytes;
            entries.RemoveRange(Position, Count - Position);
            sequence++;
        }
        var now = Environment.TickCount64;
        if (mergeKey != null && entries.Count > 0 && entries[^1] is { } last &&
            Equals(last.Key, mergeKey) && last.Sequence == sequence && (gestures.Count > 0 || now - last.Time < 300))
        {
            entries[^1] = last with { Redo = redo, Label = label, Time = now };
            if (gestures.Count == 0) Notify();
            return;
        }
        entries.Add(new Entry(label, undo, redo, mergeKey, sequence, now, bytes));
        weight += bytes;
        while (entries.Count > Limit || weight > ExtraAudioLimit && entries.Count > 1)
        {
            weight -= entries[0].Bytes;
            entries.RemoveAt(0);
        }
        Position = Count;
        Notify();
    }

    internal void Clear()
    {
        entries.Clear();
        weight = 0;
        gestures.Clear();
        ++sequence;
        Position = 0;
        Notify();
    }

    internal bool Undo() => CanUndo && Replay(-1);
    internal bool Redo() => CanRedo && Replay(1);

    private bool Replay(int direction)
    {
        IsReplaying = true;
        sequence++;
        try
        {
            var entry = entries[direction < 0 ? Position - 1 : Position];
            if (direction < 0) entry.Undo(); else entry.Redo();
            Position += direction;
            return true;
        }
        finally { IsReplaying = false; Notify(); }
    }

    internal void Notify()
    {
        Changed?.Invoke();
        CommandManager.InvalidateRequerySuggested();
    }
}
