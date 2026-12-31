using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

internal sealed class CaptionWordLookup : IDisposable
{
    static readonly Regex EnglishWord = new Regex(
        @"(?<![A-Za-z0-9_])[A-Za-z]+(?:['’\-][A-Za-z]+)*(?![A-Za-z0-9_])",
        RegexOptions.CultureInvariant);

    readonly TextBlock caption;
    readonly Func<bool> shiftHeld;
    readonly TextBlock meaning = new TextBlock
    {
        Foreground = Brushes.White, FontSize = 15, MaxWidth = 350, TextWrapping = TextWrapping.Wrap
    };
    readonly Popup popup;
    readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
    readonly Task<Dictionary<string, string>> dictionary =
        Task.Factory.StartNew<Dictionary<string, string>>(LoadDictionary, System.Threading.CancellationToken.None,
            TaskCreationOptions.None, TaskScheduler.Default);
    string shownWord;
    bool shownFromClick;
    bool shownWhileLoading;
    string clickedWord;
    double clickedX;
    long clickExpires;
    static readonly long ClickDuration = System.Diagnostics.Stopwatch.Frequency * 5;

    public CaptionWordLookup(TextBlock caption, Func<bool> shiftHeld)
    {
        this.caption = caption;
        this.shiftHeld = shiftHeld;
        popup = new Popup
        {
            AllowsTransparency = true,
            IsHitTestVisible = false,
            StaysOpen = true,
            Placement = PlacementMode.Mouse,
            PlacementTarget = caption,
            CustomPopupPlacementCallback = PlaceClickedPopup,
            Child = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(27, 33, 43)),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10, 7, 10, 7),
                Child = meaning
            }
        };
        timer.Tick += delegate { Refresh(); };
        caption.MouseEnter += delegate { timer.Start(); Refresh(); };
        caption.MouseLeave += delegate { if (clickedWord == null) { timer.Stop(); Hide(); } };
        caption.IsVisibleChanged += delegate
        {
            if (!caption.IsVisible)
            {
                clickedWord = null;
                timer.Stop();
                Hide();
            }
        };
    }

    public bool ShowClickedWord(Point point)
    {
        clickedWord = WordAtPoint(caption, point);
        if (clickedWord == null) return false;
        clickedX = point.X;
        clickExpires = System.Diagnostics.Stopwatch.GetTimestamp() + ClickDuration;
        Hide();
        timer.Start();
        Refresh();
        return true;
    }

    CustomPopupPlacement[] PlaceClickedPopup(Size popupSize, Size captionSize, Point offset)
    {
        const double gap = 10;
        double left = clickedX - popupSize.Width / 2;
        return new[]
        {
            new CustomPopupPlacement(new Point(left, -popupSize.Height - gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(left, captionSize.Height + gap), PopupPrimaryAxis.Horizontal)
        };
    }

    void Hide()
    {
        popup.IsOpen = false;
        shownWord = null;
    }

    void Refresh()
    {
        if (clickedWord != null && System.Diagnostics.Stopwatch.GetTimestamp() >= clickExpires)
            clickedWord = null;
        bool hovering = caption.IsMouseOver;
        if (clickedWord == null && !hovering) timer.Stop();
        string word = clickedWord ?? (hovering && shiftHeld() ? WordAtPoint(caption, Mouse.GetPosition(caption)) : null);
        if (word == null)
        {
            Hide();
            return;
        }

        bool fromClick = clickedWord != null;
        bool loading = !dictionary.IsCompleted;
        if ((loading && !fromClick) || (shownFromClick == fromClick && shownWhileLoading == loading &&
            String.Equals(shownWord, word, StringComparison.OrdinalIgnoreCase)))
            return;

        Hide();
        string translation;
        meaning.Text = word + "\n" + (!dictionary.IsCompleted ? "正在加载词典…" :
            dictionary.Status != TaskStatus.RanToCompletion ? "离线词典加载失败" :
            dictionary.Result.TryGetValue(word.Replace('’', '\''), out translation)
            ? translation
            : "离线词典未收录");
        shownWord = word;
        shownWhileLoading = loading;
        shownFromClick = fromClick;
        popup.Placement = fromClick ? PlacementMode.Custom : PlacementMode.Mouse;
        popup.IsOpen = true;
    }

    internal static string WordAtPoint(TextBlock caption, Point point)
    {
        if (!caption.IsArrangeValid) caption.UpdateLayout();
        TextPointer caret = caption.GetPositionFromPoint(point, false);
        if (caret == null) return null;
        int index = new TextRange(caption.ContentStart, caret).Text.Length;
        Rect insertion = caret.GetCharacterRect(LogicalDirection.Forward);
        if (!insertion.IsEmpty && point.X < insertion.X) index--;
        foreach (Match match in EnglishWord.Matches(caption.Text))
            if (index >= match.Index && index < match.Index + match.Length)
                return match.Value;
        return null;
    }

    internal static Dictionary<string, string> LoadDictionary()
    {
        var words = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        using (Stream data = Assembly.GetExecutingAssembly().GetManifestResourceStream("CaptionDictionary.tsv.gz"))
        using (var gzip = new GZipStream(data, CompressionMode.Decompress))
        using (var reader = new StreamReader(gzip))
        {
            string line;
            while ((line = reader.ReadLine()) != null)
            {
                int separator = line.IndexOf('\t');
                if (separator > 0)
                    words[line.Substring(0, separator)] = line.Substring(separator + 1);
            }
        }
        return words;
    }

    public void Dispose()
    {
        timer.Stop();
        Hide();
    }
}
