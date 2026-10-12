using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using FuzzyExplore.Fzf;
using FuzzyExplore.Indexing;
using FuzzyExplore.Search;
using FuzzyExplore.Shell;

namespace FuzzyExplore.UI;

/// <summary>
/// Custom-drawn, virtualized result list. Only the visible rows are measured and drawn,
/// and match highlighting is computed lazily for those rows.
/// </summary>
internal sealed class ResultsView : FrameworkElement
{
    public const double RowHeight = 36;
    private const double IconX = 14, TextX = 42, RightPad = 14;

    private static readonly Typeface NameFace = new(new FontFamily("Segoe UI Variable Text, Segoe UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
    private static readonly Typeface DirFace = NameFace;

    private readonly MatchScratch _scratch = new();
    private readonly List<int> _positions = [];
    private bool[] _hit = new bool[1024];

    private SearchSnapshot? _snap;
    private Theme? _theme;
    private int _selected, _top, _hover = -1;
    private string? _emptyTitle, _emptyHint;

    public event Action? ItemActivated;
    public event Action? SelectionChanged;

    public int Count => _snap?.Top.Length ?? 0;
    public int SelectedIndex => _selected;
    public int SelectedEntry => Count > 0 ? _snap!.Top[_selected] : -1;
    public SearchSnapshot? Snapshot => _snap;
    private int VisibleRows => Math.Max(1, (int)(ActualHeight / RowHeight));

    public ResultsView()
    {
        Focusable = false;
        ClipToBounds = true;
        SnapsToDevicePixels = true;
    }

    public void SetTheme(Theme theme)
    {
        _theme = theme;
        InvalidateVisual();
    }

    public void SetEmptyState(string? title, string? hint)
    {
        if (_emptyTitle == title && _emptyHint == hint) return;
        _emptyTitle = title;
        _emptyHint = hint;
        if (Count == 0) InvalidateVisual();
    }

    public void Clear()
    {
        _snap = null;
        _selected = _top = 0;
        _hover = -1;
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    /// <param name="keepSelection">Keep the same item selected if it is still in the list (used while results stream in).</param>
    public void SetSnapshot(SearchSnapshot snap, bool keepSelection, string? selectPath = null)
    {
        int keepEntry = keepSelection ? SelectedEntry : -1;
        _snap = snap;

        int idx = -1;
        if (selectPath != null)
        {
            for (int i = 0; i < snap.Top.Length; i++)
                if (string.Equals(snap.Index.FullPath(snap.Top[i]), selectPath, StringComparison.OrdinalIgnoreCase)) { idx = i; break; }
        }
        else if (keepEntry >= 0)
        {
            idx = Array.IndexOf(snap.Top, keepEntry);
        }

        if (idx >= 0) _selected = idx;
        else if (!keepSelection) { _selected = 0; _top = 0; }
        ClampAndReveal();
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    // ---- navigation ------------------------------------------------------------------------------

    public void Move(int delta)
    {
        if (Count == 0) return;
        _selected = Math.Clamp(_selected + delta, 0, Count - 1);
        ClampAndReveal();
        InvalidateVisual();
        SelectionChanged?.Invoke();
    }

    public void Page(int direction) => Move(direction * Math.Max(1, VisibleRows - 1));

    public void MoveToEdge(bool end) => Move(end ? Count : -Count);

    private void Scroll(int rows)
    {
        int max = Math.Max(0, Count - VisibleRows);
        int top = Math.Clamp(_top + rows, 0, max);
        if (top == _top) return;
        _top = top;
        InvalidateVisual();
    }

    private void ClampAndReveal()
    {
        if (Count == 0) { _selected = 0; _top = 0; return; }
        _selected = Math.Clamp(_selected, 0, Count - 1);
        int visible = VisibleRows;
        if (_selected < _top) _top = _selected;
        else if (_selected >= _top + visible) _top = _selected - visible + 1;
        _top = Math.Clamp(_top, 0, Math.Max(0, Count - visible));
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        ClampAndReveal();
    }

    // ---- mouse -------------------------------------------------------------------------------------

    private int RowAt(double y)
    {
        int i = _top + (int)(y / RowHeight);
        return y >= 0 && i < Count ? i : -1;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        int i = RowAt(e.GetPosition(this).Y);
        if (i != _hover) { _hover = i; InvalidateVisual(); }
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        if (_hover != -1) { _hover = -1; InvalidateVisual(); }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        int i = RowAt(e.GetPosition(this).Y);
        if (i >= 0)
        {
            _selected = i;
            InvalidateVisual();
            SelectionChanged?.Invoke();
            if (e.ClickCount == 2) ItemActivated?.Invoke();
        }
        e.Handled = true;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        Scroll(-Math.Sign(e.Delta) * 3);
        _hover = RowAt(e.GetPosition(this).Y);
        e.Handled = true;
    }

    // ---- rendering ---------------------------------------------------------------------------------

    protected override void OnRender(DrawingContext dc)
    {
        var t = _theme;
        if (t == null) return;
        double w = ActualWidth, h = ActualHeight;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // hit-test surface

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_snap == null || Count == 0)
        {
            DrawEmpty(dc, t, w, h, dpi);
            return;
        }

        int rows = (int)Math.Ceiling(h / RowHeight);
        for (int r = 0; r < rows; r++)
        {
            int i = _top + r;
            if (i >= Count) break;
            double y = r * RowHeight;
            var rowRect = new Rect(0, y + 1, w, RowHeight - 2);
            if (i == _selected)
            {
                dc.DrawRoundedRectangle(t.Selected, null, rowRect, 5, 5);
                dc.DrawRoundedRectangle(t.Accent, null, new Rect(0, y + (RowHeight - 16) / 2, 3, 16), 1.5, 1.5);
            }
            else if (i == _hover)
            {
                dc.DrawRoundedRectangle(t.Hover, null, rowRect, 5, 5);
            }
            DrawRow(dc, t, _snap.Top[i], y, w, dpi);
        }

        // scroll indicator
        int visible = VisibleRows;
        if (Count > visible)
        {
            double track = h - 8;
            double thumb = Math.Max(24, track * visible / Count);
            double pos = 4 + (track - thumb) * _top / Math.Max(1, Count - visible);
            dc.DrawRoundedRectangle(t.TextTertiary, null, new Rect(w - 4, pos, 2.5, thumb), 1.25, 1.25);
        }
    }

    private void DrawRow(DrawingContext dc, Theme t, int id, double y, double width, double dpi)
    {
        var index = _snap!.Index;
        ref readonly var e = ref index[id];
        string dir = index.DirPath(e.Dir);
        var name = index.Name(e);
        bool hidden = (e.Flags & EntryFlags.Hidden) != 0;

        // highlight positions over "dir\name"
        int textLen = dir.Length + name.Length;
        var buf = _scratch.EnsureText(textLen);
        dir.CopyTo(buf);
        name.CopyTo(buf.AsSpan(dir.Length));
        if (_hit.Length < textLen + 1) _hit = new bool[textLen * 2];
        Array.Clear(_hit, 0, textLen + 1);
        if (!_snap.Pattern.IsEmpty)
        {
            _snap.Pattern.Positions(buf.AsSpan(0, textLen), _scratch, _positions);
            foreach (int p in _positions)
                if ((uint)p < (uint)textLen) _hit[p] = true;
        }

        var icon = IconCache.Get(name, e.IsDirectory);
        if (icon != null)
        {
            var iconRect = new Rect(IconX, y + (RowHeight - 16) / 2, 16, 16);
            if (hidden) dc.PushOpacity(0.55);
            dc.DrawImage(icon, iconRect);
            if (hidden) dc.Pop();
        }

        double x = TextX;
        double avail = width - x - RightPad;

        // file name
        var nameText = new FormattedText(name.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            NameFace, 14, hidden ? t.TextSecondary : t.TextPrimary, dpi)
        {
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxTextWidth = Math.Max(40, dir.Length > 0 ? avail * 0.7 : avail),
        };
        Highlight(nameText, dir.Length, name.Length, t);
        double nameY = Math.Round(y + (RowHeight - nameText.Height) / 2);
        dc.DrawText(nameText, new Point(x, nameY));
        x += nameText.WidthIncludingTrailingWhitespace + 10;

        // parent folder (relative), elided from the left so the part closest to the file stays visible
        if (dir.Length > 1)
        {
            double dirAvail = width - x - RightPad;
            if (dirAvail < 30) return;
            int dirLen = dir.Length - 1; // without trailing separator
            var dirText = MakeDirText(dir, dirLen, dirAvail, t, dpi);
            double dirY = nameY + nameText.Baseline - dirText.Baseline;
            dc.DrawText(dirText, new Point(x, dirY));
        }
    }

    private FormattedText MakeDirText(string dir, int dirLen, double avail, Theme t, double dpi)
    {
        FormattedText Build(int from, bool ellipsis)
        {
            string s = ellipsis ? "…\\" + dir.Substring(from, dirLen - from) : dir[..dirLen];
            var ft = new FormattedText(s, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, DirFace, 12.5, t.TextTertiary, dpi)
            {
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
                MaxTextWidth = Math.Max(1, avail),
            };
            int shift = ellipsis ? 2 : 0;
            for (int i = from; i < dirLen; i++)
            {
                if (!_hit[i]) continue;
                int run = i;
                while (run + 1 < dirLen && _hit[run + 1]) run++;
                ft.SetForegroundBrush(t.AccentText, i - from + shift, run - i + 1);
                ft.SetFontWeight(FontWeights.SemiBold, i - from + shift, run - i + 1);
                i = run;
            }
            return ft;
        }

        var full = Build(0, false);
        if (full.WidthIncludingTrailingWhitespace <= avail) return full;

        // drop leading segments until it fits
        for (int i = 0; i < dirLen; i++)
        {
            if (dir[i] != '\\') continue;
            var candidate = Build(i + 1, true);
            if (candidate.WidthIncludingTrailingWhitespace <= avail) return candidate;
        }
        int last = dir.LastIndexOf('\\', dirLen - 1);
        return last >= 0 ? Build(last + 1, true) : full;
    }

    private void Highlight(FormattedText ft, int offset, int length, Theme t)
    {
        for (int i = 0; i < length; i++)
        {
            int p = offset + i;
            if (!_hit[p]) continue;
            int run = i;
            while (run + 1 < length && _hit[offset + run + 1]) run++;
            ft.SetForegroundBrush(t.AccentText, i, run - i + 1);
            ft.SetFontWeight(FontWeights.SemiBold, i, run - i + 1);
            i = run;
        }
    }

    private void DrawEmpty(DrawingContext dc, Theme t, double w, double h, double dpi)
    {
        if (string.IsNullOrEmpty(_emptyTitle)) return;
        var title = new FormattedText(_emptyTitle, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, NameFace, 14, t.TextSecondary, dpi)
        {
            TextAlignment = TextAlignment.Center,
            MaxTextWidth = Math.Max(1, w - 40),
        };
        double total = title.Height;
        FormattedText? hint = null;
        if (!string.IsNullOrEmpty(_emptyHint))
        {
            hint = new FormattedText(_emptyHint, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, NameFace, 12.5, t.TextTertiary, dpi)
            {
                TextAlignment = TextAlignment.Center,
                MaxTextWidth = Math.Max(1, w - 40),
            };
            total += 6 + hint.Height;
        }
        double y = Math.Round((h - total) / 2 - 8);
        dc.DrawText(title, new Point(20, y));
        if (hint != null) dc.DrawText(hint, new Point(20, y + title.Height + 6));
    }
}
